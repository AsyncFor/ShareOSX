#region License Information (GPL v3)

/*
    ShareX - A program that allows you to take screenshots and share any file type
    Copyright (c) 2007-2026 ShareX Team

    This program is free software; you can redistribute it and/or
    modify it under the terms of the GNU General Public License
    as published by the Free Software Foundation; either version 2
    of the License, or (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

    Optionally you can also view the license at <http://www.gnu.org/licenses/>.
*/

#endregion License Information (GPL v3)

using ShareX.HelpersLib;
using ShareX.Platform;
using ShareX.Platform.MacOS;
using ShareX.Platform.MacOS.Native;
using ShareX.ScreenRecordingLib.Audio;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ShareX.ScreenRecordingLib.MacOS;

/// <summary>A single native recording session. Prepare during a countdown to remove setup from StartAsync.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacScreenRecorder : INativeScreenRecording
{
    // ScreenCaptureKit delivers audio packets noticeably later than their timestamps.
    private static readonly long AudioLatency = TimeSpan.FromMilliseconds(200).Ticks;
    private static readonly long Timeout = TimeSpan.FromSeconds(10).Ticks;

    private readonly NativeRecordingRequest request;
    private readonly bool isGif, hasAudio;
    private readonly RecordingClock clock = new();
    private readonly object sync = new();
    private readonly ManualResetEvent stop = new(false);
    private readonly ManualResetEvent begin = new(false);
    private readonly AutoResetEvent changed = new(false);
    private readonly TaskCompletionSource prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<NativeRecordingResult> completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Thread? worker;
    private bool startRequested, disposed, resumeRequested;
    private PlatformRectangle? resumeRegion;
    // Pixels per point of the recording, known once it is prepared.
    private double scale = 1;
    private int aborted;

    public Task<NativeRecordingResult> Completion => completed.Task;
    /// <summary>Nonfatal camera errors; screen and audio recording continue.</summary>
    public event Action<string>? Diagnostic;
    /// <summary>GIF encoding progress after capture has stopped, from 0 to 100.</summary>
    public event Action<int>? EncodingProgressChanged;

    public MacScreenRecorder(NativeRecordingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.OutputPath);
        string extension = Path.GetExtension(request.OutputPath);
        isGif = extension.Equals(".gif", StringComparison.OrdinalIgnoreCase);
        hasAudio = !isGif && (request.CaptureSystemAudio || request.CaptureMicrophone);
        Validate(request, extension);
        this.request = request with { OutputPath = Path.GetFullPath(request.OutputPath) };
    }

    private void Validate(NativeRecordingRequest request, string extension)
    {
        if (!isGif && !extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Native recording writes H.264/AAC MP4 or adaptive GIF files.", nameof(request));
        if (request.WindowHandle == 0 && (request.Region.Width < 2 || request.Region.Height < 2))
            throw new ArgumentException("Select a window or a region of at least 2 × 2 pixels.", nameof(request));
        if (request.FramesPerSecond is < 1 or > 240) throw new ArgumentOutOfRangeException(nameof(request.FramesPerSecond));
        if (isGif && request.FramesPerSecond > 100)
            throw new ArgumentOutOfRangeException(nameof(request.FramesPerSecond), "GIF frames have a minimum duration of 10 ms.");
        if (!isGif && request.VideoBitrate is < 100_000 or > 200_000_000) throw new ArgumentOutOfRangeException(nameof(request.VideoBitrate));
        if (request.Duration < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(request.Duration));
        if (!Enum.IsDefined(request.CameraResolution)) throw new ArgumentOutOfRangeException(nameof(request.CameraResolution));
        if (!Enum.IsDefined(request.CameraPosition)) throw new ArgumentOutOfRangeException(nameof(request.CameraPosition));
        if (!Enum.IsDefined(request.CameraShape)) throw new ArgumentOutOfRangeException(nameof(request.CameraShape));
        if (request.CameraFramesPerSecond is < 1 or > 60) throw new ArgumentOutOfRangeException(nameof(request.CameraFramesPerSecond));
        if (request.CameraWidthPercent is < 5 or > 50) throw new ArgumentOutOfRangeException(nameof(request.CameraWidthPercent));
        if (request.CameraMargin is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(request.CameraMargin));
        if (!float.IsFinite(request.SystemAudioGain) || request.SystemAudioGain is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(request.SystemAudioGain));
        if (!float.IsFinite(request.MicrophoneGain) || request.MicrophoneGain is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(request.MicrophoneGain));
    }

    public async Task PrepareAsync(CancellationToken cancellationToken = default)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (worker == null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                worker = new Thread(Run) { IsBackground = true, Name = "ShareX native recording" };
                worker.Start();
            }
        }
        // Cancellation stops this session, including its capture streams and partially created output.
        using CancellationTokenRegistration registration = cancellationToken.Register(RequestStop);
        await prepared.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await PrepareAsync(cancellationToken).ConfigureAwait(false);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (startRequested) throw new InvalidOperationException("A recorder instance can only be started once.");
            startRequested = true;
            begin.Set();
        }
        using CancellationTokenRegistration registration = cancellationToken.Register(RequestStop);
        await started.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Pause()
    {
        lock (sync)
        {
            if (disposed) return;
            resumeRequested = false;
            resumeRegion = null;
            clock.Pause();
            changed.Set();
        }
    }

    public void Resume() => RequestResume(null);

    /// <summary>Resume desktop capture at a new position, keeping the recording's output dimensions.</summary>
    public void Resume(PlatformRectangle region)
    {
        if (request.WindowHandle != 0) throw new InvalidOperationException("Window capture follows its target window rather than a desktop region.");
        int sizeMask = isGif ? -1 : ~1;
        if ((ToPixels(region.Width) & sizeMask) != (ToPixels(request.Region.Width) & sizeMask) ||
            (ToPixels(region.Height) & sizeMask) != (ToPixels(request.Region.Height) & sizeMask))
            throw new ArgumentException("Moving the recording region cannot change its output dimensions.", nameof(region));
        RequestResume(region);
    }

    private int ToPixels(int points) => (int)Math.Round(points * Volatile.Read(ref scale));

    private void RequestResume(PlatformRectangle? region)
    {
        lock (sync)
        {
            if (disposed || !clock.IsPaused) return;
            resumeRegion = region;
            resumeRequested = true;
            changed.Set();
        }
    }

    /// <summary>Nonblocking stop request, safe from a UI thread. Await Completion to finalize the output.</summary>
    public void RequestStop()
    {
        lock (sync) { if (!disposed) stop.Set(); }
    }

    /// <summary>Discard this recording and cancel any pending GIF encoding.</summary>
    public void RequestAbort()
    {
        Interlocked.Exchange(ref aborted, 1);
        RequestStop();
    }

    private unsafe void Run()
    {
        bool ownsOutput = false;
        string? videoPath = null;
        nint recorder = 0;
        GCHandle audioHandle = default;
        void ReleaseRecorder()
        {
            if (recorder != 0) RecorderNative.DestroyRecorder(recorder);
            recorder = 0;
        }
        try
        {
            PlatformRectangle? window = request.WindowHandle != 0 ? GetWindowBounds() : null;
            RecorderConfig config = MacNativeScreenRecorderService.CreateConfig(request,
                PlatformServices.Current.ScreenCapture.GetScreens(), window);
            Volatile.Write(ref scale, config.Scale);
            int width = config.OutputWidth, height = config.OutputHeight;
            RequirePermissions();
            string directory = Path.GetDirectoryName(request.OutputPath)!;
            Directory.CreateDirectory(directory);
            // Reserve the name atomically. Never overwrite or delete a pre-existing user file.
            using (new FileStream(request.OutputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            ownsOutput = true;
            // AVAssetWriter refuses an existing file, so it writes beside the reserved name and then replaces it.
            if (!isGif) videoPath = Path.Combine(directory, $".{Path.GetFileName(request.OutputPath)}.{Guid.NewGuid():N}.mp4");
            AudioMixer mixer = new(clock);
            AudioSink? sink = null;
            if (hasAudio)
            {
                sink = new(mixer, request.SystemAudioGain, request.MicrophoneGain);
                audioHandle = GCHandle.Alloc(sink);
            }
            recorder = RecorderNative.CreateRecorder(config, videoPath, request.MicrophoneDeviceId, request.CameraDeviceId,
                &OnAudio, GCHandle.ToIntPtr(audioHandle), out RecorderInfo info, out _);
            if (info.Hevc != 0) ReportDiagnostic($"H.264 cannot encode a {width} × {height} recording on this Mac, using HEVC.");
            string encoderName = isGif ? "ShareX adaptive GIF encoder" : info.Hevc != 0 ? "HEVC (VideoToolbox)" : "H.264 (VideoToolbox)";
            bool hardware = !isGif && info.Hardware != 0;
            using GifFrameRecorder? gif = isGif ? new(request.OutputPath, width, height) : null;
            GifFrameRecorder.CopyFrame? copyFrame = isGif
                ? (destination, rowBytes) => RecorderNative.CopyRecorderFrame(recorder, destination, rowBytes) : null;
            prepared.TrySetResult();
            if (WaitHandle.WaitAny([stop, begin]) == 0) throw new OperationCanceledException("Recording stopped before capture began.");
            string warning = RecorderNative.StartRecorder(recorder, MacScreenOverlay.GetWindowNumbers());
            if (warning.Length > 0) ReportDiagnostic(warning);
            long waitStart = RecordingClock.Now;
            RecorderState state;
            while ((state = RecorderNative.PollRecorder(recorder)).HasFrame == 0)
            {
                if (stop.WaitOne(5)) throw new OperationCanceledException("Recording stopped before the first video frame.");
                sink?.ThrowIfFailed();
                if (state.Ended != 0) throw new IOException("Screen sharing was stopped before recording started.");
                if (RecordingClock.Now - waitStart > Timeout)
                    throw new TimeoutException("macOS did not deliver a capture frame. The window may be minimized, protected, or unavailable.");
            }
            clock.Start(RecordingClock.Now);
            int fps = request.FramesPerSecond;
            long nextFrame = 0, written = 0, dropped = 0, audioFrame = 0, duration = 0;
            bool cameraDisabled = !request.CaptureCamera;
            int cameraFrames = 0;
            long lastCameraFrame = 0;
            short[] audioBlock = new short[480 * 2]; // 10 ms, 48 kHz stereo
            WaitHandle[] waits = [stop, changed];
            PlatformRectangle currentRegion = request.Region;
            long resumeWaitStart = 0, nextWindowCheck = 0;
            while (!stop.WaitOne(0))
            {
                state = RecorderNative.PollRecorder(recorder);
                if (state.Ended != 0) break;
                sink?.ThrowIfFailed();
                if (window is PlatformRectangle original && RecordingClock.Now >= nextWindowCheck)
                {
                    // The recording keeps its dimensions, so it ends when the window closes or is resized.
                    if (GetWindowBounds() is not PlatformRectangle bounds || bounds.Width != original.Width || bounds.Height != original.Height) break;
                    nextWindowCheck = RecordingClock.Now + TimeSpan.FromMilliseconds(500).Ticks;
                }
                if (clock.IsPaused)
                {
                    PlatformRectangle? requestedRegion;
                    lock (sync) requestedRegion = resumeRequested ? resumeRegion : null;
                    if (requestedRegion is PlatformRectangle region && region != currentRegion)
                    {
                        // Only the screen streams change. Keep the encoder, camera, audio and media timeline alive.
                        // The recording's scale stays: on a display with another scale the region covers the same
                        // points and is resampled to the same output size.
                        RecorderNative.SetRecorderRegion(recorder, ToPixels(region.X), ToPixels(region.Y));
                        currentRegion = region;
                        resumeWaitStart = RecordingClock.Now;
                        continue;
                    }
                    if (state.HasFrame == 0 && RecordingClock.Now - resumeWaitStart > Timeout)
                        throw new TimeoutException("macOS did not deliver a frame for the moved recording region.");
                    WriteAudioUntil(recorder, mixer, audioBlock, ref audioFrame, clock.Elapsed);
                    lock (sync)
                    {
                        // Keep media time paused until the new region has a frame. A later pause or
                        // resume request supersedes this one without briefly recording an old target.
                        if (resumeRequested && resumeRegion == requestedRegion && state.HasFrame != 0)
                        {
                            clock.Resume();
                            resumeRequested = false;
                            resumeRegion = null;
                        }
                    }
                    if (!clock.IsPaused) continue;
                    if (WaitHandle.WaitAny(waits, 20) == 0) break;
                    continue;
                }
                long elapsed = clock.Elapsed;
                if (request.Duration > TimeSpan.Zero && elapsed >= request.Duration.Ticks) break;
                if (!cameraDisabled)
                {
                    if (state.CameraFrames != cameraFrames)
                    {
                        cameraFrames = state.CameraFrames;
                        lastCameraFrame = elapsed;
                    }
                    string? failure = state.CameraFailed != 0 ? RecorderNative.GetRecorderCameraError(recorder)
                        : elapsed - lastCameraFrame > Timeout ? "The camera did not deliver a new frame for ten seconds." : null;
                    if (failure != null)
                    {
                        cameraDisabled = true;
                        RecorderNative.DisableRecorderCamera(recorder);
                        ReportDiagnostic($"Camera overlay disabled; screen and audio recording continue. {failure}");
                    }
                }
                if (elapsed >= nextFrame * TimeSpan.TicksPerSecond / fps)
                {
                    // Skip overdue frame slots. Never accelerate playback or queue a catch-up burst.
                    long dueFrame = elapsed * fps / TimeSpan.TicksPerSecond;
                    if (written > 0 && dueFrame > nextFrame)
                    {
                        dropped += dueFrame - nextFrame;
                        nextFrame = dueFrame;
                    }
                    bool accepted = gif != null
                        ? gif.TryAddFrame(nextFrame * TimeSpan.TicksPerSecond / fps, copyFrame!)
                        : RecorderNative.WriteRecorderVideo(recorder, nextFrame);
                    nextFrame++;
                    if (accepted)
                    {
                        written++;
                        duration = nextFrame * TimeSpan.TicksPerSecond / fps;
                        started.TrySetResult();
                    }
                    else dropped++;
                }
                // Timestamps keep late packets aligned with video.
                WriteAudioUntil(recorder, mixer, audioBlock, ref audioFrame, Math.Max(0, clock.Elapsed - AudioLatency));
                long remaining = nextFrame * TimeSpan.TicksPerSecond / fps - clock.Elapsed;
                int wait = (int)Math.Ceiling(Math.Max(0, remaining) / (double)TimeSpan.TicksPerMillisecond);
                if (WaitHandle.WaitAny(waits, wait) == 0) break;
            }
            long stoppedAt = clock.Elapsed;
            // Stop and drain capture before writing the final audio blocks and finalizing the container.
            RecorderNative.StopRecorderCapture(recorder);
            clock.Stop();
            duration = Math.Max(duration, request.Duration > TimeSpan.Zero ? Math.Min(stoppedAt, request.Duration.Ticks) : stoppedAt);
            if (Volatile.Read(ref aborted) != 0) throw new OperationCanceledException("Recording aborted.");
            if (written == 0) throw new IOException("No video frames were accepted by the encoder.");
            if (gif == null)
            {
                if (hasAudio)
                {
                    // The writer may wait for more video before it accepts the remaining audio.
                    RecorderNative.EndRecorderVideo(recorder);
                    WriteAudioUntil(recorder, mixer, audioBlock, ref audioFrame, duration, flush: true);
                }
                RecorderNative.FinishRecorder(recorder, duration);
                File.Move(videoPath!, request.OutputPath, true);
            }
            else
            {
                ReleaseRecorder();
                gif.Finish(duration, ReportEncodingProgress, () => Volatile.Read(ref aborted) != 0);
            }
            completed.TrySetResult(new(encoderName, hardware, written, dropped, mixer.Discontinuities));
        }
        catch (Exception ex)
        {
            try
            {
                ReleaseRecorder();
                if (ownsOutput)
                {
                    if (videoPath != null) File.Delete(videoPath);
                    File.Delete(request.OutputPath);
                }
            }
            catch (Exception cleanup) { ex = new AggregateException("Recording failed and its incomplete output could not be removed.", ex, cleanup); }
            prepared.TrySetException(ex); started.TrySetException(ex); completed.TrySetException(ex);
        }
        finally
        {
            clock.Stop();
            ReleaseRecorder();
            // Only after the recorder is gone can no more audio callbacks arrive.
            if (audioHandle.IsAllocated) audioHandle.Free();
        }
    }

    // Also finds a minimized window or one on another Space, which must not end its recording.
    private PlatformRectangle? GetWindowBounds() => MacWindowService.GetExistingWindowBounds(request.WindowHandle);

    private void RequirePermissions()
    {
        if (!CoreGraphics.CGPreflightScreenCaptureAccess() && !CoreGraphics.CGRequestScreenCaptureAccess())
            throw new UnauthorizedAccessException("ShareX needs Screen Recording permission. Allow ShareX in System Settings > " +
                "Privacy & Security > Screen & System Audio Recording, then restart ShareX.");
        if (request.CaptureCamera && !RecorderNative.RequestMediaAccess(true))
            throw new UnauthorizedAccessException("ShareX needs Camera permission. Allow it in System Settings > " +
                "Privacy & Security > Camera, or turn off the camera overlay.");
        if (hasAudio && request.CaptureMicrophone && !RecorderNative.RequestMediaAccess(false))
            throw new UnauthorizedAccessException("ShareX needs Microphone permission. Allow it in System Settings > " +
                "Privacy & Security > Microphone, or turn off microphone recording.");
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnAudio(nint context, int source, long timestamp, float* samples, int frames)
    {
        AudioSink sink = (AudioSink)GCHandle.FromIntPtr(context).Target!;
        try { sink.Write(source, timestamp, frames, new ReadOnlySpan<float>(samples, frames * 2)); }
        catch (Exception ex) { sink.Fail(ex); } // Exceptions must not cross into native code.
    }

    /// <summary>Feeds the mixer from the two native capture queues, one per source.</summary>
    private sealed class AudioSink(AudioMixer mixer, float systemGain, float microphoneGain)
    {
        private readonly long[] expected = new long[2];
        private Exception? failure;

        public void Write(int source, long timestamp, int frames, ReadOnlySpan<float> packet)
        {
            bool gap = expected[source] != 0 && Math.Abs(timestamp - expected[source]) > TimeSpan.FromMilliseconds(50).Ticks;
            if (gap) mixer.MarkDiscontinuity();
            expected[source] = timestamp + frames * TimeSpan.TicksPerSecond / AudioMixer.SampleRate;
            mixer.Write(source, timestamp, frames, packet, source == 0 ? systemGain : microphoneGain, gap);
        }

        public void Fail(Exception exception) => Volatile.Write(ref failure, exception);

        public void ThrowIfFailed()
        {
            if (Volatile.Read(ref failure) is Exception exception) throw new IOException("Audio capture failed.", exception);
        }
    }

    private void ReportDiagnostic(string message)
    {
        try { Diagnostic?.Invoke(message); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private void ReportEncodingProgress(int progress)
    {
        try { EncodingProgressChanged?.Invoke(progress); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private void WriteAudioUntil(nint recorder, AudioMixer mixer, short[] block, ref long firstFrame, long until, bool flush = false)
    {
        if (!hasAudio) return;
        long endFrame = (long)((Int128)until * AudioMixer.SampleRate / TimeSpan.TicksPerSecond);
        long waitStart = RecordingClock.Now;
        while (firstFrame + block.Length / 2 <= endFrame || (flush && firstFrame < endFrame))
        {
            // Mixed samples are consumed by reading them, so only read what the encoder accepts now.
            if (!RecorderNative.IsRecorderAudioReady(recorder))
            {
                if (!flush) return;
                if (RecordingClock.Now - waitStart > Timeout) throw new TimeoutException("The audio encoder stopped accepting data.");
                Thread.Sleep(2);
                continue;
            }
            int count = (int)Math.Min(block.Length / 2, endFrame - firstFrame);
            Span<short> output = block.AsSpan(0, count * 2);
            mixer.Read(firstFrame, output);
            RecorderNative.WriteRecorderAudio(recorder, output, firstFrame);
            firstFrame += count;
            waitStart = RecordingClock.Now;
        }
    }

    public async ValueTask DisposeAsync()
    {
        RequestStop();
        if (worker != null) { try { await Completion.ConfigureAwait(false); } catch { } }
        worker?.Join();
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            stop.Dispose(); begin.Dispose(); changed.Dispose();
        }
    }
}

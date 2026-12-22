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

using ShareX.AvaloniaUI.Integration;
using ShareX.AvaloniaUI.MacOS;
using ShareX.HelpersLib;
using ShareX.ScreenRecordingLib.Audio;
using ShareX.ScreenRecordingLib.Encoding;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ShareX.ScreenRecordingLib;

/// <summary>A single native recording session. Prepare during a countdown to remove setup from StartAsync.</summary>
public sealed class ScreenRecorder : IDisposable, IAsyncDisposable
{
    // ScreenCaptureKit delivers audio packets noticeably later than their timestamps.
    private static readonly long AudioLatency = TimeSpan.FromMilliseconds(200).Ticks;
    private static readonly long Timeout = TimeSpan.FromSeconds(10).Ticks;

    private readonly RecordingOptions options;
    private readonly RecordingClock clock = new();
    private readonly object sync = new();
    private readonly ManualResetEvent stop = new(false);
    private readonly ManualResetEvent begin = new(false);
    private readonly AutoResetEvent changed = new(false);
    private readonly TaskCompletionSource prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<RecordingResult> completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Thread? worker;
    private bool startRequested, disposed, resumeRequested;
    private Rectangle? resumeRegion;
    private int recording, aborted;

    public Task<RecordingResult> Completion => completed.Task;
    public VideoEncoderInfo? Encoder { get; private set; }
    public CameraCaptureInfo? Camera { get; private set; }
    /// <summary>Nonfatal camera errors; screen and audio recording continue.</summary>
    public event Action<string>? Diagnostic;
    /// <summary>GIF encoding progress after capture has stopped, from 0 to 100.</summary>
    public event Action<int>? EncodingProgressChanged;
    public bool IsRecording => Volatile.Read(ref recording) != 0;
    public bool IsPaused => clock.IsPaused;
    public TimeSpan Elapsed => TimeSpan.FromTicks(clock.Elapsed);

    public ScreenRecorder(RecordingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        this.options = options with { OutputPath = Path.GetFullPath(options.OutputPath) };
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
    public void Resume(Rectangle region)
    {
        if (options.WindowHandle != 0) throw new InvalidOperationException("Window capture follows its target window rather than a desktop region.");
        int sizeMask = options.IsGif ? -1 : ~1;
        if ((region.Width & sizeMask) != (options.Region.Width & sizeMask) || (region.Height & sizeMask) != (options.Region.Height & sizeMask))
            throw new ArgumentException("Moving the recording region cannot change its output dimensions.", nameof(region));
        RequestResume(region);
    }

    private void RequestResume(Rectangle? region)
    {
        lock (sync)
        {
            if (disposed || !clock.IsPaused) return;
            resumeRegion = region;
            resumeRequested = true;
            changed.Set();
        }
    }

    /// <summary>Nonblocking stop request, safe from a UI thread. Await StopAsync or Completion to finalize the output.</summary>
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

    public Task<RecordingResult> StopAsync()
    {
        lock (sync)
        {
            if (worker == null) throw new InvalidOperationException("The recorder has not been prepared.");
            if (!disposed) stop.Set();
        }
        return Completion;
    }

    private unsafe void Run()
    {
        bool ownsOutput = false;
        string? videoPath = null;
        nint recorder = 0;
        GCHandle audioHandle = default;
        void ReleaseRecorder()
        {
            if (recorder != 0) MacOSNative.DestroyRecorder(recorder);
            recorder = 0;
        }
        try
        {
            MacOSRecorderConfig config = CreateConfig();
            int width = config.OutputWidth, height = config.OutputHeight;
            RequirePermissions();
            string directory = Path.GetDirectoryName(options.OutputPath)!;
            Directory.CreateDirectory(directory);
            // Reserve the name atomically. Never overwrite or delete a pre-existing user file.
            using (new FileStream(options.OutputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            ownsOutput = true;
            // AVAssetWriter refuses an existing file, so it writes beside the reserved name and then replaces it.
            if (!options.IsGif) videoPath = Path.Combine(directory, $".{Path.GetFileName(options.OutputPath)}.{Guid.NewGuid():N}.mp4");
            AudioMixer mixer = new(clock);
            AudioSink? sink = null;
            if (options.HasAudio)
            {
                sink = new(mixer, options.SystemAudioGain, options.MicrophoneGain);
                audioHandle = GCHandle.Alloc(sink);
            }
            recorder = MacOSNative.CreateRecorder(config, videoPath, options.MicrophoneDeviceId, options.CameraDeviceId,
                &OnAudio, GCHandle.ToIntPtr(audioHandle), out MacOSRecorderInfo info, out string cameraName);
            if (info.Hevc != 0) ReportDiagnostic($"H.264 cannot encode a {width} × {height} recording on this Mac, using HEVC.");
            Encoder = options.IsGif ? GifWriter.Encoder
                : new(info.Hevc != 0 ? "HEVC (VideoToolbox)" : "H.264 (VideoToolbox)", info.Hardware != 0, false);
            if (options.CaptureCamera)
            {
                uint format = info.CameraPixelFormat;
                Camera = new(cameraName, info.CameraWidth, info.CameraHeight, info.CameraFramesPerSecond,
                    new string([(char)(format >> 24), (char)(format >> 16 & 255), (char)(format >> 8 & 255), (char)(format & 255)]));
            }
            using GifWriter? gifWriter = options.IsGif ? new(options, width, height) : null;
            prepared.TrySetResult();
            if (WaitHandle.WaitAny([stop, begin]) == 0) throw new OperationCanceledException("Recording stopped before capture began.");
            string warning = MacOSNative.StartRecorder(recorder, [.. options.IncludedWindowIds]);
            if (warning.Length > 0) ReportDiagnostic(warning);
            long waitStart = RecordingClock.Now;
            MacOSRecorderState state;
            while ((state = MacOSNative.PollRecorder(recorder)).HasFrame == 0)
            {
                if (stop.WaitOne(5)) throw new OperationCanceledException("Recording stopped before the first video frame.");
                sink?.ThrowIfFailed();
                if (state.Ended != 0) throw new IOException("Screen sharing was stopped before recording started.");
                if (RecordingClock.Now - waitStart > Timeout)
                    throw new TimeoutException("macOS did not deliver a capture frame. The window may be minimized, protected, or unavailable.");
            }
            clock.Start(RecordingClock.Now);
            Volatile.Write(ref recording, 1);
            int fps = options.FramesPerSecond;
            long nextFrame = 0, written = 0, dropped = 0, audioFrame = 0, duration = 0;
            bool cameraDisabled = !options.CaptureCamera;
            int cameraFrames = 0;
            long lastCameraFrame = 0;
            short[] audioBlock = new short[480 * 2]; // 10 ms, 48 kHz stereo
            WaitHandle[] waits = [stop, changed];
            Rectangle currentRegion = options.Region;
            long resumeWaitStart = 0, nextWindowCheck = 0;
            while (!stop.WaitOne(0))
            {
                state = MacOSNative.PollRecorder(recorder);
                if (state.Ended != 0) break;
                sink?.ThrowIfFailed();
                if (options.WindowHandle != 0 && RecordingClock.Now >= nextWindowCheck)
                {
                    // The recording keeps its dimensions, so it ends when the window closes or is resized.
                    if (NativeMethods.GetWindowRect(options.WindowHandle).Size != new Size(config.Width, config.Height)) break;
                    nextWindowCheck = RecordingClock.Now + TimeSpan.FromMilliseconds(500).Ticks;
                }
                if (clock.IsPaused)
                {
                    Rectangle? requestedRegion;
                    lock (sync) requestedRegion = resumeRequested ? resumeRegion : null;
                    if (requestedRegion is Rectangle region && region != currentRegion)
                    {
                        // Only the screen streams change. Keep the encoder, camera, audio and media timeline alive.
                        MacOSNative.SetRecorderRegion(recorder, region.X, region.Y);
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
                if (options.Duration > TimeSpan.Zero && elapsed >= options.Duration.Ticks) break;
                if (!cameraDisabled)
                {
                    if (state.CameraFrames != cameraFrames)
                    {
                        cameraFrames = state.CameraFrames;
                        lastCameraFrame = elapsed;
                    }
                    string? failure = state.CameraFailed != 0 ? MacOSNative.GetRecorderCameraError(recorder)
                        : elapsed - lastCameraFrame > Timeout ? "The camera did not deliver a new frame for ten seconds." : null;
                    if (failure != null)
                    {
                        cameraDisabled = true;
                        MacOSNative.DisableRecorderCamera(recorder);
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
                    bool accepted = gifWriter != null
                        ? gifWriter.TryWriteVideo(recorder, nextFrame * TimeSpan.TicksPerSecond / fps)
                        : MacOSNative.WriteRecorderVideo(recorder, nextFrame);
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
            MacOSNative.StopRecorderCapture(recorder);
            clock.Stop();
            Volatile.Write(ref recording, 0);
            duration = Math.Max(duration, options.Duration > TimeSpan.Zero ? Math.Min(stoppedAt, options.Duration.Ticks) : stoppedAt);
            if (Volatile.Read(ref aborted) != 0) throw new OperationCanceledException("Recording aborted.");
            if (written == 0) throw new IOException("No video frames were accepted by the encoder.");
            if (gifWriter == null)
            {
                if (options.HasAudio)
                {
                    // The writer may wait for more video before it accepts the remaining audio.
                    MacOSNative.EndRecorderVideo(recorder);
                    WriteAudioUntil(recorder, mixer, audioBlock, ref audioFrame, duration, flush: true);
                }
                MacOSNative.FinishRecorder(recorder, duration);
                File.Move(videoPath!, options.OutputPath, true);
            }
            else
            {
                ReleaseRecorder();
                gifWriter.Finish(duration, ReportEncodingProgress, () => Volatile.Read(ref aborted) != 0);
            }
            completed.TrySetResult(new(options.OutputPath, TimeSpan.FromTicks(duration), written, dropped, mixer.Discontinuities, Encoder));
        }
        catch (Exception ex)
        {
            try
            {
                ReleaseRecorder();
                if (ownsOutput)
                {
                    if (videoPath != null) File.Delete(videoPath);
                    File.Delete(options.OutputPath);
                }
            }
            catch (Exception cleanup) { ex = new AggregateException("Recording failed and its incomplete output could not be removed.", ex, cleanup); }
            prepared.TrySetException(ex); started.TrySetException(ex); completed.TrySetException(ex);
        }
        finally
        {
            clock.Stop();
            Volatile.Write(ref recording, 0);
            ReleaseRecorder();
            // Only after the recorder is gone can no more audio callbacks arrive.
            if (audioHandle.IsAllocated) audioHandle.Free();
        }
    }

    private MacOSRecorderConfig CreateConfig()
    {
        bool window = options.WindowHandle != 0;
        Rectangle area = window ? NativeMethods.GetWindowRect(options.WindowHandle) : options.Region;
        int sizeMask = options.IsGif ? -1 : ~1;
        int width = area.Width & sizeMask, height = area.Height & sizeMask;
        if (width < 2 || height < 2) throw new IOException("The window to record is unavailable or too small.");
        (int cameraWidth, int cameraHeight) = options.CameraResolution switch
        {
            CameraCaptureResolution.Size640x480 => (640, 480),
            CameraCaptureResolution.Size1920x1080 => (1920, 1080),
            _ => (1280, 720)
        };
        return new()
        {
            X = area.X,
            Y = area.Y,
            // A window is captured whole and an odd last row or column is cropped, which avoids rescaling it.
            Width = window ? area.Width : width,
            Height = window ? area.Height : height,
            OutputWidth = width,
            OutputHeight = height,
            Scale = DesktopCoordinates.Scale,
            WindowId = (uint)options.WindowHandle,
            FramesPerSecond = options.FramesPerSecond,
            VideoBitrate = options.VideoBitrate,
            AudioBitrate = options.AudioBitrate,
            Cursor = options.IncludeCursor ? 1 : 0,
            RequireHardware = options.RequireHardwareEncoder ? 1 : 0,
            SystemAudio = options.HasAudio && options.CaptureSystemAudio ? 1 : 0,
            Microphone = options.HasAudio && options.CaptureMicrophone ? 1 : 0,
            Camera = options.CaptureCamera ? 1 : 0,
            CameraWidth = cameraWidth,
            CameraHeight = cameraHeight,
            CameraFramesPerSecond = options.CameraFramesPerSecond,
            CameraCircle = options.CameraShape == CameraOverlayShape.Circle ? 1 : 0,
            CameraRight = options.CameraPosition is CameraOverlayPosition.TopRight or CameraOverlayPosition.BottomRight ? 1 : 0,
            CameraBottom = options.CameraPosition is CameraOverlayPosition.BottomLeft or CameraOverlayPosition.BottomRight ? 1 : 0,
            CameraWidthPercent = options.CameraWidthPercent,
            CameraMargin = options.CameraMargin
        };
    }

    private void RequirePermissions()
    {
        if (!MacOSNative.HasCaptureAccess() && !MacOSNative.RequestCaptureAccess())
            throw new UnauthorizedAccessException("ShareX needs Screen Recording permission. Allow it in System Settings > " +
                "Privacy & Security > Screen & System Audio Recording, then restart ShareX.");
        if (options.CaptureCamera && !MacOSNative.RequestMediaAccess(true))
            throw new UnauthorizedAccessException("ShareX needs Camera permission. Allow it in System Settings > " +
                "Privacy & Security > Camera, or turn off the camera overlay.");
        if (options.HasAudio && options.CaptureMicrophone && !MacOSNative.RequestMediaAccess(false))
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
        if (!options.HasAudio) return;
        long endFrame = (long)((Int128)until * AudioMixer.SampleRate / TimeSpan.TicksPerSecond);
        long waitStart = RecordingClock.Now;
        while (firstFrame + block.Length / 2 <= endFrame || (flush && firstFrame < endFrame))
        {
            // Mixed samples are consumed by reading them, so only read what the encoder accepts now.
            if (!MacOSNative.IsRecorderAudioReady(recorder))
            {
                if (!flush) return;
                if (RecordingClock.Now - waitStart > Timeout) throw new TimeoutException("The audio encoder stopped accepting data.");
                Thread.Sleep(2);
                continue;
            }
            int count = (int)Math.Min(block.Length / 2, endFrame - firstFrame);
            Span<short> output = block.AsSpan(0, count * 2);
            mixer.Read(firstFrame, output);
            MacOSNative.WriteRecorderAudio(recorder, output, firstFrame);
            firstFrame += count;
            waitStart = RecordingClock.Now;
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            stop.Set();
        }
        worker?.Join();
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            stop.Dispose(); begin.Dispose(); changed.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        RequestStop();
        if (worker != null) { try { await Completion.ConfigureAwait(false); } catch { } }
        Dispose();
    }
}

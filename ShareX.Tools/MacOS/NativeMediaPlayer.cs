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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using ShareX.AvaloniaUI.MacOS;
using System.Runtime.InteropServices;

namespace ShareX.Tools;

public sealed record VideoPlaybackInfo(double Duration, int Width, int Height);

/// <summary>
/// An AVFoundation player. AVPlayer decodes and synchronizes video and audio, and an AVPlayerLayer in a native view
/// presents the frames. All public operations and events run on the Avalonia UI thread, which is the main queue.
/// </summary>
public sealed class NativeMediaPlayer : NativeControlHost, IDisposable
{
    private TaskCompletionSource<VideoPlaybackInfo>? _loadCompletion;
    private nint _player;
    private GCHandle _self;
    private int _generation;
    private double _duration;
    private double _position;
    private double _videoAspectRatio;
    private double? _pendingSeek;
    private int _pendingSteps;
    private bool _seeking, _ended, _playWhenReady, _disposed;
    private double _volume = 1;
    private bool _isMuted;

    public event Action<double>? PositionChanged;
    public event Action<bool>? IsPlayingChanged;
    public event Action<Exception>? PlaybackFailed;
    public event Action? VideoClicked;

    /// <summary>Includes a play request waiting for a pending seek to finish.</summary>
    public bool IsPlaybackRequested => _playWhenReady;

    public double Volume
    {
        get => _volume;
        set
        {
            Dispatcher.UIThread.VerifyAccess();
            if (!double.IsFinite(value)) return;
            _volume = Math.Clamp(value, 0, 1);
            if (_player != 0) MacOSNative.SetPlayerVolume(_player, _volume);
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            Dispatcher.UIThread.VerifyAccess();
            _isMuted = value;
            if (_player != 0) MacOSNative.SetPlayerMuted(_player, _isMuted);
        }
    }

    public unsafe NativeMediaPlayer()
    {
        Focusable = false;
        _self = GCHandle.Alloc(this);
        _player = MacOSNative.CreatePlayer(&OnPlayerEvent, GCHandle.ToIntPtr(_self));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_videoAspectRatio <= 0) return base.MeasureOverride(availableSize);
        double width = Math.Min(availableSize.Width, availableSize.Height * _videoAspectRatio);
        return double.IsFinite(width) ? new Size(width, width / _videoAspectRatio) : base.MeasureOverride(availableSize);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) =>
        _player != 0 ? new PlatformHandle(MacOSNative.GetPlayerView(_player), "NSView") : base.CreateNativeControlCore(parent);

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (control.HandleDescriptor != "NSView")
        {
            base.DestroyNativeControlCore(control);
            return;
        }

        // The player owns the view and releases it when disposed.
        if (!_disposed) CloseMedia();
    }

    public async Task<VideoPlaybackInfo> LoadAsync(string path, CancellationToken token = default)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        CloseMedia();
        int generation = _generation;
        try
        {
            token.ThrowIfCancellationRequested();
            _loadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            MacOSNative.LoadPlayer(_player, Path.GetFullPath(path));
            return await _loadCompletion.Task.WaitAsync(token);
        }
        catch
        {
            if (generation == _generation) CloseMedia();
            throw;
        }
    }

    public void Unload()
    {
        Dispatcher.UIThread.VerifyAccess();
        CloseMedia();
    }

    public void Seek(double seconds)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_duration <= 0 || !double.IsFinite(seconds)) return;
        Pause();
        _pendingSteps = 0;
        _ended = false;
        // Seeking exactly to EOF has no video frame. Keep the final frame available when paused.
        _pendingSeek = _position = Math.Clamp(seconds, 0, Math.Max(0, _duration - 0.000001));
        RunPendingOperation();
    }

    public void Play()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_duration <= 0) return;
        if ((_ended || _position >= _duration - 0.001) && !_seeking && _pendingSeek == null) Seek(0);
        _playWhenReady = true;
        RunPendingOperation();
    }

    public void Pause()
    {
        Dispatcher.UIThread.VerifyAccess();
        _playWhenReady = false;
        if (_player != 0) MacOSNative.PausePlayer(_player);
        IsPlayingChanged?.Invoke(false);
    }

    public void StepFrame(bool forward)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_duration <= 0) return;
        Pause();
        _ended = false;
        _pendingSteps = Math.Clamp(_pendingSteps + (forward ? 1 : -1), -60, 60);
        RunPendingOperation();
    }

    // One seek runs at a time, so dragging a slider only decodes the latest requested position.
    private void RunPendingOperation()
    {
        if (_player == 0 || _seeking) return;
        if (_pendingSeek is double target)
        {
            _pendingSeek = null;
            _seeking = true;
            MacOSNative.SeekPlayer(_player, target);
        }
        else if (_pendingSteps != 0)
        {
            int steps = _pendingSteps;
            _pendingSteps = 0;
            MacOSNative.StepPlayer(_player, steps);
        }
        else if (_playWhenReady) MacOSNative.PlayPlayer(_player);
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnPlayerEvent(nint context, int kind, double seconds, double width, double height, byte* message)
    {
        try
        {
            if (GCHandle.FromIntPtr(context).Target is not NativeMediaPlayer player || player._disposed) return;
            try
            {
                player.HandlePlayerEvent((MacOSPlayerEvent)kind, seconds, width, height, Marshal.PtrToStringUTF8((nint)message));
            }
            catch (Exception ex) { player.Fail(ex); }
        }
        catch (Exception ex)
        {
            // Exceptions must not cross the native callback.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void HandlePlayerEvent(MacOSPlayerEvent playerEvent, double seconds, double width, double height, string? message)
    {
        switch (playerEvent)
        {
            case MacOSPlayerEvent.Ready:
                _duration = seconds;
                _videoAspectRatio = width / height;
                InvalidateMeasure();
                _loadCompletion?.TrySetResult(new(seconds, (int)Math.Round(width), (int)Math.Round(height)));
                PublishPosition(0);
                break;
            case MacOSPlayerEvent.Failed:
                Fail(new InvalidOperationException(message ?? Localization.Strings.VideoTrimmer_InvalidVideo));
                break;
            case MacOSPlayerEvent.Position:
                PublishPosition(seconds);
                break;
            case MacOSPlayerEvent.Playing:
                if (_playWhenReady) IsPlayingChanged?.Invoke(true);
                break;
            case MacOSPlayerEvent.Paused:
                IsPlayingChanged?.Invoke(false);
                break;
            case MacOSPlayerEvent.Ended:
                if (_seeking || _pendingSeek != null) break;
                _ended = true;
                _playWhenReady = false;
                IsPlayingChanged?.Invoke(false);
                PublishPosition(_duration);
                break;
            case MacOSPlayerEvent.Seeked:
                _seeking = false;
                RunPendingOperation();
                PublishPosition(seconds);
                break;
            case MacOSPlayerEvent.Clicked:
                if (_duration > 0) VideoClicked?.Invoke();
                break;
        }
    }

    private void PublishPosition(double position)
    {
        if (_duration <= 0 || _seeking || _pendingSeek != null || !double.IsFinite(position)) return;
        _position = Math.Clamp(position, 0, _duration);
        PositionChanged?.Invoke(_position);
    }

    private void Fail(Exception error)
    {
        if (_loadCompletion is { Task.IsCompleted: false } load)
        {
            load.TrySetException(error); // LoadAsync owns cleanup.
            return;
        }
        // A failed load can report more than once before LoadAsync resumes.
        if (_loadCompletion is { Task.IsFaulted: true }) return;
        CloseMedia();
        PlaybackFailed?.Invoke(error);
    }

    private void CloseMedia()
    {
        _generation++;
        _loadCompletion?.TrySetCanceled();
        _loadCompletion = null;
        _pendingSeek = null;
        _pendingSteps = 0;
        _duration = _position = _videoAspectRatio = 0;
        _seeking = _ended = _playWhenReady = false;
        InvalidateMeasure();
        if (_player != 0) MacOSNative.UnloadPlayer(_player);
        IsPlayingChanged?.Invoke(false);
    }

    public void Dispose()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        CloseMedia();
        MacOSNative.DestroyPlayer(_player);
        _player = 0;
        _self.Free();
    }
}
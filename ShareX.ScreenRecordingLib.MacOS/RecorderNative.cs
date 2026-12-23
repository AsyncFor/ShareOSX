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

using System.Runtime.InteropServices;

namespace ShareX.ScreenRecordingLib.MacOS;

/// <summary>Settings of one recording. Rectangles are pixels (points times <see cref="Scale"/>), flags are 0 or 1.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RecorderConfig
{
    /// <summary>Captured desktop area, or the size of the captured window.</summary>
    public int X, Y, Width, Height;
    public int OutputWidth, OutputHeight;
    public double Scale;
    public uint WindowId;
    public int FramesPerSecond, VideoBitrate, AudioBitrate;
    public int Cursor, RequireHardware, SystemAudio, Microphone, Camera;
    public int CameraWidth, CameraHeight, CameraFramesPerSecond;
    public int CameraCircle, CameraRight, CameraBottom, CameraWidthPercent, CameraMargin;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RecorderInfo
{
    public int Hevc, Hardware, CameraWidth, CameraHeight;
    public double CameraFramesPerSecond;
    public uint CameraPixelFormat;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RecorderState
{
    /// <summary>Every captured display or window has delivered a picture.</summary>
    public int HasFrame;
    /// <summary>The user stopped sharing the screen from the menu bar.</summary>
    public int Ended;
    /// <summary>Camera frames received so far.</summary>
    public int CameraFrames;
    public int CameraFailed;
}

// Screen recorder, see Native/recorder.m. A recorder handle must be used from one thread at a time.
internal static unsafe partial class RecorderNative
{
    private const string Library = "libsharexrecorder";
    private const int TextCapacity = 2048;
    private const int DeviceListCapacity = 16384;

    /// <summary>The library is missing when ShareX was built without Xcode, and cannot be loaded on older versions of macOS.</summary>
    public static bool IsAvailable { get; } = OperatingSystem.IsMacOS() &&
        NativeLibrary.TryLoad(Library, typeof(RecorderNative).Assembly, null, out _);

    /// <summary>Asks for camera or microphone access on first use. Blocks until the user has answered.</summary>
    [LibraryImport(Library, EntryPoint = "sx_request_media_access")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool RequestMediaAccess([MarshalAs(UnmanagedType.I1)] bool video);

    [LibraryImport(Library, EntryPoint = "sx_capture_devices")]
    private static partial void GetCaptureDevices([MarshalAs(UnmanagedType.I1)] bool video, byte* buffer, int capacity);

    [LibraryImport(Library, EntryPoint = "sx_default_capture_device")]
    private static partial void GetDefaultCaptureDevice([MarshalAs(UnmanagedType.I1)] bool video, byte* buffer, int capacity);

    /// <summary>Cameras or microphones with their unique ids.</summary>
    public static (string Id, string Name)[] GetCaptureDevices(bool video)
    {
        byte* buffer = stackalloc byte[DeviceListCapacity];
        GetCaptureDevices(video, buffer, DeviceListCapacity);
        return ParseDevices(Marshal.PtrToStringUTF8((nint)buffer));
    }

    public static (string Id, string Name)? GetDefaultCaptureDevice(bool video)
    {
        byte* buffer = stackalloc byte[TextCapacity];
        GetDefaultCaptureDevice(video, buffer, TextCapacity);
        (string Id, string Name)[] devices = ParseDevices(Marshal.PtrToStringUTF8((nint)buffer));
        return devices.Length > 0 ? devices[0] : null;
    }

    private static (string Id, string Name)[] ParseDevices(string? entries) =>
        (entries ?? "").Split('\x1e', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\x1f'))
            .Where(parts => parts.Length == 2)
            .Select(parts => (parts[0], parts[1])).ToArray();

    [LibraryImport(Library, EntryPoint = "sx_recorder_create", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint CreateRecorder(in RecorderConfig config, string? path, string? microphoneId, string? cameraId,
        delegate* unmanaged<nint, int, long, float*, int, void> audio, nint context, out RecorderInfo info,
        byte* cameraName, int cameraNameCapacity, byte* error, int errorCapacity);

    /// <summary>Opens devices and the output file. Capture starts with <see cref="StartRecorder(nint, ReadOnlySpan{uint})"/>.</summary>
    /// <param name="path">MP4 to create, or null to only copy frames.</param>
    /// <param name="audio">Receives source (0 system, 1 microphone), host time in 100 ns, and interleaved stereo float at 48 kHz.</param>
    public static nint CreateRecorder(in RecorderConfig config, string? path, string? microphoneId, string? cameraId,
        delegate* unmanaged<nint, int, long, float*, int, void> audio, nint context, out RecorderInfo info, out string cameraName)
    {
        byte* name = stackalloc byte[TextCapacity];
        byte* error = stackalloc byte[TextCapacity];
        *name = 0;
        nint recorder = CreateRecorder(config, path, microphoneId, cameraId, audio, context, out info, name, TextCapacity, error, TextCapacity);
        CheckRecorder(recorder != 0, error);
        cameraName = Marshal.PtrToStringUTF8((nint)name) ?? "";
        return recorder;
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_start")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool StartRecorder(nint recorder, uint* includedWindows, int includedWindowCount,
        byte* warning, int warningCapacity, byte* error, int errorCapacity);

    /// <summary>Starts capture, returning a warning when the recording continues without system audio.</summary>
    /// <param name="includedWindows">Windows of this process to record; all others are left out.</param>
    public static string StartRecorder(nint recorder, ReadOnlySpan<uint> includedWindows)
    {
        byte* warning = stackalloc byte[TextCapacity];
        byte* error = stackalloc byte[TextCapacity];
        fixed (uint* windows = includedWindows)
            CheckRecorder(StartRecorder(recorder, windows, includedWindows.Length, warning, TextCapacity, error, TextCapacity), error);
        return Marshal.PtrToStringUTF8((nint)warning) ?? "";
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_set_region")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool SetRecorderRegion(nint recorder, int x, int y, byte* error, int errorCapacity);

    /// <summary>Moves the captured desktop area without changing its size.</summary>
    public static void SetRecorderRegion(nint recorder, int x, int y)
    {
        byte* error = stackalloc byte[TextCapacity];
        CheckRecorder(SetRecorderRegion(recorder, x, y, error, TextCapacity), error);
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_poll")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool PollRecorder(nint recorder, out RecorderState state, byte* error, int errorCapacity);

    /// <summary>Throws when capture has failed.</summary>
    public static RecorderState PollRecorder(nint recorder)
    {
        byte* error = stackalloc byte[TextCapacity];
        CheckRecorder(PollRecorder(recorder, out RecorderState state, error, TextCapacity), error);
        return state;
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_camera_error")]
    private static partial void GetRecorderCameraError(nint recorder, byte* buffer, int capacity);

    public static string GetRecorderCameraError(nint recorder)
    {
        byte* buffer = stackalloc byte[TextCapacity];
        GetRecorderCameraError(recorder, buffer, TextCapacity);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? "";
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_disable_camera")]
    public static partial void DisableRecorderCamera(nint recorder);

    [LibraryImport(Library, EntryPoint = "sx_recorder_write_video")]
    private static partial int WriteRecorderVideo(nint recorder, long frame, byte* error, int errorCapacity);

    /// <summary>Encodes the current picture at this frame slot. Returns false when the encoder is busy.</summary>
    public static bool WriteRecorderVideo(nint recorder, long frame)
    {
        byte* error = stackalloc byte[TextCapacity];
        int result = WriteRecorderVideo(recorder, frame, error, TextCapacity);
        CheckRecorder(result >= 0, error);
        return result > 0;
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_copy_frame")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool CopyRecorderFrame(nint recorder, byte* pixels, int rowBytes, byte* error, int errorCapacity);

    /// <summary>Copies the current picture as BGRA of the output size.</summary>
    public static void CopyRecorderFrame(nint recorder, byte* pixels, int rowBytes)
    {
        byte* error = stackalloc byte[TextCapacity];
        CheckRecorder(CopyRecorderFrame(recorder, pixels, rowBytes, error, TextCapacity), error);
    }

    [LibraryImport(Library, EntryPoint = "sx_recorder_audio_ready")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool IsRecorderAudioReady(nint recorder);

    [LibraryImport(Library, EntryPoint = "sx_recorder_write_audio")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool WriteRecorderAudio(nint recorder, short* samples, int frames, long firstFrame, byte* error, int errorCapacity);

    /// <summary>Encodes interleaved stereo at 48 kHz, placed at this frame of the recording timeline.</summary>
    public static void WriteRecorderAudio(nint recorder, ReadOnlySpan<short> samples, long firstFrame)
    {
        byte* error = stackalloc byte[TextCapacity];
        fixed (short* pointer = samples)
            CheckRecorder(WriteRecorderAudio(recorder, pointer, samples.Length / 2, firstFrame, error, TextCapacity), error);
    }

    /// <summary>Declares that no more video follows, so the writer takes the remaining audio.</summary>
    [LibraryImport(Library, EntryPoint = "sx_recorder_end_video")]
    public static partial void EndRecorderVideo(nint recorder);

    /// <summary>Stops all capture. The audio callback does not run after this returns.</summary>
    [LibraryImport(Library, EntryPoint = "sx_recorder_stop_capture")]
    public static partial void StopRecorderCapture(nint recorder);

    [LibraryImport(Library, EntryPoint = "sx_recorder_finish")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool FinishRecorder(nint recorder, long durationTicks, byte* error, int errorCapacity);

    /// <summary>Finalizes the MP4 with a duration in 100 ns.</summary>
    public static void FinishRecorder(nint recorder, long durationTicks)
    {
        byte* error = stackalloc byte[TextCapacity];
        CheckRecorder(FinishRecorder(recorder, durationTicks, error, TextCapacity), error);
    }

    /// <summary>Releases the recorder, discarding an unfinished file.</summary>
    [LibraryImport(Library, EntryPoint = "sx_recorder_destroy")]
    public static partial void DestroyRecorder(nint recorder);

    private static void CheckRecorder(bool success, byte* error)
    {
        if (!success) throw new InvalidOperationException(Marshal.PtrToStringUTF8((nint)error));
    }
}

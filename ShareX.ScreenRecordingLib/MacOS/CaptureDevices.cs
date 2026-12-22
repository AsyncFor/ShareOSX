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

using ShareX.AvaloniaUI.MacOS;

namespace ShareX.ScreenRecordingLib;

/// <summary>An audio input or the system mix. Id can be passed to RecordingOptions.MicrophoneDeviceId or SystemAudioDeviceId.</summary>
public sealed record AudioCaptureDevice(string Id, string Name);

public static class AudioCaptureDevices
{
    // macOS records one mix of everything that plays; there is no loopback per output device.
    private static readonly AudioCaptureDevice systemAudio = new("system", "System audio");

    public static IReadOnlyList<AudioCaptureDevice> GetMicrophones() =>
        MacOSNative.GetCaptureDevices(video: false).Select(device => new AudioCaptureDevice(device.Id, device.Name)).ToArray();

    public static IReadOnlyList<AudioCaptureDevice> GetSystemAudioDevices() => [systemAudio];

    public static AudioCaptureDevice? GetDefaultSystemAudioDevice() => systemAudio;

    public static AudioCaptureDevice? GetDefaultMicrophone() =>
        MacOSNative.GetDefaultCaptureDevice(video: false) is (string id, string name) ? new(id, name) : null;
}

/// <summary>A camera. Id is its persistent AVFoundation unique id.</summary>
public sealed record CameraCaptureDevice(string Id, string Name);

public static class CameraCaptureDevices
{
    public static IReadOnlyList<CameraCaptureDevice> GetCameras() =>
        MacOSNative.GetCaptureDevices(video: true).Select(device => new CameraCaptureDevice(device.Id, device.Name)).ToArray();
}

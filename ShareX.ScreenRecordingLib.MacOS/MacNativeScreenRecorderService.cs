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

using ShareX.Platform;
using System.Runtime.Versioning;

namespace ShareX.ScreenRecordingLib.MacOS;

/// <summary>ShareX's own screen recorder on macOS: ScreenCaptureKit and AVAssetWriter (H.264/AAC MP4 and GIF).</summary>
[SupportedOSPlatform("macos")]
public sealed class MacNativeScreenRecorderService : INativeScreenRecorderService
{
    // macOS records one mix of everything that plays; there is no loopback per output device.
    private static readonly CaptureDevice SystemAudio = new("system", "System audio");

    public FeatureSupport Support => !OperatingSystem.IsMacOSVersionAtLeast(14)
        ? FeatureSupport.NotSupported("ShareX's own screen recorder needs macOS 14 or later.")
        : !RecorderNative.IsAvailable
            ? FeatureSupport.NotSupported("ShareX's screen recording library is missing from this installation.")
            : FeatureSupport.Supported;

    /// <summary>Empty, so only the default system mix is offered.</summary>
    public IReadOnlyList<CaptureDevice> GetSystemAudioDevices() => [];

    public IReadOnlyList<CaptureDevice> GetMicrophones() => GetDevices(video: false);

    public IReadOnlyList<CaptureDevice> GetCameras() => GetDevices(video: true);

    public CaptureDevice? GetDefaultSystemAudioDevice() => Support.IsSupported ? SystemAudio : null;

    public CaptureDevice? GetDefaultMicrophone() =>
        Support.IsSupported && RecorderNative.GetDefaultCaptureDevice(video: false) is (string id, string name) ? new(id, name) : null;

    public INativeScreenRecording Create(NativeRecordingRequest request) =>
        Support.IsSupported ? new MacScreenRecorder(request) : throw new PlatformNotSupportedException(Support.Reason);

    private IReadOnlyList<CaptureDevice> GetDevices(bool video) => Support.IsSupported
        ? RecorderNative.GetCaptureDevices(video).Select(device => new CaptureDevice(device.Id, device.Name)).ToArray()
        : [];

    /// <summary>
    /// The native settings of a recording. The request's area is in points; the recorder takes pixels of the display that shows
    /// most of it.
    /// </summary>
    internal static RecorderConfig CreateConfig(NativeRecordingRequest request, IReadOnlyList<ScreenInfo> screens,
        PlatformRectangle? windowBounds)
    {
        bool window = request.WindowHandle != 0;
        bool gif = Path.GetExtension(request.OutputPath).Equals(".gif", StringComparison.OrdinalIgnoreCase);
        bool audio = !gif && (request.CaptureSystemAudio || request.CaptureMicrophone);
        PlatformRectangle area = !window ? request.Region
            : windowBounds ?? throw new IOException("The window to record is unavailable.");

        double scale = 1;
        long largest = 0;
        foreach (ScreenInfo screen in screens)
        {
            PlatformRectangle bounds = screen.Bounds;
            long width = Math.Min(area.X + area.Width, bounds.X + bounds.Width) - Math.Max(area.X, bounds.X);
            long height = Math.Min(area.Y + area.Height, bounds.Y + bounds.Height) - Math.Max(area.Y, bounds.Y);
            if (width > 0 && height > 0 && width * height > largest)
            {
                largest = width * height;
                scale = screen.ScaleFactor;
            }
        }

        int ToPixels(int points) => (int)Math.Round(points * scale);
        int sizeMask = gif ? -1 : ~1;
        int pixelWidth = ToPixels(area.Width), pixelHeight = ToPixels(area.Height);
        int outputWidth = pixelWidth & sizeMask, outputHeight = pixelHeight & sizeMask;
        if (outputWidth < 2 || outputHeight < 2) throw new IOException("The area to record is too small.");
        (int cameraWidth, int cameraHeight) = request.CameraResolution switch
        {
            CameraCaptureResolution.Size640x480 => (640, 480),
            CameraCaptureResolution.Size1920x1080 => (1920, 1080),
            _ => (1280, 720)
        };

        return new()
        {
            X = ToPixels(area.X),
            Y = ToPixels(area.Y),
            // A window is captured whole and an odd last row or column is cropped, which avoids rescaling it.
            Width = window ? pixelWidth : outputWidth,
            Height = window ? pixelHeight : outputHeight,
            OutputWidth = outputWidth,
            OutputHeight = outputHeight,
            Scale = scale,
            WindowId = (uint)request.WindowHandle,
            FramesPerSecond = request.FramesPerSecond,
            VideoBitrate = request.VideoBitrate,
            AudioBitrate = 192_000,
            Cursor = request.IncludeCursor ? 1 : 0,
            RequireHardware = request.RequireHardwareEncoder ? 1 : 0,
            SystemAudio = audio && request.CaptureSystemAudio ? 1 : 0,
            Microphone = audio && request.CaptureMicrophone ? 1 : 0,
            Camera = request.CaptureCamera ? 1 : 0,
            CameraWidth = cameraWidth,
            CameraHeight = cameraHeight,
            CameraFramesPerSecond = request.CameraFramesPerSecond,
            CameraCircle = request.CameraShape == CameraOverlayShape.Circle ? 1 : 0,
            CameraRight = request.CameraPosition is CameraOverlayPosition.TopRight or CameraOverlayPosition.BottomRight ? 1 : 0,
            CameraBottom = request.CameraPosition is CameraOverlayPosition.BottomLeft or CameraOverlayPosition.BottomRight ? 1 : 0,
            CameraWidthPercent = request.CameraWidthPercent,
            CameraMargin = request.CameraMargin
        };
    }
}

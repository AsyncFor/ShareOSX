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
using SkiaSharp;
using System;
using System.Drawing;

namespace ShareX.HelpersLib;

/// <summary>Screenshots through ScreenCaptureKit. Rectangles are desktop pixels, see <see cref="DesktopCoordinates"/>.</summary>
public static class MacOSScreenCapture
{
    public static SKBitmap Capture(Rectangle rectangle, bool captureCursor)
    {
        if (rectangle.Width <= 0 || rectangle.Height <= 0) return null;
        RequireAccess();
        double scale = DesktopCoordinates.Scale;
        // Every pixel is opaque, so Unpremul matches the Windows capture without converting anything.
        SKBitmap bitmap = new(new SKImageInfo(rectangle.Width, rectangle.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        try
        {
            MacOSNative.CaptureRect(rectangle.X / scale, rectangle.Y / scale, rectangle.Width / scale, rectangle.Height / scale,
                captureCursor, bitmap.GetPixels(), bitmap.Width, bitmap.Height, bitmap.RowBytes);
            bitmap.NotifyPixelsChanged();
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    /// <summary>Captures a window with its transparent corners, even when other windows cover it.</summary>
    public static SKBitmap CaptureWindow(IntPtr handle, bool captureCursor, bool captureShadow)
    {
        Rectangle bounds = NativeMethods.GetWindowRect(handle);
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;
        RequireAccess();
        SKBitmap bitmap = new(new SKImageInfo(bounds.Width, bounds.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        try
        {
            MacOSNative.CaptureWindow((uint)handle, captureCursor, captureShadow, bitmap.GetPixels(), bitmap.Width, bitmap.Height, bitmap.RowBytes);
            bitmap.NotifyPixelsChanged();
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    // macOS shows its permission prompt only for the first request; afterwards the user has to open System Settings.
    private static void RequireAccess()
    {
        if (MacOSNative.HasCaptureAccess() || MacOSNative.RequestCaptureAccess()) return;
        throw new UnauthorizedAccessException("ShareX needs Screen Recording permission. Allow it in System Settings > " +
            "Privacy & Security > Screen & System Audio Recording, then restart ShareX.");
    }
}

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
using System;
using System.Drawing;
using Bitmap = SkiaSharp.SKBitmap;

namespace ShareX.ScreenCaptureLib
{
    public partial class Screenshot
    {
        /// <summary>
        /// ScreenCaptureKit returns a window with its own transparency, so no background windows are needed.
        /// </summary>
        public Bitmap CaptureWindowTransparent(IntPtr handle)
        {
            if (handle.ToInt32() > 0)
            {
                return MacOSScreenCapture.CaptureWindow(handle, CaptureCursor, CaptureShadow);
            }

            return null;
        }

        /// <summary>
        /// Captures a window's rounded corners, but keeps the opaque window pixels of <paramref name="windowImage"/>, an
        /// earlier capture of <paramref name="windowRectangle"/> such as an annotated region capture. Returns null when the
        /// window has moved since or can't be captured, so the caller can keep its own image.
        /// The shadow is left out even with <see cref="CaptureShadow"/>, because macOS doesn't report where the window
        /// lies inside a capture that includes it.
        /// </summary>
        public Bitmap CaptureWindowTransparent(IntPtr handle, Bitmap windowImage, Rectangle windowRectangle)
        {
            ArgumentNullException.ThrowIfNull(windowImage);

            if (handle.ToInt32() <= 0)
            {
                return null;
            }

            Rectangle rect = CaptureHelpers.GetWindowRectangle(handle);

            if (rect != windowRectangle || windowImage.Width != rect.Width || windowImage.Height != rect.Height)
            {
                DebugHelper.WriteLine("Transparent capture skipped. Reason: Window rectangle changed.");
                return null;
            }

            // The window image already shows the cursor if the region capture drew it.
            Bitmap transparentImage = MacOSScreenCapture.CaptureWindow(handle, false, false);

            if (transparentImage != null)
            {
                CopyOpaquePixels(windowImage, transparentImage, Point.Empty);
            }

            return transparentImage;
        }

        public Bitmap CaptureActiveWindowTransparent()
        {
            IntPtr handle = NativeMethods.GetForegroundWindow();

            return CaptureWindowTransparent(handle);
        }
    }
}

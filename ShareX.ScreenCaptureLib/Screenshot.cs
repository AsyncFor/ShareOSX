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
        public bool CaptureCursor { get; set; } = false;
        public bool CaptureClientArea { get; set; } = false;
        public bool RemoveOutsideScreenArea { get; set; } = true;
        public bool CaptureShadow { get; set; } = false;
        // The next three only affect Windows: macOS draws its own window shadow, has no taskbar to hide
        // and ScreenCaptureKit already returns sRGB. They stay so settings can be applied on both systems.
        public int ShadowOffset { get; set; } = 20;
        public bool AutoHideTaskbar { get; set; } = false;
        public bool HDRScreenshotColorCorrection { get; set; } = false;

        public Bitmap CaptureRectangle(Rectangle rect)
        {
            if (RemoveOutsideScreenArea)
            {
                Rectangle bounds = CaptureHelpers.GetScreenBounds();
                rect = Rectangle.Intersect(bounds, rect);
            }

            return CaptureRectangleNative(rect, CaptureCursor);
        }

        public Bitmap CaptureFullscreen()
        {
            Rectangle bounds = CaptureHelpers.GetScreenBounds();

            return CaptureRectangle(bounds);
        }

        public Bitmap CaptureWindow(IntPtr handle)
        {
            if (handle.ToInt32() > 0)
            {
                Rectangle rect;

                if (CaptureClientArea)
                {
                    rect = NativeMethods.GetClientRect(handle);
                }
                else
                {
                    rect = CaptureHelpers.GetWindowRectangle(handle);
                }

#if WINDOWS
                bool isTaskbarHide = false;

                try
                {
                    if (AutoHideTaskbar)
                    {
                        isTaskbarHide = NativeMethods.SetTaskbarVisibilityIfIntersect(false, rect);
                    }

                    return CaptureRectangle(rect);
                }
                finally
                {
                    if (isTaskbarHide)
                    {
                        NativeMethods.SetTaskbarVisibility(true);
                    }
                }
#else
                return CaptureRectangle(rect);
#endif
            }

            return null;
        }

        public Bitmap CaptureActiveWindow()
        {
            IntPtr handle = NativeMethods.GetForegroundWindow();

            return CaptureWindow(handle);
        }

        public Bitmap CaptureActiveMonitor()
        {
            Rectangle bounds = CaptureHelpers.GetActiveScreenBounds();

            return CaptureRectangle(bounds);
        }

#if WINDOWS
        private Bitmap CaptureRectangleNative(Rectangle rect, bool captureCursor = false)
        {
            IntPtr handle = NativeMethods.GetDesktopWindow();
            return CaptureRectangleNative(handle, rect, captureCursor);
        }

        private Bitmap CaptureRectangleNative(IntPtr handle, Rectangle rect, bool captureCursor = false)
        {
            if (rect.Width == 0 || rect.Height == 0)
            {
                return null;
            }

            if (HDRScreenshotColorCorrection)
            {
                Bitmap bitmap = CaptureRectangleGDI(handle, rect, false);

                try
                {
                    HDRScreenCapture.ApplyColorCorrection(bitmap, rect);
                }
                catch (Exception e)
                {
                    DebugHelper.WriteException(e, "HDR screenshot color correction failed.");
                }

                if (captureCursor)
                {
                    try
                    {
                        CursorData cursorData = new CursorData();
                        cursorData.DrawCursor(bitmap, rect.Location);
                    }
                    catch (Exception e)
                    {
                        DebugHelper.WriteException(e, "Cursor capture failed.");
                    }
                }

                return bitmap;
            }

            return CaptureRectangleGDI(handle, rect, captureCursor);
        }

        private Bitmap CaptureRectangleGDI(IntPtr handle, Rectangle rect, bool captureCursor)
        {
            return WindowsImageInterop.Capture(rect, captureCursor ? dc =>
            {
                try { new CursorData().DrawCursor(dc, rect.Location); }
                catch (Exception exception) { DebugHelper.WriteException(exception, "Cursor capture failed."); }
            }
            : null, handle);
        }
#else
        private Bitmap CaptureRectangleNative(Rectangle rect, bool captureCursor = false)
        {
            return MacOSScreenCapture.Capture(rect, captureCursor);
        }
#endif

        /// <summary>
        /// Copies <paramref name="source"/> onto <paramref name="destination"/> at <paramref name="offset"/> as opaque
        /// pixels, except where a pixel in the source's corner squares or outer edge is not opaque in the destination, so
        /// the rounded corners and the translucent Windows 11 border keep their transparency instead of the desktop
        /// behind them. Translucent window content such as acrylic is taken from the source, because annotations may
        /// cover it.
        /// </summary>
        internal static void CopyOpaquePixels(Bitmap source, Bitmap destination, Point offset)
        {
            // Covers the 8 px Windows 11 corner radius up to 400% scaling.
            const int maxCornerSize = 32;
            const int edgeSize = 2;
            int cornerSize = Math.Min(maxCornerSize, Math.Min(source.Width, source.Height) / 2);

            Rectangle area = Rectangle.Intersect(new Rectangle(offset, new Size(source.Width, source.Height)),
                new Rectangle(0, 0, destination.Width, destination.Height));

            if (area.IsEmpty)
            {
                return;
            }

            using (SkiaPixelBuffer sourceBuffer = new SkiaPixelBuffer(source, true, PixelAccess.ReadOnly))
            using (SkiaPixelBuffer destinationBuffer = new SkiaPixelBuffer(destination, true))
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    int sourceY = y - offset.Y;
                    bool cornerRow = sourceY < cornerSize || sourceY >= source.Height - cornerSize;
                    bool edgeRow = sourceY < edgeSize || sourceY >= source.Height - edgeSize;

                    for (int x = area.Left; x < area.Right; x++)
                    {
                        int sourceX = x - offset.X;
                        bool keepTransparency = edgeRow || sourceX < edgeSize || sourceX >= source.Width - edgeSize ||
                            (cornerRow && (sourceX < cornerSize || sourceX >= source.Width - cornerSize));

                        if (!keepTransparency || destinationBuffer.GetPixel(x, y).Alpha == 255)
                        {
                            ColorBgra color = sourceBuffer.GetPixel(sourceX, sourceY);
                            color.Alpha = 255;
                            destinationBuffer.SetPixel(x, y, color);
                        }
                    }
                }
            }
        }
    }
}

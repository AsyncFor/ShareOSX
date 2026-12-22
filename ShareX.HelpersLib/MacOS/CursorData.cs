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
using System.Drawing;
using System.Runtime.InteropServices;

namespace ShareX.HelpersLib;

/// <summary>The current mouse cursor, in desktop pixels.</summary>
public unsafe class CursorData
{
    // Fits the largest accessibility cursor on a Retina display.
    private const int BufferSize = 1024 * 1024 * 4;

    private byte[] pixels = [];

    public Point Position { get; private set; }
    public Size Size { get; private set; }
    public Point Hotspot { get; private set; }
    public Point DrawPosition => new(Position.X - Hotspot.X, Position.Y - Hotspot.Y);
    public bool IsVisible { get; private set; }

    public CursorData() => UpdateCursorData();

    public void UpdateCursorData()
    {
        Position = CaptureHelpers.GetCursorPosition();
        void* buffer = NativeMemory.Alloc(BufferSize);
        try
        {
            IsVisible = MacOSNative.GetCursorImage(DesktopCoordinates.Scale, buffer, BufferSize, out int width, out int height,
                out double hotspotX, out double hotspotY);
            if (!IsVisible) return;
            Size = new Size(width, height);
            Hotspot = new Point((int)hotspotX, (int)hotspotY);
            pixels = new System.ReadOnlySpan<byte>(buffer, width * height * 4).ToArray();
        }
        finally { NativeMemory.Free(buffer); }
    }

    public void DrawCursor(SKBitmap image) => DrawCursor(image, Point.Empty);

    public void DrawCursor(SKBitmap image, Point offset)
    {
        if (!IsVisible) return;
        using SKBitmap cursor = ToBitmap();
        using SKCanvas canvas = new(image);
        canvas.DrawBitmap(cursor, DrawPosition.X - offset.X, DrawPosition.Y - offset.Y);
    }

    public SKBitmap ToBitmap()
    {
        if (!IsVisible) return null;
        SKBitmap bitmap = new(new SKImageInfo(Size.Width, Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        bitmap.NotifyPixelsChanged();
        return bitmap;
    }

    /// <summary>macOS cursors never invert the background, so it is not needed to draw them.</summary>
    public SKBitmap ToBitmap(SKBitmap background, Point offset) => ToBitmap();
}

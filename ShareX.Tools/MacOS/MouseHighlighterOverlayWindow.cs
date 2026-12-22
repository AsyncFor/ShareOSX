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
using ShareX.AvaloniaUI.Integration;
using ShareX.AvaloniaUI.MacOS;
using SkiaSharp;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ShareX.Tools;

// A click-through NSWindow covers the screen; only a layer the size of the effects changes.
internal sealed unsafe partial class MouseHighlighterOverlayWindow
{
    private readonly double _scale = DesktopCoordinates.Scale;
    private nint _window;
    private void* _pixels;

    public uint WindowId { get; }

    public MouseHighlighterOverlayWindow(MouseHighlighterService service, PixelRect bounds)
    {
        _service = service;
        _screenBounds = new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        _window = MacOSNative.CreateHighlightOverlay(bounds.X / _scale, bounds.Y / _scale, bounds.Width / _scale, bounds.Height / _scale);
        WindowId = MacOSNative.GetWindowNumber(_window);
    }

    private partial void Hide()
    {
        if (_visible) MacOSNative.HideHighlightOverlay(_window);
        _visible = false;
    }

    private partial void Present(Rectangle bounds)
    {
        if (!MacOSNative.ShowHighlightOverlay(_window, _pixels, bounds.Width, bounds.Height, _bufferWidth * 4,
            (bounds.X - _screenBounds.X) / _scale, (bounds.Y - _screenBounds.Y) / _scale, bounds.Width / _scale, bounds.Height / _scale))
        {
            throw new InvalidOperationException("Could not update the mouse highlighter overlay.");
        }
        _visible = true;
    }

    private partial SKSurface CreateBuffer()
    {
        _pixels = NativeMemory.Alloc((nuint)_bufferWidth * (nuint)_bufferHeight * 4);
        return SKSurface.Create(new SKImageInfo(_bufferWidth, _bufferHeight, SKColorType.Bgra8888, SKAlphaType.Premul), (nint)_pixels, _bufferWidth * 4)
            ?? throw new InvalidOperationException("Could not create the mouse highlighter surface.");
    }

    private partial void ReleaseBuffer()
    {
        _surface?.Dispose();
        _surface = null;
        NativeMemory.Free(_pixels);
        _pixels = null;
    }

    public void Dispose()
    {
        ReleaseBuffer();
        if (_window != 0) MacOSNative.DestroyHighlightOverlay(_window);
        _window = 0;
    }
}

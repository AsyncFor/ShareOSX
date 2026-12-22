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

#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
#if WINDOWS
using Avalonia.Threading;
using ShareX.HelpersLib;
using System;
using System.Runtime.InteropServices;
#else
using Avalonia.Media;
using ShareX.AvaloniaUI.Integration;
using ShareX.AvaloniaUI.MacOS;
using System;
#endif
using DrawingRectangle = System.Drawing.Rectangle;

namespace ShareX.ScreenCaptureLib;

/// <summary>A click-through frame drawn around, never over, a rectangle given in desktop pixels.</summary>
public partial class ScrollingCaptureRegionWindow : Window
{
#if WINDOWS
    private const int BorderPixels = 1;
    private const int RegionDiff = 4;

    private readonly int _frameWidth;
    private readonly int _frameHeight;
    private readonly PixelPoint _initialPosition;
    private double _windowScaling = 1;
#else
    // The line is one point wide, which is two pixels on a Retina display.
    internal static int BorderPixels => (int)Math.Ceiling(DesktopCoordinates.Scale);

    private RecordingRegionBorder RegionFrame => (RecordingRegionBorder)Content!;
    private DrawingRectangle _region;
#endif

    public ScrollingCaptureRegionWindow()
        : this(new DrawingRectangle(0, 0, 640, 420))
    {
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

#if WINDOWS
    public ScrollingCaptureRegionWindow(DrawingRectangle regionRectangle)
    {
        _frameWidth = regionRectangle.Width + BorderPixels * 2;
        _frameHeight = regionRectangle.Height + BorderPixels * 2;
        _initialPosition = new PixelPoint(
            regionRectangle.X - BorderPixels,
            regionRectangle.Y - BorderPixels);

        InitializeComponent();
        Position = _initialPosition;
        ConfigureGeometry(1);

        Opened += OnOpened;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        ConfigureGeometry(GetScreenScaling());
        Helpers.EnsureWindowPosition(this, _initialPosition.X, _initialPosition.Y);
        ApplyClickThroughToolWindowStyle();
        ApplyNativeFrameRegion();
        Dispatcher.UIThread.Post(ApplyNativeFrameRegion, DispatcherPriority.Loaded);
    }

    private void ConfigureGeometry(double scaling)
    {
        _windowScaling = Math.Max(0.5, scaling);
        Width = _frameWidth / _windowScaling;
        Height = _frameHeight / _windowScaling;
    }

    private double GetScreenScaling()
    {
        return Screens.ScreenFromPoint(_initialPosition)?.Scaling ?? Screens.Primary?.Scaling ?? 1;
    }

    private void ApplyClickThroughToolWindowStyle()
    {
        IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        WindowInfo info = new(handle);
        info.ExStyle |= WindowStyles.WS_EX_TRANSPARENT | WindowStyles.WS_EX_TOOLWINDOW;
    }

    private void ApplyNativeFrameRegion()
    {
        IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        IntPtr frameRegion = CreateRectRgn(0, 0, _frameWidth, _frameHeight);
        IntPtr apertureRegion = CreateRectRgn(
            BorderPixels,
            BorderPixels,
            _frameWidth - BorderPixels,
            _frameHeight - BorderPixels);

        if (frameRegion == IntPtr.Zero || apertureRegion == IntPtr.Zero)
        {
            DeleteRegion(frameRegion);
            DeleteRegion(apertureRegion);
            return;
        }

        CombineRgn(frameRegion, frameRegion, apertureRegion, RegionDiff);
        DeleteObject(apertureRegion);

        if (SetWindowRgn(handle, frameRegion, true) == 0)
        {
            DeleteObject(frameRegion);
        }
    }

    private static void DeleteRegion(IntPtr region)
    {
        if (region != IntPtr.Zero)
        {
            DeleteObject(region);
        }
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(IntPtr destination, IntPtr source1, IntPtr source2, int combineMode);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr windowHandle, IntPtr regionHandle, bool redraw);
#else
    public ScrollingCaptureRegionWindow(DrawingRectangle regionRectangle)
    {
        InitializeComponent();
        SetRegion(regionRectangle);

        // Showing the window and moving it between displays can change its frame, level and pixel grid.
        Opened += (_, _) => ApplyFrame();
        ScalingChanged += (_, _) => ApplyFrame();
    }

    internal IBrush AccentBrush
    {
        set => RegionFrame.AccentBrush = value;
    }

    internal void SetRegion(DrawingRectangle region)
    {
        _region = region;
        ApplyFrame();
    }

    private void ApplyFrame()
    {
        double scale = DesktopCoordinates.Scale;
        double frameLeft = (_region.Left - BorderPixels) / scale;
        double frameTop = (_region.Top - BorderPixels) / scale;
        double frameRight = (_region.Right + BorderPixels) / scale;
        double frameBottom = (_region.Bottom + BorderPixels) / scale;

        // A window covers whole points, which can be more than the frame when the region starts or ends between them.
        int left = (int)Math.Floor(frameLeft);
        int top = (int)Math.Floor(frameTop);
        int width = (int)Math.Ceiling(frameRight) - left;
        int height = (int)Math.Ceiling(frameBottom) - top;

        Position = new PixelPoint(left, top);
        Width = width;
        Height = height;

        // The line is inset on the display's pixel grid, rounding away from the region.
        double grid = RenderScaling;
        double Inset(double points) => Math.Floor(points * grid) / grid;
        RegionFrame.Margin = new Thickness(Inset(frameLeft - left), Inset(frameTop - top),
            Inset(left + width - frameRight), Inset(top + height - frameBottom));

        IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle != IntPtr.Zero)
        {
            // Places the window exactly, then lowers it from the shielding level to one above the menu bar and Dock but below
            // menus and tooltips, on all spaces.
            MacOSNative.MakeOverlay(handle, left, top, width, height);
            MacOSNative.PinWindow(handle, true);
            MacOSNative.SetClickThrough(handle, true);
        }
    }
#endif
}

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
using ShareX.AvaloniaUI.MacOS;

namespace ShareX.AvaloniaUI.Integration;

/// <summary>
/// ShareX measures the desktop in physical pixels, so a screen rectangle and its screenshot have the same size.
/// Avalonia positions windows and screens in physical pixels on Windows but in display points on macOS. Values passed
/// to or read from Avalonia go through this class.
/// <para>
/// macOS displays can have different backing scales while sharing one point space. All of them use the highest scale,
/// which keeps the pixel space continuous; a lower density display is captured enlarged.
/// </para>
/// </summary>
public static class DesktopCoordinates
{
    /// <summary>Desktop pixels per Avalonia desktop unit.</summary>
    public static double Scale => OperatingSystem.IsMacOS() ? MacOSNative.GetDesktopScale() : 1;

    public static PixelPoint ToPixels(PixelPoint desktop) => Convert(desktop, Scale);

    public static PixelRect ToPixels(PixelRect desktop) => Convert(desktop, Scale);

    public static PixelPoint FromPixels(PixelPoint pixels) => Convert(pixels, 1 / Scale);

    public static PixelRect FromPixels(PixelRect pixels) => Convert(pixels, 1 / Scale);

    public static PixelRect GetPixelBounds(this Screen screen) => ToPixels(screen.Bounds);

    public static PixelRect GetPixelWorkingArea(this Screen screen) => ToPixels(screen.WorkingArea);

    /// <summary>Desktop pixels per device independent unit on a screen. Avalonia reports 1 for every macOS screen.</summary>
    public static double GetPixelScaling(this Screen screen) => OperatingSystem.IsMacOS() ? Scale : screen.Scaling;

    /// <summary>Desktop pixels per device independent unit in a window.</summary>
    public static double GetPixelScaling(this TopLevel topLevel)
    {
        double scaling = OperatingSystem.IsMacOS() ? Scale : topLevel.RenderScaling;
        return double.IsFinite(scaling) && scaling > 0 ? scaling : 1;
    }

    public static Screen? ScreenFromPixel(this Screens screens, PixelPoint pixel) => screens.ScreenFromPoint(FromPixels(pixel));

    public static Screen? ScreenFromPixels(this Screens screens, PixelRect pixels) => screens.ScreenFromBounds(FromPixels(pixels));

    public static PixelPoint GetPixelPosition(this Window window) => ToPixels(window.Position);

    public static void SetPixelPosition(this Window window, PixelPoint pixels) => window.Position = FromPixels(pixels);

    /// <summary>Like PointToScreen, but keeps the sub-point precision that a high density display has.</summary>
    public static PixelPoint PointToPixel(this Visual visual, Point point)
    {
        if (!OperatingSystem.IsMacOS()) return visual.PointToScreen(point);
        double scale = Scale;
        PixelPoint origin = visual.PointToScreen(default);
        return new PixelPoint((int)Math.Round((origin.X + point.X) * scale), (int)Math.Round((origin.Y + point.Y) * scale));
    }

    public static Point PixelToClient(this Visual visual, PixelPoint pixel)
    {
        if (!OperatingSystem.IsMacOS()) return visual.PointToClient(pixel);
        double scale = Scale;
        PixelPoint origin = visual.PointToScreen(default);
        return new Point(pixel.X / scale - origin.X, pixel.Y / scale - origin.Y);
    }

    private static PixelPoint Convert(PixelPoint point, double scale) => scale == 1 ? point :
        new PixelPoint((int)Math.Round(point.X * scale), (int)Math.Round(point.Y * scale));

    // Edges are converted instead of sizes, so adjacent rectangles stay adjacent.
    private static PixelRect Convert(PixelRect rect, double scale) => scale == 1 ? rect :
        new PixelRect(Convert(rect.TopLeft, scale), Convert(rect.BottomRight, scale));
}

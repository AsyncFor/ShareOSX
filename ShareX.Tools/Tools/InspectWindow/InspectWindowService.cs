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
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;
#if WINDOWS
using SkiaSharp;
using System.Runtime.InteropServices;
using ImageFormat = SkiaSharp.SKEncodedImageFormat;
#else
using Avalonia;
using Avalonia.Platform;
using ShareX.AvaloniaUI.MacOS;
#endif

namespace ShareX.Tools;

public sealed class InspectWindowListItem : IDisposable
{
    public IntPtr Handle { get; }
    public string Title { get; }
    public string ProcessName { get; }
    public AvaloniaBitmap? Icon { get; }
    public bool HasIcon => Icon != null;
    public string DisplayName => string.IsNullOrWhiteSpace(ProcessName) ? Title : $"{Title}  —  {ProcessName}";

    public InspectWindowListItem(IntPtr handle, string title, string processName, AvaloniaBitmap? icon)
    {
        Handle = handle;
        Title = title;
        ProcessName = processName;
        Icon = icon;
    }

    public void Dispose()
    {
        Icon?.Dispose();
    }

    public override string ToString() => Title;
}

public static class InspectWindowService
{
#if WINDOWS
    private const uint GA_ROOT = 2;
    private static readonly string[] IgnoredClasses = ["Progman", "Button"];
#endif

#if WINDOWS
    public static IntPtr GetWindowAtPoint(int x, int y, bool topLevel)
    {
        IntPtr handle = WindowFromPoint(new POINT(x, y));
        return topLevel && handle != IntPtr.Zero ? GetAncestor(handle, GA_ROOT) : handle;
    }
#else
    // Child controls are not exposed by the window server, so both picking modes return a window.
    // The picker overlays are above the normal window level, which EnumWindows leaves out.
    public static IntPtr GetWindowAtPoint(int x, int y, bool topLevel)
    {
        IntPtr result = IntPtr.Zero;

        NativeMethods.EnumWindows((handle, _) =>
        {
            if (!NativeMethods.GetWindowRect(handle).Contains(x, y))
            {
                return true;
            }

            result = handle;
            return false;
        }, IntPtr.Zero);

        return result;
    }
#endif

    public static IReadOnlyList<InspectWindowListItem> GetVisibleWindows(IntPtr ignoredHandle)
    {
        List<InspectWindowListItem> windows = [];

        NativeMethods.EnumWindows((handle, _) =>
        {
            if (handle == ignoredHandle)
            {
                return true;
            }

            try
            {
                WindowInfo window = new(handle);
                string title = window.Text;
                string className = window.ClassName;
                System.Drawing.Rectangle rectangle = window.Rectangle;

#if WINDOWS
                bool isListed = !window.IsCloaked && !IgnoredClasses.Contains(className, StringComparer.OrdinalIgnoreCase);
#else
                // Titles of other applications need Screen Recording permission; list application names until then.
                if (string.IsNullOrWhiteSpace(title) && !MacOSNative.HasCaptureAccess())
                {
                    title = className;
                }

                bool isListed = true;
#endif

                if (isListed && window.IsVisible && !string.IsNullOrWhiteSpace(title) &&
                    rectangle.Width > 0 && rectangle.Height > 0)
                {
                    windows.Add(new InspectWindowListItem(
                        handle,
                        title,
                        TryGet(() => window.ProcessName),
                        GetWindowIcon(window)));
                }
            }
            catch (Exception ex)
            {
                ToolsDiagnostics.ReportWarning(nameof(InspectWindowService), "Failed to inspect a window while building the window list.", ex);
            }

            return true;
        }, IntPtr.Zero);

        return windows.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string TryGet(Func<string> valueFactory)
    {
        try
        {
            return valueFactory() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static AvaloniaBitmap? GetWindowIcon(IntPtr handle)
    {
        return handle == IntPtr.Zero ? null : GetWindowIcon(new WindowInfo(handle));
    }

#if WINDOWS
    private static AvaloniaBitmap? GetWindowIcon(WindowInfo window)
    {
        try
        {
            using System.Drawing.Icon? icon = window.Icon;
            if (icon == null || icon.Width <= 0 || icon.Height <= 0)
            {
                return null;
            }

            using SKBitmap bitmap = WindowsImageInterop.FromIcon(icon.Handle);
            using MemoryStream stream = new();
            bitmap.Save(stream, ImageFormat.Png);
            stream.Position = 0;
            return new AvaloniaBitmap(stream);
        }
        catch
        {
            return null;
        }
    }
#else
    private static AvaloniaBitmap? GetWindowIcon(WindowInfo window)
    {
        // Twice the 16 DIP display size, for high density displays.
        const int size = 32;
        byte[] pixels = new byte[size * size * 4];
        int processId = window.ProcessId;

        if (processId <= 0 || !MacOSNative.GetApplicationIcon(processId, pixels, size))
        {
            return null;
        }

        unsafe
        {
            fixed (byte* pointer = pixels)
            {
                return new AvaloniaBitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (IntPtr)pointer,
                    new PixelSize(size, size), new Vector(192, 192), size * 4);
            }
        }
    }
#endif

#if WINDOWS
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
#endif
}

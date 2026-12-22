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
using System;
using System.Diagnostics;
using System.Drawing;

namespace ShareX.HelpersLib;

public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

/// <summary>
/// The part of the native API that macOS can provide, with the signatures shared code uses on Windows. The Win32 declarations
/// are not compiled for macOS, so calling anything else is a build error. Window handles are window server ids.
/// </summary>
public static partial class NativeMethods
{
    private static Rectangle ToPixels(in MacOSWindow window)
    {
        double scale = DesktopCoordinates.Scale;
        return Rectangle.FromLTRB((int)Math.Round(window.X * scale), (int)Math.Round(window.Y * scale),
            (int)Math.Round((window.X + window.Width) * scale), (int)Math.Round((window.Y + window.Height) * scale));
    }

    public static IntPtr GetForegroundWindow() => (IntPtr)MacOSNative.GetForegroundWindow();

    public static bool SetForegroundWindow(IntPtr handle) => MacOSNative.ActivateWindow((uint)handle);

    public static bool IsActive(IntPtr handle) => GetForegroundWindow() == handle;

    public static string GetForegroundWindowText() => GetWindowText(GetForegroundWindow());

    public static string GetWindowText(IntPtr handle) => handle == IntPtr.Zero ? null : MacOSNative.GetWindowTitle((uint)handle);

    /// <summary>macOS windows have no class; the owning application's name serves the same filtering purpose.</summary>
    public static string GetClassName(IntPtr handle) => handle == IntPtr.Zero ? null : MacOSNative.GetWindowOwner((uint)handle);

    public static uint GetWindowThreadProcessId(IntPtr handle, out uint processId)
    {
        processId = MacOSNative.TryGetWindow((uint)handle, out MacOSWindow window) ? (uint)window.ProcessId : 0;
        return 0;
    }

    public static Process GetProcessByWindowHandle(IntPtr handle)
    {
        GetWindowThreadProcessId(handle, out uint processId);
        if (processId == 0) return null;
        try { return Process.GetProcessById((int)processId); }
        catch (ArgumentException) { return null; } // The process has exited.
    }

    public static Process GetForegroundWindowProcess() => GetProcessByWindowHandle(GetForegroundWindow());

    public static string GetForegroundWindowProcessName()
    {
        using Process process = GetForegroundWindowProcess();
        return process?.ProcessName;
    }

    public static Rectangle GetWindowRect(IntPtr handle) =>
        MacOSNative.TryGetWindow((uint)handle, out MacOSWindow window) ? ToPixels(window) : Rectangle.Empty;

    /// <summary>The window server does not separate the content area from the title bar.</summary>
    public static Rectangle GetClientRect(IntPtr handle) => GetWindowRect(handle);

    public static bool IsWindowVisible(IntPtr handle) =>
        MacOSNative.TryGetWindow((uint)handle, out MacOSWindow window) && window.OnScreen != 0 && window.Alpha > 0;

    /// <summary>Calls the callback for normal application windows, front to back, until it returns false.</summary>
    public static bool EnumWindows(EnumWindowsProc callback, IntPtr parameter)
    {
        foreach (MacOSWindow window in MacOSNative.GetWindows())
        {
            // Other layers are the menu bar, Dock, notifications and overlays.
            if (window.Layer == 0 && window.Alpha > 0 && !callback((IntPtr)window.Id, parameter)) return false;
        }
        return true;
    }

    public static bool GetCursorPos(out POINT point)
    {
        double scale = DesktopCoordinates.Scale;
        MacOSNative.GetCursorPosition(out double x, out double y);
        point = new POINT((int)Math.Floor(x * scale), (int)Math.Floor(y * scale));
        return true;
    }

    public static bool SetCursorPos(int x, int y)
    {
        double scale = DesktopCoordinates.Scale;
        MacOSNative.SetCursorPosition(x / scale, y / scale);
        return true;
    }

    public static void OpenFolderAndSelectFile(string filePath)
    {
        using Process process = Process.Start("/usr/bin/open", ["-R", filePath]);
    }

    public static unsafe SkiaSharp.SKBitmap GetFileThumbnail(string filePath, Size thumbnailSize)
    {
        int width = thumbnailSize.Width, height = thumbnailSize.Height;
        byte[] pixels = new byte[width * height * 4];
        fixed (byte* pointer = pixels)
        {
            if (!MacOSNative.GetFileThumbnail(filePath, pointer, ref width, ref height)) return null;
            SkiaSharp.SKBitmap bitmap = new(new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul));
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), width * height * 4);
            bitmap.NotifyPixelsChanged();
            return bitmap;
        }
    }
}

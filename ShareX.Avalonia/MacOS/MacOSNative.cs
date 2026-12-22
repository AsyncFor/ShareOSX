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
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ShareX.AvaloniaUI.MacOS;

/// <summary>A window from the macOS window server. Bounds are display points with a top-left origin.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MacOSWindow
{
    public uint Id;
    public int ProcessId;
    public int Layer;
    public int OnScreen;
    public double X, Y, Width, Height, Alpha;
}

/// <summary>Managed side of MacOS/Native/sharexmac.m.</summary>
[SupportedOSPlatform("macos")]
public static unsafe partial class MacOSNative
{
    private const string Library = "sharexmac";
    private const int TextCapacity = 2048;

    [LibraryImport(Library, EntryPoint = "sx_has_capture_access")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool HasCaptureAccess();

    [LibraryImport(Library, EntryPoint = "sx_request_capture_access")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool RequestCaptureAccess();

    [LibraryImport(Library, EntryPoint = "sx_has_accessibility_access")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool HasAccessibilityAccess([MarshalAs(UnmanagedType.I1)] bool prompt);

    [LibraryImport(Library, EntryPoint = "sx_desktop_scale")]
    public static partial double GetDesktopScale();

    [LibraryImport(Library, EntryPoint = "sx_cursor_position")]
    public static partial void GetCursorPosition(out double x, out double y);

    [LibraryImport(Library, EntryPoint = "sx_set_cursor_position")]
    public static partial void SetCursorPosition(double x, double y);

    [LibraryImport(Library, EntryPoint = "sx_windows")]
    private static partial int GetWindows(MacOSWindow* windows, int capacity);

    /// <summary>Visible windows, front to back.</summary>
    public static MacOSWindow[] GetWindows()
    {
        const int capacity = 1024;
        MacOSWindow[] windows = new MacOSWindow[capacity];
        int count;
        fixed (MacOSWindow* pointer = windows) count = GetWindows(pointer, capacity);
        return windows[..count];
    }

    [LibraryImport(Library, EntryPoint = "sx_window")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool TryGetWindow(uint windowId, out MacOSWindow window);

    [LibraryImport(Library, EntryPoint = "sx_window_title")]
    private static partial void GetWindowTitle(uint windowId, byte* buffer, int capacity);

    /// <summary>Window title. Empty without Screen Recording permission.</summary>
    public static string GetWindowTitle(uint windowId)
    {
        byte* buffer = stackalloc byte[TextCapacity];
        GetWindowTitle(windowId, buffer, TextCapacity);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? "";
    }

    [LibraryImport(Library, EntryPoint = "sx_window_owner")]
    private static partial void GetWindowOwner(uint windowId, byte* buffer, int capacity);

    public static string GetWindowOwner(uint windowId)
    {
        byte* buffer = stackalloc byte[TextCapacity];
        GetWindowOwner(windowId, buffer, TextCapacity);
        return Marshal.PtrToStringUTF8((nint)buffer) ?? "";
    }

    [LibraryImport(Library, EntryPoint = "sx_foreground_window")]
    public static partial uint GetForegroundWindow();

    [LibraryImport(Library, EntryPoint = "sx_activate_window")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool ActivateWindow(uint windowId);

    /// <summary>Window server id of an NSWindow.</summary>
    [LibraryImport(Library, EntryPoint = "sx_window_number")]
    public static partial uint GetWindowNumber(nint window);

    /// <summary>Puts a borderless NSWindow above everything, including the menu bar, at the given display points.</summary>
    [LibraryImport(Library, EntryPoint = "sx_make_overlay")]
    public static partial void MakeOverlay(nint window, double x, double y, double width, double height);

    [LibraryImport(Library, EntryPoint = "sx_capture_rect")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool CaptureRect(double x, double y, double width, double height, [MarshalAs(UnmanagedType.I1)] bool cursor,
        nint pixels, int pixelWidth, int pixelHeight, int rowBytes, byte* error, int errorCapacity);

    /// <summary>Captures a desktop area as opaque BGRA. Areas outside every display are black.</summary>
    public static void CaptureRect(double x, double y, double width, double height, bool cursor,
        nint pixels, int pixelWidth, int pixelHeight, int rowBytes)
    {
        byte* error = stackalloc byte[TextCapacity];
        if (!CaptureRect(x, y, width, height, cursor, pixels, pixelWidth, pixelHeight, rowBytes, error, TextCapacity))
            throw new InvalidOperationException(Marshal.PtrToStringUTF8((nint)error));
    }

    [LibraryImport(Library, EntryPoint = "sx_capture_window")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool CaptureWindow(uint windowId, [MarshalAs(UnmanagedType.I1)] bool cursor, [MarshalAs(UnmanagedType.I1)] bool shadow,
        nint pixels, int pixelWidth, int pixelHeight, int rowBytes, byte* error, int errorCapacity);

    /// <summary>Captures one window, without anything covering it, as premultiplied BGRA.</summary>
    public static void CaptureWindow(uint windowId, bool cursor, bool shadow, nint pixels, int pixelWidth, int pixelHeight, int rowBytes)
    {
        byte* error = stackalloc byte[TextCapacity];
        if (!CaptureWindow(windowId, cursor, shadow, pixels, pixelWidth, pixelHeight, rowBytes, error, TextCapacity))
            throw new InvalidOperationException(Marshal.PtrToStringUTF8((nint)error));
    }

    [LibraryImport(Library, EntryPoint = "sx_hotkeys_start")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool StartHotkeys(delegate* unmanaged<uint, void> callback);

    /// <summary>Returns a handle for <see cref="UnregisterHotkey"/>, or zero when the combination is unavailable.</summary>
    [LibraryImport(Library, EntryPoint = "sx_hotkey_register")]
    public static partial nint RegisterHotkey(uint id, uint keyCode, uint modifiers);

    [LibraryImport(Library, EntryPoint = "sx_hotkey_unregister")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool UnregisterHotkey(nint hotkey);

    /// <summary>Writes the system cursor as premultiplied BGRA. Returns false when it is hidden or larger than the buffer.</summary>
    [LibraryImport(Library, EntryPoint = "sx_cursor_image")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool GetCursorImage(double scale, void* pixels, int capacity, out int width, out int height, out double hotspotX, out double hotspotY);

    [LibraryImport(Library, EntryPoint = "sx_send_mouse_move")]
    public static partial void SendMouseMove(double x, double y);

    [LibraryImport(Library, EntryPoint = "sx_send_mouse_button")]
    public static partial void SendMouseButton(int button, [MarshalAs(UnmanagedType.I1)] bool up);

    [LibraryImport(Library, EntryPoint = "sx_send_mouse_wheel")]
    public static partial void SendMouseWheel(int lines);

    [LibraryImport(Library, EntryPoint = "sx_send_key")]
    public static partial void SendKey(ushort keyCode, [MarshalAs(UnmanagedType.I1)] bool up);

    [LibraryImport(Library, EntryPoint = "sx_send_character")]
    public static partial void SendCharacter(ushort character, [MarshalAs(UnmanagedType.I1)] bool up);

    [LibraryImport(Library, EntryPoint = "sx_settings_key")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool GetSettingsKey(byte* key, int length);

    /// <summary>Reads the 256-bit key that protects saved credentials from the keychain, creating it on first use.</summary>
    public static bool TryGetSettingsKey(out byte[] key)
    {
        key = new byte[32];
        fixed (byte* pointer = key) return GetSettingsKey(pointer, key.Length);
    }

    [LibraryImport(Library, EntryPoint = "sx_play_sound")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool PlaySound(byte* data, int length);

    /// <summary>Plays an audio file held in memory. Blocks until it has finished.</summary>
    public static bool PlaySound(ReadOnlySpan<byte> data)
    {
        fixed (byte* pointer = data) return PlaySound(pointer, data.Length);
    }

    /// <summary>Paper size of the default printer, in points.</summary>
    [LibraryImport(Library, EntryPoint = "sx_paper_size")]
    public static partial void GetPaperSize(out double width, out double height);

    [LibraryImport(Library, EntryPoint = "sx_print_pdf", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool PrintPdf(byte* data, int length, string title, string? printerName, [MarshalAs(UnmanagedType.I1)] bool showDialog);

    /// <summary>Prints a PDF document. Returns false when the user cancels. Main thread only.</summary>
    public static bool PrintPdf(ReadOnlySpan<byte> data, string title, string? printerName, bool showDialog)
    {
        fixed (byte* pointer = data) return PrintPdf(pointer, data.Length, title, printerName, showDialog);
    }

    /// <summary>Writes a Quick Look thumbnail as premultiplied BGRA. The size is the maximum on input and the actual size on output.</summary>
    [LibraryImport(Library, EntryPoint = "sx_file_thumbnail", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool GetFileThumbnail(string path, byte* pixels, ref int width, ref int height);
}

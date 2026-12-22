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

namespace ShareX.AvaloniaUI.MacOS;

/// <summary>SMAppServiceStatus, plus Unsupported for a process outside an application bundle.</summary>
public enum MacOSLoginItemStatus
{
    Unsupported = -1,
    NotRegistered,
    Enabled,
    RequiresApproval,
    NotFound
}

public static unsafe partial class MacOSNative
{
    [LibraryImport(Library, EntryPoint = "sx_login_item_status")]
    public static partial MacOSLoginItemStatus GetLoginItemStatus();

    [LibraryImport(Library, EntryPoint = "sx_set_login_item")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool SetLoginItem([MarshalAs(UnmanagedType.I1)] bool enabled, byte* error, int capacity);

    /// <summary>Registers or unregisters the application bundle as a login item.</summary>
    public static bool TrySetLoginItem(bool enabled, out string error)
    {
        byte* buffer = stackalloc byte[TextCapacity];
        buffer[0] = 0;
        bool result = SetLoginItem(enabled, buffer, TextCapacity);
        error = Marshal.PtrToStringUTF8((nint)buffer) ?? "";
        return result;
    }

    [LibraryImport(Library, EntryPoint = "sx_open_login_item_settings")]
    public static partial void OpenLoginItemSettings();
}

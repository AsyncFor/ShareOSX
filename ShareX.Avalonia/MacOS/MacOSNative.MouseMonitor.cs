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

/// <summary>Managed side of MacOS/Native/mousemonitor.m.</summary>
public static unsafe partial class MacOSNative
{
    /// <summary>
    /// Reports mouse events of every application on the main thread. The callback receives the context, the button
    /// (0 primary, 1 secondary, 2 middle, -1 plain move, -2 position only), whether it was pressed, and the position
    /// in display points. Returns zero on failure. Main thread only.
    /// </summary>
    [LibraryImport(Library, EntryPoint = "sx_mouse_monitor_start")]
    public static partial nint StartMouseMonitor(delegate* unmanaged<nint, int, byte, double, double, void> callback, nint context);

    [LibraryImport(Library, EntryPoint = "sx_mouse_monitor_stop")]
    public static partial void StopMouseMonitor(nint monitor);
}

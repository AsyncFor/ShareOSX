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

/// <summary>Managed side of MacOS/Native/highlightoverlay.m. Display points, main thread only.</summary>
public static unsafe partial class MacOSNative
{
    /// <summary>Creates a transparent, click-through NSWindow over a screen, above other windows on all Spaces.</summary>
    [LibraryImport(Library, EntryPoint = "sx_highlight_overlay_create")]
    public static partial nint CreateHighlightOverlay(double x, double y, double width, double height);

    /// <summary>Shows premultiplied BGRA pixels at a position inside the window. The pixels are copied.</summary>
    [LibraryImport(Library, EntryPoint = "sx_highlight_overlay_show")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool ShowHighlightOverlay(nint overlay, void* pixels, int pixelWidth, int pixelHeight, int rowBytes,
        double x, double y, double width, double height);

    [LibraryImport(Library, EntryPoint = "sx_highlight_overlay_hide")]
    public static partial void HideHighlightOverlay(nint overlay);

    [LibraryImport(Library, EntryPoint = "sx_highlight_overlay_destroy")]
    public static partial void DestroyHighlightOverlay(nint overlay);
}

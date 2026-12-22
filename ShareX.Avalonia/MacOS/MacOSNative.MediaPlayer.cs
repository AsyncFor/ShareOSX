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

/// <summary>Events of the native player. Matches SXPlayerEvent in MacOS/Native/mediaplayer.m.</summary>
public enum MacOSPlayerEvent
{
    Ready,
    Failed,
    Position,
    Playing,
    Paused,
    Ended,
    Seeked,
    Clicked
}

/// <summary>Managed side of MacOS/Native/mediaplayer.m.</summary>
public static unsafe partial class MacOSNative
{
    /// <summary>
    /// Creates an AVPlayer and the view that shows it. Main thread only, like every other player function.
    /// The callback receives the context, a <see cref="MacOSPlayerEvent"/>, seconds, the video width and height, and a
    /// UTF-8 error message. It is always called from the main queue, never from inside a player function.
    /// </summary>
    [LibraryImport(Library, EntryPoint = "sx_player_create")]
    public static partial nint CreatePlayer(delegate* unmanaged<nint, int, double, double, double, byte*, void> callback, nint context);

    /// <summary>Releases the player. No callback is made afterwards.</summary>
    [LibraryImport(Library, EntryPoint = "sx_player_destroy")]
    public static partial void DestroyPlayer(nint player);

    /// <summary>The NSView owned by the player.</summary>
    [LibraryImport(Library, EntryPoint = "sx_player_view")]
    public static partial nint GetPlayerView(nint player);

    [LibraryImport(Library, EntryPoint = "sx_player_load", StringMarshalling = StringMarshalling.Utf8)]
    public static partial void LoadPlayer(nint player, string path);

    [LibraryImport(Library, EntryPoint = "sx_player_unload")]
    public static partial void UnloadPlayer(nint player);

    [LibraryImport(Library, EntryPoint = "sx_player_play")]
    public static partial void PlayPlayer(nint player);

    [LibraryImport(Library, EntryPoint = "sx_player_pause")]
    public static partial void PausePlayer(nint player);

    /// <summary>Seeks to the exact frame and reports <see cref="MacOSPlayerEvent.Seeked"/>.</summary>
    [LibraryImport(Library, EntryPoint = "sx_player_seek")]
    public static partial void SeekPlayer(nint player, double seconds);

    [LibraryImport(Library, EntryPoint = "sx_player_step")]
    public static partial void StepPlayer(nint player, int frames);

    [LibraryImport(Library, EntryPoint = "sx_player_set_volume")]
    public static partial void SetPlayerVolume(nint player, double volume);

    [LibraryImport(Library, EntryPoint = "sx_player_set_muted")]
    public static partial void SetPlayerMuted(nint player, [MarshalAs(UnmanagedType.I1)] bool muted);

    [LibraryImport(Library, EntryPoint = "sx_thumbnails_create", StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint CreateThumbnailGenerator(string path, int maximumWidth, int maximumHeight);

    /// <summary>
    /// Writes the frame at the given time as opaque BGRA rows of width * 4 bytes. The buffer must hold the maximum size.
    /// Blocks, so call it from a worker thread.
    /// </summary>
    [LibraryImport(Library, EntryPoint = "sx_thumbnails_image")]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool GetThumbnail(nint generator, double seconds, byte* pixels, out int width, out int height);

    /// <summary>May be called from any thread.</summary>
    [LibraryImport(Library, EntryPoint = "sx_thumbnails_cancel")]
    public static partial void CancelThumbnails(nint generator);

    [LibraryImport(Library, EntryPoint = "sx_thumbnails_destroy")]
    public static partial void DestroyThumbnailGenerator(nint generator);
}
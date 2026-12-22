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

using ShareX.AvaloniaUI.MacOS;
using SkiaSharp;
using System.Runtime.Versioning;

namespace ShareX.ImageEditor.Presentation.Emoji;

/// <summary>
/// The macOS rasterizer behind <see cref="WindowsEmojiBitmapRenderer"/>, which keeps the trimming, sizing and caching
/// so stickers come out the same on both platforms.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacOSEmojiBitmapRenderer
{
    public static SKBitmap? Render(string glyph, int canvasSize, float fontSize)
    {
        var bitmap = new SKBitmap(new SKImageInfo(canvasSize, canvasSize, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);

        if (MacOSNative.RenderEmoji(glyph, fontSize, bitmap.GetPixels(), canvasSize, canvasSize, bitmap.RowBytes))
        {
            return bitmap;
        }

        bitmap.Dispose();
        return null;
    }
}

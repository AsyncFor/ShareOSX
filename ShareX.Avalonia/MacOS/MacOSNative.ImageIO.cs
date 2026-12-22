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

using SkiaSharp;
using System.Runtime.InteropServices;

namespace ShareX.AvaloniaUI.MacOS;

/// <summary>Managed side of MacOS/Native/imageio.m.</summary>
public static unsafe partial class MacOSNative
{
    [LibraryImport(Library, EntryPoint = "sx_imageio_open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ImageIOOpen(string path, out int width, out int height, out double dpi);

    [LibraryImport(Library, EntryPoint = "sx_imageio_draw")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static partial bool ImageIODraw(nint image, nint pixels, int rowBytes);

    [LibraryImport(Library, EntryPoint = "sx_imageio_close")]
    private static partial void ImageIOClose(nint image);

    [LibraryImport(Library, EntryPoint = "sx_imageio_tiff")]
    private static partial nint ImageIOEncodeTiff(nint pixels, int width, int height, int rowBytes,
        [MarshalAs(UnmanagedType.I1)] bool premultiplied, double dpi, byte** bytes, nint* length);

    [LibraryImport(Library, EntryPoint = "sx_imageio_release")]
    private static partial void ImageIORelease(nint data);

    /// <summary>
    /// Decodes the first page of an image file as premultiplied BGRA, or returns null when ImageIO cannot read it.
    /// <paramref name="dpi"/> is 0 when the file has no resolution.
    /// </summary>
    public static SKBitmap? DecodeImageFile(string path, out double dpi)
    {
        nint image = ImageIOOpen(path, out int width, out int height, out dpi);
        if (image == 0) return null;
        try
        {
            SKBitmap bitmap = new(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            bitmap.Erase(SKColors.Transparent);
            if (ImageIODraw(image, bitmap.GetPixels(), bitmap.RowBytes)) return bitmap;
            bitmap.Dispose();
            return null;
        }
        finally
        {
            ImageIOClose(image);
        }
    }

    /// <summary>Writes a single page TIFF with the bitmap's alpha channel.</summary>
    public static void SaveTiff(SKBitmap bitmap, Stream stream, double dpi)
    {
        using SKBitmap? converted = bitmap.ColorType == SKColorType.Bgra8888 ? null : bitmap.Copy(SKColorType.Bgra8888);
        SKBitmap source = converted ?? bitmap;
        byte* bytes;
        nint length;
        nint data = ImageIOEncodeTiff(source.GetPixels(), source.Width, source.Height, source.RowBytes,
            source.AlphaType != SKAlphaType.Unpremul, dpi, &bytes, &length);
        if (data == 0) throw new InvalidOperationException("ImageIO could not encode the TIFF image.");
        try
        {
            stream.Write(new ReadOnlySpan<byte>(bytes, checked((int)length)));
        }
        finally
        {
            ImageIORelease(data);
        }
    }
}

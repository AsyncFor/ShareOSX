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
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ShareX.AvaloniaUI.MacOS;

namespace ShareX.Tools;

/// <summary>Uses one AVAssetImageGenerator for a sparse filmstrip, independently of the playback engine.</summary>
internal static class NativeVideoThumbnails
{
    private const int MaximumWidth = 160, MaximumHeight = 90;

    public static Task<IReadOnlyList<VideoTrimmerThumbnail>> CreateAsync(string path, double duration, CancellationToken token) =>
        Task.Run<IReadOnlyList<VideoTrimmerThumbnail>>(() =>
        {
            List<VideoTrimmerThumbnail> thumbnails = [];
            nint generator = MacOSNative.CreateThumbnailGenerator(Path.GetFullPath(path), MaximumWidth, MaximumHeight);
            try
            {
                using (token.Register(() => MacOSNative.CancelThumbnails(generator)))
                {
                    byte[] pixels = new byte[MaximumWidth * MaximumHeight * 4];
                    for (int i = 0; i < 12; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        double target = duration * i / 12;
                        if (CreateBitmap(generator, target, pixels) is Bitmap bitmap) thumbnails.Add(new(target, bitmap));
                    }
                }
                token.ThrowIfCancellationRequested();
                return thumbnails;
            }
            catch
            {
                foreach (var thumbnail in thumbnails) thumbnail.Image.Dispose();
                throw;
            }
            finally { MacOSNative.DestroyThumbnailGenerator(generator); }
        }, token);

    private static unsafe Bitmap? CreateBitmap(nint generator, double seconds, byte[] pixels)
    {
        fixed (byte* pointer = pixels)
        {
            if (!MacOSNative.GetThumbnail(generator, seconds, pointer, out int width, out int height)) return null;
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)pointer,
                new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
    }
}
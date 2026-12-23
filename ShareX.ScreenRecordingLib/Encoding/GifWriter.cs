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
using ShareX.ScreenRecordingLib.Video;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace ShareX.ScreenRecordingLib.Encoding;

/// <summary>Reads frames back from the GPU for <see cref="GifFrameRecorder"/>.</summary>
internal sealed unsafe class GifWriter : IDisposable
{
    public static VideoEncoderInfo Encoder { get; } = new("ShareX adaptive GIF encoder", false, false);
    private readonly GraphicsDevice graphics;
    private readonly ID3D11Texture2D staging = null!;
    private readonly GifFrameRecorder recorder = null!;
    private readonly GifFrameRecorder.CopyFrame copyFrame;
    private readonly int height;
    private ID3D11Texture2D source = null!;
    private bool disposed;

    public GifWriter(GraphicsDevice graphics, RecordingOptions options, int width, int height)
    {
        this.graphics = graphics;
        this.height = height;
        copyFrame = CopyPixels;
        try
        {
            staging = graphics.Device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new(1, 0),
                Usage = ResourceUsage.Staging,
                CPUAccessFlags = CpuAccessFlags.Read
            });
            recorder = new(options.OutputPath, width, height);
        }
        catch { Dispose(); throw; }
    }

    public bool TryWriteVideo(ID3D11Texture2D texture, long timestamp)
    {
        source = texture;
        return recorder.TryAddFrame(timestamp, copyFrame);
    }

    private void CopyPixels(byte* destination, int rowBytes)
    {
        graphics.Context.CopyResource(staging, source);
        graphics.Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None, out MappedSubresource mapped).CheckError();
        try
        {
            // Copy only the pixels; GPU rows may contain padding.
            for (int y = 0; y < height; y++)
                Buffer.MemoryCopy((byte*)mapped.DataPointer + y * mapped.RowPitch,
                    destination + y * rowBytes, rowBytes, rowBytes);
        }
        finally { graphics.Context.Unmap(staging, 0); }
    }

    public void Finish(long duration, Action<int> progress, Func<bool> aborted) => recorder.Finish(duration, progress, aborted);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { recorder?.Dispose(); }
        finally { staging?.Dispose(); }
    }
}

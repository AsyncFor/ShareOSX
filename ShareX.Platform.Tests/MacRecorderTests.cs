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
using ShareX.ScreenRecordingLib.MacOS;
using SkiaSharp;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ShareX.Platform.Tests;

public class MacRecorderTests
{
    // A 2x display on the left of the global origin, a 1x display to its right.
    private static readonly ScreenInfo[] Screens =
    [
        new ScreenInfo("retina", "Retina", new PlatformRectangle(-1440, -200, 1440, 900), default, true, 2),
        new ScreenInfo("external", "External", new PlatformRectangle(0, 0, 1920, 1080), default, false, 1)
    ];

    private static NativeRecordingRequest Request(string outputPath, PlatformRectangle region) =>
        new NativeRecordingRequest { OutputPath = outputPath, Region = region, CaptureSystemAudio = false };

    [Fact]
    public void RegionOnRetinaScreenIsConvertedToPixelsIncludingNegativeOrigins()
    {
        RecorderConfig config = MacNativeScreenRecorderService.CreateConfig(
            Request("video.mp4", new PlatformRectangle(-1000, -100, 200, 120)), Screens, null);

        Assert.Equal(2, config.Scale);
        Assert.Equal((-2000, -200, 400, 240), (config.X, config.Y, config.Width, config.Height));
        Assert.Equal((400, 240), (config.OutputWidth, config.OutputHeight));
    }

    [Fact]
    public void RegionMostlyOnStandardScreenUsesItsScale()
    {
        RecorderConfig config = MacNativeScreenRecorderService.CreateConfig(
            Request("video.mp4", new PlatformRectangle(-40, 100, 200, 100)), Screens, null);

        Assert.Equal(1, config.Scale);
        Assert.Equal((-40, 100, 200, 100), (config.X, config.Y, config.Width, config.Height));
    }

    [Theory]
    [InlineData("video.mp4", 100, 50)]
    [InlineData("animation.gif", 101, 51)]
    public void OddSizesAreRoundedDownOnlyForVideo(string path, int width, int height)
    {
        RecorderConfig config = MacNativeScreenRecorderService.CreateConfig(
            Request(path, new PlatformRectangle(10, 10, 101, 51)), Screens, null);

        Assert.Equal((width, height), (config.OutputWidth, config.OutputHeight));
    }

    [Fact]
    public void WindowRecordingUsesTheWindowBounds()
    {
        NativeRecordingRequest request = Request("video.mp4", new PlatformRectangle(10, 10, 640, 480)) with { WindowHandle = 42 };

        RecorderConfig config = MacNativeScreenRecorderService.CreateConfig(request, Screens, new PlatformRectangle(-800, 50, 300, 200));

        Assert.Equal(42u, config.WindowId);
        Assert.Equal((-1600, 100, 600, 400), (config.X, config.Y, config.Width, config.Height));
        Assert.Equal((600, 400), (config.OutputWidth, config.OutputHeight));
    }

    [Fact]
    public void WindowRecordingWithoutBoundsFails()
    {
        NativeRecordingRequest request = Request("video.mp4", new PlatformRectangle(10, 10, 640, 480)) with { WindowHandle = 42 };

        Assert.Throws<IOException>(() => MacNativeScreenRecorderService.CreateConfig(request, Screens, null));
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(100, 1)]
    [InlineData(0, 0)]
    public void AreaSmallerThanTwoPixelsFails(int width, int height)
    {
        NativeRecordingRequest request = Request("video.mp4", new PlatformRectangle(10, 10, width, height));

        Assert.Throws<IOException>(() => MacNativeScreenRecorderService.CreateConfig(request, Screens, null));
    }

    [MacOSFact]
    public Task WrongExtensionIsRejectedBeforeAFileIsCreated() => AssertRejected("video.avi", 30);

    [MacOSFact]
    public Task ZeroFrameRateIsRejectedBeforeAFileIsCreated() => AssertRejected("video.mp4", 0);

    private static async Task AssertRejected(string fileName, int framesPerSecond)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("sharex-recorder-");
        try
        {
            NativeRecordingRequest request = Request(Path.Combine(directory.FullName, fileName), new PlatformRectangle(0, 0, 100, 100))
                with { FramesPerSecond = framesPerSecond };

            await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
            {
                await using INativeScreenRecording recording = new MacNativeScreenRecorderService().Create(request);
                await recording.PrepareAsync();
            });

            Assert.Empty(directory.GetFileSystemInfos());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [MacOSFact]
    public void NativeLibraryLoadsAndListsDevices()
    {
        Assert.True(RecorderNative.IsAvailable);

        // Listing does not ask for camera or microphone access.
        RecorderNative.GetCaptureDevices(true);
        RecorderNative.GetCaptureDevices(false);
    }

    [Fact]
    public unsafe void GifHasTheRequestedSizeAndFrameTiming()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("sharex-gif-");
        try
        {
            string path = Path.Combine(directory.FullName, "animation.gif");

            using (GifFrameRecorder recorder = new GifFrameRecorder(path, 16, 8))
            {
                AddFrame(recorder, TimeSpan.Zero, 0xFFFF0000);
                AddFrame(recorder, TimeSpan.FromMilliseconds(500), 0xFF00FF00);
                AddFrame(recorder, TimeSpan.FromMilliseconds(1200), 0xFF0000FF);
                recorder.Finish(TimeSpan.FromSeconds(2).Ticks, _ => { }, () => false);
            }

            using SKCodec codec = SKCodec.Create(path);
            Assert.NotNull(codec);
            Assert.Equal((16, 8), (codec.Info.Width, codec.Info.Height));
            Assert.Equal(new[] { 500, 700, 800 }, codec.FrameInfo.Select(frame => frame.Duration));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void AbortedGifEncodingThrows()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("sharex-gif-");
        try
        {
            using GifFrameRecorder recorder = new GifFrameRecorder(Path.Combine(directory.FullName, "animation.gif"), 16, 8);
            AddFrame(recorder, TimeSpan.Zero, 0xFFFF0000);

            Assert.Throws<OperationCanceledException>(() => recorder.Finish(TimeSpan.FromSeconds(1).Ticks, _ => { }, () => true));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Adds a 16x8 frame of one colour; in memory, BGRA pixels read as 0xAARRGGBB.</summary>
    private static unsafe void AddFrame(GifFrameRecorder recorder, TimeSpan timestamp, uint color)
    {
        Assert.True(recorder.TryAddFrame(timestamp.Ticks, (destination, rowBytes) =>
        {
            for (int y = 0; y < 8; y++)
            {
                new Span<uint>(destination + (y * rowBytes), 16).Fill(color);
            }
        }));
    }
}

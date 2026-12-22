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

using ShareX.AvaloniaUI.Integration;
using ShareX.HelpersLib;
using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ShareX.ScreenCaptureLib
{
    public partial class ScreenRecordingOptions
    {
        private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

        [StructLayout(LayoutKind.Sequential)]
        private struct CGRect
        {
            public double X, Y, Width, Height;
        }

        [DllImport(CoreGraphics)]
        private static extern int CGGetActiveDisplayList(uint maxDisplays, [Out] uint[] activeDisplays, out uint displayCount);

        [DllImport(CoreGraphics)]
        private static extern CGRect CGDisplayBounds(uint display);

        /// <summary>Appends the avfoundation input and returns the crop filter it needs, or null.</summary>
        private string AppendAVFoundationInput(StringBuilder args, string framerate, bool isCustom)
        {
            bool isScreen = FFmpeg.IsVideoSourceSelected &&
                FFmpeg.VideoSource.Equals(FFmpegCaptureDevice.AVFoundation.Value, StringComparison.OrdinalIgnoreCase);
            string video = FFmpeg.IsVideoSourceSelected ? FFmpeg.VideoSource : "none";
            string audio = FFmpeg.IsAudioSourceSelected ? FFmpeg.AudioSource : "none";
            string cropFilter = null;

            // https://ffmpeg.org/ffmpeg-devices.html#avfoundation
            args.Append("-f avfoundation ");
            args.Append("-thread_queue_size 1024 ");

            if (isScreen)
            {
                (int screenIndex, Rectangle screenBounds) = GetCaptureScreen();
                video = $"Capture screen {screenIndex}";
                cropFilter = GetCropFilter(screenBounds, isCustom);

                string cursor = isCustom ? "$cursor$" : DrawCursor ? "1" : "0";
                args.Append($"-capture_cursor {cursor} ");
            }

            if (FFmpeg.IsVideoSourceSelected)
            {
                args.Append($"-framerate {framerate} ");
            }

            args.Append($"-i {Helpers.EscapeCLIText($"{video}:{audio}")} ");

            return cropFilter;
        }

        // The display with the largest part of the capture area. Indexes follow CGGetActiveDisplayList, as "Capture screen N" does.
        private (int Index, Rectangle Bounds) GetCaptureScreen()
        {
            uint[] displays = new uint[32];

            if (CGGetActiveDisplayList((uint)displays.Length, displays, out uint count) != 0 || count == 0)
            {
                throw new InvalidOperationException("Unable to list the active displays.");
            }

            int screenIndex = 0;
            Rectangle screenBounds = Rectangle.Empty;
            long maxIntersectionArea = 0;

            for (int i = 0; i < count; i++)
            {
                CGRect rect = CGDisplayBounds(displays[i]);
                Avalonia.PixelRect pixels = DesktopCoordinates.ToPixels(new Avalonia.PixelRect((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height));
                Rectangle bounds = new Rectangle(pixels.X, pixels.Y, pixels.Width, pixels.Height);
                Rectangle intersection = Rectangle.Intersect(bounds, CaptureArea);
                long intersectionArea = (long)intersection.Width * intersection.Height;

                if (i == 0 || intersectionArea > maxIntersectionArea)
                {
                    maxIntersectionArea = intersectionArea;
                    screenIndex = i;
                    screenBounds = bounds;
                }
            }

            return (screenIndex, screenBounds);
        }

        // CaptureArea is in desktop pixels, while the frames have the display's native size, which can be smaller.
        // Scaling by the input size (iw, ih) covers every display density.
        private string GetCropFilter(Rectangle screenBounds, bool isCustom)
        {
            string x, y, width, height;

            if (isCustom)
            {
                x = $"($area_x$-({screenBounds.X}))";
                y = $"($area_y$-({screenBounds.Y}))";
                width = "$area_width$";
                height = "$area_height$";
            }
            else
            {
                Rectangle area = Rectangle.Intersect(screenBounds, CaptureArea);
                if (area.IsEmpty) area = screenBounds;

                x = (area.X - screenBounds.X).ToString();
                y = (area.Y - screenBounds.Y).ToString();
                width = area.Width.ToString();
                height = area.Height.ToString();
            }

            string w = $"iw*{width}/{screenBounds.Width}";
            string h = $"ih*{height}/{screenBounds.Height}";

            if (IsLossless || FFmpeg.IsEvenSizeRequired)
            {
                w = $"trunc({w}/2)*2";
                h = $"trunc({h}/2)*2";
            }

            return $"crop=w={w}:h={h}:x=iw*{x}/{screenBounds.Width}:y=ih*{y}/{screenBounds.Height}";
        }

        // FFmpeg keeps only the last -vf, and rejects it next to a complex graph, so the crop goes into the user's filter.
        private static string AddCropFilter(string userArgs, string cropFilter)
        {
            userArgs ??= "";

            // The last occurrence is the one FFmpeg uses.
            Match match = Regex.Matches(userArgs, @"(?<!\S)(?<option>-vf|-filter:v(?::0)?|-filter_complex|-lavfi)\s+(?:""(?<graph>(?:\\.|[^""\\])*)""|(?<graph>[^\s""]+))",
                RegexOptions.CultureInvariant).LastOrDefault();

            if (match == null)
            {
                return $"{userArgs} -vf \"{cropFilter}\"".TrimStart();
            }

            Group graph = match.Groups["graph"];
            string filter = graph.Value;

            if (match.Groups["option"].Value is "-filter_complex" or "-lavfi")
            {
                Regex videoInput = new Regex(@"\[0(?::v(?::0)?)?\]");
                int count = videoInput.Matches(filter).Count;

                if (count > 0)
                {
                    // A filter output can be consumed only once, so split it for every reference to the video input.
                    StringBuilder source = new StringBuilder($"[0:v]{cropFilter}");
                    if (count > 1) source.Append($",split={count}");
                    for (int i = 0; i < count; i++) source.Append($"[sx{i}]");

                    int index = 0;
                    filter = $"{source};{videoInput.Replace(filter, _ => $"[sx{index++}]")}";
                }
                else
                {
                    filter = $"{cropFilter},{filter}";
                }
            }
            else
            {
                filter = $"{cropFilter},{filter}";
            }

            // Graph separators are only safe inside quotes.
            if (userArgs[graph.Index - 1] != '"') filter = $"\"{filter}\"";

            return userArgs.Remove(graph.Index, graph.Length).Insert(graph.Index, filter);
        }
    }
}

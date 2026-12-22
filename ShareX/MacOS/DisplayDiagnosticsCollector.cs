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

#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using ShareX.AvaloniaUI.Integration;
using ShareX.AvaloniaUI.MacOS;
using ShareX.HelpersLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace ShareX;

/// <summary>
/// Collects everything needed to diagnose display, scaling and permission problems into one plain text report. The report
/// stays in English on purpose: it is written for the people who read bug reports, whatever language ShareX is shown in.
/// </summary>
internal static class DisplayDiagnosticsCollector
{
    private const int LabelWidth = 30;

    public static DisplayDiagnosticsResult Collect(Window owner)
    {
        StringBuilder report = new();
        List<string> findings = [];

        report.AppendLine("ShareX display diagnostics");
        report.AppendLine(new string('=', 26));
        Line(report, "Generated", DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        report.AppendLine();
        int findingsInsertIndex = report.Length;

        AppendApplication(report);
        AppendPermissions(report, findings);
        List<DisplayDiagnosticsMonitor> monitors = AppendScreens(report, findings, owner.Screens.All);
        Point cursor = AppendCursor(report);
        AppendOverlayWindows(report, findings);

        StringBuilder findingsText = new();
        findingsText.AppendLine("Findings");
        if (findings.Count == 0)
        {
            findingsText.AppendLine("  - Nothing unusual detected.");
        }
        else
        {
            foreach (string finding in findings)
            {
                findingsText.Append("  - ").AppendLine(finding);
            }
        }
        findingsText.AppendLine();
        report.Insert(findingsInsertIndex, findingsText.ToString());

        return new DisplayDiagnosticsResult
        {
            Monitors = monitors,
            Findings = findings,
            CursorPosition = cursor,
            Text = report.ToString().TrimEnd() + Environment.NewLine
        };
    }

    private static void AppendApplication(StringBuilder report)
    {
        report.AppendLine("ShareX");
        Line(report, "Version", ApplicationInfo.VersionText);
        Line(report, "Build", ApplicationInfo.Build.ToString());
        Line(report, ".NET", RuntimeInformation.FrameworkDescription);
        Line(report, "Avalonia", typeof(Window).Assembly.GetName().Version?.ToString() ?? "Unknown");
        Line(report, "Process architecture", RuntimeInformation.ProcessArchitecture.ToString());
        Line(report, "Language", CultureInfo.CurrentUICulture.Name);
        report.AppendLine();

        report.AppendLine("macOS");
        Line(report, "Version", Environment.OSVersion.Version.ToString());
        Line(report, "OS architecture", RuntimeInformation.OSArchitecture.ToString());
        report.AppendLine();
    }

    private static void AppendPermissions(StringBuilder report, List<string> findings)
    {
        bool capture = MacOSNative.HasCaptureAccess();
        bool accessibility = MacOSNative.HasAccessibilityAccess(false);

        report.AppendLine("Permissions");
        Line(report, "Screen Recording", capture ? "Granted" : "Not granted");
        Line(report, "Accessibility", accessibility ? "Granted" : "Not granted");
        report.AppendLine();

        if (!capture)
        {
            findings.Add("ShareX does not have the Screen Recording permission, so it cannot capture the screen or read window titles. " +
                "Allow it in System Settings > Privacy & Security > Screen & System Audio Recording, then restart ShareX.");
        }

        if (!accessibility)
        {
            findings.Add("ShareX does not have the Accessibility permission, so it cannot send mouse or keyboard input or control " +
                "other windows. Allow it in System Settings > Privacy & Security > Accessibility.");
        }
    }

    private static List<DisplayDiagnosticsMonitor> AppendScreens(StringBuilder report, List<string> findings,
        IReadOnlyList<Screen> screens)
    {
        report.AppendLine("Desktop");
        Line(report, "Pixels per point", FormatNumber(DesktopCoordinates.Scale));
        Line(report, "Screen count", screens.Count.ToString(CultureInfo.InvariantCulture));
        Line(report, "ShareX capture bounds (px)", Format(CaptureHelpers.GetScreenBounds()));
        report.AppendLine();

        List<DisplayDiagnosticsMonitor> monitors = [];
        List<double> scales = [];

        foreach (Screen screen in screens)
        {
            int number = monitors.Count + 1;
            PixelRect points = screen.Bounds;
            double backingScale = MacOSNative.GetDisplayScale(points.X + points.Width / 2.0, points.Y + points.Height / 2.0);
            scales.Add(backingScale);

            DisplayDiagnosticsMonitor monitor = new()
            {
                Number = number,
                Name = string.IsNullOrWhiteSpace(screen.DisplayName) ? "Unknown monitor" : screen.DisplayName,
                Primary = screen.IsPrimary,
                Bounds = ToRectangle(screen.GetPixelBounds()),
                WorkingArea = ToRectangle(screen.GetPixelWorkingArea()),
                ScalePercent = (int)Math.Round(backingScale * 100)
            };
            monitors.Add(monitor);

            report.AppendLine($"Monitor {number}{(monitor.Primary ? " (primary)" : "")}");
            Line(report, "Name", monitor.Name);
            Line(report, "Scale", $"{monitor.ScalePercent}%");
            Line(report, "Bounds (points)", Format(ToRectangle(points)));
            Line(report, "Bounds (pixels)", Format(monitor.Bounds));
            Line(report, "Working area (points)", Format(ToRectangle(screen.WorkingArea)));
            Line(report, "Working area (pixels)", Format(monitor.WorkingArea));
            report.AppendLine();
        }

        if (scales.Distinct().Count() > 1)
        {
            findings.Add($"Displays use different scales ({string.Join(", ", monitors.Select(x => x.ScalePercent).Distinct().Order().Select(x => x + "%"))}). " +
                "Lower density displays are captured enlarged.");
        }

        return monitors;
    }

    private static Point AppendCursor(StringBuilder report)
    {
        MacOSNative.GetCursorPosition(out double x, out double y);
        Point pixels = CaptureHelpers.GetCursorPosition();

        report.AppendLine("Cursor");
        Line(report, "Position (points)", $"{FormatNumber(x)}, {FormatNumber(y)}");
        Line(report, "Position (pixels)", $"{pixels.X}, {pixels.Y}");
        report.AppendLine();

        return pixels;
    }

    private static void AppendOverlayWindows(StringBuilder report, List<string> findings)
    {
        IReadOnlyList<WindowGeometryEntry> entries = WindowGeometryLog.Entries;
        if (entries.Count == 0)
        {
            return;
        }

        report.AppendLine("Recent capture windows");

        foreach (WindowGeometryEntry entry in entries.Reverse())
        {
            report.AppendLine($"  {entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {entry.Source}");
            Line(report, "  Expected", Format(entry.ExpectedBounds));
            Line(report, "  Actual window", Format(entry.ActualBounds));
            Line(report, "  Client origin", $"{entry.ClientOrigin.X}, {entry.ClientOrigin.Y}");
            Line(report, "  Avalonia render scaling", FormatNumber(entry.RenderScaling));
            Line(report, "  Client size (DIPs)", $"{FormatNumber(entry.ClientSize.Width)} x {FormatNumber(entry.ClientSize.Height)}");
            if (!entry.ImageSize.IsEmpty)
            {
                Line(report, "  Screenshot size", $"{entry.ImageSize.Width} x {entry.ImageSize.Height}");
            }

            foreach (WindowGeometryCheck check in entry.Checks)
            {
                bool mismatch = (check.CompareX || check.CompareY) && !check.Matches();
                Line(report, "  " + check.Name, $"expected {check.Expected.X}, {check.Expected.Y}; " +
                    $"actual {check.Actual.X}, {check.Actual.Y}{(mismatch ? "  MISMATCH" : "")}");

                if (mismatch)
                {
                    findings.Add($"{entry.Source}: {check.Name.ToLowerInvariant()} is at {check.Actual.X}, {check.Actual.Y} instead of " +
                        $"{check.Expected.X}, {check.Expected.Y}.");
                }
            }
        }

        report.AppendLine();
    }

    private static void Line(StringBuilder report, string label, string value)
    {
        report.Append("  ").Append((label + ":").PadRight(LabelWidth)).AppendLine(value);
    }

    private static Rectangle ToRectangle(PixelRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static string Format(Rectangle rectangle) =>
        $"X={rectangle.X} Y={rectangle.Y} W={rectangle.Width} H={rectangle.Height}";

    private static string FormatNumber(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

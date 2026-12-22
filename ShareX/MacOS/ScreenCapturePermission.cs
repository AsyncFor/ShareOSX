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

using Avalonia.Threading;
using ShareX.AvaloniaUI.MacOS;
using ShareX.Localization;
using System.Diagnostics;
using DialogResult = ShareX.AvaloniaUI.DialogResult;
using MessageBox = ShareX.AvaloniaUI.MessageBox;
using MessageBoxButtons = ShareX.AvaloniaUI.MessageBoxButtons;
using MessageBoxIcon = ShareX.AvaloniaUI.MessageBoxIcon;

namespace ShareX;

/// <summary>The gate for features that read the screen, which macOS allows only with the Screen Recording permission.</summary>
internal static class ScreenCapturePermission
{
    private const string SettingsUrl = "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture";

    private static bool isDialogOpen;

    /// <summary>
    /// Returns whether the screen may be captured. If not, macOS shows its own prompt for the first request
    /// and ShareX offers to open the System Settings pane.
    /// </summary>
    public static bool Check()
    {
        if (MacOSNative.HasCaptureAccess() || MacOSNative.RequestCaptureAccess()) return true;

        // Hotkeys keep working while the dialog is open; don't stack another one on it.
        if (!isDialogOpen)
        {
            isDialogOpen = true;
            // Posted so that callers, which can be inside the native hotkey callback, are not blocked by the dialog.
            Dispatcher.UIThread.Post(OfferSettings);
        }

        return false;
    }

    private static void OfferSettings()
    {
        try
        {
            if (MessageBox.Show(Strings.ScreenCapturePermission_Required, "ShareX", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                using Process? process = Process.Start("/usr/bin/open", [SettingsUrl]);
            }
        }
        finally
        {
            isDialogOpen = false;
        }
    }
}

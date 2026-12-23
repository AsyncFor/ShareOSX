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
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ShareX.Platform;

namespace ShareX.AvaloniaUI.Integration;

/// <summary>
/// Keeps ShareX in the Dock only while it has a window there, as the Windows task bar does. macOS otherwise shows the icon for as
/// long as the application runs, also when it was closed to the menu bar. Overlays, notifications and tool bars do not count:
/// they are the windows with ShowInTaskbar off.
/// </summary>
public static class DockIcon
{
    private static Func<bool>? _canHide;
    private static bool _visible = true;
    private static bool _queued;

    /// <param name="canHide">Whether ShareX can be reached without the Dock, that is, through its menu bar icon.</param>
    public static void Track(Func<bool> canHide)
    {
        if (_canHide == null)
        {
            Visual.IsVisibleProperty.Changed.AddClassHandler<Window>((_, _) => Refresh());
        }

        _canHide = canHide;
        Refresh();
    }

    public static void Refresh()
    {
        if (_canHide == null || _queued)
        {
            return;
        }

        // Once for several changes, so that replacing one window with another does not make the icon blink.
        _queued = true;
        Dispatcher.UIThread.Post(Update, DispatcherPriority.Background);
    }

    private static void Update()
    {
        _queued = false;

        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return;
        }

        bool visible = !_canHide!() || desktop.Windows.Any(window => window.IsVisible && window.ShowInTaskbar);

        if (visible == _visible || !PlatformServices.Current.Windows.SetDockIconVisible(visible))
        {
            return;
        }

        _visible = visible;

        // macOS shows the application's menu only once it is activated again after returning to the Dock.
        if (visible && desktop.Windows.Any(window => window.IsActive))
        {
            PlatformServices.Current.Windows.ActivateOwnApplication();
        }
    }
}

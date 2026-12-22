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
using System;

namespace ShareX
{
    public static class StartupManager
    {
        /// <summary>Login items need an .app bundle, so a bare executable cannot start at login.</summary>
        public static bool IsSupported => MacOSNative.GetLoginItemStatus() != MacOSLoginItemStatus.Unsupported;

        public static StartupState State
        {
            get
            {
                return MacOSNative.GetLoginItemStatus() switch
                {
                    MacOSLoginItemStatus.Enabled => StartupState.Enabled,
                    MacOSLoginItemStatus.RequiresApproval => StartupState.DisabledByUser,
                    _ => StartupState.Disabled
                };
            }
            set
            {
                if (value != StartupState.Enabled && value != StartupState.Disabled)
                {
                    throw new NotSupportedException();
                }

                bool enable = value == StartupState.Enabled;
                MacOSLoginItemStatus status = MacOSNative.GetLoginItemStatus();

                if (status == MacOSLoginItemStatus.Unsupported)
                {
                    if (enable)
                    {
                        throw new NotSupportedException("Starting at login requires ShareX to run from an application bundle.");
                    }

                    return;
                }

                bool registered = status == MacOSLoginItemStatus.Enabled || status == MacOSLoginItemStatus.RequiresApproval;
                string error = null;

                if (enable != registered)
                {
                    MacOSNative.TrySetLoginItem(enable, out error);
                    status = MacOSNative.GetLoginItemStatus();
                }

                if (enable && status == MacOSLoginItemStatus.RequiresApproval)
                {
                    // Only the user can allow it, so take them to the Login Items settings.
                    MacOSNative.OpenLoginItemSettings();
                }
                else if (!string.IsNullOrEmpty(error))
                {
                    throw new InvalidOperationException(error);
                }
            }
        }
    }
}

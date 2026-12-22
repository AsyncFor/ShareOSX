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

namespace ShareX.HelpersLib
{
    public enum TaskbarProgressBarStatus
    {
        NoProgress = 0,
        Indeterminate = 0x1,
        Normal = 0x2,
        Error = 0x4,
        Paused = 0x8
    }

    /// <summary>Shows progress as a badge on the Dock icon.</summary>
    public static class TaskbarManager
    {
        public static bool Enabled { get; set; }

        public static bool IsPlatformSupported => true;

        public static void SetProgressValue(int currentValue, int maximumValue = 100)
        {
            if (Enabled && maximumValue > 0)
            {
                int percentage = (int)(Math.Clamp(currentValue, 0, maximumValue) * 100L / maximumValue);
                MacOSNative.SetDockBadge($"{percentage}%");
            }
        }

        // A badge has no error or paused appearance, so only the states without a value change it.
        // Clearing ignores Enabled, so that turning the setting off during an upload cannot leave a badge behind.
        public static void SetProgressState(TaskbarProgressBarStatus state)
        {
            if (state is TaskbarProgressBarStatus.NoProgress or TaskbarProgressBarStatus.Indeterminate)
            {
                MacOSNative.SetDockBadge(null);
            }
        }
    }
}

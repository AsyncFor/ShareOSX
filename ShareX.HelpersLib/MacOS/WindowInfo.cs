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
using System;
using System.Diagnostics;
using System.Drawing;

namespace ShareX.HelpersLib;

/// <summary>
/// A window of any application. macOS has no public way to restyle, pin or fade another application's window,
/// so the Windows members for that do not exist here.
/// </summary>
public class WindowInfo(IntPtr handle)
{
    public IntPtr Handle { get; } = handle;

    public bool IsHandleCreated => Handle != IntPtr.Zero;

    public string Text => NativeMethods.GetWindowText(Handle);

    public string ClassName => NativeMethods.GetClassName(Handle);

    public Process Process => NativeMethods.GetProcessByWindowHandle(Handle);

    public string ProcessName
    {
        get
        {
            using Process process = Process;
            return process?.ProcessName;
        }
    }

    public string ProcessFilePath
    {
        get
        {
            using Process process = Process;
            return process?.MainModule?.FileName;
        }
    }

    public string ProcessFileName => FileHelpers.GetFileNameSafe(ProcessFilePath);

    public int ProcessId
    {
        get
        {
            NativeMethods.GetWindowThreadProcessId(Handle, out uint processId);
            return (int)processId;
        }
    }

    public Rectangle Rectangle => CaptureHelpers.GetWindowRectangle(Handle);

    public Rectangle ClientRectangle => NativeMethods.GetClientRect(Handle);

    public bool IsVisible => NativeMethods.IsWindowVisible(Handle);

    public bool IsActive => NativeMethods.IsActive(Handle);

    public void Activate()
    {
        if (IsHandleCreated) NativeMethods.SetForegroundWindow(Handle);
    }

    public override string ToString() => Text;
}

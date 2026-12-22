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
using Avalonia.Threading;
using ShareX.AvaloniaUI.MacOS;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace ShareX.HelpersLib;

/// <summary>macOS global hotkeys on Avalonia's UI thread. Only one host can be open.</summary>
public sealed unsafe class MacOSHotkeyHost : IHotkeyHost
{
    private static MacOSHotkeyHost current;

    private readonly Stopwatch repeatLimitTimer = Stopwatch.StartNew();
    private readonly Dictionary<ushort, (HotkeyInfo Info, nint Handle)> hotkeys = new();
    private ushort lastId;
    private bool closing;

    public event HotkeyEventHandler HotkeyPress;
    public event EventHandler Closed;
    // Window messages exist only on Windows.
    public event EventHandler<NativeWindowMessageEventArgs> NativeMessageReceived { add { } remove { } }

    public IntPtr Handle => IntPtr.Zero;
    public bool IsDisposed { get; private set; }
    public int HotkeyRepeatLimit { get; set; } = 1000;

    public void Initialize()
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (current == this) return;
        if (current != null) throw new InvalidOperationException("A hotkey host is already open.");
        if (!MacOSNative.StartHotkeys(&OnHotkey)) throw new InvalidOperationException("Unable to listen for global hotkeys.");
        current = this;
    }

    public void RegisterHotkey(HotkeyInfo hotkeyInfo)
    {
        Initialize();
        ObjectDisposedException.ThrowIf(closing, this);
        if (hotkeyInfo == null || hotkeyInfo.Status == HotkeyStatus.Registered) return;
        if (!hotkeyInfo.IsValidHotkey)
        {
            hotkeyInfo.Status = HotkeyStatus.NotConfigured;
            return;
        }
        do lastId++; while (lastId == 0 || hotkeys.ContainsKey(lastId));
        nint handle = MacOSKeyCodes.TryGetKeyCode(hotkeyInfo.KeyCode, out uint keyCode)
            ? MacOSNative.RegisterHotkey(lastId, keyCode, MacOSKeyCodes.GetCarbonModifiers(hotkeyInfo.ModifiersEnum)) : 0;
        if (handle == 0)
        {
            DebugHelper.WriteLine("Unable to register hotkey: " + hotkeyInfo);
            hotkeyInfo.ID = 0;
            hotkeyInfo.Status = HotkeyStatus.Failed;
            return;
        }
        hotkeyInfo.ID = lastId;
        hotkeyInfo.Status = HotkeyStatus.Registered;
        hotkeys.Add(lastId, (hotkeyInfo, handle));
    }

    public bool UnregisterHotkey(HotkeyInfo hotkeyInfo)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (hotkeyInfo == null) return false;
        if (hotkeys.Remove(hotkeyInfo.ID, out (HotkeyInfo Info, nint Handle) hotkey) && MacOSNative.UnregisterHotkey(hotkey.Handle))
        {
            hotkeyInfo.ID = 0;
            hotkeyInfo.Status = HotkeyStatus.NotConfigured;
            return true;
        }
        hotkeyInfo.Status = HotkeyStatus.Failed;
        return false;
    }

    [UnmanagedCallersOnly]
    private static void OnHotkey(uint id)
    {
        try { current?.OnHotkeyPressed((ushort)id); }
        catch (Exception exception)
        {
            // Never let a managed exception unwind through the native event handler.
            Dispatcher.UIThread.Post(ExceptionDispatchInfo.Capture(exception).Throw);
        }
    }

    private void OnHotkeyPressed(ushort id)
    {
        if (!hotkeys.TryGetValue(id, out (HotkeyInfo Info, nint Handle) hotkey)) return;
        if (HotkeyRepeatLimit > 0)
        {
            if (repeatLimitTimer.ElapsedMilliseconds < HotkeyRepeatLimit) return;
            repeatLimitTimer.Restart();
        }
        HotkeyPress?.Invoke(id, hotkey.Info.KeyCode, hotkey.Info.ModifiersEnum);
    }

    public void Close()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (IsDisposed || closing) return;
        closing = true;
        try { Closed?.Invoke(this, EventArgs.Empty); }
        finally
        {
            foreach ((HotkeyInfo info, nint handle) in hotkeys.Values.ToArray())
            {
                MacOSNative.UnregisterHotkey(handle);
                info.ID = 0;
                info.Status = HotkeyStatus.NotConfigured;
            }
            hotkeys.Clear();
            if (current == this) current = null;
            IsDisposed = true;
            closing = false;
        }
    }

    public void Dispose() => Close();
}

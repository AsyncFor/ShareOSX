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
using ShareX.AvaloniaUI.Integration;
using ShareX.AvaloniaUI.MacOS;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace ShareX.Tools;

// NSEvent monitors report on the main thread, which is the Avalonia UI thread.
internal sealed unsafe class MouseHighlighterMouseHook : IDisposable
{
    private readonly MouseHighlighterInputBuffer _input;
    private readonly Action<bool> _inputReceived;
    private readonly GCHandle _context;
    private readonly nint _monitor;
    private double _scale = DesktopCoordinates.Scale;
    private bool _disposed;

    public Exception? Failure { get; private set; }

    /// <param name="inputReceived">Called after input is published, with true when a button changed.</param>
    public MouseHighlighterMouseHook(MouseHighlighterInputBuffer input, Action<bool> inputReceived)
    {
        _input = input;
        _inputReceived = inputReceived;
        _context = GCHandle.Alloc(this);
        _monitor = MacOSNative.StartMouseMonitor(&OnMouseInput, GCHandle.ToIntPtr(_context));
        if (_monitor == 0)
        {
            _context.Free();
            throw new InvalidOperationException("Could not monitor mouse input.");
        }
    }

    public void UpdateScale() => _scale = DesktopCoordinates.Scale;

    [UnmanagedCallersOnly]
    private static void OnMouseInput(nint context, int button, byte pressed, double x, double y)
    {
        MouseHighlighterMouseHook hook = (MouseHighlighterMouseHook)GCHandle.FromIntPtr(context).Target!;
        try { hook.Publish(button, pressed != 0, x, y); }
        catch (Exception ex)
        {
            // Nothing may propagate into AppKit. The service reports the failure on its next tick.
            hook.Failure = ex;
            Dispatcher.UIThread.Post(() =>
            {
                if (!hook._disposed) hook._inputReceived(true);
            });
        }
    }

    private void Publish(int button, bool pressed, double x, double y)
    {
        Point point = new((int)Math.Floor(x * _scale), (int)Math.Floor(y * _scale));
        _input.SetPosition(point);
        bool changed = button >= 0;
        if (changed)
        {
            PublishButton((MouseHighlightButton)button, pressed, point);
        }
        else if (button == -1 && _input.PressedButtons is int held && held != 0)
        {
            // A plain move means that every button is up. Menus and window drags run their own
            // event loops, which can swallow a release.
            for (int i = 0; i <= (int)MouseHighlightButton.Middle; i++)
            {
                if ((held & (1 << i)) != 0) PublishButton((MouseHighlightButton)i, false, point);
            }
            changed = true;
        }
        _inputReceived(changed);
    }

    private void PublishButton(MouseHighlightButton button, bool pressed, Point point) =>
        _input.PublishButton(new MouseHighlighterButtonEvent(button, pressed, point, Stopwatch.GetTimestamp()));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MacOSNative.StopMouseMonitor(_monitor);
        _context.Free();
    }
}

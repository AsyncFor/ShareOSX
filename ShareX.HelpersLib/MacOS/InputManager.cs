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
using ShareX.AvaloniaUI.MacOS;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace ShareX.HelpersLib;

/// <summary>Queues mouse and keyboard input for other applications. Sending it needs Accessibility permission.</summary>
public class InputManager
{
    private const int WheelDelta = 120;

    private readonly List<Action> inputs = [];

    public bool AutoClearAfterSend { get; set; }

    /// <summary>Returns false, after macOS has asked the user, when the permission is missing.</summary>
    public bool SendInputs()
    {
        bool allowed = MacOSNative.HasAccessibilityAccess(prompt: true);
        if (allowed)
        {
            foreach (Action input in inputs) input();
        }
        if (AutoClearAfterSend) ClearInputs();
        return allowed;
    }

    public void ClearInputs() => inputs.Clear();

    private void AddKeyInput(VirtualKeyCode keyCode, bool isKeyUp)
    {
        if (!MacOSKeyCodes.TryGetInputKeyCode((InputKey)keyCode, out uint macKeyCode))
            throw new PlatformNotSupportedException($"The {keyCode} key does not exist on macOS.");
        inputs.Add(() => MacOSNative.SendKey((ushort)macKeyCode, isKeyUp));
    }

    public void AddKeyDown(VirtualKeyCode keyCode) => AddKeyInput(keyCode, false);

    public void AddKeyUp(VirtualKeyCode keyCode) => AddKeyInput(keyCode, true);

    public void AddKeyPress(VirtualKeyCode keyCode)
    {
        AddKeyDown(keyCode);
        AddKeyUp(keyCode);
    }

    public void AddKeyPressModifiers(VirtualKeyCode keyCode, params VirtualKeyCode[] modifiers)
    {
        foreach (VirtualKeyCode modifier in modifiers) AddKeyDown(modifier);
        AddKeyPress(keyCode);
        foreach (VirtualKeyCode modifier in modifiers) AddKeyUp(modifier);
    }

    public void AddKeyPressText(string text)
    {
        foreach (char character in text)
        {
            inputs.Add(() => MacOSNative.SendCharacter(character, false));
            inputs.Add(() => MacOSNative.SendCharacter(character, true));
        }
    }

    private void AddMouseInput(InputMouseButton button, bool isMouseUp)
    {
        int number = button switch
        {
            InputMouseButton.Left => 0,
            InputMouseButton.Right => 1,
            InputMouseButton.Middle => 2,
            InputMouseButton.XButton1 => 3,
            InputMouseButton.XButton2 => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        };
        inputs.Add(() => MacOSNative.SendMouseButton(number, isMouseUp));
    }

    public void AddMouseDown(InputMouseButton button = InputMouseButton.Left) => AddMouseInput(button, false);

    public void AddMouseUp(InputMouseButton button = InputMouseButton.Left) => AddMouseInput(button, true);

    public void AddMouseClick(InputMouseButton button = InputMouseButton.Left)
    {
        AddMouseDown(button);
        AddMouseUp(button);
    }

    public void AddMouseClick(int x, int y, InputMouseButton button = InputMouseButton.Left)
    {
        AddMouseMove(x, y);
        AddMouseClick(button);
    }

    public void AddMouseClick(Point position, InputMouseButton button = InputMouseButton.Left) => AddMouseClick(position.X, position.Y, button);

    public void AddMouseMove(int x, int y)
    {
        double scale = DesktopCoordinates.Scale;
        inputs.Add(() => MacOSNative.SendMouseMove(x / scale, y / scale));
    }

    public void AddMouseMove(Point position) => AddMouseMove(position.X, position.Y);

    /// <summary>One Windows wheel notch scrolls three lines by default.</summary>
    public void AddMouseWheel(int delta) => inputs.Add(() => MacOSNative.SendMouseWheel(delta * 3 / WheelDelta));
}

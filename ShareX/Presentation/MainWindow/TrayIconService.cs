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

using ShareX.AvaloniaUI.Integration;
using ShareX.HelpersLib;
using System;
using System.IO;

namespace ShareX;

internal interface ITrayIconService : IDisposable
{
    event Action? RightButtonDown;
    event Action? RightButtonUp;

    bool Visible { get; set; }
    string ToolTipText { get; set; }

    void SetIcon(byte[] iconBytes);
}

/// <summary>
/// Tray icon. Windows has separate mouse actions and ShareX's own menu; on macOS a click on the menu bar icon
/// opens the native menu.
/// </summary>
internal sealed class DesktopTrayIconService : ITrayIconService
{
#if WINDOWS
    private readonly WindowsTrayIcon _windowsIcon;
    private readonly Avalonia.Threading.DispatcherTimer _singleClickTimer;
    private int _leftClickCount;
    private bool _disposed;
    public event Action? RightButtonDown;
    public event Action? RightButtonUp;

    public bool Visible
    {
        get => _windowsIcon.Visible;
        set => _windowsIcon.Visible = value;
    }
    public string ToolTipText
    {
        get => _windowsIcon.ToolTipText;
        set => _windowsIcon.ToolTipText = value;
    }

    public DesktopTrayIconService(IHotkeyHost host, byte[] icon, string text, bool visible)
    {
        _singleClickTimer = new Avalonia.Threading.DispatcherTimer { Interval = WindowsTrayIcon.DoubleClickTime };
        _singleClickTimer.Tick += OnSingleClickTimerTick;
        _windowsIcon = new WindowsTrayIcon(host);
        _windowsIcon.MouseDown += OnMouseDown;
        _windowsIcon.MouseUp += OnMouseUp;
        ToolTipText = text;
        SetIcon(icon);
        Visible = visible;
    }

    public void SetIcon(byte[] bytes) => _windowsIcon.SetIcon(bytes);

    private void OnMouseDown(InputMouseButton button)
    {
        if (button == InputMouseButton.Right) RightButtonDown?.Invoke();
    }

    private async void OnMouseUp(InputMouseButton button)
    {
        switch (button)
        {
            case InputMouseButton.Left:
                if (ApplicationState.Settings.TrayLeftDoubleClickAction == HotkeyType.None)
                {
                    await TaskHelpers.ExecuteJob(ApplicationState.Settings.TrayLeftClickAction);
                }
                else
                {
                    _leftClickCount++;

                    if (_leftClickCount == 1)
                    {
                        _singleClickTimer.Start();
                    }
                    else
                    {
                        _leftClickCount = 0;
                        _singleClickTimer.Stop();
                        await TaskHelpers.ExecuteJob(ApplicationState.Settings.TrayLeftDoubleClickAction);
                    }
                }
                break;
            case InputMouseButton.Middle:
                await TaskHelpers.ExecuteJob(ApplicationState.Settings.TrayMiddleClickAction);
                break;
            case InputMouseButton.Right:
                RightButtonUp?.Invoke();
                break;
        }
    }

    private async void OnSingleClickTimerTick(object? sender, EventArgs e)
    {
        _singleClickTimer.Stop();

        if (_leftClickCount == 1)
        {
            _leftClickCount = 0;
            await TaskHelpers.ExecuteJob(ApplicationState.Settings.TrayLeftClickAction);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _singleClickTimer.Stop();
        _singleClickTimer.Tick -= OnSingleClickTimerTick;
        _windowsIcon.MouseDown -= OnMouseDown;
        _windowsIcon.MouseUp -= OnMouseUp;
        _windowsIcon.Dispose();
    }
#else
    private readonly Avalonia.Controls.TrayIcon _avaloniaIcon;
    private readonly IDisposable _avaloniaIconRegistration;
    private bool _disposed;

    // Every click on the menu bar icon opens the menu, so there are no separate mouse actions to report.
    public event Action? RightButtonDown { add { } remove { } }
    public event Action? RightButtonUp { add { } remove { } }

    public bool Visible
    {
        get => _avaloniaIcon.IsVisible;
        set => _avaloniaIcon.IsVisible = value;
    }
    public string ToolTipText
    {
        get => _avaloniaIcon.ToolTipText ?? string.Empty;
        set => _avaloniaIcon.ToolTipText = value;
    }

    public DesktopTrayIconService(IHotkeyHost host, byte[] icon, string text, bool visible)
    {
        Avalonia.Controls.NativeMenu menu = new();
        // NeedsUpdate is the only menu event whose item changes are applied before the menu is shown.
        menu.NeedsUpdate += (_, _) => BuildNativeMenu(menu, new MainMenuBuilder(true).BuildTrayMenu());
        _avaloniaIcon = new Avalonia.Controls.TrayIcon { Menu = menu, IsVisible = false };
        ToolTipText = text;
        SetIcon(icon);
        _avaloniaIconRegistration = DesktopServices.RegisterTrayIcon(_avaloniaIcon);
        Visible = visible;
    }

    public void SetIcon(byte[] bytes)
    {
        using MemoryStream stream = new(bytes, writable: false);
        _avaloniaIcon.Icon = new Avalonia.Controls.WindowIcon(stream);
    }

    private static void BuildNativeMenu(Avalonia.Controls.NativeMenu menu, System.Collections.Generic.IReadOnlyList<MainMenuEntry> entries)
    {
        menu.Items.Clear();
        foreach (MainMenuEntry entry in entries)
        {
            if (!entry.IsVisible) continue;
            if (entry.IsSeparator) { menu.Items.Add(new Avalonia.Controls.NativeMenuItemSeparator()); continue; }
            Avalonia.Controls.NativeMenuItem item = new(entry.Header)
            {
                IsEnabled = entry.IsEnabled,
                // Without a toggle type the check mark is not drawn.
                ToggleType = entry.ToggleType switch
                {
                    MainMenuToggleType.CheckBox => Avalonia.Controls.MenuItemToggleType.CheckBox,
                    MainMenuToggleType.Radio => Avalonia.Controls.MenuItemToggleType.Radio,
                    _ => Avalonia.Controls.MenuItemToggleType.None
                },
                IsChecked = entry.IsChecked
            };
            if (entry.BitmapIcon != null)
            {
                using MemoryStream stream = new(entry.BitmapIcon, writable: false);
                item.Icon = new Avalonia.Media.Imaging.Bitmap(stream);
            }
            if (entry.CreateChildren != null)
            {
                Avalonia.Controls.NativeMenu submenu = new();
                submenu.NeedsUpdate += (_, _) => BuildNativeMenu(submenu, entry.CreateChildren());
                item.Menu = submenu;
            }
            else if (entry.CreateCategories != null)
            {
                Avalonia.Controls.NativeMenu submenu = new();
                submenu.NeedsUpdate += (_, _) =>
                {
                    submenu.Items.Clear();
                    foreach (MainMenuCategory category in entry.CreateCategories())
                    {
                        Avalonia.Controls.NativeMenuItem categoryItem = new(category.Header) { Menu = new Avalonia.Controls.NativeMenu() };
                        BuildNativeMenu(categoryItem.Menu, category.Entries);
                        submenu.Items.Add(categoryItem);
                    }
                };
                item.Menu = submenu;
            }
            else
            {
                item.Click += async (_, _) =>
                {
                    if (entry.ExecuteAsync != null) await entry.ExecuteAsync();
                    // Like the Windows tray menu, keep the settings that the menu changed.
                    if (!ApplicationLifecycle.IsClosing) SettingManager.SaveAllSettingsAsync();
                };
            }
            menu.Items.Add(item);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _avaloniaIconRegistration.Dispose();
    }
#endif
}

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
using System;

namespace ShareX;

public static class TaskSettingsIntegration
{
    private static TaskSettingsWindow? _defaultWindow;
    private static TaskSettingsWindow? _hotkeyWindow;

    internal static void ShowDefault(string? pageId = null) =>
        Show(ApplicationState.DefaultTaskSettings, true, () =>
        {
            if (!ApplicationLifecycle.IsClosing)
            {
                MainWindowIntegration.RefreshMenus();
                SettingManager.SaveApplicationConfigAsync();
            }
        }, pageId);

    public static void Show(TaskSettings settings, bool isDefault, Action? closed = null, string? pageId = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            // Gallery shortcuts must never edit an open hotkey's private settings.
            TaskSettingsWindow? window = isDefault ? _defaultWindow : _hotkeyWindow;
            if (window != null)
            {
                if (pageId != null) window.NavigateToPage(pageId);
                if (window.WindowState == Avalonia.Controls.WindowState.Minimized)
                    window.WindowState = Avalonia.Controls.WindowState.Normal;
                window.Activate();
                return;
            }

            if (!isDefault)
            {
                settings.SetDefaultSettings();
            }

            window = new TaskSettingsWindow(settings, isDefault);
            if (pageId != null) window.NavigateToPage(pageId);
            if (isDefault) _defaultWindow = window;
            else _hotkeyWindow = window;
            window.Closed += (_, _) =>
            {
                if (isDefault) _defaultWindow = null;
                else _hotkeyWindow = null;
                closed?.Invoke();
            };
            window.Show();
        });
    }
}

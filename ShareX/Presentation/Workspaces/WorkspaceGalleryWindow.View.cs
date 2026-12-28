// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using Avalonia.Controls;
using Avalonia.Input;
using ShareX.Icons;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShareX;

public enum WorkspaceMediaOrder { Newest, Oldest, FileName }

public partial class WorkspaceGalleryWindow
{
    private readonly MenuItem _stayOnTop = new() { Header = "Siempre visible", ToggleType = MenuItemToggleType.CheckBox };
    private int ZoomLevel => Math.Clamp(ApplicationState.Settings.WorkspaceGalleryZoom, -1, 2);
    private int ThumbnailWidth => 198 + ZoomLevel * 50;
    private int ColumnsForWidth() => Math.Max(1, (int)((MediaRows.Bounds.Width - 20) / (ThumbnailWidth + 22)));

    private void AddViewSettings(MenuFlyout menu)
    {
        _stayOnTop.IsChecked = Topmost;
        _stayOnTop.InputGesture = new KeyGesture(Key.F8);
        _stayOnTop.Click += (_, _) => SetAlwaysOnTop(_stayOnTop.IsChecked);
        menu.Items.Add(_stayOnTop);
        MenuItem zoom = new() { Header = "Miniaturas", Icon = MainWindow.CreateAccentMenuIcon(AppIcons.ZoomIn, 16) };
        zoom.Items.Add(MenuAction("Más grandes   Ctrl +", AppIcons.Plus, () => SetZoom(ZoomLevel + 1)));
        zoom.Items.Add(MenuAction("Más pequeñas   Ctrl −", AppIcons.Minus, () => SetZoom(ZoomLevel - 1)));
        zoom.Items.Add(MenuAction("Tamaño original   Ctrl 0", AppIcons.Images, () => SetZoom(0)));
        menu.Items.Add(zoom);

        MenuItem order = new() { Header = "Ordenar por" };
        void AddOrder(WorkspaceMediaOrder value, string title)
        {
            MenuItem option = new()
            {
                Header = title, ToggleType = MenuItemToggleType.Radio,
                IsChecked = ApplicationState.Settings.WorkspaceGalleryOrder == value
            };
            option.Click += (_, _) =>
            {
                ApplicationState.Settings.WorkspaceGalleryOrder = value;
                SettingManager.SaveApplicationConfigAsync();
                RenderFiles();
            };
            order.Items.Add(option);
        }
        AddOrder(WorkspaceMediaOrder.Newest, "Más recientes primero");
        AddOrder(WorkspaceMediaOrder.Oldest, "Más antiguos primero");
        AddOrder(WorkspaceMediaOrder.FileName, "Nombre de archivo");
        menu.Items.Add(order);
        menu.Items.Add(new Separator());
    }

    private IEnumerable<FileInfo> OrderedFiles() => ApplicationState.Settings.WorkspaceGalleryOrder switch
    {
        WorkspaceMediaOrder.Oldest => _files.Reverse(),
        WorkspaceMediaOrder.FileName => _files.OrderBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase),
        _ => _files
    };

    private void SetAlwaysOnTop(bool enabled)
    {
        Topmost = _stayOnTop.IsChecked = ApplicationState.Settings.WorkspaceGalleryTopmost = enabled;
        SettingManager.SaveApplicationConfigAsync();
    }

    private void SetZoom(int level)
    {
        level = Math.Clamp(level, -1, 2);
        if (ZoomLevel == level) return;
        int first = Math.Max(0, MediaRows.GetRealizedContainers()
            .Select(MediaRows.IndexFromContainer).DefaultIfEmpty(0).Min()) * _columns;
        ApplicationState.Settings.WorkspaceGalleryZoom = level;
        SettingManager.SaveApplicationConfigAsync();
        _columns = ColumnsForWidth();
        RenderFiles();
        if (first < _entries.Count) MediaRows.ScrollIntoView(first / _columns);
    }

    private void OnGalleryWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != CommandKey || IsDraggingMedia || PromptOverlay.IsVisible || e.Delta.Y == 0) return;
        e.Handled = true;
        SetZoom(ZoomLevel + Math.Sign(e.Delta.Y));
    }

    private bool HandleViewShortcut(KeyEventArgs e)
    {
        if (e.Key == Key.F8 && e.KeyModifiers == KeyModifiers.None) SetAlwaysOnTop(!Topmost);
        else if (e.Key == Key.F && e.KeyModifiers == CommandKey)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (SearchBox.IsKeyboardFocusWithin) return false;
        else if (e.Key == Key.C && e.KeyModifiers == (CommandKey | KeyModifiers.Shift)) CopyPaths();
        else if (e.KeyModifiers == CommandKey)
        {
            switch (e.Key)
            {
                case Key.Add or Key.OemPlus: SetZoom(ZoomLevel + 1); break;
                case Key.Subtract or Key.OemMinus: SetZoom(ZoomLevel - 1); break;
                case Key.D0 or Key.NumPad0: SetZoom(0); break;
                default: return false;
            }
        }
        else return false;
        return true;
    }
}

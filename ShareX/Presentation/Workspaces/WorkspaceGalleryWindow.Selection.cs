// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShareX.HistoryLib;
using ShareX.HelpersLib;
using ShareX.Icons;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace ShareX;

public partial class WorkspaceGalleryWindow
{
    private sealed record TilePress(PointerPressedEventArgs Trigger, ImageHistoryEntry Entry, Point Start)
    {
        public IPointer Pointer => Trigger.Pointer;
        public KeyModifiers Modifiers => Trigger.KeyModifiers;
    }

    private ImageHistoryEntry? _selectionAnchor;
    private int _selectionCount;
    private TilePress? _press;
    private ImageHistoryEntry? _pendingOpen;
    private string[]? _dragPaths;
    private ListBoxItem? _dropRow;
    private readonly DispatcherTimer _dragScroll = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private Point _overPlaces;
    private bool _dragCopy;
    private bool _exporting;
    private bool IsDraggingMedia => _dragPaths != null || _marquee != null || _exporting;

    private static KeyModifiers CommandKey => Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;
    private string CopyCaption => _selectionCount > 1 ? $"Copiar ({_selectionCount})" : "Copiar archivo";
    private string[] SelectedPaths() => _entries.Where(x => x.IsSelected).Select(x => x.Item.FilePath).ToArray();

    private void InitializeMediaSelection()
    {
        // Watch the button gesture before it is handled, but let ordinary clicks retain keyboard and accessibility support.
        MediaRows.AddHandler(PointerPressedEvent, OnTilePress, RoutingStrategies.Tunnel);
        MediaRows.AddHandler(PointerMovedEvent, OnTileMove, RoutingStrategies.Tunnel);
        MediaRows.AddHandler(PointerReleasedEvent, OnTileRelease, RoutingStrategies.Tunnel);
        MediaRows.PointerCaptureLost += (_, e) =>
        {
            if (e.Source == MediaRows && IsDraggingMedia) CancelMediaDrag();
        };
        _dragScroll.Tick += (_, _) => ScrollPlaces();
        _marqueeScroll.Tick += (_, _) => ScrollMarquee();
        KeyDown += OnDragModifier;
        KeyUp += OnDragModifier;
        Deactivated += (_, _) => CancelMediaDrag();
    }

    private void SelectMedia(ImageHistoryEntry? entry, KeyModifiers modifiers = KeyModifiers.None)
    {
        bool toggle = modifiers.HasFlag(CommandKey);
        if (entry != null && modifiers.HasFlag(KeyModifiers.Shift) && _selectionAnchor != null)
        {
            int anchor = _entries.IndexOf(_selectionAnchor);
            int target = _entries.IndexOf(entry);
            if (anchor < 0 || target < 0) return;
            int start = Math.Min(anchor, target), end = Math.Max(anchor, target);
            for (int i = 0; i < _entries.Count; i++)
                _entries[i].IsSelected = (i >= start && i <= end) || (toggle && _entries[i].IsSelected);
        }
        else
        {
            if (toggle && entry != null) entry.IsSelected = !entry.IsSelected;
            else
            {
                foreach (var candidate in _entries) candidate.IsSelected = candidate == entry;
            }
            _selectionAnchor = entry;
        }
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        _selectionCount = _entries.Count(entry => entry.IsSelected);
        if (_selectionCount == 0) _selectionAnchor = null;
        CountLabel.IsVisible = _selectionCount == 0;
        CopyButton.IsVisible = _selectionCount != 0;
        UpdateEditButton();
        ResetCopyLabel();
    }

    private void OnSelectMedia(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ImageHistoryEntry entry } || IsDraggingMedia) return;
        var modifiers = _press?.Entry == entry ? _press.Modifiers : KeyModifiers.None;
        bool open = _pendingOpen == entry && modifiers == KeyModifiers.None;
        _pendingOpen = null;
        _press = null;
        SelectMedia(entry, modifiers);
        if (open) OpenMedia(entry);
    }

    private void OnTilePress(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(MediaRows).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Visual source || IsDraggingMedia) return;
        _pendingOpen = null;
        _press = null;
        // A gap can inherit the same data context as the card inside its presenter.
        if (source.FindAncestorOfType<Button>(includeSelf: true) is { } button)
        {
            if (button.Classes.Contains("tile") && button.DataContext is ImageHistoryEntry entry)
                _press = new TilePress(e, entry, e.GetPosition(this));
            return;
        }
        StartMarquee(source, e);
    }

    private async void OnTileMove(object? sender, PointerEventArgs e)
    {
        if (_marquee is { } box && box.Pointer == e.Pointer)
        {
            e.Handled = true;
            MoveMarquee(box, e);
            return;
        }
        if (_press is not { } press || press.Pointer != e.Pointer || _importing || _exporting || PromptOverlay.IsVisible ||
            !e.GetCurrentPoint(MediaRows).Properties.IsLeftButtonPressed) return;
        if (_dragPaths == null)
        {
            Vector delta = e.GetPosition(this) - press.Start;
            if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
            // Pressing a selected tile keeps the whole group until we know whether this is a click or a drag.
            if (!press.Entry.IsSelected) SelectMedia(press.Entry, press.Modifiers);
            _pendingOpen = null;
            _dragPaths = SelectedPaths();
            e.Pointer.Capture(MediaRows);
        }

        e.Handled = true;
        if (!new Rect(ClientSize).Contains(e.GetPosition(this)))
        {
            await DragFilesOutsideAsync(press, _dragPaths);
            return;
        }
        _overPlaces = e.GetPosition(Places);
        _dragCopy = e.KeyModifiers.HasFlag(CommandKey);
        if (new Rect(Places.Bounds.Size).Contains(_overPlaces) &&
            (_overPlaces.Y < 12 || _overPlaces.Y > Places.Bounds.Height - 12))
            _dragScroll.Start();
        else _dragScroll.Stop();
        UpdateDragPreview();
    }

    private async Task DragFilesOutsideAsync(TilePress press, string[] paths)
    {
        // Native drag releases pointer capture. Keep self-drops blocked until the OS completes the transfer.
        _exporting = true;
        List<IStorageFile> files = [];
        try
        {
            using DataTransfer data = new();
            foreach (string path in paths)
            {
                var file = await StorageProvider.TryGetFileFromPathAsync(path);
                if (file != null) files.Add(file);
                if (_closed || _press != press || _dragPaths != paths) return;
                if (file == null)
                {
                    ShowNotice("Algún archivo ya no está disponible. Pulsa F5 para actualizar la galería.");
                    return;
                }
                data.Add(DataTransferItem.CreateFile(file));
            }
            CancelMediaDrag();
            if (files.Count > 0) await DragDrop.DoDragDropAsync(press.Trigger, data, DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            if (!_closed) ShowNotice("No se pudieron arrastrar los archivos. Prueba a copiarlos con Ctrl+C.");
        }
        finally
        {
            CancelMediaDrag();
            _exporting = false;
            foreach (var file in files) file.Dispose();
        }
    }

    private void ScrollPlaces()
    {
        if (Places.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } viewer) return;
        if (_overPlaces.Y < 12) viewer.LineUp();
        else viewer.LineDown();
        Dispatcher.UIThread.Post(UpdateDragPreview, DispatcherPriority.Loaded);
    }

    private void OnDragModifier(object? sender, KeyEventArgs e)
    {
        if (_marquee is { } box && MarqueeOutline.IsVisible && box.Modifiers != e.KeyModifiers)
        {
            box.Modifiers = e.KeyModifiers;
            UpdateMarquee(box);
        }
        if (_dragPaths == null || e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LWin or Key.RWin)) return;
        _dragCopy = e.KeyModifiers.HasFlag(CommandKey);
        UpdateDragPreview();
    }

    private void UpdateDragPreview()
    {
        if (_dragPaths == null) return;
        ListBoxItem? row = WorkspaceUnderPointer(_overPlaces);
        HighlightDropRow(row);
        string count = _dragPaths.Length == 1 ? "1 archivo" : $"{_dragPaths.Length} archivos";
        DropLabel.Text = row?.DataContext is WorkspaceChoice place
            ? $"{(_dragCopy ? "Copiar" : "Mover")} {count} a «{place.Name}»"
            : $"Arrastra {count} a un espacio de trabajo";
        DropFolder.Text = "Ctrl para copiar · Esc para cancelar";
        DropOverlay.IsVisible = true;
    }

    private ListBoxItem? WorkspaceUnderPointer(Point point)
    {
        if (!new Rect(Places.Bounds.Size).Contains(point)) return null;
        var row = (Places.InputHitTest(point) as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        return row?.DataContext is WorkspaceChoice { All: false } ? row : null;
    }

    private void HighlightDropRow(ListBoxItem? row)
    {
        if (_dropRow == row) return;
        _dropRow?.Classes.Remove("drop-target");
        _dropRow = row;
        _dropRow?.Classes.Add("drop-target");
    }

    private void CancelMediaDrag()
    {
        EndMarquee(cancel: true);
        var pointer = _press?.Pointer;
        _press = null;
        _pendingOpen = null;
        if (_dragPaths == null) return;
        _dragPaths = null;
        _dragScroll.Stop();
        HighlightDropRow(null);
        DropOverlay.IsVisible = false;
        if (pointer?.Captured == MediaRows) pointer.Capture(null);
    }

    private async void OnTileRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (_marquee is { } box && box.Pointer == e.Pointer && e.InitialPressMouseButton == MouseButton.Left)
        {
            e.Handled = true;
            MoveMarquee(box, e);
            EndMarquee(cancel: false);
            return;
        }
        if (_dragPaths is not { } paths || _press?.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        e.Handled = true;
        var place = WorkspaceUnderPointer(e.GetPosition(Places))?.DataContext as WorkspaceChoice;
        var mode = e.KeyModifiers.HasFlag(CommandKey) ? WorkspaceTransfer.Copy : WorkspaceTransfer.Move;
        CancelMediaDrag();
        if (!_exporting && place != null) await TransferMediaAsync(paths, DropTarget(place), mode);
    }

    private void AddTransferMenus(ContextMenu menu)
    {
        string[] paths = SelectedPaths();
        MenuItem move = new() { Header = "Mover a", Icon = MainWindow.CreateAccentMenuIcon(AppIcons.Folder, 16) };
        MenuItem copy = new() { Header = "Copiar a", Icon = MainWindow.CreateAccentMenuIcon(AppIcons.Copy, 16) };
        foreach (var place in Places.Items.OfType<WorkspaceChoice>().Where(x => !x.All))
        {
            if (!_all && place.Active) continue;
            var target = DropTarget(place);
            move.Items.Add(MenuAction(place.Name, place.Icon, async () => await TransferMediaAsync(paths, target, WorkspaceTransfer.Move)));
            copy.Items.Add(MenuAction(place.Name, place.Icon, async () => await TransferMediaAsync(paths, target, WorkspaceTransfer.Copy)));
        }
        if (move.Items.Count == 0) return;
        move.IsEnabled = copy.IsEnabled = !_importing;
        menu.Items.Add(move);
        menu.Items.Add(copy);
    }
}

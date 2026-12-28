// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShareX.HistoryLib;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShareX;

public partial class WorkspaceGalleryWindow
{
    private sealed class Marquee(IPointer pointer, ScrollContentPresenter viewport, ScrollViewer viewer, Point start)
    {
        public IPointer Pointer { get; } = pointer;
        public ScrollContentPresenter Viewport { get; } = viewport;
        public ScrollViewer Viewer { get; } = viewer;
        public Point Start { get; } = start + viewer.Offset;
        public Point Current { get; set; } = start;
        public KeyModifiers Modifiers { get; set; }
        public ImageHistoryEntry? Anchor { get; init; }
        public required HashSet<ImageHistoryEntry> Original { get; init; }
        public Dictionary<ImageHistoryEntry, Rect> Bounds { get; } = [];
    }

    private Marquee? _marquee;
    private readonly DispatcherTimer _marqueeScroll = new() { Interval = TimeSpan.FromMilliseconds(30) };

    private void StartMarquee(Visual source, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse || _entries.Count == 0 || PromptOverlay.IsVisible ||
            source.FindAncestorOfType<ScrollBar>(includeSelf: true) != null ||
            source.FindAncestorOfType<ScrollContentPresenter>(includeSelf: true) is not { } viewport ||
            viewport.FindAncestorOfType<ScrollViewer>() is not { } viewer) return;

        e.Handled = true;
        MediaRows.Focus(NavigationMethod.Pointer);
        _marquee = new(e.Pointer, viewport, viewer, e.GetPosition(viewport))
        {
            Original = _entries.Where(entry => entry.IsSelected).ToHashSet(),
            Anchor = _selectionAnchor,
            Modifiers = e.KeyModifiers
        };
        UpdateDragToolTips();
        viewer.ScrollChanged += OnMarqueeScroll;
        e.Pointer.Capture(MediaRows);
    }

    private void MoveMarquee(Marquee box, PointerEventArgs e)
    {
        box.Current = e.GetPosition(box.Viewport);
        box.Modifiers = e.KeyModifiers;
        Vector delta = box.Current + box.Viewer.Offset - box.Start;
        if (!MarqueeOutline.IsVisible && Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;

        UpdateMarquee(box);
        _marqueeScroll.IsEnabled = ScrollStep(box) != 0;
    }

    private static double ScrollStep(Marquee box)
    {
        const double edge = 24;
        double y = box.Current.Y;
        double bottom = box.Viewport.Bounds.Height - edge;
        return Math.Clamp(y < edge ? y - edge : y > bottom ? y - bottom : 0, -32, 32);
    }

    private void ScrollMarquee()
    {
        if (_marquee is not { } box) return;
        var old = box.Viewer.Offset;
        box.Viewer.Offset = old + new Vector(0, ScrollStep(box));
        if (box.Viewer.Offset == old) _marqueeScroll.Stop();
    }

    private void OnMarqueeScroll(object? sender, ScrollChangedEventArgs e)
    {
        if (_marquee is { } box && MarqueeOutline.IsVisible) UpdateMarquee(box);
    }

    private void UpdateMarquee(Marquee box)
    {
        if (box.Viewport.TranslatePoint(default, MarqueeLayer) is not { } origin) return;
        var size = box.Viewport.Bounds.Size;
        var offset = box.Viewer.Offset;
        var end = new Point(Math.Clamp(box.Current.X, 0, size.Width), Math.Clamp(box.Current.Y, 0, size.Height)) + offset;
        var area = new Rect(Math.Min(box.Start.X, end.X), Math.Min(box.Start.Y, end.Y),
            Math.Max(1, Math.Abs(end.X - box.Start.X)), Math.Max(1, Math.Abs(end.Y - box.Start.Y)));
        var shown = new Rect(area.Position - offset, area.Size).Intersect(new Rect(size));
        Canvas.SetLeft(MarqueeOutline, origin.X + shown.X);
        Canvas.SetTop(MarqueeOutline, origin.Y + shown.Y);
        MarqueeOutline.Width = shown.Width;
        MarqueeOutline.Height = shown.Height;
        MarqueeOutline.IsVisible = true;

        // Keep measured positions in content coordinates. Virtualized buttons are reused as we scroll.
        foreach (var (tile, entry) in _visibleTiles)
        {
            if (tile.IsEffectivelyVisible && tile.TranslatePoint(default, box.Viewport) is { } point)
                box.Bounds[entry] = new Rect(point + offset, tile.Bounds.Size);
        }

        bool add = box.Modifiers.HasFlag(KeyModifiers.Shift);
        bool toggle = box.Modifiers.HasFlag(CommandKey);
        bool changed = false;
        foreach (var entry in _entries)
        {
            bool hit = box.Bounds.TryGetValue(entry, out var bounds) && bounds.Intersects(area);
            bool initial = box.Original.Contains(entry);
            bool selected = add ? initial || hit : toggle ? initial ^ hit : hit;
            if (entry.IsSelected == selected) continue;
            entry.IsSelected = selected;
            changed = true;
        }
        if (changed) UpdateSelection();
    }

    private void EndMarquee(bool cancel)
    {
        if (_marquee is not { } box) return;
        _marquee = null;
        UpdateDragToolTips();
        _marqueeScroll.Stop();
        box.Viewer.ScrollChanged -= OnMarqueeScroll;
        if (cancel)
        {
            foreach (var entry in _entries) entry.IsSelected = box.Original.Contains(entry);
            _selectionAnchor = box.Anchor;
            UpdateSelection();
        }
        else if (MarqueeOutline.IsVisible) _selectionAnchor = _entries.FirstOrDefault(entry => entry.IsSelected);
        else if (box.Modifiers == KeyModifiers.None) SelectMedia(null);
        MarqueeOutline.IsVisible = false;
        if (box.Pointer.Captured == MediaRows) box.Pointer.Capture(null);
    }
}

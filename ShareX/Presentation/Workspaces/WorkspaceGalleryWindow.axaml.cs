// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShareX.AvaloniaUI.Theming;
using ShareX.HelpersLib;
using ShareX.HistoryLib;
using ShareX.Icons;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ShareX;

public sealed record WorkspaceChoice(string Name, string? Folder, string Hint, bool Active, bool All = false)
{
    public string Icon => All ? AppIcons.Images : Folder == null ? AppIcons.ScreenshotsFolder : AppIcons.Folder;
}

public partial class WorkspaceGalleryWindow : Window
{
    private static WorkspaceGalleryWindow? _instance;
    private readonly ImageHistoryThumbnailLoader _loader = new();
    private readonly Dictionary<Control, ImageHistoryEntry> _visibleTiles = [];
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer _filter = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly List<ImageHistoryEntry> _entries = [];
    private CancellationTokenSource? _scan;
    private FileInfo[] _files = [];
    private int _columns;
    private bool _all = true;
    private bool _closed;
    private bool _updatingPlaces;
    private string _parent = string.Empty;

    private static WorkspaceCatalog Catalog => ApplicationState.Settings.CaptureWorkspaces;
    private static string DestinationPath => Catalog.ActiveFolder ?? TaskHelpers.GetScreenshotsFolder();

    public static void ShowGallery()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_instance == null)
            {
                _instance = new WorkspaceGalleryWindow();
                _instance.PlaceAtTray();
                _instance.Show();
            }
            else
            {
                if (_instance.WindowState == Avalonia.Controls.WindowState.Minimized)
                    _instance.WindowState = Avalonia.Controls.WindowState.Normal;
                _instance.Activate();
                _instance.ScheduleRefresh();
            }
        });
    }

    public WorkspaceGalleryWindow()
    {
        InitializeComponent();
        RequestedThemeVariant = ThemeManager.GetCurrentTheme();
        Opened += OnOpened;
        Closed += OnClosed;
        KeyDown += OnKeyDownGallery;
        Places.SelectionChanged += OnPlaceSelected;
        _refresh.Tick += async (_, _) => await LoadFilesAsync();
        _filter.Tick += (_, _) => RenderFiles();
        SearchBox.TextChanged += (_, _) =>
        {
            _filter.Stop();
            _filter.Start();
        };
        MediaType.SelectionChanged += (_, _) => RenderFiles();
        MediaRows.SizeChanged += (_, _) =>
        {
            int columns = Math.Max(1, (int)((MediaRows.Bounds.Width - 20) / 220));
            if (columns == _columns) return;
            _columns = columns;
            ArrangeRows();
        };
        ScalingChanged += (_, _) => _loader.RenderScaling = RenderScaling;
    }

    private void PlaceAtTray()
    {
        var cursor = CaptureHelpers.GetCursorPosition();
        var screen = Screens.ScreenFromPoint(new PixelPoint(cursor.X, cursor.Y)) ?? Screens.Primary;
        if (screen == null) return;

        PixelRect area = screen.WorkingArea;
        Width = Math.Max(MinWidth, Math.Min(Width, area.Width / screen.Scaling - 32));
        Height = Math.Max(MinHeight, Math.Min(Height, area.Height / screen.Scaling - 52));
        PixelSize size = PixelSize.FromSize(new Size(Width, Height), screen.Scaling);
        Position = new PixelPoint(Math.Max(area.X, area.Right - size.Width - 12),
            Math.Max(area.Y + 32, area.Bottom - size.Height - 12));
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        _loader.RenderScaling = RenderScaling;
        _columns = Math.Max(1, _columns);
        LinkButton.IsEnabled = StorageProvider.CanPickFolder;
        SetAvailability(CaptureButton, HotkeyType.RectangleRegion);
        SetAvailability(RecordButton, HotkeyType.ScreenRecorder);
        UpdatePlaces();
        TaskManager.TaskChanged += OnTaskChanged;
        Activate();
        await LoadFilesAsync();
    }

    private static void SetAvailability(Button button, HotkeyType job)
    {
        var support = TaskFeatureSupport.Get(job);
        button.IsEnabled = support.IsSupported;
        if (!support.IsSupported) ToolTip.SetTip(button, support.Reason);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        if (_instance == this) _instance = null;
        TaskManager.TaskChanged -= OnTaskChanged;
        _refresh.Stop();
        _filter.Stop();
        _scan?.Cancel();
        ClearRows();
        _loader.Dispose();
    }

    private void UpdatePlaces()
    {
        string? active = Catalog.ActiveFolder;
        string path = DestinationPath;
        List<WorkspaceChoice> places =
        [
            new("Todas", null, "Ver todos los archivos sin cambiar el destino", false, true),
            new("Predeterminado", null, "Usar las rutas habituales de ShareX", active == null)
        ];
        foreach (string folder in Catalog.Folders)
        {
            places.Add(new(new DirectoryInfo(folder).Name, folder, folder, folder == active));
        }

        _updatingPlaces = true;
        Places.ItemsSource = places;
        Places.SelectedIndex = _all ? 0 : places.FindIndex(x => x.Active);
        _updatingPlaces = false;
        UnlinkButton.IsVisible = CanUnlink;
        DestinationCaption.Text = active == null ? "Guardar en · Predeterminado" : "Guardar en · " + new DirectoryInfo(active).Name;
        Destination.Text = path;
        ToolTip.SetTip(Destination, path);
        GalleryTitle.Text = _all ? "Todas las capturas" : (Places.SelectedItem as WorkspaceChoice)?.Name;
    }

    private async void OnPlaceSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingPlaces) return;
        if (Places.SelectedItem is not WorkspaceChoice choice)
        {
            UnlinkButton.IsVisible = false;
            return;
        }
        if (choice.All)
        {
            _all = true;
            UpdatePlaces();
            await LoadFilesAsync(true);
        }
        else
        {
            await SelectFolderAsync(choice.Folder);
        }
    }

    private async Task SelectFolderAsync(string? folder)
    {
        try
        {
            Catalog.SelectFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            UpdatePlaces();
            ShowNotice("No se puede acceder a la carpeta. Se mantiene el destino anterior. " + ex.Message);
            return;
        }

        _all = false;
        CreateOverlay.IsVisible = false;
        UpdatePlaces();
        SettingManager.SaveApplicationConfigAsync();
        await LoadFilesAsync(true);
    }

    private bool CanUnlink => !_all && Places.SelectedItem is WorkspaceChoice { Folder: not null, Active: true } choice &&
        choice.Folder == Catalog.ActiveFolder;

    private async void OnUnlinkFolder(object? sender, RoutedEventArgs e)
    {
        if (!CanUnlink || !Catalog.UnlinkActive()) return;

        _all = true;
        UpdatePlaces();
        SettingManager.SaveApplicationConfigAsync();
        await LoadFilesAsync(true);
    }

    private void OnNewSpace(object? sender, RoutedEventArgs e)
    {
        _parent = FileHelpers.GetAbsolutePath(AppPaths.ScreenshotsParentFolder);
        ParentLabel.Text = "Se creará dentro de " + _parent;
        FolderName.Text = string.Empty;
        FolderError.IsVisible = false;
        CreateOverlay.IsVisible = true;
        FolderName.Focus();
    }

    private void OnCancelNew(object? sender, RoutedEventArgs e) => CreateOverlay.IsVisible = false;

    private void OnFolderKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnCreate(sender, e);
    }

    private async void OnCreate(object? sender, RoutedEventArgs e)
    {
        try
        {
            string path = WorkspaceCatalog.NewFolderPath(_parent, FolderName.Text ?? string.Empty);
            if (Directory.Exists(path) || File.Exists(path))
            {
                ShowFolderError("El nombre ya existe. Para usar esa carpeta, elige «Vincular carpeta».");
                return;
            }
            Directory.CreateDirectory(path);
            await SelectFolderAsync(path);
        }
        catch (ArgumentException)
        {
            ShowFolderError("Escribe un nombre de carpeta válido, sin rutas ni barras.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ShowFolderError("No se pudo crear el espacio. " + ex.Message);
        }
    }

    private void ShowFolderError(string message)
    {
        FolderError.Text = message;
        FolderError.IsVisible = true;
    }

    private async void OnLinkFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Vincular carpeta como espacio de trabajo",
                AllowMultiple = false
            });
            using var folder = picked.FirstOrDefault();
            if (folder == null || _closed) return;
            if (folder.TryGetLocalPath() is string path) await SelectFolderAsync(path);
            else ShowNotice("Selecciona una carpeta del sistema de archivos.");
        }
        catch (Exception ex)
        {
            ShowNotice("No se pudo abrir la carpeta. " + ex.Message);
        }
    }

    private void OnTaskChanged(WorkerTask task)
    {
        if (task.Status == TaskStatus.Completed && !string.IsNullOrEmpty(task.Info?.FilePath))
            Dispatcher.UIThread.Post(ScheduleRefresh);
    }

    private void ScheduleRefresh()
    {
        if (_closed) return;
        _refresh.Stop();
        _refresh.Start();
    }

    private async void OnRefresh(object? sender, RoutedEventArgs e) => await LoadFilesAsync();

    private async Task LoadFilesAsync(bool clear = false)
    {
        if (_closed) return;
        _refresh.Stop();
        _scan?.Cancel();
        using CancellationTokenSource scan = new();
        _scan = scan;
        CancellationToken token = scan.Token;
        if (clear)
        {
            _files = [];
            ClearRows();
            SearchBox.Text = string.Empty;
            MediaType.SelectedIndex = 0;
        }

        ShowNotice(null);
        CountLabel.Text = "Cargando…";
        RecordLabel.Text = ScreenRecordManager.IsRecording ? "Iniciar / parar" : "Grabar vídeo";
        if (_files.Length == 0)
        {
            EmptyState.IsVisible = true;
            EmptyLabel.Text = "Cargando archivos…";
        }

        try
        {
            string target = DestinationPath;
            string[] folders = _all ? [.. Catalog.Folders, TaskHelpers.GetScreenshotsFolder()] : [target];
            var history = _all ? ApplicationState.HistoryManager : null;
            List<string> unavailable = [];
            FileInfo[] files = await Task.Run(() =>
            {
                IEnumerable<string> paths = history?.GetHistoryItems().Select(x => x.FilePath) ?? [];
                return WorkspaceCatalog.ReadMedia(folders, paths, unavailable, token);
            }, token);

            if (token.IsCancellationRequested || _closed) return;
            _files = files;
            string? missing = unavailable.FirstOrDefault(path => Catalog.Folders.Contains(path));
            if (missing != null) ShowNotice("Carpeta no disponible · " + missing);
            RenderFiles();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || _closed) return;
            DebugHelper.WriteException(ex);
            RenderFiles();
            ShowNotice("No se pudo actualizar la galería. " + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_scan, scan)) _scan = null;
        }
    }

    private void ShowNotice(string? message)
    {
        Notice.Text = message;
        Notice.IsVisible = !string.IsNullOrEmpty(message);
    }

    private void RenderFiles()
    {
        _filter.Stop();
        if (_closed) return;
        ClearRows();
        string query = SearchBox.Text?.Trim() ?? string.Empty;
        int kind = MediaType.SelectedIndex;
        foreach (FileInfo file in _files)
        {
            if (!file.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (kind == 1 && !FileHelpers.IsImageFile(file.Name)) continue;
            if (kind == 2 && !FileHelpers.IsVideoFile(file.Name)) continue;
            HistoryItem item = new() { FilePath = file.FullName, FileName = file.Name };
            _entries.Add(new ImageHistoryEntry(item, 198, 112, ImageHistoryThumbnailHeaderPosition.Bottom));
        }
        CountLabel.Text = _entries.Count == 1 ? "1 archivo" : $"{_entries.Count:N0} archivos";
        EmptyLabel.Text = _files.Length == 0 ? "Las capturas y grabaciones aparecerán aquí." : "Ningún archivo coincide con el filtro.";
        EmptyState.IsVisible = _entries.Count == 0;
        ArrangeRows();
        if (MediaRows.ItemCount > 0) MediaRows.ScrollIntoView(0);
    }

    private void ArrangeRows()
    {
        if (_closed) return;
        List<ImageHistoryRow> rows = [];
        foreach (ImageHistoryEntry entry in _entries)
        {
            if (rows.Count == 0 || rows[^1].Items.Count >= _columns) rows.Add(new ImageHistoryRow());
            rows[^1].Items.Add(entry);
        }
        MediaRows.ItemsSource = rows;
    }

    private void ClearRows()
    {
        MediaRows.ItemsSource = null;
        foreach (var entry in _visibleTiles.Values) entry.Unrealize();
        _visibleTiles.Clear();
        foreach (var entry in _entries) entry.Dispose();
        _entries.Clear();
    }

    private void OnTileAttached(object? sender, VisualTreeAttachmentEventArgs e) => BindTile(sender as Control);
    private void OnTileDetached(object? sender, VisualTreeAttachmentEventArgs e) => UnbindTile(sender as Control);
    private void OnTileChanged(object? sender, EventArgs e)
    {
        if (sender is Control tile && tile.IsAttachedToVisualTree()) BindTile(tile);
    }

    private async void BindTile(Control? tile)
    {
        if (_closed || tile == null) return;
        if (_visibleTiles.TryGetValue(tile, out var current) && ReferenceEquals(tile.DataContext, current)) return;
        UnbindTile(tile);
        if (tile.DataContext is not ImageHistoryEntry entry) return;
        _visibleTiles.Add(tile, entry);
        await entry.RealizeAsync(_loader);
    }

    private void UnbindTile(Control? tile)
    {
        if (tile != null && _visibleTiles.Remove(tile, out var entry)) entry.Unrealize();
    }

    private void OnOpenMedia(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: ImageHistoryEntry entry }) return;
        string path = entry.Item.FilePath;
        if (!File.Exists(path))
        {
            ScheduleRefresh();
            return;
        }
        if (entry.IsVideo) FileHelpers.OpenFile(path);
        else ImageViewerWindowIntegration.ShowImage(path);
    }

    private void OnOpenFolder(object? sender, RoutedEventArgs e) => TaskHelpers.OpenScreenshotsFolder();
    private async void OnRecord(object? sender, RoutedEventArgs e) => await RunJobAsync(HotkeyType.ScreenRecorder);
    private async void OnCapture(object? sender, RoutedEventArgs e) => await RunJobAsync(HotkeyType.RectangleRegion);

    private async Task RunJobAsync(HotkeyType job)
    {
        Close();
        // Let the compositor remove the gallery before ShareX snapshots the screen.
        await Task.Delay(100);
        await TaskHelpers.ExecuteJob(job);
    }

    private async void OnKeyDownGallery(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (CreateOverlay.IsVisible) CreateOverlay.IsVisible = false;
            else Close();
        }
        else if (e.Key == Key.F5 && !CreateOverlay.IsVisible)
        {
            e.Handled = true;
            await LoadFilesAsync();
        }
    }
}

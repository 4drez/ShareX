// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ShareX.AvaloniaUI.Theming;
using ShareX.HelpersLib;
using ShareX.HistoryLib;
using ShareX.Icons;
using ShareX.Platform;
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
    private readonly DispatcherTimer _copyFeedback = new() { Interval = TimeSpan.FromSeconds(1.6) };
    private readonly List<ImageHistoryEntry> _entries = [];
    private ImageHistoryEntry? _selected;
    private CancellationTokenSource? _scan;
    private FileInfo[] _files = [];
    private int _columns;
    private bool _all = true;
    private bool _closed;
    private bool _updatingPlaces;
    private bool _importing;
    private bool? _dragHasMedia;
    private enum PromptKind { NewSpace, Rename, Delete }
    private PromptKind _promptKind;
    private string _promptPath = string.Empty;
    private string? _defaultFolder;

    private static WorkspaceCatalog Catalog => ApplicationState.Settings.CaptureWorkspaces;
    private static string DestinationPath => Catalog.ActiveFolder ?? TaskHelpers.GetScreenshotsFolder();

    public static void ShowGallery()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (ApplicationLifecycle.IsClosing) return;
            if (_instance == null)
            {
                _instance = new WorkspaceGalleryWindow { ShowInTaskbar = !ApplicationState.IsTrayUsable };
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
        SettingsButton.Flyout = CreateSettingsMenu();
        Opened += OnOpened;
        Closed += OnClosed;
        KeyDown += OnKeyDownGallery;
        MediaRows.AddHandler(KeyDownEvent, OnMediaKeyDown, RoutingStrategies.Tunnel);
        Places.SelectionChanged += OnPlaceSelected;
        _copyFeedback.Tick += (_, _) => ResetCopyLabel();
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
        Activated += OnGalleryActivated;
        TaskManager.TaskChanged += OnTaskChanged;
        Activate();
        await LoadFilesAsync();
    }

    private static void SetAvailability(Button button, HotkeyType job)
    {
        var support = TaskFeatureSupport.Get(job);
        button.IsEnabled = support.IsSupported;
        ToolTip.SetTip(button, support.IsSupported ? null : support.Reason);
    }

    private static MenuItem MenuAction(string title, string icon, Action action)
    {
        MenuItem item = new() { Header = title, Icon = MainWindow.CreateAccentMenuIcon(icon, 16) };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuFlyout CreateSettingsMenu()
    {
        MenuFlyout menu = new() { Placement = PlacementMode.BottomEdgeAlignedRight };
        MenuItem Add(string title, string icon, Action open)
        {
            MenuItem item = MenuAction(title, icon, open);
            menu.Items.Add(item);
            return item;
        }

        Add("Ajustes de la aplicación", AppIcons.Settings, () => MainWindowIntegration.ExecuteCommand(MainFormCommand.ApplicationSettings));
        Add("Atajos de teclado", AppIcons.Keyboard, () => MainWindowIntegration.ExecuteCommand(MainFormCommand.HotkeySettings))
            .IsEnabled = ApplicationState.HotkeyManager != null;
        menu.Items.Add(new Separator());
        Add("Captura de pantalla", AppIcons.Camera, () => TaskSettingsIntegration.ShowDefault("capture"));
        Add("Grabación de pantalla", AppIcons.ScreenRecording, () => TaskSettingsIntegration.ShowDefault("capture-screen-recorder"));
        Add("Nombres de archivo", AppIcons.FileEdit, () => TaskSettingsIntegration.ShowDefault("upload-file-naming"));
        Add("Ajustes de tareas", AppIcons.Sliders, () => MainWindowIntegration.ExecuteCommand(MainFormCommand.TaskSettings));
        if (!SystemOptions.DisableUpload)
            Add("Destinos de subida", AppIcons.DestinationSettings, () => MainWindowIntegration.ExecuteCommand(MainFormCommand.DestinationSettings));
        menu.Items.Add(new Separator());
        Add("Ventana principal de ShareX", AppIcons.Window, MainWindowIntegration.Activate);
        return menu;
    }

    private void OnGalleryActivated(object? sender, EventArgs e)
    {
        RequestedThemeVariant = ThemeManager.GetCurrentTheme();
        SetAvailability(RecordButton, HotkeyType.ScreenRecorder);
        if (_defaultFolder != TaskHelpers.GetScreenshotsFolder())
        {
            UpdatePlaces();
            if (_all || Catalog.ActiveFolder == null) ScheduleRefresh();
        }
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
        _defaultFolder = TaskHelpers.GetScreenshotsFolder();
        string path = active ?? _defaultFolder;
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
        PromptOverlay.IsVisible = false;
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

    private void OnNewSpace(object? sender, RoutedEventArgs e) =>
        ShowPrompt(PromptKind.NewSpace, FileHelpers.GetAbsolutePath(AppPaths.ScreenshotsParentFolder));

    private void ShowPrompt(PromptKind kind, string path)
    {
        _promptKind = kind;
        _promptPath = path;
        bool rename = kind == PromptKind.Rename;
        (PromptTitle.Text, PromptDetails.Text, ConfirmButton.Content) = kind switch
        {
            PromptKind.Rename => ("Cambiar nombre", "Carpeta · " + Path.GetDirectoryName(path), "Guardar"),
            PromptKind.Delete => ("¿Enviar a la papelera?", path, "Enviar a la papelera"),
            _ => ("Nuevo espacio de trabajo", "Se creará dentro de " + path, "Crear y seleccionar")
        };
        NameBox.PlaceholderText = rename ? "Nombre del archivo" : "Nombre de la carpeta";
        NameBox.MaxLength = rename ? 255 : 120;
        NameBox.Text = rename ? Path.GetFileNameWithoutExtension(path) : string.Empty;
        ExtensionLabel.Text = rename ? Path.GetExtension(path) : string.Empty;
        ExtensionLabel.IsVisible = rename;
        NameRow.IsVisible = kind != PromptKind.Delete;
        PromptError.IsVisible = false;
        PromptOverlay.IsVisible = true;
        if (kind == PromptKind.Delete) CancelButton.Focus();
        else
        {
            NameBox.Focus();
            NameBox.SelectAll();
        }
    }

    private void OnCancelPrompt(object? sender, RoutedEventArgs e) => PromptOverlay.IsVisible = false;

    private void OnNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnConfirmPrompt(sender, e);
    }

    private async void OnConfirmPrompt(object? sender, RoutedEventArgs e)
    {
        if (!PromptOverlay.IsVisible || !ConfirmButton.IsEnabled) return;
        ConfirmButton.IsEnabled = false;
        try
        {
            string path = _promptPath;
            string name = NameBox.Text ?? string.Empty;
            if (_promptKind == PromptKind.NewSpace)
            {
                string folder = WorkspaceCatalog.NewFolderPath(path, name);
                if (Directory.Exists(folder) || File.Exists(folder))
                {
                    ShowPromptError("El nombre ya existe. Para usar esa carpeta, elige «Vincular carpeta».");
                    return;
                }
                Directory.CreateDirectory(folder);
                await SelectFolderAsync(folder);
                return;
            }

            if (!File.Exists(path))
            {
                ShowPromptError("El archivo ya no está disponible.");
                return;
            }
            if (_promptKind == PromptKind.Delete)
            {
                if (!PlatformServices.Current.Shell.RecycleFile(path))
                {
                    ShowPromptError("No se pudo enviar el archivo a la papelera. Comprueba que esté en una unidad local y no esté en uso.");
                    return;
                }
                SelectMedia(null);
            }
            else
            {
                string renamed = WorkspaceCatalog.RenameMediaFile(path, name);
                if (_selected?.Item.FilePath == path) _selected.Item.FilePath = renamed;
                if (renamed != path)
                {
                    try
                    {
                        ApplicationState.HistoryManager?.RenameFileReferences(path, renamed);
                    }
                    catch (Exception ex)
                    {
                        DebugHelper.WriteException(ex);
                        PromptOverlay.IsVisible = false;
                        await LoadFilesAsync();
                        ShowNotice("Se cambió el nombre del archivo, pero no se pudo actualizar el historial.");
                        return;
                    }
                }
            }
            PromptOverlay.IsVisible = false;
            await LoadFilesAsync();
        }
        catch (ArgumentException)
        {
            ShowPromptError("Escribe un nombre válido, sin rutas ni barras.");
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            ShowPromptError("No se pudo completar la operación. " + ex.Message);
        }
        finally
        {
            ConfirmButton.IsEnabled = true;
        }
    }

    private void ShowPromptError(string message)
    {
        PromptError.Text = message;
        PromptError.IsVisible = true;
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

    private static (string Path, string Name, bool IsDefault) DropTarget(DragEventArgs e)
    {
        // Dropping on a workspace explicitly targets it without changing the next capture's destination.
        string? folder = e.Source is Control { DataContext: WorkspaceChoice { All: false } place }
            ? place.Folder : Catalog.ActiveFolder;
        return folder == null
            ? (TaskHelpers.GetScreenshotsFolder(), "Predeterminado", true)
            : (folder, new DirectoryInfo(folder).Name, false);
    }

    private bool CanDrop(DragEventArgs e) => !_closed && !_importing && !PromptOverlay.IsVisible &&
        (e.DragEffects & DragDropEffects.Copy) != 0;

    private void OnMediaDrag(object? sender, DragEventArgs e)
    {
        bool accept = CanDrop(e) && (_dragHasMedia ??= e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>()
            .Any(file => WorkspaceCatalog.IsMedia(file.Name)) == true);
        e.DragEffects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        DropOverlay.IsVisible = accept;
        if (!accept) return;
        var target = DropTarget(e);
        if (DropFolder.Text == target.Path) return;
        DropLabel.Text = $"Suelta para copiar en «{target.Name}»";
        DropFolder.Text = target.Path;
    }

    private void OnMediaLeave(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        _dragHasMedia = null;
        e.Handled = true;
    }

    private async void OnMediaDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        _dragHasMedia = null;
        e.Handled = true;
        // Read the native data transfer before returning to the drag source.
        string[] paths = CanDrop(e) ? e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>()
            .Select(file => file.TryGetLocalPath()).OfType<string>().ToArray() ?? [] : [];
        if (!paths.Any(WorkspaceCatalog.IsMedia))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        var target = DropTarget(e);
        _importing = true;
        ShowNotice($"Copiando en «{target.Name}»…");
        try
        {
            MediaImportResult result = await Task.Run(() =>
            {
                if (target.IsDefault) Directory.CreateDirectory(target.Path);
                return WorkspaceCatalog.ImportMedia(target.Path, paths);
            });
            if (_closed) return;
            await LoadFilesAsync();
            if (_closed) return;
            string message = result.Copied == 1 ? $"1 archivo copiado en «{target.Name}»." :
                $"{result.Copied} archivos copiados en «{target.Name}».";
            if (result.Skipped > 0) message += $" Se omitieron {result.Skipped} por formato o duplicado.";
            if (result.Failed > 0) message += $" Fallos de copia · {result.Failed}. {result.FirstError}";
            ShowNotice(message);
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            if (!_closed) ShowNotice("No se pudo copiar en la carpeta de destino. " + ex.Message);
        }
        finally
        {
            _importing = false;
        }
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
        string? selectedPath = _selected?.Item.FilePath;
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
            if (file.FullName == selectedPath) SelectMedia(_entries[^1]);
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
        SelectMedia(null);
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

    private void SelectMedia(ImageHistoryEntry? entry)
    {
        if (_selected == entry) return;
        if (_selected != null) _selected.IsSelected = false;
        _selected = entry;
        if (entry != null) entry.IsSelected = true;
        CountLabel.IsVisible = entry == null;
        CopyButton.IsVisible = entry != null;
        ResetCopyLabel();
    }

    private void OnSelectMedia(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ImageHistoryEntry entry }) SelectMedia(entry);
    }

    private void OnOpenMedia(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ImageHistoryEntry entry }) OpenMedia(entry);
    }

    private void OnMediaKeyDown(object? sender, KeyEventArgs e)
    {
        if (PromptOverlay.IsVisible || e.KeyModifiers != KeyModifiers.None ||
            e.Source is not Button { DataContext: ImageHistoryEntry entry }) return;
        if (e.Key is Key.Enter or Key.F2 or Key.Delete)
        {
            e.Handled = true;
            SelectMedia(entry);
            if (e.Key == Key.Enter) OpenMedia(entry);
            else if (e.Key == Key.F2) ShowPrompt(PromptKind.Rename, entry.Item.FilePath);
            else if (PlatformServices.Current.Shell.RecycleFileSupport.IsSupported) ShowPrompt(PromptKind.Delete, entry.Item.FilePath);
        }
    }

    private void OnMediaContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: ImageHistoryEntry entry } tile) return;
        e.Handled = true;
        SelectMedia(entry);
        ContextMenu menu = new();
        menu.Items.Add(MenuAction("Copiar archivo", AppIcons.ClipboardCopy, () => CopyMedia(entry)));
        if (!entry.IsVideo)
            menu.Items.Add(MenuAction("Copiar imagen", AppIcons.ClipboardImage, () => CopyMedia(entry, asImage: true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuAction("Abrir", AppIcons.ExternalLink, () => OpenMedia(entry)));
        string path = entry.Item.FilePath;
        menu.Items.Add(MenuAction("Mostrar en carpeta", AppIcons.FolderOpen, () => FileHelpers.OpenFolderWithFile(path)));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuAction("Cambiar nombre", AppIcons.FileEdit, () => ShowPrompt(PromptKind.Rename, path)));
        var support = PlatformServices.Current.Shell.RecycleFileSupport;
        MenuItem delete = MenuAction("Eliminar", AppIcons.Trash, () => ShowPrompt(PromptKind.Delete, path));
        delete.IsEnabled = support.IsSupported;
        if (!support.IsSupported) ToolTip.SetTip(delete, support.Reason);
        menu.Items.Add(delete);
        menu.Open(tile);
    }

    private void OnCopyFile(object? sender, RoutedEventArgs e)
    {
        if (_selected != null) CopyMedia(_selected);
    }

    private void ResetCopyLabel()
    {
        _copyFeedback.Stop();
        CopyLabel.Text = "Copiar archivo";
    }

    private void CopyMedia(ImageHistoryEntry entry, bool asImage = false)
    {
        string path = entry.Item.FilePath;
        ResetCopyLabel();
        if (!File.Exists(path))
        {
            ShowNotice("El archivo ya no está disponible. Pulsa F5 para actualizar la galería.");
            return;
        }
        bool copied = asImage ? ClipboardHelpers.CopyImageFromFile(path) : ClipboardHelpers.CopyFile(path);
        if (!copied)
        {
            ShowNotice("No se pudo copiar al portapapeles. Vuelve a intentarlo.");
            return;
        }
        ShowNotice(null);
        CopyLabel.Text = asImage ? "Imagen copiada" : "Copiado";
        _copyFeedback.Start();
    }

    private void OpenMedia(ImageHistoryEntry entry)
    {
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
            if (PromptOverlay.IsVisible) PromptOverlay.IsVisible = false;
            else Close();
        }
        else if (e.Key == Key.F5 && !PromptOverlay.IsVisible)
        {
            e.Handled = true;
            await LoadFilesAsync();
        }
        else if (e.Key == Key.C && e.KeyModifiers == (Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control)
            && _selected != null && !PromptOverlay.IsVisible && !SearchBox.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            CopyMedia(_selected);
        }
    }
}

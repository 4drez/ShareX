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
    private string[] _promptPaths = [];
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
                if (!_instance.IsVisible) _instance.Show();
                _instance.Activate();
                _instance.ScheduleRefresh();
            }
        });
    }

    public WorkspaceGalleryWindow()
    {
        InitializeComponent();
        RequestedThemeVariant = ThemeManager.GetCurrentTheme();
        Topmost = ApplicationState.Settings.WorkspaceGalleryTopmost;
        SettingsButton.Flyout = CreateSettingsMenu();
        Opened += OnOpened;
        Closed += OnClosed;
        KeyDown += OnKeyDownGallery;
        InitializeMediaSelection();
        MediaRows.AddHandler(PointerWheelChangedEvent, OnGalleryWheel, RoutingStrategies.Tunnel);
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
            int columns = ColumnsForWidth();
            if (columns == _columns) return;
            EndMarquee(cancel: true);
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
        Opened -= OnOpened;
        _loader.RenderScaling = RenderScaling;
        _columns = Math.Max(1, _columns);
        LinkButton.IsEnabled = StorageProvider.CanPickFolder;
        var recycle = PlatformServices.Current.Shell.RecycleFileSupport;
        DeleteButton.IsEnabled = recycle.IsSupported;
        if (!recycle.IsSupported) ToolTip.SetTip(DeleteButton, recycle.Reason);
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

    private MenuFlyout CreateSettingsMenu()
    {
        MenuFlyout menu = new() { Placement = PlacementMode.BottomEdgeAlignedRight };
        MenuItem Add(string title, string icon, Action open)
        {
            MenuItem item = MenuAction(title, icon, open);
            menu.Items.Add(item);
            return item;
        }

        AddViewSettings(menu);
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
        CancelMediaDrag();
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

    private void OnDeleteSelection(object? sender, RoutedEventArgs e) => PromptDeleteSelection();

    private void PromptDeleteSelection()
    {
        if (_selectionCount == 0 || !DeleteButton.IsEnabled || IsDraggingMedia || PromptOverlay.IsVisible) return;
        ShowPrompt(PromptKind.Delete, SelectedPaths());
    }

    private void ShowPrompt(PromptKind kind, params string[] paths)
    {
        if (paths.Length == 0) return;
        _promptKind = kind;
        _promptPaths = paths;
        string path = paths[0];
        bool rename = kind == PromptKind.Rename;
        bool delete = kind == PromptKind.Delete;
        (PromptTitle.Text, PromptDetails.Text, ConfirmButton.Content) = kind switch
        {
            PromptKind.Rename => ("Cambiar nombre", "Carpeta · " + Path.GetDirectoryName(path), "Guardar"),
            PromptKind.Delete => (paths.Length == 1 ? "¿Enviar a la papelera?" : $"¿Enviar {paths.Length} archivos a la papelera?",
                string.Empty, "Enviar a la papelera"),
            _ => ("Nuevo espacio de trabajo", "Se creará dentro de " + path, "Crear y seleccionar")
        };
        PromptScroll.IsVisible = !delete;
        DeleteScroll.IsVisible = delete;
        DeleteFiles.ItemsSource = delete ? paths.Select(p => new FileInfo(p)).ToArray() : null;
        DeleteScroll.Offset = default;
        NameBox.PlaceholderText = rename ? "Nombre del archivo" : "Nombre de la carpeta";
        NameBox.MaxLength = rename ? 255 : 120;
        NameBox.Text = rename ? Path.GetFileNameWithoutExtension(path) : string.Empty;
        ExtensionLabel.Text = rename ? Path.GetExtension(path) : string.Empty;
        ExtensionLabel.IsVisible = rename;
        NameRow.IsVisible = !delete;
        PromptError.IsVisible = false;
        PromptOverlay.IsVisible = true;
        if (delete) CancelButton.Focus();
        else
        {
            NameBox.Focus();
            NameBox.SelectAll();
        }
    }

    private void OnCancelPrompt(object? sender, RoutedEventArgs e)
    {
        if (CancelButton.IsEnabled) PromptOverlay.IsVisible = false;
    }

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
            if (_promptKind == PromptKind.Delete)
            {
                CancelButton.IsEnabled = false;
                ConfirmButton.Content = "Enviando a la papelera…";
                await RecycleSelectionAsync(_promptPaths);
                return;
            }

            string path = _promptPaths[0];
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
            string renamed = WorkspaceCatalog.RenameMediaFile(path, name);
            var selected = _entries.FirstOrDefault(x => x.IsSelected && x.Item.FilePath == path);
            if (selected != null) selected.Item.FilePath = renamed;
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
            PromptOverlay.IsVisible = false;
            await LoadFilesAsync();
        }
        catch (ArgumentException) when (_promptKind != PromptKind.Delete)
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
            if (_promptKind == PromptKind.Delete) ConfirmButton.Content = "Enviar a la papelera";
            CancelButton.IsEnabled = true;
            ConfirmButton.IsEnabled = true;
        }
    }

    private async Task RecycleSelectionAsync(string[] paths)
    {
        // Use the paths shown in the confirmation, even if a gallery refresh changed the selection.
        string[] failed = await WorkspaceCatalog.RecycleMediaAsync(paths, PlatformServices.Current.Shell.RecycleFile);
        if (_closed) return;
        await LoadFilesAsync();
        if (_closed) return;
        PromptOverlay.IsVisible = false;
        int count = paths.Length - failed.Length;
        string message = count == 1 ? "1 archivo enviado a la papelera." : $"{count} archivos enviados a la papelera.";
        if (failed.Length > 0)
        {
            message = $"{count} de {paths.Length} enviados a la papelera. No se pudo enviar «{Path.GetFileName(failed[0])}». " +
                "Comprueba que esté disponible en una unidad local y no esté en uso.";
        }
        ShowNotice(message);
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

    private static (string Path, string Name, bool IsDefault) DropTarget(WorkspaceChoice? place)
    {
        // Dropping on a workspace explicitly targets it without changing the next capture's destination.
        string? folder = place is { All: false } ? place.Folder : Catalog.ActiveFolder;
        return folder == null
            ? (TaskHelpers.GetScreenshotsFolder(), "Predeterminado", true)
            : (folder, new DirectoryInfo(folder).Name, false);
    }

    private bool CanDrop(DragEventArgs e) => !_closed && !_importing && !IsDraggingMedia && !PromptOverlay.IsVisible &&
        (e.DragEffects & DragDropEffects.Copy) != 0;

    private void OnMediaDrag(object? sender, DragEventArgs e)
    {
        bool accept = CanDrop(e) && (_dragHasMedia ??= e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>()
            .Any(file => WorkspaceCatalog.IsMedia(file.Name)) == true);
        e.DragEffects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (!accept)
        {
            HideDropPreview();
            return;
        }
        var target = DropTarget((e.Source as Control)?.DataContext as WorkspaceChoice);
        HighlightDropRow(WorkspaceUnderPointer(e.GetPosition(Places)));
        ShowDropPreview(e.GetPosition(DragLayer), $"Copiar en «{target.Name}»");
    }

    private void OnMediaLeave(object? sender, DragEventArgs e)
    {
        HideDropPreview();
        _dragHasMedia = null;
        e.Handled = true;
    }

    private async void OnMediaDrop(object? sender, DragEventArgs e)
    {
        HideDropPreview();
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
        var target = DropTarget((e.Source as Control)?.DataContext as WorkspaceChoice);
        await TransferMediaAsync(paths, target, WorkspaceTransfer.Copy);
    }

    private async Task TransferMediaAsync(string[] paths, (string Path, string Name, bool IsDefault) target, WorkspaceTransfer mode)
    {
        if (_closed || _importing || paths.Length == 0) return;
        _importing = true;
        DeleteButton.IsEnabled = false;
        UpdateEditButton();
        bool move = mode == WorkspaceTransfer.Move;
        var history = move ? ApplicationState.HistoryManager : null;
        ShowNotice(move ? $"Moviendo a «{target.Name}»…" : $"Copiando en «{target.Name}»…");
        try
        {
            MediaTransferResult result = await Task.Run(() =>
            {
                if (target.IsDefault) Directory.CreateDirectory(target.Path);
                return WorkspaceCatalog.TransferMedia(target.Path, paths, mode, history);
            });
            if (_closed) return;
            await LoadFilesAsync();
            if (_closed) return;
            string action = move ? "movido" : "copiado";
            string message = result.Transferred == 1 ? $"1 archivo {action} a «{target.Name}»." :
                $"{result.Transferred} archivos {action}s a «{target.Name}».";
            if (result.Skipped > 0) message += $" Omitidos por formato o duplicado · {result.Skipped}.";
            if (result.Failed > 0) message += $" Fallos · {result.Failed}. {result.FirstError}";
            if (result.HistoryFailures > 0) message += $" Rutas sin actualizar en el historial · {result.HistoryFailures}.";
            ShowNotice(message);
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            if (!_closed) ShowNotice("No se pudo completar la operación. " + ex.Message);
        }
        finally
        {
            _importing = false;
            DeleteButton.IsEnabled = PlatformServices.Current.Shell.RecycleFileSupport.IsSupported;
            UpdateEditButton();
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
        if (!clear && IsDraggingMedia)
        {
            ScheduleRefresh();
            return;
        }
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
        if (IsDraggingMedia)
        {
            _filter.Start();
            return;
        }
        HashSet<string> selectedPaths = SelectedPaths().ToHashSet();
        string? anchorPath = _selectionAnchor?.Item.FilePath;
        ClearRows();
        string query = SearchBox.Text?.Trim() ?? string.Empty;
        int kind = MediaType.SelectedIndex;
        int width = ThumbnailWidth;
        int height = (int)Math.Ceiling(width * 9d / 16);
        foreach (FileInfo file in OrderedFiles())
        {
            if (!file.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (kind == 1 && !FileHelpers.IsImageFile(file.Name)) continue;
            if (kind == 2 && !FileHelpers.IsVideoFile(file.Name)) continue;
            HistoryItem item = new() { FilePath = file.FullName, FileName = file.Name };
            _entries.Add(new ImageHistoryEntry(item, width, height, ImageHistoryThumbnailHeaderPosition.Bottom));
            _entries[^1].IsSelected = selectedPaths.Contains(file.FullName);
            if (file.FullName == anchorPath) _selectionAnchor = _entries[^1];
        }
        UpdateSelection();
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
        EndMarquee(cancel: true);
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

    private void OnOpenMedia(object? sender, TappedEventArgs e)
    {
        // Avalonia raises DoubleTapped on press. Wait for the click so a quick drag never opens the viewer.
        if (e.KeyModifiers == KeyModifiers.None && sender is Control { DataContext: ImageHistoryEntry entry }) _pendingOpen = entry;
    }

    private void OnMediaKeyDown(object? sender, KeyEventArgs e)
    {
        if (PromptOverlay.IsVisible || e.KeyModifiers != KeyModifiers.None ||
            e.Source is not Button { DataContext: ImageHistoryEntry entry }) return;
        if (e.Key is Key.Enter or Key.F2)
        {
            e.Handled = true;
            if (_selectionCount > 1 && entry.IsSelected) return;
            SelectMedia(entry);
            if (e.Key == Key.Enter) OpenMedia(entry);
            else ShowPrompt(PromptKind.Rename, entry.Item.FilePath);
        }
    }

    private void OnMediaContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: ImageHistoryEntry entry } tile) return;
        e.Handled = true;
        if (!entry.IsSelected) SelectMedia(entry);
        ContextMenu menu = new();
        menu.Items.Add(MenuAction(CopyCaption, AppIcons.ClipboardCopy, CopySelection));
        menu.Items.Add(MenuAction(_selectionCount == 1 ? "Copiar ruta" : "Copiar rutas", AppIcons.Copy, CopyPaths));
        AddTransferMenus(menu);
        if (_selectionCount == 1)
        {
            if (!entry.IsVideo)
                menu.Items.Add(MenuAction("Copiar imagen", AppIcons.ClipboardImage, () => CopyMedia([entry.Item.FilePath], asImage: true)));
            menu.Items.Add(new Separator());
            MenuItem edit = MenuAction(EditLabel.Text!, AppIcons.Edit, EditSelection);
            edit.IsEnabled = EditButton.IsEnabled;
            edit.InputGesture = new KeyGesture(Key.E, CommandKey);
            menu.Items.Add(edit);
            menu.Items.Add(MenuAction("Abrir", AppIcons.ExternalLink, () => OpenMedia(entry)));
            string path = entry.Item.FilePath;
            menu.Items.Add(MenuAction("Mostrar en carpeta", AppIcons.FolderOpen, () => FileHelpers.OpenFolderWithFile(path)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuAction("Cambiar nombre", AppIcons.FileEdit, () => ShowPrompt(PromptKind.Rename, path)));
        }
        else menu.Items.Add(new Separator());
        var support = PlatformServices.Current.Shell.RecycleFileSupport;
        string label = _selectionCount == 1 ? "Eliminar" : $"Eliminar ({_selectionCount})";
        MenuItem delete = MenuAction(label, AppIcons.Trash, PromptDeleteSelection);
        delete.IsEnabled = DeleteButton.IsEnabled;
        if (!support.IsSupported) ToolTip.SetTip(delete, support.Reason);
        menu.Items.Add(delete);
        menu.Open(tile);
    }

    private void OnCopyFile(object? sender, RoutedEventArgs e) => CopySelection();

    private void CopySelection() => CopyMedia(SelectedPaths());

    private void CopyPaths()
    {
        if (_selectionCount == 0) return;
        bool copied = ClipboardHelpers.CopyText(string.Join(Environment.NewLine, SelectedPaths()));
        ShowNotice(copied ? (_selectionCount == 1 ? "Ruta copiada." : "Rutas copiadas.") : "No se pudieron copiar las rutas.");
    }

    private void ResetCopyLabel()
    {
        _copyFeedback.Stop();
        CopyLabel.Text = CopyCaption;
    }

    private void CopyMedia(string[] paths, bool asImage = false)
    {
        if (paths.Length == 0) return;
        ResetCopyLabel();
        if (paths.Any(path => !File.Exists(path)))
        {
            ShowNotice("Algún archivo ya no está disponible. Pulsa F5 para actualizar la galería.");
            return;
        }
        bool copied = asImage ? ClipboardHelpers.CopyImageFromFile(paths[0]) : ClipboardHelpers.CopyFile(paths);
        if (!copied)
        {
            ShowNotice("No se pudo copiar al portapapeles. Vuelve a intentarlo.");
            return;
        }
        ShowNotice(null);
        CopyLabel.Text = asImage ? "Imagen copiada" : paths.Length == 1 ? "Copiado" : $"{paths.Length} copiados";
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
        if (!PromptOverlay.IsVisible && !IsDraggingMedia && HandleViewShortcut(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (IsDraggingMedia) CancelMediaDrag();
            else if (PromptOverlay.IsVisible) OnCancelPrompt(sender, e);
            else Close();
        }
        else if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None &&
            !SearchBox.IsKeyboardFocusWithin && !PromptOverlay.IsVisible && _selectionCount > 0)
        {
            e.Handled = true;
            PromptDeleteSelection();
        }
        else if (e.Key == Key.F5 && !PromptOverlay.IsVisible)
        {
            e.Handled = true;
            await LoadFilesAsync();
        }
        else if (e.KeyModifiers == CommandKey && !PromptOverlay.IsVisible && !SearchBox.IsKeyboardFocusWithin && !IsDraggingMedia)
        {
            if (e.Key == Key.E && _selectionCount == 1)
            {
                e.Handled = true;
                EditSelection();
            }
            else if (e.Key == Key.C && _selectionCount > 0)
            {
                e.Handled = true;
                CopySelection();
            }
            else if (e.Key == Key.A)
            {
                e.Handled = true;
                foreach (var entry in _entries) entry.IsSelected = true;
                _selectionAnchor = _entries.FirstOrDefault();
                UpdateSelection();
            }
        }
    }
}

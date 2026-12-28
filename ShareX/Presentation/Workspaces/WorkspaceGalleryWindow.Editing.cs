// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using Avalonia.Controls;
using Avalonia.Interactivity;
using ShareX.HelpersLib;
using ShareX.ImageEditor.Integration;
using ShareX.ImageEditor.Presentation.ViewModels;
using ShareX.ImageEditor.Presentation.Views;
using ShareX.Tools;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ShareX;

public partial class WorkspaceGalleryWindow
{
    private bool _editing;

    private void UpdateEditButton()
    {
        EditButton.IsEnabled = _selectionCount == 1 && !_editing && !_importing;
        var entry = _selectionCount == 1 ? _entries.First(x => x.IsSelected) : null;
        EditLabel.Text = entry?.IsVideo == true ? "Recortar vídeo" :
            entry?.Item.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) == true ? "Recortar GIF" : "Editar";
    }

    private void OnEdit(object? sender, RoutedEventArgs e) => EditSelection();

    private async void EditSelection()
    {
        if (!EditButton.IsEnabled || IsDraggingMedia || PromptOverlay.IsVisible || _selectionCount != 1) return;
        var entry = _entries.First(x => x.IsSelected);
        string path = entry.Item.FilePath;
        if (!File.Exists(path))
        {
            ShowNotice("El archivo ya no está disponible. Pulsa F5 para actualizar la galería.");
            return;
        }

        _editing = true;
        UpdateEditButton();
        try
        {
            var settings = TaskSettings.GetDefaultTaskSettings();
            void Notify() => TaskHelpers.PlayNotificationSoundAsync(NotificationSound.ActionCompleted, settings);
            Window editor;
            if (entry.IsVideo)
            {
                var options = settings.CaptureSettings.FFmpegOptions;
                editor = new VideoTrimmerWindow(options.FFmpegPath, path, Notify,
                    () => TaskHelpers.CheckFFmpeg(settings) ? options.FFmpegPath : null);
            }
            else if (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                editor = new AnimatedGifTrimmerWindow(path, Notify);
            else
            {
                var bitmap = await Task.Run(() => SkiaImageHelpers.LoadImage(path));
                if (_closed || bitmap == null)
                {
                    bitmap?.Dispose();
                    if (!_closed) ShowNotice("No se pudo leer la imagen.");
                    return;
                }
                ImageEditorIntegration.Initialize();
                var window = new EditorWindow(settings.ToolsSettingsReference.ImageEditorOptions)
                {
                    RequestedThemeVariant = RequestedThemeVariant
                };
                window.LoadImage(bitmap); // The editor takes ownership.
                var vm = (MainViewModel)window.DataContext!;
                vm.ImageFilePath = path;
                vm.ShowFileMenu = true;
                vm.ShowTaskButtons = false;
                vm.ShowBottomToolbar = true;
                vm.ShowStartScreen = false;
                vm.HasHostSaveHandler = vm.HasHostSaveAsHandler = true;
                vm.SaveRequested += () => SaveEdit(window, vm, saveAs: false);
                vm.SaveAsRequested += () => SaveEdit(window, vm, saveAs: true);
                editor = window;
            }

            TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            editor.Closed += (_, _) => closed.TrySetResult();
            editor.Show();
            Hide();
            await closed.Task;
            if (_closed || ApplicationLifecycle.IsClosing) return;
            if (!IsVisible) Show();
            Activate();
            await LoadFilesAsync();
            int index = _entries.FindIndex(x => x.Item.FilePath == path);
            if (index >= 0) MediaRows.ScrollIntoView(index / _columns);
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            if (!_closed) ShowNotice("No se pudo abrir el editor. " + ex.Message);
        }
        finally
        {
            _editing = false;
            if (!_closed) UpdateEditButton();
        }
    }

    private static Task<string?> SaveEdit(EditorWindow window, MainViewModel vm, bool saveAs)
    {
        using var bitmap = window.GetResultBitmap();
        if (bitmap == null) return Task.FromResult<string?>(null);
        string? path = vm.ImageFilePath;
        try
        {
            if (saveAs || string.IsNullOrEmpty(path) || !SkiaImageHelpers.TryGetImageFormat(path, out _))
            {
                if (string.IsNullOrEmpty(path)) path = "imagen.png";
                if (!SkiaImageHelpers.TryGetImageFormat(path, out _)) path = Path.ChangeExtension(path, ".png");
                path = SkiaImageHelpers.SaveImageFileDialog(bitmap, path, useLastDirectory: false);
                if (string.IsNullOrEmpty(path)) return Task.FromResult<string?>(null);
            }
            else
            {
                // Finish encoding beside the original before replacing it on an explicit Save.
                string temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}{Path.GetExtension(path)}");
                try
                {
                    if (!SkiaImageHelpers.SaveImage(bitmap, temp)) return Task.FromResult<string?>(null);
                    File.Move(temp, path, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
            vm.ImageFilePath = path;
            vm.IsDirty = false;
            return Task.FromResult<string?>(path);
        }
        catch (Exception ex)
        {
            DebugHelper.WriteException(ex);
            AvaloniaUI.MessageBox.Show(window, ex.Message, "No se pudo guardar la imagen");
            return Task.FromResult<string?>(null);
        }
    }
}

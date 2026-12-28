// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ShareX.HistoryLib.Tests;

public sealed class WorkspaceCatalogTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ShareX-workspaces-");

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("folder/child")]
    [InlineData("../other")]
    [InlineData("folder.")]
    public void NewSpaceIsOneChildOfTheChosenDirectory(string name)
    {
        Assert.Throws<ArgumentException>(() => WorkspaceCatalog.NewFolderPath(_root.FullName, name));
    }

    [Fact]
    public async Task RecycleOnlySubmitsConfirmedMediaOnceAndKeepsGoingAfterFailures()
    {
        string photo = Write(_root.FullName, "foto.PNG");
        string movie = Write(_root.FullName, "vídeo.mp4");
        string missing = Path.Combine(_root.FullName, "missing.png");
        string locked = Write(_root.FullName, "locked.jpg");
        string denied = Write(_root.FullName, "denied.webm");
        string notes = Write(_root.FullName, "notes.txt");
        string partial = Write(_root.FullName, $"clip-recording-{Guid.NewGuid():N}.mp4");
        List<string> submitted = [];
        ApartmentState? apartment = null;
        var failed = await WorkspaceCatalog.RecycleMediaAsync(
            [missing, photo, locked, denied, notes, partial, movie, photo], path =>
            {
                apartment ??= Thread.CurrentThread.GetApartmentState();
                submitted.Add(path);
                if (path == denied) throw new UnauthorizedAccessException();
                return path != locked;
            });

        if (OperatingSystem.IsWindows()) Assert.Equal(ApartmentState.STA, apartment);
        Assert.Equal(new[] { photo, locked, denied, movie }, submitted);
        Assert.Equal(new[] { missing, locked, denied, notes, partial }, failed);
        // A simulated refusal must never cause a fallback to permanent deletion.
        Assert.All(new[] { photo, movie, locked, denied, notes, partial }, path => Assert.True(File.Exists(path)));
    }

    [Fact]
    public void ImportCopiesMediaOnlyAndKeepsTheOriginals()
    {
        string destination = _root.CreateSubdirectory("Destino").FullName;
        string photo = Write(_root.FullName, "foto.PNG");
        string video = Write(_root.FullName, "vídeo.mp4");
        string notes = Write(_root.FullName, "notes.txt");
        string partial = Write(_root.FullName, $"clip-recording-{Guid.NewGuid():N}.mp4");
        string local = Write(destination, "a.jpg");
        var result = WorkspaceCatalog.TransferMedia(destination, [photo, video, notes, partial, local, photo], WorkspaceTransfer.Copy);
        Assert.Equal(2, result.Transferred);
        Assert.Equal(4, result.Skipped);
        Assert.Equal(0, result.Failed);
        Assert.Equal(3, Directory.GetFiles(destination).Length);
        foreach (string original in new[] { photo, video })
        {
            Assert.Equal(File.ReadAllBytes(original), File.ReadAllBytes(Path.Combine(destination, Path.GetFileName(original))));
        }
    }

    [Fact]
    public void ImportDoesNotOverwriteFilesOrCollideWithFolders()
    {
        string destination = _root.CreateSubdirectory("Destino").FullName;
        string first = Write(_root.FullName, "foto.png");
        string second = Write(_root.CreateSubdirectory("Otra").FullName, "foto.png");
        File.WriteAllText(second, "second");
        string existing = Write(destination, "foto.png");
        File.WriteAllText(existing, "original");
        Directory.CreateDirectory(Path.Combine(destination, "foto (2).png"));
        var result = WorkspaceCatalog.TransferMedia(destination, [first, second], WorkspaceTransfer.Copy);
        Assert.Equal(2, result.Transferred);
        Assert.Equal("original", File.ReadAllText(existing));
        Assert.Equal("test", File.ReadAllText(Path.Combine(destination, "foto (3).png")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(destination, "foto (4).png")));
        Assert.Empty(Directory.GetFiles(destination, "*.tmp"));
    }

    [Fact]
    public void ImportContinuesAfterMissingSourceAndDoesNotRecreateAnUnavailableWorkspace()
    {
        string video = Write(_root.FullName, "clip.mp4");
        string destination = _root.CreateSubdirectory("Destino").FullName;
        var result = WorkspaceCatalog.TransferMedia(destination, [Path.Combine(_root.FullName, "missing.png"), video], WorkspaceTransfer.Copy);
        Assert.Equal(1, result.Transferred);
        Assert.Equal(1, result.Failed);
        Assert.Equal("clip.mp4", Path.GetFileName(Assert.Single(Directory.GetFiles(destination))));
        string missing = Path.Combine(_root.FullName, "unlinked");
        Assert.Equal(1, WorkspaceCatalog.TransferMedia(missing, [video], WorkspaceTransfer.Copy).Failed);
        Assert.False(Directory.Exists(missing));
        Assert.Equal(1, WorkspaceCatalog.TransferMedia(missing, [video], WorkspaceTransfer.Move).Failed);
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void MovingMixedSelectionSkipsLocalFilesAndContinuesAfterErrors()
    {
        string destination = _root.CreateSubdirectory("Destino").FullName;
        string image = Write(_root.FullName, "foto.png");
        string video = Write(_root.FullName, "vídeo.mp4");
        string local = Write(destination, "foto.png");
        File.WriteAllText(local, "keep");
        string missing = Path.Combine(_root.FullName, "missing.mp4");
        var result = WorkspaceCatalog.TransferMedia(destination, [image, local, missing, video, image], WorkspaceTransfer.Move);
        Assert.Equal(2, result.Transferred);
        Assert.Equal(2, result.Skipped);
        Assert.Equal(1, result.Failed);
        Assert.False(File.Exists(image));
        Assert.False(File.Exists(video));
        Assert.Equal("keep", File.ReadAllText(local));
        Assert.Equal("test", File.ReadAllText(Path.Combine(destination, "foto (2).png")));
        Assert.Equal("test", File.ReadAllText(Path.Combine(destination, "vídeo.mp4")));
    }

    [Fact]
    public void RenameKeepsTheFolderAndExtensionAndNeverReplacesAnotherFile()
    {
        string source = Write(_root.FullName, "original.MP4");
        string other = Write(_root.FullName, "otro.MP4");
        File.WriteAllText(other, "keep");
        Assert.Throws<IOException>(() => WorkspaceCatalog.RenameMediaFile(source, "otro"));
        Assert.Equal("keep", File.ReadAllText(other));
        Assert.Equal("test", File.ReadAllText(source));
        string renamed = WorkspaceCatalog.RenameMediaFile(source, "Prueba 1.mp4");
        Assert.Equal(Path.Combine(_root.FullName, "Prueba 1.MP4"), renamed);
        Assert.False(File.Exists(source));
        Assert.Equal("test", File.ReadAllText(renamed));
        Assert.Equal(renamed, WorkspaceCatalog.RenameMediaFile(renamed, "Prueba 1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("  ")]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("nested/file")]
    [InlineData("name.")]
    public void RenameRejectsPathsAndEmptyNames(string name)
    {
        string source = Write(_root.FullName, "capture.png");
        Assert.Throws<ArgumentException>(() => WorkspaceCatalog.RenameMediaFile(source, name));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void ExistingFoldersAreDeduplicatedAndTheActivePathRoundTripsLiterally()
    {
        WorkspaceCatalog catalog = new();
        string folder = WorkspaceCatalog.NewFolderPath(_root.FullName, "  Cliente %y  ");
        Directory.CreateDirectory(folder);
        catalog.SelectFolder(folder);
        catalog.SelectFolder(folder + Path.DirectorySeparatorChar);
        var restored = JsonConvert.DeserializeObject<WorkspaceCatalog>(JsonConvert.SerializeObject(catalog))!;
        Assert.Equal(Path.Combine(_root.FullName, "Cliente %y"), restored.ActiveFolder);
        Assert.Equal(folder, Assert.Single(restored.Folders));
        Assert.Throws<DirectoryNotFoundException>(() => restored.SelectFolder(Path.Combine(folder, "missing")));
        Assert.Equal(folder, restored.ActiveFolder);
        restored.SelectFolder(null);
        Assert.Null(restored.ActiveFolder);
        Assert.Single(restored.Folders);
    }

    [Fact]
    public void UnlinkingOnlyDropsTheActiveLinkAndKeepsItsFilesAvailableForRelinking()
    {
        WorkspaceCatalog catalog = new();
        string other = _root.CreateSubdirectory("A").FullName;
        string active = _root.CreateSubdirectory("B").FullName;
        string file = Write(active, "capture.png");
        catalog.SelectFolder(other);
        catalog.SelectFolder(active);

        Assert.True(catalog.UnlinkActive());
        Assert.Null(catalog.ActiveFolder);
        Assert.Equal(other, Assert.Single(catalog.Folders));
        Assert.True(Directory.Exists(active));
        Assert.Equal("test", File.ReadAllText(file));

        Assert.False(catalog.UnlinkActive());
        Assert.Equal(other, Assert.Single(catalog.Folders));
        catalog.SelectFolder(active);
        Assert.Equal(active, catalog.ActiveFolder);
        Assert.Equal(new[] { other, active }, catalog.Folders);
    }

    [Fact]
    public void FolderViewIsShallowAndAllViewIncludesExistingHistoryExactlyOnce()
    {
        string a = _root.CreateSubdirectory("A").FullName;
        string b = _root.CreateSubdirectory("B").FullName;
        string screenshot = Write(a, "capture.PNG");
        string movie = Write(b, "recording.mp4");
        string old = Write(_root.FullName, "old.gif");
        Write(a, "notes.txt");
        Write(a, $"demo-recording-{Guid.NewGuid():N}.mp4");
        Write(Directory.CreateDirectory(Path.Combine(a, "nested")).FullName, "other.png");
        File.SetLastWriteTimeUtc(movie, DateTime.UtcNow.AddMinutes(-5));
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-10));
        List<string> errors = [];
        Assert.Equal(screenshot, Assert.Single(WorkspaceCatalog.ReadMedia([a], [], errors, default)).FullName);
        string missing = Path.Combine(_root.FullName, "offline");
        var files = WorkspaceCatalog.ReadMedia([a, b, missing], [old, screenshot, movie, old, ""], errors, default);
        Assert.Equal(new[] { screenshot, movie, old }, files.Select(f => f.FullName));
        Assert.Equal(missing, Assert.Single(errors));
    }

    [Fact]
    public void InterruptedFolderScanStopsBeforeVisitingTheNextWorkspace()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            WorkspaceCatalog.ReadMedia([_root.FullName], [], new List<string>(), cancellation.Token));
    }

    private static string Write(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "test");
        return path;
    }

    public void Dispose() => _root.Delete(recursive: true);
}

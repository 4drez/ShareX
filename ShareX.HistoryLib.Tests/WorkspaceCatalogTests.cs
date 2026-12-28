// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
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
    public void ExistingFoldersAreDeduplicatedAndTheActivePathRoundTripsLiterally()
    {
        WorkspaceCatalog catalog = new();
        string folder = WorkspaceCatalog.NewFolderPath(_root.FullName, "  Cliente %y  ");
        Directory.CreateDirectory(folder);
        catalog.SelectFolder(folder);
        catalog.SelectFolder(folder + Path.DirectorySeparatorChar);
        var restored = JsonSerializer.Deserialize<WorkspaceCatalog>(JsonSerializer.Serialize(catalog))!;
        Assert.Equal(Path.Combine(_root.FullName, "Cliente %y"), restored.ActiveFolder);
        Assert.Equal(folder, Assert.Single(restored.Folders));
        Assert.Throws<DirectoryNotFoundException>(() => restored.SelectFolder(Path.Combine(folder, "missing")));
        Assert.Equal(folder, restored.ActiveFolder);
        restored.SelectFolder(null);
        Assert.Null(restored.ActiveFolder);
        Assert.Single(restored.Folders);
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

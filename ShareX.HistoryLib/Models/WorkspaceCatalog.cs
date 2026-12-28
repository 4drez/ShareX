// SPDX-License-Identifier: GPL-3.0-or-later

#nullable enable

using ShareX.HelpersLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ShareX.HistoryLib;

public sealed record MediaImportResult(int Copied, int Skipped, int Failed, string? FirstError);

/// <summary>Only the registered folders and the destination are persisted. "All" is a view, never a destination.</summary>
public sealed class WorkspaceCatalog
{
    private static readonly StringComparer Paths = Path.DirectorySeparatorChar == '\\'
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public string[] Folders { get; set; } = [];
    public string? ActiveFolder { get; set; }

    public void SelectFolder(string? folder)
    {
        if (folder == null)
        {
            ActiveFolder = null;
            return;
        }

        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException(nameof(folder));
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);

        string? known = Folders.FirstOrDefault(x => Paths.Equals(path, x));
        if (known == null) Folders = [.. Folders, path];
        ActiveFolder = known ?? path;
    }

    /// <summary>Remove the active link without changing the directory or any of its files.</summary>
    public bool UnlinkActive()
    {
        if (ActiveFolder is not string active) return false;

        Folders = Folders.Where(folder => !Paths.Equals(folder, active)).ToArray();
        ActiveFolder = null;
        return true;
    }

    private static string ValidName(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name is "." or ".." || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetFileName(name) != name)
            throw new ArgumentException(nameof(name));
        return name;
    }

    public static string NewFolderPath(string parent, string name) =>
        Path.Combine(Path.GetFullPath(parent), ValidName(name));

    public static string RenameMediaFile(string path, string name)
    {
        if (!Path.IsPathFullyQualified(path) || !IsMedia(path)) throw new ArgumentException(nameof(path));
        string extension = Path.GetExtension(path);
        name = name.Trim();
        if (name == Path.GetFileNameWithoutExtension(path)) return path;
        if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length];
        string destination = Path.Combine(Path.GetDirectoryName(path)!, ValidName(name) + extension);
        if (!IsMedia(destination)) throw new ArgumentException(nameof(name));

        // Never overwrite a file that arrived between opening the dialog and saving.
        if (path != destination) File.Move(path, destination, overwrite: false);
        return destination;
    }

    /// <summary>Copy local media into one fixed destination without starting any upload or capture tasks.</summary>
    public static MediaImportResult ImportMedia(string destination, IEnumerable<string> sources)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        HashSet<string> seen = new(Paths);
        int copied = 0, skipped = 0, failed = 0;
        string? firstError = null;
        foreach (string source in sources)
        {
            try
            {
                if (!Path.IsPathFullyQualified(source) || !IsMedia(source))
                {
                    skipped++;
                    continue;
                }

                string path = Path.GetFullPath(source);
                if (!seen.Add(path) || Paths.Equals(Path.GetDirectoryName(path), folder))
                {
                    skipped++;
                    continue;
                }

                CopyMediaFile(path, folder);
                copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                failed++;
                firstError ??= Path.GetFileName(source) + " · " + ex.Message;
            }
        }
        return new(copied, skipped, failed, firstError);
    }

    private static void CopyMediaFile(string source, string folder)
    {
        // Keep partial video files out of gallery scans until the copy is complete.
        string temp = Path.Combine(folder, $".sharex-{Guid.NewGuid():N}.tmp");
        using FileStream input = File.OpenRead(source);
        if (input.Length == 0) throw new IOException("El archivo está vacío.");
        FileStream output = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output) input.CopyTo(output);
            string stem = Path.GetFileNameWithoutExtension(source);
            string extension = Path.GetExtension(source);
            for (int n = 1; ; n++)
            {
                string name = n == 1 ? Path.GetFileName(source) : $"{stem} ({n}){extension}";
                string target = Path.Combine(folder, name);
                try
                {
                    File.Move(temp, target, overwrite: false);
                    return;
                }
                catch (IOException) when (File.Exists(target) || Directory.Exists(target))
                {
                    // A concurrent import may have claimed this name.
                }
            }
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>Read only the top level of each folder. Never import files into the history database.</summary>
    public static FileInfo[] ReadMedia(IEnumerable<string> folders, IEnumerable<string> history,
        ICollection<string> unavailable, CancellationToken token)
    {
        Dictionary<string, FileInfo> media = new(Paths);
        foreach (string folder in folders.Distinct(Paths))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles())
                {
                    token.ThrowIfCancellationRequested();
                    if (IsMedia(file.Name) && file.Length > 0) media.TryAdd(file.FullName, file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                unavailable.Add(folder);
            }
        }

        foreach (string path in history)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !IsMedia(path) ||
                media.ContainsKey(path) || !File.Exists(path)) continue;

            FileInfo file = new(path);
            if (file.Exists) media.TryAdd(file.FullName, file);
        }

        token.ThrowIfCancellationRequested();
        return media.Values.OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenBy(file => file.FullName, Paths).ToArray();
    }

    public static bool IsMedia(string path)
    {
        if (!FileHelpers.IsImageFile(path) && !FileHelpers.IsVideoFile(path)) return false;

        // Native recording writes to <name>-recording-<guid> until the file is finalized.
        const string marker = "-recording-";
        ReadOnlySpan<char> stem = Path.GetFileNameWithoutExtension(path.AsSpan());
        int markerIndex = stem.Length - marker.Length - 32;
        return markerIndex < 0 || !stem[markerIndex..].StartsWith(marker, StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(stem[^32..], "N", out _);
    }
}

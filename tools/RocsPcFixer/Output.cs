using System.IO.Compression;
using System.Text;

namespace RocsPcFixer;

/// <summary>Everything that writes: the backup, the collection, the Illegal folder, and undo.</summary>
internal sealed class Output(string root, string results, Action<string, int, int> progress)
{
    private const string BackupPrefix = "Backup of originals";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true); // Excel and Notepad need the mark for the Japanese names

    public string IllegalFolder => Path.Combine(results, "Illegal");

    private static string Stamp => DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");

    /// <summary>The untouched originals of every file about to be replaced. It's read back in full before anything is replaced.</summary>
    public string Backup(IReadOnlyList<Entry> changed)
    {
        Directory.CreateDirectory(results);
        var file = Path.Combine(results, $"{BackupPrefix} {Stamp}.zip");
        using (var zip = new ZipArchive(new FileStream(file, FileMode.CreateNew), ZipArchiveMode.Create))
            for (var i = 0; i < changed.Count; i++)
            {
                using (var s = zip.CreateEntry(changed[i].Path).Open()) s.Write(changed[i].Original);
                progress("Backing up", i + 1, changed.Count);
            }
        using (var zip = ZipFile.OpenRead(file))
        {
            if (zip.Entries.Count != changed.Count) throw new IOException("The backup is incomplete. Nothing in the collection was changed.");
            foreach (var e in changed)
                if (zip.GetEntry(e.Path) is not { } entry || !Read(entry).AsSpan().SequenceEqual(e.Original))
                    throw new IOException("The backup didn't read back correctly. Nothing in the collection was changed.");
        }
        return file;
    }

    /// <summary>Puts the legal versions in the collection. A file that changed since it was checked is left alone.</summary>
    public (int Replaced, List<string> Skipped) Replace(IReadOnlyList<Entry> changed, CancellationToken stop)
    {
        var (replaced, skipped) = (0, new List<string>());
        for (var i = 0; i < changed.Count && !stop.IsCancellationRequested; i++)
        {
            var e = changed[i];
            var file = Collection.FullPath(root, e.Path);
            try
            {
                if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(e.Original)) skipped.Add($"{e.Path}: changed while the fixer was running");
                else { WriteFile(file, e.Result!); replaced++; }
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { skipped.Add($"{e.Path}: {x.Message}"); }
            progress("Replacing", i + 1, changed.Count);
        }
        return (replaced, skipped);
    }

    // written next to it and then swapped in, so a crash or a full disk never leaves half a Pokémon behind
    private static void WriteFile(string file, byte[] data)
    {
        var temp = file + ".fixing";
        try
        {
            File.WriteAllBytes(temp, data);
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(data)) throw new IOException("the new file didn't read back correctly");
            File.Move(temp, file, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>
    /// Copies of what still needs something, in Illegal\Tracker and Illegal\Unfixed. Copies from an earlier run that aren't needed any
    /// more are removed, but only when they're still exactly the file the fixer put there. Anything edited stays.
    /// </summary>
    public int WriteIllegal(IReadOnlyList<Entry> all, bool rebuild)
    {
        var left = all.Where(e => e.Status is Status.Tracker or Status.Unfixed).ToList();
        var wanted = left.ToDictionary(e => $"{e.Status}/{e.Path}", StringComparer.OrdinalIgnoreCase);
        var known = all.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        var edited = 0;
        foreach (var kind in new[] { nameof(Status.Tracker), nameof(Status.Unfixed) })
        {
            var folder = Path.Combine(IllegalFolder, kind);
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(folder, file).Replace('\\', '/');
                if (known.TryGetValue(rel, out var e) && File.ReadAllBytes(file).AsSpan().SequenceEqual(e.Original))
                {
                    if (wanted.ContainsKey($"{kind}/{rel}")) continue;
                    File.Delete(file);
                    for (var d = Path.GetDirectoryName(file)!; d.Length >= folder.Length && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d)!) Directory.Delete(d);
                }
                else edited++;
            }
        }
        Directory.CreateDirectory(IllegalFolder);
        foreach (var (rel, e) in wanted)
        {
            var file = Collection.FullPath(IllegalFolder, rel);
            if (File.Exists(file)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, e.Original);
        }
        File.WriteAllText(Path.Combine(IllegalFolder, Notes.NeedsName), Notes.Needs(left, rebuild), Utf8);
        return edited;
    }

    public string WriteReport(IEnumerable<Entry> entries, string name)
    {
        Directory.CreateDirectory(results);
        var file = Path.Combine(results, $"{name} {Stamp}.csv");
        File.WriteAllText(file, Notes.Report(entries), Utf8);
        return file;
    }

    // ---- undo

    public string? NewestBackup() => Directory.Exists(results)
        ? Directory.GetFiles(results, BackupPrefix + "*.zip").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
        : null;

    public (int Restored, List<string> Skipped) Restore(string backup)
    {
        var (restored, skipped, i) = (0, new List<string>(), 0);
        using var zip = ZipFile.OpenRead(backup);
        var inside = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            var file = Path.GetFullPath(Collection.FullPath(root, entry.FullName));
            // only files the collection has: a changed zip can't put anything anywhere else
            if (!file.StartsWith(inside, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) skipped.Add($"{entry.FullName}: not in the collection");
            else
                try { WriteFile(file, Read(entry)); restored++; }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { skipped.Add($"{entry.FullName}: {x.Message}"); }
            progress("Putting back", ++i, zip.Entries.Count);
        }
        return (restored, skipped);
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }
}

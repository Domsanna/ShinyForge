using System.IO.Compression;
using System.Text;

namespace RocsPcFixer;

/// <summary>Everything that writes: the backup, the collection, the Illegal folder, and undo.</summary>
internal sealed class Output(string root, string results, Action<string, int, int> progress)
{
    private const string BackupPrefix = "Backup of originals";
    private const string Unfinished = " (unfinished)"; // in a backup's name until every file in it has been replaced, so Undo knows a later run carried on from it
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true); // Excel and Notepad need the mark for the Japanese names

    public string IllegalFolder => Path.Combine(results, "Illegal");

    private static string Stamp => DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");

    /// <summary>The untouched originals of every file about to be replaced. It's read back in full before anything is replaced.</summary>
    public string Backup(IReadOnlyList<Entry> changed)
    {
        Directory.CreateDirectory(results);
        var file = Path.Combine(results, $"{BackupPrefix} {Stamp}{Unfinished}.zip");
        var temp = file + ".writing"; // named .zip only once it's complete, so Undo never finds half a backup
        using (var zip = new ZipArchive(new FileStream(temp, FileMode.CreateNew), ZipArchiveMode.Create))
            for (var i = 0; i < changed.Count; i++)
            {
                using (var s = zip.CreateEntry(changed[i].Path).Open()) s.Write(changed[i].Original);
                progress("Backing up", i + 1, changed.Count);
            }
        using (var zip = ZipFile.OpenRead(temp))
        {
            if (zip.Entries.Count != changed.Count) throw new IOException("The backup is incomplete. Nothing in the collection was changed.");
            foreach (var e in changed)
                if (zip.GetEntry(e.Path) is not { } entry || !Read(entry).AsSpan().SequenceEqual(e.Original))
                    throw new IOException("The backup didn't read back correctly. Nothing in the collection was changed.");
        }
        File.Move(temp, file);
        return file;
    }

    /// <summary>Takes the unfinished mark off a backup's name. If that fails the mark stays, and Undo only puts back more than it had to.</summary>
    public static string MarkFinished(string backup)
    {
        if (!IsUnfinished(backup)) return backup;
        var name = Path.GetFileNameWithoutExtension(backup);
        var file = Path.Combine(Path.GetDirectoryName(backup)!, name[..^Unfinished.Length] + ".zip");
        try { File.Move(backup, file); return file; }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return backup; }
    }

    private static bool IsUnfinished(string backup) => Path.GetFileNameWithoutExtension(backup).EndsWith(Unfinished, StringComparison.Ordinal);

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

    /// <summary>
    /// The backups Undo puts back, newest first: the last run's, and those of unfinished runs right before it. A run that carries on
    /// after one that stopped only backs up what was left, so its own backup isn't all of it.
    /// </summary>
    public List<string> BackupsToUndo()
    {
        if (!Directory.Exists(results)) return [];
        var all = Directory.GetFiles(results, BackupPrefix + "*.zip").OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        return all.Take(1).Concat(all.Skip(1).TakeWhile(IsUnfinished)).ToList();
    }

    /// <summary>Puts the originals back. A file that's in more than one backup gets the newest: that's what it was before it was last replaced.</summary>
    public (int Restored, List<string> Skipped) Restore(IReadOnlyList<string> backups)
    {
        var (restored, skipped, done) = (0, new List<string>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        foreach (var backup in backups) restored += Restore(backup, done, skipped);
        // all put back: a later run doesn't carry on from these any more
        if (skipped.Count == 0) foreach (var backup in backups) MarkFinished(backup);
        return (restored, skipped);
    }

    private int Restore(string backup, HashSet<string> done, List<string> skipped)
    {
        var (restored, i) = (0, 0);
        using var zip = ZipFile.OpenRead(backup);
        var inside = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            progress("Putting back", ++i, zip.Entries.Count);
            if (!done.Add(entry.FullName)) continue;
            var file = Path.GetFullPath(Collection.FullPath(root, entry.FullName));
            // only files the collection has: a changed zip can't put anything anywhere else
            if (!file.StartsWith(inside, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) skipped.Add($"{entry.FullName}: not in the collection");
            else
                try { WriteFile(file, Read(entry)); restored++; }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { skipped.Add($"{entry.FullName}: {x.Message}"); }
        }
        return restored;
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }
}

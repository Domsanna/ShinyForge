using System.Text.RegularExpressions;
using PKHeX.Core;

namespace RocsPcFixer;

/// <summary>Finds the RoCs-PC folder and reads its Pokémon files.</summary>
internal static partial class Collection
{
    [GeneratedRegex(@"^\d+ - Gen [IVX]+ - ")]
    private static partial Regex GameFolder();

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pkm", ".pkx", ".pk1", ".pk2", ".pk3", ".pk4", ".pk5", ".pk6", ".pk7", ".pk8", ".pk9",
        ".pb7", ".pb8", ".pa8", ".pa9", ".ck3", ".xk3", ".bk4", ".rk4", ".xdpkm", ".colopkm", ".3gpkm",
    };

    /// <summary>The folder that holds the "NN - Gen ..." folders: this one, or one inside it (the zip unpacks into RoCs-PC-master\RoCs-PC-master).</summary>
    public static string? Normalize(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return null;
        try
        {
            dir = Path.GetFullPath(dir.Trim().Trim('"'));
            if (!Directory.Exists(dir)) return null;
            if (IsRoot(dir)) return dir;
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (IsRoot(sub)) return sub;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    // three, so a lone folder somebody copied out of the collection isn't taken for the whole of it
    private static bool IsRoot(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).Count(d => GameFolder().IsMatch(Path.GetFileName(d))) >= 3; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Every RoCs-PC folder next to the program or in the usual places.</summary>
    public static List<string> FindAll()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var places = new List<string?>
        {
            AppContext.BaseDirectory, Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)),
            Environment.CurrentDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(home, "Desktop"),
            Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), home,
        };
        try { places.AddRange(DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed or DriveType.Removable, IsReady: true }).Select(d => d.RootDirectory.FullName)); }
        catch (IOException) { }

        var found = new List<string>();
        void Add(string? d)
        {
            if (Normalize(d) is { } root && !found.Contains(root, StringComparer.OrdinalIgnoreCase)) found.Add(root);
        }
        foreach (var place in places.OfType<string>().Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Add(place);
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(place, "*roc*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true }))
                    Add(sub);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>
    /// Where the backup, the report and the Illegal folder go: next to the collection, never inside it. When the collection isn't in
    /// a RoCs-PC folder of its own they get one folder, so they don't end up loose on the desktop.
    /// </summary>
    public static string ResultsFolder(string root)
    {
        var parent = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar)) ?? root;
        return Path.GetFileName(parent).Contains("rocs", StringComparison.OrdinalIgnoreCase) ? parent : Path.Combine(parent, "RoCs-PC Fixer results");
    }

    public static List<string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(f => Extensions.Contains(Path.GetExtension(f)))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith('.'))
            .Order(StringComparer.Ordinal).ToList();

    public static string FullPath(string root, string rel) => Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));

    private const int Stored = 136, Gen5Party = 220, Gen4Party = 236;

    /// <summary>What PKHeX makes of a file, nothing repaired.</summary>
    public static PKM? Read(byte[] data, string path)
    {
        if (!EntityDetection.IsSizePlausible(data.Length)) return null;
        return FileUtil.TryGetPKM(data.ToArray(), out var pk, Path.GetExtension(path)) && pk.Species != 0 ? pk : null;
    }

    /// <summary>
    /// A few Gen IV event files have a stray "sanity" value in their header. PKHeX then reads them as the big-endian Battle
    /// Revolution format, and everything in them turns into nonsense. Read again as what they are, with that value cleared.
    /// </summary>
    public static PKM? ReadStrayHeader(byte[] data, PKM asRead)
    {
        if (asRead is not BK4 || asRead.ChecksumValid) return null;
        if (data.Length is Stored or Gen4Party)
        {
            // Gen IV and V share the stored size, and a checksum only covers what both have: a transferred one was met in Poké Transfer (30001)
            if (new PK5(data.ToArray()) is { ChecksumValid: true, Species: > 0 and <= 649, MetLocation: 30001 } five) { five.Sanity = 0; return five; }
            if (new PK4(data.ToArray()) is { ChecksumValid: true, Species: > 0 and <= 493 } four) { four.Sanity = 0; return four; }
        }
        else if (data.Length == Gen5Party && new PK5(data.ToArray()) is { ChecksumValid: true, Species: > 0 and <= 649 } party) { party.Sanity = 0; return party; }
        return null;
    }

    /// <summary>The file's bytes for a Pokémon, as long as the file it replaces (box or party size).</summary>
    public static byte[] Write(PKM pk, int size)
    {
        if (pk is GBPKM)
        {
            var gb = new byte[pk.SIZE_STORED];
            pk.WriteDecryptedDataStored(gb);
            return gb;
        }
        var data = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(data);
        return size >= pk.SIZE_PARTY ? data : data[..pk.SIZE_STORED];
    }
}

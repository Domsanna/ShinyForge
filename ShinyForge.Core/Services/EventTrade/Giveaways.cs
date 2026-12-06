using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>A Pokémon the bot gives away, and the file it came from.</summary>
public sealed record Giveaway(PKM Pk, string File)
{
    /// <summary>"Raichu (Alolan) ♀ ★": species, form when it has several, gender when it has two, ★ when shiny.</summary>
    public string Name => GiveawayCatalog.Describe(Pk, gender: true, number: false);
}

/// <summary>
/// Giveaway Pokémon from a RoCs-PC collection (RoC's PC: one legal file per Pokémon, one folder per game, named
/// "NN - Gen X - GAME Collection" and "... RNG &amp; Shiny"). The bot picks a random file from the folders of the game it
/// trades in and offers it only when PKHeX calls it legal.
/// </summary>
public static class Giveaways
{
    /// <summary>The RoCs-PC folders (their name after "NN - ") each ShinyForge game (GameCatalog id) takes its giveaways from.</summary>
    public static readonly IReadOnlyList<(string[] GameIds, string[] Folders)> Map = new (string[], string[])[]
    {
        (new[] { "gb_red", "gb_green", "gb_blue", "gb_yellow" }, new[] { "Gen I - RBY Collection {pk1}" }),
        (new[] { "gbc_gold", "gbc_silver", "gbc_crystal" }, new[] { "Gen II - GSC Collection {pk2}" }),
        (new[] { "gba_ruby", "gba_sapphire", "gba_emerald" }, new[] { "Gen III - RSE Collection" }),
        (new[] { "gba_firered", "gba_leafgreen", "sw_frlg_fr", "sw_frlg_lg" }, new[] { "Gen III - FRLG Collection" }),
        (new[] { "nds_diamond", "nds_pearl", "nds_platinum" }, new[] { "Gen IV - DPPt Collection", "Gen IV - RNG & Shiny" }),
        (new[] { "nds_heartgold", "nds_soulsilver" }, new[] { "Gen IV - HGSS Collection", "Gen IV - RNG & Shiny" }),
        (new[] { "nds_black", "nds_white" }, new[] { "Gen V - BW Collection", "Gen V - RNG & Shiny" }),
        (new[] { "nds_black2", "nds_white2" }, new[] { "Gen V - B2W2 Collection", "Gen V - RNG & Shiny" }),
        (new[] { "3ds_x", "3ds_y" }, new[] { "Gen VI - XY Collection", "Gen VI - RNG & Shiny" }),
        (new[] { "3ds_or", "3ds_as" }, new[] { "Gen VI - ORAS Collection", "Gen VI - RNG & Shiny" }),
        (new[] { "3ds_sun", "3ds_moon" }, new[] { "Gen VII - SM Collection", "Gen VII - RNG & Shiny" }),
        (new[] { "3ds_usun", "3ds_umoon" }, new[] { "Gen VII - USUM Collection", "Gen VII - RNG & Shiny" }),
        (new[] { "sw_lgp", "sw_lge" }, new[] { "Gen VII - LGPE Collection", "Gen VII - LGPE RNG & Shiny" }),
        (new[] { "sw_sword", "sw_shield" }, new[] { "Gen VIII - SWSH Collection", "Gen VIII - SWSH RNG & Shiny" }),
        (new[] { "sw_bd", "sw_sp" }, new[] { "Gen VIII - BDSP Collection", "Gen VIII - BDSP RNG & Shiny" }),
        (new[] { "sw_pla" }, new[] { "Gen VIII - PLA Collection", "Gen VIII - PLA RNG & Shiny" }),
        (new[] { "sw_scarlet", "sw_violet" }, new[] { "Gen IX - SV Collection", "Gen IX - SV RNG & Shiny" }),
        (new[] { "sw_za" }, new[] { "Gen IX - PLZA Collection", "Gen IX - PLZA Shinies" }),
    };

    /// <summary>Subfolders that hold no giveaways (save files, the old collection).</summary>
    private static readonly string[] Skip = { "Save Data", "zArchive" };

    public static string[] FolderNames(string gameId) => Map.FirstOrDefault(m => m.GameIds.Contains(gameId)).Folders ?? Array.Empty<string>();

    /// <summary>The ShinyForge game page of a trade bot version.</summary>
    public static string? GameIdOf(GameVersion v) => GameCatalog.All.FirstOrDefault(g => g.Versions.Contains(v))?.Id;

    /// <summary>A RoCs-PC folder holds "NN - Gen ..." folders (the zip unpacks into RoCs-PC-master\RoCs-PC-master - either works).</summary>
    public static string? Normalize(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;
        try
        {
            if (IsRoot(dir)) return dir;
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (IsRoot(sub)) return sub;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    private static bool IsRoot(string dir) =>
        Directory.EnumerateDirectories(dir).Any(d => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"^\d+ - Gen [IVX]+ - "));

    private static string? _found;

    /// <summary>The chosen RoCs-PC folder, else one found in Documents, Downloads or near the top of a fixed drive.</summary>
    public static string? FindRoot(string? configured)
    {
        if (Normalize(configured) is { } set) return set;
        if (_found != null && Directory.Exists(_found)) return _found;
        var places = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        try { places.AddRange(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName)); }
        catch { }
        foreach (var place in places.Where(Directory.Exists))
        {
            // the place itself, its folders and theirs (D:\Pokémon\RoCs-PC-master)
            foreach (var dir in Children(place).Prepend(place).SelectMany(d => Children(d).Prepend(d)))
                if (Path.GetFileName(dir).StartsWith("RoCs-PC", StringComparison.OrdinalIgnoreCase) && Normalize(dir) is { } root)
                    return _found = root;
        }
        return null;

        static IEnumerable<string> Children(string d)
        {
            try { return Directory.GetDirectories(d); } catch { return Array.Empty<string>(); }
        }
    }

    /// <summary>The game's RoCs-PC folders that exist under <paramref name="root"/>.</summary>
    public static List<string> Folders(string root, string gameId)
    {
        var dirs = Directory.GetDirectories(root);
        return FolderNames(gameId)
            .Select(name => dirs.FirstOrDefault(d => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"^\d+ - " + System.Text.RegularExpressions.Regex.Escape(name) + "$",
                                                                                               System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            .OfType<string>().ToList();
    }

    /// <summary>Every Pokémon file in the game's folders (not yet checked: <see cref="Load"/> does that).</summary>
    public static List<string> Files(string root, string gameId)
    {
        var files = new List<string>();
        foreach (var folder in Folders(root, gameId))
            files.AddRange(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => !Skip.Any(s => f.Contains(Path.DirectorySeparatorChar + s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                .Where(f => EntityDetection.IsSizePlausible(new FileInfo(f).Length)));
        return files;
    }

    /// <summary>The file as a Pokémon of <paramref name="v"/>'s format that PKHeX calls legal, else null and why.</summary>
    public static PKM? Load(string file, GameVersion v, out string why)
    {
        why = "";
        var context = v.Context;
        PKM? pk;
        try { pk = EntityFormat.GetFromBytes(File.ReadAllBytes(file), context); }
        catch (Exception e) { why = e.Message; return null; }
        if (pk == null || pk.Species == 0) { why = "not a Pokémon file"; return null; }
        if (pk.Context != context) { why = $"a {pk.Context} file, not {context}"; return null; }
        if (pk.IsEgg) { why = "an Egg"; return null; }
        var la = new LegalityAnalysis(pk);
        if (!la.Valid) { why = "not legal: " + la.Report().Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim(); return null; }
        pk.ResetPartyStats();
        return pk;
    }

    /// <summary>A random legal giveaway for the game (tries up to <paramref name="tries"/> files), else null.</summary>
    public static Giveaway? Pick(IReadOnlyList<string> files, GameVersion v, Random rng, Action<string>? skipped = null, int tries = 60)
    {
        if (files.Count == 0) return null;
        for (var i = 0; i < tries; i++)
        {
            var file = files[rng.Next(files.Count)];
            if (Load(file, v, out var why) is { } pk) return new Giveaway(pk, file);
            skipped?.Invoke($"{Path.GetFileName(file)}: {why}");
        }
        return null;
    }
}

using System.Text.RegularExpressions;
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
/// Giveaway Pokémon from a RoCs-PC collection (RoC's PC: one file per Pokémon, in folders named "NN - Gen X - GAME Collection",
/// "... RNG &amp; Shiny" / "... Shinies" and "... Events"). The bot reads every one of those folders that belongs to the game it
/// trades in, and offers a file only when PKHeX calls it legal.
/// </summary>
public static class Giveaways
{
    /// <summary>The abbreviations RoCs-PC folder names use, and the ShinyForge games (GameCatalog ids) each stands for.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Abbreviations = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["RBY"] = new[] { "gb_red", "gb_green", "gb_blue", "gb_yellow" },
        ["GSC"] = new[] { "gbc_gold", "gbc_silver", "gbc_crystal" },
        ["RSE"] = new[] { "gba_ruby", "gba_sapphire", "gba_emerald" },
        ["FRLG"] = new[] { "gba_firered", "gba_leafgreen", "sw_frlg_fr", "sw_frlg_lg" },
        ["XDCOLO"] = Array.Empty<string>(), // Colosseum and XD: no ShinyForge game
        ["DPPt"] = new[] { "nds_diamond", "nds_pearl", "nds_platinum" },
        ["HGSS"] = new[] { "nds_heartgold", "nds_soulsilver" },
        ["BW"] = new[] { "nds_black", "nds_white" },
        ["B2W2"] = new[] { "nds_black2", "nds_white2" },
        ["XY"] = new[] { "3ds_x", "3ds_y" },
        ["ORAS"] = new[] { "3ds_or", "3ds_as" },
        ["SM"] = new[] { "3ds_sun", "3ds_moon" },
        ["USUM"] = new[] { "3ds_usun", "3ds_umoon" },
        ["LGPE"] = new[] { "sw_lgp", "sw_lge" },
        ["SWSH"] = new[] { "sw_sword", "sw_shield" },
        ["BDSP"] = new[] { "sw_bd", "sw_sp" },
        ["PLA"] = new[] { "sw_pla" },
        ["SV"] = new[] { "sw_scarlet", "sw_violet" },
        ["PLZA"] = new[] { "sw_za" },
        ["ZA"] = new[] { "sw_za" },
    };

    private static readonly string[] Generations = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };
    private static readonly Regex FolderName = new(@"^(\d+) - Gen ([IVX]+) - (.+)$", RegexOptions.IgnoreCase);

    /// <summary>What a folder holds, in the order the bot prefers it (the Collection's plain Pokémon first).</summary>
    private enum Kind { Collection, Shiny, Events }

    /// <summary>
    /// Whether a RoCs-PC folder belongs to the game, by its name. A game abbreviation (SV, PLZA...) ties it to those games. A folder
    /// with only a generation ("Gen VIII - Events") is shared by that generation's games: each reads the files of its own format.
    /// Folders of Pokémon moved up from older games ("Gen V - Gen IV Poke Transfer") aren't the game's own and stay out.
    /// </summary>
    private static (Kind Kind, int Number, bool Shared)? Match(string folderName, Game game)
    {
        if (FolderName.Match(folderName) is not { Success: true } m) return null;
        if (Array.IndexOf(Generations, m.Groups[2].Value.ToUpperInvariant()) + 1 != game.Gen) return null;
        var rest = m.Groups[3].Value;
        Kind kind;
        if (Regex.IsMatch(rest, @"\bCollection\b", RegexOptions.IgnoreCase)) kind = Kind.Collection;
        else if (Regex.IsMatch(rest, @"\b(RNG|Shiny|Shinies)\b", RegexOptions.IgnoreCase)) kind = Kind.Shiny;
        else if (Regex.IsMatch(rest, @"\bEvents?\b", RegexOptions.IgnoreCase)) kind = Kind.Events;
        else return null;
        var named = Regex.Matches(rest, "[A-Za-z0-9]+").Select(w => w.Value).Where(Abbreviations.ContainsKey).ToList();
        if (named.Count > 0 && !named.Any(w => Abbreviations[w].Contains(game.Id))) return null;
        // no abbreviation: shared, when the name is only what it holds (not a game ShinyForge doesn't know: "Gen X - NEW Collection")
        var shared = named.Count == 0;
        if (shared && !Regex.IsMatch(rest, @"^(RNG|Shiny|Shinies|Events?)\b", RegexOptions.IgnoreCase)) return null;
        return (kind, int.Parse(m.Groups[1].Value), shared);
    }

    /// <summary>Subfolders that hold no giveaways (save files, the old collection).</summary>
    private static readonly string[] Skip = { "Save Data", "zArchive" };

    /// <summary>What the game's folders are called, for "looked for ..." messages: "Gen IX - SV Collection / RNG &amp; Shiny / Events".</summary>
    public static string LookedFor(string gameId) =>
        GameCatalog.All.FirstOrDefault(g => g.Id == gameId) is { Gen: > 0 } game
            ? $"Gen {Generations[game.Gen - 1]} - {Abbreviations.FirstOrDefault(a => a.Value.Contains(gameId)).Key} Collection / RNG & Shiny / Events"
            : "";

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
        Directory.EnumerateDirectories(dir).Any(d => Regex.IsMatch(Path.GetFileName(d), @"^\d+ - Gen [IVX]+ - "));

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

    /// <summary>The game's RoCs-PC folders under <paramref name="root"/>: Collection, RNG &amp; Shiny, then Events.</summary>
    public static List<string> Folders(string root, string gameId)
    {
        if (GameCatalog.All.FirstOrDefault(g => g.Id == gameId) is not { } game) return new();
        var found = Directory.GetDirectories(root)
            .Select(d => (Dir: d, Match: Match(Path.GetFileName(d), game)))
            .Where(x => x.Match != null)
            .Select(x => (x.Dir, x.Match!.Value.Kind, x.Match.Value.Number, x.Match.Value.Shared))
            .ToList();
        // "RBY Collection" and "RBY Collection {pk1}" hold the same Pokémon: the one PKHeX's file format is named for
        found.RemoveAll(x => found.Any(y => Tail(y.Dir).StartsWith(Tail(x.Dir) + " {", StringComparison.OrdinalIgnoreCase)));
        // a shared folder counts only when it has files for this game (Gen VII - Events has none for Let's Go)
        return found.Where(x => !x.Shared || FilesIn(x.Dir, game).Any())
            .OrderBy(x => x.Kind).ThenBy(x => x.Number).Select(x => x.Dir).ToList();

        static string Tail(string dir) => FolderName.Match(Path.GetFileName(dir)).Groups[3].Value;
    }

    /// <summary>Every Pokémon file in the game's folders (not yet checked: <see cref="Load"/> does that).</summary>
    public static List<string> Files(string root, string gameId) =>
        GameCatalog.All.FirstOrDefault(g => g.Id == gameId) is { } game
            ? Folders(root, gameId).SelectMany(d => FilesIn(d, game)).ToList()
            : new();

    private static IEnumerable<string> FilesIn(string folder, Game game)
    {
        var context = game.Versions[0].Context;
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !Skip.Any(s => f.Contains(Path.DirectorySeparatorChar + s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            .Where(f => IsFormat(f, context))
            .Where(f => EntityDetection.IsSizePlausible(new FileInfo(f).Length));
    }

    /// <summary>False for a file whose extension says it's another game's format (.pk8 in a folder read for Shining Pearl).</summary>
    private static bool IsFormat(string file, EntityContext context)
    {
        var ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
        if (!Regex.IsMatch(ext, @"^[pe][kab]\d$")) return true; // .pkm and the like: the contents tell
        return ext[1..] == context switch
        {
            EntityContext.Gen7b => "b7",
            EntityContext.Gen8a => "a8",
            EntityContext.Gen8b => "b8",
            EntityContext.Gen9a => "a9",
            _ => $"k{context.Generation}",
        };
    }

    /// <summary>The file as a Pokémon of <paramref name="v"/>'s format that PKHeX calls legal, else null and why.</summary>
    /// <param name="eggs">an Egg is fine too (one the user ticked); giveaways and the Pokédex trade leave them out</param>
    public static PKM? Load(string file, GameVersion v, out string why, bool eggs = false)
    {
        why = "";
        var context = v.Context;
        PKM? pk;
        try { pk = EntityFormat.GetFromBytes(File.ReadAllBytes(file), context); }
        catch (Exception e) { why = e.Message; return null; }
        if (pk == null || pk.Species == 0) { why = "not a Pokémon file"; return null; }
        if (pk.Context != context) { why = $"a {pk.Context} file, not {context}"; return null; }
        if (pk.IsEgg && !eggs) { why = "an Egg"; return null; }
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

using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// The Pokémon players trade to the bot, kept as PKHeX files in the "Received Pokémon" folder of the game the trade
/// happened in (GameFolders), named the way PKHeX names an export ("0037-01 ★ - Vulpix - 1A2B3C4D5E6F.pk9").
/// The board's pokeldn writes its files into a staging folder first; they are copied here under their names.
/// </summary>
public static class ReceivedPokemon
{
    /// <summary>A received Pokémon was saved (the file's full path) - the details window shows it.</summary>
    public static event Action<string>? Saved;

    /// <summary>The game's "Received Pokémon" folder (GameFolders).</summary>
    public static string FolderFor(GameVersion v) => GameFolders.Sub(v, GameFolders.Received);

    /// <summary>Where pokeldn writes what it receives during a session, before the files get their names.</summary>
    internal static string IncomingDir
    {
        get
        {
            var d = Directory.CreateDirectory(Path.Combine(EventTradeRunner.OutputDir, ".incoming"));
            try { d.Attributes |= FileAttributes.Hidden; } catch { }
            return d.FullName;
        }
    }

    /// <summary>"Shiny Vulpix (Alola)", "Pikachu", "Unown (Q)" - the file name without the number for duplicates.</summary>
    public static string NameOf(PKM pk)
    {
        var species = SpeciesText(pk.Species);
        var form = PokemonDetails.FormName(pk);
        return $"{(pk.IsShiny ? "Shiny " : "")}{species}{(form.Length > 0 ? $" ({form})" : "")}";
    }

    internal static string SpeciesText(ushort species)
    {
        try { return GameInfo.Strings.Species[species]; }
        catch { return $"Pokémon {species}"; }
    }

    /// <summary>Saves a received Pokémon in the game's folder under its name; returns the file, or null if it couldn't be saved.</summary>
    public static string? Save(PKM pk, GameVersion v)
    {
        try
        {
            var file = GameFolders.SavePokemon(pk, FolderFor(v));
            Saved?.Invoke(file);
            return file;
        }
        catch (Exception e) { AppPaths.Log("Received Pokémon: couldn't save one: " + e.Message); return null; }
    }

    /// <summary>
    /// Copies a file pokeldn wrote into the game's folder under the Pokémon's name (a file PKHeX can't read keeps its own
    /// name). Returns the new file, or null if it couldn't be copied.
    /// </summary>
    public static string? Store(string file, PKM? pk, GameVersion v)
    {
        try
        {
            pk ??= Read(file);
            string to;
            if (pk != null) to = GameFolders.SavePokemon(pk, FolderFor(v));
            else
            {
                var ext = Path.GetExtension(file).TrimStart('.');
                to = Unique(FolderFor(v), Path.GetFileNameWithoutExtension(file), ext.Length > 0 ? ext : "bin");
                File.Copy(file, to);
            }
            Saved?.Invoke(to);
            return to;
        }
        catch (Exception e) { AppPaths.Log($"Received Pokémon: couldn't keep {Path.GetFileName(file)}: {e.Message}"); return null; }
    }

    public static PKM? Read(string file)
    {
        // The extension says which games: a .pb8 (BD/SP) or .pa8 (Legends: Arceus) is the size of a Sword/Shield .pk8 and is
        // misread as one without it (PKHeX then calls a fine Pokémon illegal).
        try { return EntityFormat.GetFromBytes(File.ReadAllBytes(file), EntityFileExtension.GetContextFromExtension(Path.GetExtension(file))); }
        catch { return null; }
    }

    /// <summary>
    /// Sorts the files saved before game folders existed ("sv-20261206-121424-3.pk9", "20261126-181906 Koraidon.pk9" loose in
    /// Received, or left in the staging folder after a crash) into the game folders under the Pokémon's names. The file type
    /// says which pair of games it was traded in (pk9 = Scarlet or Violet); of the two, <paramref name="hint"/> (the game the
    /// trade bot is set to; the first one of the pair) decides, then the Pokémon's own game, then the first of the pair. Returns how many were moved.
    /// </summary>
    public static int Organize(params GameVersion[] hint)
    {
        var moved = 0;
        var loose = Directory.EnumerateFiles(EventTradeRunner.ReceivedDir).ToList();
        var incoming = Path.Combine(EventTradeRunner.OutputDir, ".incoming");
        if (Directory.Exists(incoming)) loose.AddRange(Directory.EnumerateFiles(incoming));
        foreach (var f in loose.OrderBy(File.GetLastWriteTimeUtc))
        {
            var pair = PairFor(Path.GetExtension(f));
            if (pair.Length == 0) continue; // not a Pokémon file
            var pk = Read(f);
            var game = hint.FirstOrDefault(pair.Contains) is { } h && h != default ? h
                     : pk != null && pair.Contains(pk.Version) ? pk.Version
                     : pair[0];
            try
            {
                var to = Unique(FolderFor(game), pk != null ? string.Concat(EntityFileNamer.GetName(pk).Split(Path.GetInvalidFileNameChars())) : Path.GetFileNameWithoutExtension(f),
                                Path.GetExtension(f).TrimStart('.'));
                File.Move(f, to); // keeps the file's time = when it was traded
                moved++;
            }
            catch (Exception e) { AppPaths.Log($"Received Pokémon: couldn't sort {Path.GetFileName(f)}: {e.Message}"); }
        }
        if (moved > 0) AppPaths.Log($"Received Pokémon: sorted {moved} older file(s) into game folders.");
        return moved;
    }

    /// <summary>The games a Pokémon file type is traded in (in the order a guess takes them).</summary>
    private static GameVersion[] PairFor(string ext) => ext.TrimStart('.').ToLowerInvariant() switch
    {
        "pk8" => new[] { GameVersion.SW, GameVersion.SH },
        "pb8" => new[] { GameVersion.BD, GameVersion.SP },
        "pa8" => new[] { GameVersion.PLA },
        "pk9" => new[] { GameVersion.SL, GameVersion.VL },
        "pa9" => new[] { GameVersion.ZA },
        "pb7" => new[] { GameVersion.GP, GameVersion.GE },
        _ => Array.Empty<GameVersion>(),
    };

    /// <summary>Every received Pokémon file, newest first, with its game's name ("Pokemon Violet").</summary>
    public static List<(string Game, string File)> All()
    {
        return TradeGames.EventGames.Select(GameFolders.GameOf).Distinct()
            .Select(g => (Name: GameFolders.Name(g), Dir: Path.Combine(GameFolders.For(g), GameFolders.Received)))
            .Where(x => Directory.Exists(x.Dir))
            .SelectMany(x => Directory.EnumerateFiles(x.Dir).Where(f => PairFor(Path.GetExtension(f)).Length > 0).Select(f => (Game: x.Name, File: f)))
            .OrderByDescending(x => File.GetLastWriteTimeUtc(x.File)).ToList();
    }

    /// <summary>"Pikachu.pk9", then "Pikachu (2).pk9", "Pikachu (3).pk9"...</summary>
    internal static string Unique(string dir, string name, string ext)
    {
        name = Safe(name).Trim();
        if (name.Length == 0) name = "Pokémon";
        var file = Path.Combine(dir, $"{name}.{ext}");
        for (var n = 2; File.Exists(file); n++) file = Path.Combine(dir, $"{name} ({n}).{ext}");
        return file;
    }

    private static string Safe(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars()));
}

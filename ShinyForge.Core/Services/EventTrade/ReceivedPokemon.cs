using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// The Pokémon players trade to the bot, kept as PKHeX files: one folder per game the trade happened in
/// ("Received\Pokémon Violet") and each file named after the Pokémon ("Shiny Vulpix (Alola).pk9", "Pikachu (2).pk9").
/// The board's pokeldn writes its files into a staging folder first; they are copied here under their names.
/// </summary>
public static class ReceivedPokemon
{
    /// <summary>A received Pokémon was saved (the file's full path) - the details window shows it.</summary>
    public static event Action<string>? Saved;

    /// <summary>The game's folder inside Received ("Pokémon Legends Arceus" - characters Windows can't use are left out).</summary>
    public static string FolderFor(GameVersion v) =>
        Directory.CreateDirectory(Path.Combine(EventTradeRunner.ReceivedDir, Safe($"Pokémon {TradeGames.Name(v)}"))).FullName;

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
            var file = Unique(FolderFor(v), NameOf(pk), pk.Extension);
            File.WriteAllBytes(file, Bytes.PlainParty(pk));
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
            var name = pk != null ? NameOf(pk) : Path.GetFileNameWithoutExtension(file);
            var ext = Path.GetExtension(file).TrimStart('.');
            var to = Unique(FolderFor(v), name, ext.Length > 0 ? ext : pk?.Extension ?? "bin");
            File.Copy(file, to);
            Saved?.Invoke(to);
            return to;
        }
        catch (Exception e) { AppPaths.Log($"Received Pokémon: couldn't keep {Path.GetFileName(file)}: {e.Message}"); return null; }
    }

    public static PKM? Read(string file)
    {
        try { return EntityFormat.GetFromBytes(File.ReadAllBytes(file)); }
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
                var name = pk != null ? NameOf(pk) : Path.GetFileNameWithoutExtension(f);
                var to = Unique(FolderFor(game), name, Path.GetExtension(f).TrimStart('.'));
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

    /// <summary>Every received Pokémon file, newest first, with its game folder's name.</summary>
    public static List<(string Game, string File)> All()
    {
        var root = EventTradeRunner.ReceivedDir;
        return Directory.EnumerateDirectories(root)
            .SelectMany(d => Directory.EnumerateFiles(d).Where(f => PairFor(Path.GetExtension(f)).Length > 0).Select(f => (Game: Path.GetFileName(d), File: f)))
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

using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.EventTrade;

namespace ShinyForge.Services;

/// <summary>
/// One master folder per game ("Pokemon Brilliant Diamond") inside the games folder, holding a subfolder for each part of
/// ShinyForge that keeps files for that game, so everything about a game is in one place:
/// Save files, Save backups, HOME exports, Edited saves, Received Pokémon, Inspected Pokémon, Pokédex trade, Recordings, Shiny clips,
/// Collection tracker. Only "Save files" is made for every game up front; the others appear when something goes in them.
/// </summary>
public static class GameFolders
{
    public const string RootName = "ShinyForge Games";

    public const string SaveFiles = "Save files";
    /// <summary>Gen 1-5 games: the user's ROM and save for ShinyForge's emulator (the Play tab looks here first).</summary>
    public const string RomAndSave = "ROM and save";
    public const string SaveBackups = "Save backups";
    public const string HomeExports = "HOME exports";
    /// <summary>Copies of a save ShinyForge changed (Vivillon patterns): never read as the player's own save.</summary>
    public const string EditedSaves = "Edited saves";
    public const string Received = "Received Pokémon";
    public const string Inspected = "Inspected Pokémon";
    public const string DexTrade = "Pokédex trade";
    public const string Recordings = "Recordings";
    public const string ShinyClips = "Shiny clips";
    public const string Tracker = "Collection tracker";

    /// <summary>
    /// The games folder: the one chosen in Settings; else "ShinyForge Games" next to a game saves folder chosen in an older
    /// version; else next to ShinyForge.exe (portable) or in Documents\ShinyForge.
    /// </summary>
    public static string Root
    {
        get
        {
            var s = AppSettings.Current;
            if (!string.IsNullOrWhiteSpace(s.GamesRoot)) return s.GamesRoot.Trim();
            if (!string.IsNullOrWhiteSpace(s.GameSavesRoot) && Path.GetDirectoryName(s.GameSavesRoot.Trim().TrimEnd('\\', '/')) is { Length: > 0 } parent)
                return Path.Combine(parent, RootName);
            return DefaultRoot;
        }
    }

    public static string DefaultRoot => AppPaths.IsPortable ? Path.Combine(AppPaths.LaunchDir, RootName) : Path.Combine(OsInfo.DocumentsDir, "ShinyForge", RootName);

    /// <summary>"Pokemon Brilliant Diamond", "Pokemon Legends Arceus", "Pokemon FireRed (Switch)".</summary>
    public static string Name(Game g) => SaveService.Sanitize("Pokemon " + g.Title.Replace(": ", " "));

    /// <summary>The game's master folder (not created).</summary>
    public static string For(Game g, string? root = null) => Path.Combine(root ?? Root, Name(g));

    /// <summary>The catalog game a version belongs to (the Switch game for FireRed/LeafGreen versions).</summary>
    public static Game GameOf(GameVersion v) =>
        GameCatalog.All.Where(g => g.Versions.Contains(v)).OrderByDescending(g => g.IsSwitch).FirstOrDefault()
        ?? throw new ArgumentException($"No game for {v}.");

    /// <summary>A subfolder of the game's master folder, created.</summary>
    public static string Sub(Game g, string sub) => Directory.CreateDirectory(Path.Combine(For(g), sub)).FullName;
    public static string Sub(GameVersion v, string sub) => Sub(GameOf(v), sub);

    /// <summary>Creates the games folder, its README and every game's master folder with its Save files folder (safe every start).</summary>
    public static void EnsureAll(string? root = null)
    {
        root ??= Root;
        try
        {
            Directory.CreateDirectory(root);
            foreach (var g in GameCatalog.All)
            {
                Directory.CreateDirectory(Path.Combine(For(g, root), SaveFiles));
                if (ShinyForge.Services.Emulator.RetroArchService.ConsoleOf(g) is { } c)
                {
                    var play = Directory.CreateDirectory(Path.Combine(For(g, root), RomAndSave)).FullName;
                    var note = Path.Combine(play, "README.txt");
                    if (!File.Exists(note))
                        File.WriteAllText(note,
                            $"Put your Pokemon {g.Title} ROM ({string.Join(" / ", c.RomExtensions)}) and its save here.\r\n\r\n" +
                            "ShinyForge's Play tab looks in this folder first ('Find my ROM', 'Find my save'), plays the ROM with the save,\r\n" +
                            "and writes the game's progress back into the same save file when you close the emulator.\r\n" +
                            "The save stays a normal save: PKHeX, ShinyForge's achievements and other emulators read it as it is.\r\n" +
                            "Any save works: .sav, .srm, .dsv (DeSmuME) or sav.dat (3DS Virtual Console).\r\n");
                }
            }
            var readme = Path.Combine(root, "README.txt");
            if (!File.Exists(readme))
                File.WriteAllText(readme,
                    "SHINYFORGE GAMES\r\n" +
                    "================\r\n\r\n" +
                    "One folder per game. Everything ShinyForge keeps for a game is inside it:\r\n\r\n" +
                    "  Save files          put the game's save here (ShinyForge reads it from here; 'Open in PKHeX' too)\r\n" +
                    "  ROM and save        Gen 1-5 games: your ROM and save for the Play tab (ShinyForge's emulator)\r\n" +
                    "  Save backups        copies ShinyForge took from Checkpoint\r\n" +
                    "  HOME exports        every Pokemon of the save as PKHeX files ('Export for HOME')\r\n" +
                    "  Edited saves        copies of a save with changes you asked for (Vivillon patterns)\r\n" +
                    "  Received Pokemon    what players traded to the trade bot\r\n" +
                    "  Inspected Pokemon   what the Pokemon inspector looked at (reports in Reports)\r\n" +
                    "  Pokedex trade       the Pokedex trade's progress\r\n" +
                    "  Recordings          the Record tab (unless you chose another folder there)\r\n" +
                    "  Shiny clips         the clips saved when a hunt finds a shiny\r\n" +
                    "  Collection tracker  the game's Pokedex tracker spreadsheet, if you have one\r\n\r\n" +
                    "Which save goes in 'Save files':\r\n" +
                    "  Switch games            the save folder's files from Checkpoint / JKSV (main, SaveData.bin...)\r\n" +
                    "  3DS games               the 'main' file from Checkpoint\r\n" +
                    "  DS games                a .sav / .dsv from an emulator (melonDS, DeSmuME) or a cartridge dump\r\n" +
                    "  GBA games               a .sav from an emulator (mGBA, VBA) or a cartridge dump\r\n" +
                    "  Game Boy (Color) games  a .sav from an emulator, or 'sav.dat' from a 3DS Virtual Console game\r\n\r\n" +
                    "Sub-folders are fine (up to 3 levels): when there are several saves, the newest one is used.\r\n" +
                    "You can move this whole folder in ShinyForge's Settings (Paths > Games folder).\r\n");
        }
        catch (Exception e) { AppPaths.Log("Game folders: " + e.Message); }
    }

    /// <summary>
    /// Writes a Pokémon the way PKHeX exports one: PKHeX's own file name ("0118 - Goldeen - 252807DBF5D5.pb8"), decrypted.
    /// The same file already there is not written twice. With <paramref name="replaceSame"/> an older copy of the same Pokémon
    /// (same encryption constant and PID - even one since evolved, or saved under another file type) is replaced by this one;
    /// <paramref name="removed"/> hears each file taken out. Returns the file.
    /// </summary>
    public static string SavePokemon(PKM pk, string dir, bool replaceSame = false, Action<string>? removed = null)
    {
        var data = Bytes.PlainParty(pk);
        if (replaceSame)
            foreach (var old in SameIn(dir, pk))
            {
                try { File.Delete(old); removed?.Invoke(old); }
                catch (Exception e) { AppPaths.Log($"Couldn't replace {Path.GetFileName(old)}: {e.Message}"); }
            }
        var name = string.Concat(EntityFileNamer.GetName(pk).Split(Path.GetInvalidFileNameChars()));
        var file = Path.Combine(dir, $"{name}.{pk.Extension}");
        for (var n = 2; File.Exists(file); n++)
        {
            try { if (File.ReadAllBytes(file).AsSpan().SequenceEqual(data)) return file; } catch { }
            file = Path.Combine(dir, $"{name} ({n}).{pk.Extension}");
        }
        File.WriteAllBytes(file, data);
        return file;
    }

    /// <summary>The Pokémon files in <paramref name="dir"/> holding the same Pokémon (same encryption constant and PID).</summary>
    public static List<string> SameIn(string dir, PKM pk) =>
        PokemonFiles(dir).Where(x => InspectedTracker.Identity(x.Pk) == InspectedTracker.Identity(pk)).Select(x => x.File).ToList();

    /// <summary>Whether a file is a Pokémon by its name (.pk9 .pb8 .pa8 .ck3 .xk3 .bk4...); PKHeX may still not be able to read it.</summary>
    public static bool IsPokemonFile(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is { Length: >= 4 } ext && ext[1] is ('p' or 'c' or 'x' or 'b') && char.IsDigit(ext[^1]);

    /// <summary>Every Pokémon file in <paramref name="dir"/> (.pk9 .pb8 .pa8 .ck3 .xk3 .bk4...) that PKHeX can read.</summary>
    public static List<(string File, PKM Pk)> PokemonFiles(string dir)
    {
        var found = new List<(string, PKM)>();
        if (!Directory.Exists(dir)) return found;
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            if (!IsPokemonFile(f)) continue;
            if (ReceivedPokemon.Read(f) is { Species: > 0 } pk) found.Add((f, pk));
        }
        return found;
    }
}

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// One folder per game ("Pokemon Scarlet (Switch save)", "Pokemon FireRed (GBA .sav)"...) inside the game saves folder, where
/// the user drops each game's save files. ShinyForge always looks in the selected game's folder (as well as the game folder
/// chosen on the game page), and PKHeX is told about it.
/// </summary>
public static class GameSaveFolders
{
    public const string RootName = "Pokemon Game Save files";

    /// <summary>Default: portable = next to ShinyForge.exe, installed = Documents\ShinyForge\Pokemon Game Save files.</summary>
    public static string DefaultRoot => AppPaths.IsPortable
        ? Path.Combine(AppPaths.LaunchDir, RootName)
        : Path.Combine(OsInfo.DocumentsDir, "ShinyForge", RootName);

    /// <summary>The game saves folder: the one chosen in Settings, else <see cref="DefaultRoot"/>.</summary>
    public static string Root => string.IsNullOrWhiteSpace(AppSettings.Current.GameSavesRoot) ? DefaultRoot : AppSettings.Current.GameSavesRoot.Trim();

    /// <summary>What kind of save file goes in the game's folder.</summary>
    public static string SaveKind(Game g) => g.Platform switch
    {
        Platform.GB => "Game Boy .sav",
        Platform.GBC => "Game Boy Color .sav",
        Platform.GBA => "GBA .sav",
        Platform.NDS => "DS .sav",
        Platform.N3DS => "3DS save",
        _ => "Switch save",
    };

    /// <summary>"Pokemon Scarlet (Switch save)", "Pokemon Legends Arceus (Switch save)", "Pokemon FireRed (GBA .sav)".</summary>
    public static string FolderName(Game g)
    {
        // "FireRed (Switch)" already says Switch; "Legends: Arceus" can't keep its colon in a folder name
        var title = g.Title.Replace(" (Switch)", "").Replace(": ", " ");
        return SaveService.Sanitize($"Pokemon {title} ({SaveKind(g)})");
    }

    public static string For(Game g, string? root = null) => Path.Combine(root ?? Root, FolderName(g));

    /// <summary>The folders a game's saves are looked for in: its own save folder, then the game folder chosen on the game page.</summary>
    public static List<string> SearchFolders(Game g, GameSettings? gs)
    {
        var list = new List<string>();
        void Add(string? f)
        {
            if (string.IsNullOrWhiteSpace(f) || !Directory.Exists(f)) return;
            var full = Path.GetFullPath(f).TrimEnd('\\', '/');
            if (!list.Any(x => Path.GetFullPath(x).TrimEnd('\\', '/').Equals(full, StringComparison.OrdinalIgnoreCase))) list.Add(f);
        }
        Add(For(g));
        Add(gs?.GameFolder);
        return list;
    }

    /// <summary>Creates the game saves folder, a README and one folder per game (safe to call every start).</summary>
    public static void EnsureAll(string? root = null)
    {
        root ??= Root;
        try
        {
            Directory.CreateDirectory(root);
            foreach (var g in GameCatalog.All)
                Directory.CreateDirectory(For(g, root));
            var readme = Path.Combine(root, "README.txt");
            if (!File.Exists(readme))
                File.WriteAllText(readme,
                    "POKEMON GAME SAVE FILES\r\n" +
                    "=======================\r\n\r\n" +
                    "Put each game's save file in the folder named after that game. ShinyForge reads the save from the folder of\r\n" +
                    "the game you pick (Pokemon HOME folder, Game Info, Collection Tracker, achievements), and 'Open in PKHeX'\r\n" +
                    "opens that save (and adds the folder to PKHeX's own save folder list).\r\n\r\n" +
                    "The part in brackets says which kind of save goes there:\r\n" +
                    "  (Switch save)          the save folder's files from Checkpoint / JKSV on a Switch (main, SaveData.bin...)\r\n" +
                    "  (3DS save)             the 'main' file from Checkpoint on a 3DS\r\n" +
                    "  (DS .sav)              a .sav / .dsv from an emulator (melonDS, DeSmuME) or a cartridge dump\r\n" +
                    "  (GBA .sav)             a .sav from an emulator (mGBA, VBA) or a cartridge dump\r\n" +
                    "  (Game Boy .sav) /\r\n" +
                    "  (Game Boy Color .sav)  a .sav from an emulator, or 'sav.dat' from a 3DS Virtual Console game\r\n\r\n" +
                    "Sub-folders are fine (up to 3 levels): when there are several saves, the newest one is used.\r\n" +
                    "You can move this whole folder in ShinyForge's Settings (Paths > Game save files folder).\r\n");
        }
        catch (Exception e) { AppPaths.Log("Game save folders: " + e.Message); }
    }

    /// <summary>
    /// Adds <paramref name="folder"/> to PKHeX's own save folder list (cfg.json beside PKHeX.exe, Backup.OtherBackupPaths), so
    /// PKHeX's File > Open dialog and its folder list find the saves there. Skipped while that PKHeX is open (it rewrites
    /// cfg.json when it closes) and when PKHeX hasn't made its cfg.json yet.
    /// </summary>
    public static bool AddToPkhex(string pkhexExe, string folder)
    {
        try
        {
            var dir = Path.GetDirectoryName(pkhexExe);
            if (dir == null || !Directory.Exists(folder)) return false;
            var cfg = Path.Combine(dir, "cfg.json");
            if (!File.Exists(cfg) || IsRunning(pkhexExe)) return false;
            var root = JsonNode.Parse(File.ReadAllText(cfg)) as JsonObject;
            if (root == null) return false;
            if (root["Backup"] is not JsonObject backup) root["Backup"] = backup = new JsonObject();
            if (backup["OtherBackupPaths"] is not JsonArray paths) backup["OtherBackupPaths"] = paths = new JsonArray();
            var full = Path.GetFullPath(folder).TrimEnd('\\', '/');
            if (paths.Any(p => p?.GetValue<string>() is { } s && s.TrimEnd('\\', '/').Equals(full, StringComparison.OrdinalIgnoreCase))) return true;
            paths.Add(full);
            File.WriteAllText(cfg, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception e) { AppPaths.Log("PKHeX save folder list: " + e.Message); return false; }
    }

    private static bool IsRunning(string exe)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            try { if (string.Equals(p.MainModule?.FileName, Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) return true; }
            catch { return true; }   // can't tell: don't touch its settings
            finally { p.Dispose(); }
        }
        return false;
    }
}

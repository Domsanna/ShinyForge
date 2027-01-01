using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Each game's save folder: "Save files" in its master folder ("ShinyForge Games\Pokemon Scarlet\Save files", see
/// <see cref="GameFolders"/>), where the user drops the game's save files. ShinyForge always looks there (as well as in the
/// game folder chosen on the game page, and the save folder of older versions until it's moved), and PKHeX is told about it.
/// </summary>
public static class GameSaveFolders
{
    /// <summary>The folder older versions kept one save folder per game in ("Pokemon Game Save files").</summary>
    public const string LegacyRootName = "Pokemon Game Save files";

    /// <summary>Where older versions' save folders may be: the one chosen in Settings, and the default one.</summary>
    public static IEnumerable<string> LegacyRoots()
    {
        var def = AppPaths.IsPortable ? Path.Combine(AppPaths.LaunchDir, LegacyRootName) : Path.Combine(OsInfo.DocumentsDir, "ShinyForge", LegacyRootName);
        var chosen = AppSettings.Current.GameSavesRoot?.Trim();
        return new[] { chosen, def }.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase);
    }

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

    /// <summary>Older versions' save folder name: "Pokemon Scarlet (Switch save)", "Pokemon FireRed (GBA .sav)".</summary>
    public static string LegacyFolderName(Game g)
    {
        var title = g.Title.Replace(" (Switch)", "").Replace(": ", " ");
        return SaveService.Sanitize($"Pokemon {title} ({SaveKind(g)})");
    }

    /// <summary>"Pokemon Scarlet\Save files" - for messages.</summary>
    public static string FolderName(Game g) => Path.Combine(GameFolders.Name(g), GameFolders.SaveFiles);

    public static string For(Game g, string? root = null) => Path.Combine(GameFolders.For(g, root), GameFolders.SaveFiles);

    /// <summary>
    /// The folders a game's saves are looked for in: its Save files folder, the game folder chosen on the game page, then the
    /// save folder of an older version (until the files are moved).
    /// </summary>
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
        Add(Path.Combine(GameFolders.For(g), GameFolders.RomAndSave));   // the save played on the Play tab
        Add(gs?.GameFolder);
        foreach (var r in LegacyRoots()) Add(Path.Combine(r, LegacyFolderName(g)));
        return list;
    }

    /// <summary>Creates every game's folder with its Save files folder, and the README (safe to call every start).</summary>
    public static void EnsureAll(string? root = null) => GameFolders.EnsureAll(root);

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
            SafeFile.WriteAllText(cfg, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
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

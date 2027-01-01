using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.EventTrade;

namespace ShinyForge.Services;

/// <summary>
/// Moves what older versions kept in separate places into the one-folder-per-game layout (<see cref="GameFolders"/>):
/// the game save folders, Checkpoint copies and HOME exports (Saves), the trade bot's received Pokémon, the inspector's
/// copies, the Pokédex trade and the game's own tracker spreadsheet. Paths saved in the settings follow the files.
/// Nothing is overwritten (a different file with the same name gets " (2)"), a file that can't be moved stays where it was,
/// and every move is written to "Moved files.txt" in the games folder.
/// </summary>
public static class GameFolderMigration
{
    /// <summary>One folder (or file) to move into a game's folder.</summary>
    public sealed record Move(Game Game, string From, string To, string What, bool IsFile = false);

    public sealed record Result(int Files, int Failed, List<string> Lines, string? LogFile);

    /// <summary>Where older versions kept things (the real places, or a test's).</summary>
    public sealed record OldPlaces(IReadOnlyList<string> SaveRoots, string SavesDir, string TradeDir, string SpreadsheetRoot)
    {
        public static OldPlaces Current() => new(GameSaveFolders.LegacyRoots().ToList(), AppPaths.SavesDir, EventTradeRunner.OutputDir, AppSettings.Current.SpreadsheetRoot);
    }

    /// <summary>Whether to offer the move at start: there is something to move and the user hasn't said no.</summary>
    public static bool ShouldOffer() => !AppSettings.Current.GameFoldersOrganized && Plan().Count > 0;

    /// <summary>Everything that would be moved (only places that hold files).</summary>
    public static List<Move> Plan(string? root = null, OldPlaces? old = null)
    {
        root ??= GameFolders.Root;
        old ??= OldPlaces.Current();
        var moves = new List<Move>();
        foreach (var g in GameCatalog.All)
        {
            var to = GameFolders.For(g, root);
            void Add(string from, string sub, string what)
            {
                if (HasFiles(from) && !Same(from, Path.Combine(to, sub))) moves.Add(new Move(g, from, Path.Combine(to, sub), what));
            }
            // older versions' save folders ("Pokemon Scarlet (Switch save)")
            foreach (var r in old.SaveRoots)
                Add(Path.Combine(r, GameSaveFolders.LegacyFolderName(g)), GameFolders.SaveFiles, "save files");
            // Checkpoint copies and HOME exports (Documents\ShinyForge\Saves\<game title>)
            Add(Path.Combine(old.SavesDir, SaveService.Sanitize(g.Title)), GameFolders.SaveBackups, "save backups");
            // the trade bot, the inspector and the Pokédex trade
            foreach (var v in g.Versions.Where(TradeGames.EventGames.Contains))
            {
                if (!Equals(GameFolders.GameOf(v), g)) continue;
                var label = string.Concat($"Pokémon {TradeGames.Name(v)}".Split(Path.GetInvalidFileNameChars()));
                Add(Path.Combine(old.TradeDir, "Received", label), GameFolders.Received, "received Pokémon");
                Add(Path.Combine(old.TradeDir, "Inspected", label), GameFolders.Inspected, "inspected Pokémon");
                Add(Path.Combine(old.TradeDir, "Pokedex trade", v.ToString()), GameFolders.DexTrade, "Pokédex trade");
            }
            // the game's own tracker spreadsheet (one shared by two games - FireRed GBA and Switch - stays where it is)
            if (TrackerToMove(g, old.SpreadsheetRoot, root) is { } wb)
                moves.Add(new Move(g, wb, Path.Combine(to, GameFolders.Tracker, Path.GetFileName(wb)), "collection tracker", IsFile: true));
        }
        return moves;
    }

    /// <summary>The workbook to move into the game's Collection tracker folder, or null.</summary>
    private static string? TrackerToMove(Game g, string root, string gamesRoot)
    {
        if (string.IsNullOrWhiteSpace(g.Spreadsheet)) return null;
        if (GameCatalog.All.Count(o => Collection.Normalize(o.Spreadsheet) == Collection.Normalize(g.Spreadsheet)) > 1) return null;
        var inGame = Path.Combine(GameFolders.For(g, gamesRoot), GameFolders.Tracker);
        if (Directory.Exists(inGame) && Directory.EnumerateFiles(inGame, "*.xls*").Any()) return null;
        var gs = AppSettings.Current.For(g.Id);
        var wb = !string.IsNullOrWhiteSpace(gs.SpreadsheetPath) && File.Exists(gs.SpreadsheetPath) ? gs.SpreadsheetPath : SpreadsheetService.FindWorkbook(g, root);
        // only the user's own spreadsheets: theirs (chosen or in their spreadsheet folder), not the copies installed with ShinyForge
        if (wb == null) return null;
        var full = Path.GetFullPath(wb);
        var mine = !string.IsNullOrWhiteSpace(gs.SpreadsheetPath)
                   || (!string.IsNullOrWhiteSpace(root) && full.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase));
        return mine ? wb : null;
    }

    /// <summary>Moves everything in <see cref="Plan"/>, points the settings at the new places and writes the log.</summary>
    public static Result Run(string? root = null, OldPlaces? old = null)
    {
        root ??= GameFolders.Root;
        old ??= OldPlaces.Current();
        var s = AppSettings.Current;
        var lines = new List<string>();
        var remap = new List<(string From, string To)>();
        int files = 0, failed = 0;
        GameFolders.EnsureAll(root);
        foreach (var m in Plan(root, old))
        {
            lines.Add($"{GameFolders.Name(m.Game)} - {m.What}: {m.From}  ->  {m.To}");
            if (m.IsFile)
            {
                if (MoveFile(m.From, m.To, lines) is { } now) { files++; remap.Add((m.From, now)); } else failed++;
                continue;
            }
            switch (m.What)
            {
                case "save files":
                case "save backups":
                    // a HOME export made inside the folder goes to HOME exports; "Checkpoint" stays a folder of its own
                    foreach (var dir in Directory.EnumerateDirectories(m.From).ToList())
                    {
                        var name = Path.GetFileName(dir);
                        var dest = name.StartsWith("Pokemon Home for", StringComparison.OrdinalIgnoreCase)
                            ? Path.Combine(GameFolders.For(m.Game, root), GameFolders.HomeExports)
                            : Path.Combine(m.To, name);
                        Tree(dir, dest);
                    }
                    Tree(m.From, m.To, topFilesOnly: true);
                    break;
                case "received Pokémon":
                case "inspected Pokémon":
                    PokemonFiles(m, lines, ref files, ref failed);
                    break;
                default:
                    Tree(m.From, m.To);
                    if (m.What == "Pokédex trade") FixPaths(Path.Combine(m.To, "progress.json"), m.From, m.To);
                    break;
            }
            RemoveEmpty(m.From);
        }

        void Tree(string from, string to, bool topFilesOnly = false)
        {
            if (!Directory.Exists(from)) return;
            remap.Add((from, to));
            foreach (var f in Directory.EnumerateFiles(from, "*", topFilesOnly ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories).ToList())
            {
                if (MoveFile(f, Path.Combine(to, Path.GetRelativePath(from, f)), lines) != null) files++;
                else failed++;
            }
        }

        // settings that pointed into a moved folder follow it (longest path first)
        remap = remap.OrderByDescending(r => r.From.Length).ToList();
        string Follow(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return p;
            foreach (var (from, to) in remap)
            {
                if (p.Equals(from, StringComparison.OrdinalIgnoreCase)) return to;
                var withSep = from.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (p.StartsWith(withSep, StringComparison.OrdinalIgnoreCase)) return Path.Combine(to, p[withSep.Length..]);
            }
            return p;
        }
        foreach (var g in GameCatalog.All)
        {
            var gs = s.For(g.Id);
            var (folder, save, sheet) = (gs.GameFolder, gs.SaveFilePath, gs.SpreadsheetPath);
            gs.GameFolder = Follow(gs.GameFolder);
            gs.SaveFilePath = Follow(gs.SaveFilePath);
            gs.SpreadsheetPath = Follow(gs.SpreadsheetPath);
            if (gs.SpreadsheetPath.Length > 0 && SpreadsheetService.InGameFolder(g) is { } inGame && Same(gs.SpreadsheetPath, inGame)) gs.SpreadsheetPath = "";
            if (folder != gs.GameFolder || save != gs.SaveFilePath || sheet != gs.SpreadsheetPath)
                lines.Add($"{GameFolders.Name(g)} - settings now point at the moved files.");
            // recordings go into each game's own folder from now on (the videos already made stay where they are)
            if (!string.IsNullOrWhiteSpace(gs.RecordingFolder))
            {
                lines.Add($"{GameFolders.Name(g)} - new recordings go to its Recordings folder (was {gs.RecordingFolder}; the videos there stay).");
                gs.RecordingFolder = "";
            }
        }
        PkhexPaths(remap, lines);
        s.GamesRoot = root;
        s.GameFoldersOrganized = true;
        s.Save();
        foreach (var r in old.SaveRoots) RemoveEmpty(r, keepReadme: true);
        foreach (var d in new[] { old.SavesDir, Path.Combine(old.TradeDir, "Received"), Path.Combine(old.TradeDir, "Inspected"), Path.Combine(old.TradeDir, "Pokedex trade") })
            RemoveEmpty(d);

        string? log = null;
        try
        {
            log = Path.Combine(root, "Moved files.txt");
            File.AppendAllText(log, $"ShinyForge moved your files into one folder per game on {DateTime.Now:yyyy-MM-dd HH:mm}: {files} file(s) moved" +
                                    (failed > 0 ? $", {failed} couldn't be moved (still in their old place)" : "") + ".\r\n" + string.Join("\r\n", lines) + "\r\n\r\n", Encoding.UTF8);
        }
        catch (Exception e) { AppPaths.Log("Game folders: couldn't write the move log: " + e.Message); log = null; }
        AppPaths.Log($"Game folders: moved {files} file(s) into {root}" + (failed > 0 ? $", {failed} failed" : ""));
        return new Result(files, failed, lines, log);
    }

    /// <summary>Received / inspected Pokémon: renamed the way PKHeX names an export; an inspector report goes into Reports.</summary>
    private static void PokemonFiles(Move m, List<string> lines, ref int files, ref int failed)
    {
        Directory.CreateDirectory(m.To);
        var reports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // old name -> new name (no extension)
        var inspected = m.What == "inspected Pokémon";
        var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // older inspections whose report goes too
        // oldest first, so a newer look at the same Pokémon replaces an older one (inspected Pokémon only)
        foreach (var f in Directory.EnumerateFiles(m.From).Where(f => !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).OrderBy(File.GetLastWriteTimeUtc).ToList())
        {
            var pk = ReceivedPokemon.Read(f);
            if (inspected && pk != null)
            {
                var newer = false;
                foreach (var same in GameFolders.SameIn(m.To, pk))
                {
                    if (File.GetLastWriteTimeUtc(same) > File.GetLastWriteTimeUtc(f)) { newer = true; continue; }
                    try
                    {
                        File.Delete(same);
                        var rep = Path.Combine(m.To, "Reports", Path.GetFileNameWithoutExtension(same) + ".txt");
                        if (File.Exists(rep)) File.Delete(rep);
                        lines.Add($"   {same}: replaced by the newer look at the same Pokémon, {f}");
                        // moved earlier in this run: its report (still in the old folder) goes too
                        foreach (var k in reports.Where(r => r.Value.Equals(Path.GetFileNameWithoutExtension(same), StringComparison.OrdinalIgnoreCase)).Select(r => r.Key).ToList())
                        { reports.Remove(k); skipped.Add(k); }
                    }
                    catch (Exception e) { lines.Add($"   couldn't replace {same}: {e.Message}"); }
                }
                if (newer)
                {
                    try { File.Delete(f); lines.Add($"   {f}: a newer look at the same Pokémon is already in {m.To}"); skipped.Add(Path.GetFileNameWithoutExtension(f)); }
                    catch (Exception e) { lines.Add($"   couldn't remove {f}: {e.Message}"); failed++; }
                    continue;
                }
            }
            var name = pk != null ? string.Concat(EntityFileNamer.GetName(pk).Split(Path.GetInvalidFileNameChars())) : Path.GetFileNameWithoutExtension(f);
            var now = MoveFile(f, Path.Combine(m.To, name + Path.GetExtension(f)), lines);
            if (now == null) { failed++; continue; }
            files++;
            reports[Path.GetFileNameWithoutExtension(f)] = Path.GetFileNameWithoutExtension(now);
        }
        foreach (var t in Directory.EnumerateFiles(m.From, "*.txt").ToList())
        {
            var old = Path.GetFileNameWithoutExtension(t);
            if (skipped.Contains(old)) { try { File.Delete(t); } catch { } continue; }
            var to = Path.Combine(m.To, "Reports", (reports.TryGetValue(old, out var n) ? n : old) + ".txt");
            if (MoveFile(t, to, lines) != null) files++; else failed++;
        }
        foreach (var d in Directory.EnumerateDirectories(m.From).ToList())
            foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).ToList())
                if (MoveFile(f, Path.Combine(m.To, Path.GetRelativePath(m.From, f)), lines) != null) files++; else failed++;
    }

    /// <summary>
    /// Moves a file (its time kept). The same file already there: the old copy is removed. A different one: " (2)" is added.
    /// Returns where it is now, or null if it couldn't be moved (it stays where it was).
    /// </summary>
    internal static string? MoveFile(string from, string to, List<string> lines)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            var dir = Path.GetDirectoryName(to)!;
            var name = Path.GetFileNameWithoutExtension(to);
            var ext = Path.GetExtension(to);
            for (var n = 2; File.Exists(to); n++)
            {
                if (SameBytes(from, to)) { File.Delete(from); lines.Add($"   {from}: the same file was already in {to}"); return to; }
                to = Path.Combine(dir, $"{name} ({n}){ext}");
            }
            File.Move(from, to);
            lines.Add($"   {from}  ->  {to}");
            return to;
        }
        catch (Exception e)
        {
            lines.Add($"   couldn't move {from}: {e.Message}");
            return null;
        }
    }

    private static bool SameBytes(string a, string b)
    {
        try
        {
            var (fa, fb) = (new FileInfo(a), new FileInfo(b));
            return fa.Length == fb.Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch { return false; }
    }

    /// <summary>Rewrites a moved folder's path inside a text file (the Pokédex trade's progress.json keeps full paths).</summary>
    private static void FixPaths(string file, string from, string to)
    {
        try
        {
            if (!File.Exists(file)) return;
            var text = File.ReadAllText(file);
            var esc = (string p) => JsonSerializer.Serialize(p)[1..^1];
            var fixedText = text.Replace(esc(from), esc(to)).Replace(from, to);
            if (fixedText != text) SafeFile.WriteAllText(file, fixedText);
        }
        catch (Exception e) { AppPaths.Log("Game folders: " + e.Message); }
    }

    /// <summary>PKHeX's own save folder list (cfg.json) follows the moved save folders.</summary>
    private static void PkhexPaths(List<(string From, string To)> remap, List<string> lines)
    {
        try
        {
            if (DependencyService.PathOf("PKHeX") is not { } exe) return;
            var cfg = Path.Combine(Path.GetDirectoryName(exe)!, "cfg.json");
            if (!File.Exists(cfg) || JsonNode.Parse(File.ReadAllText(cfg)) is not JsonObject root) return;
            if (root["Backup"]?["OtherBackupPaths"] is not JsonArray paths) return;
            var changed = false;
            for (var i = 0; i < paths.Count; i++)
            {
                if (paths[i]?.GetValue<string>() is not { } p) continue;
                var hit = remap.FirstOrDefault(r => Same(r.From, p));
                if (hit.From == null) continue;
                paths[i] = hit.To;
                changed = true;
            }
            if (!changed) return;
            if (System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0)
            {
                lines.Add("PKHeX is open: its save folder list still names the old folders ('Open in PKHeX' adds the new ones).");
                return;
            }
            SafeFile.WriteAllText(cfg, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            lines.Add("PKHeX's save folder list now names the new Save files folders.");
        }
        catch (Exception e) { AppPaths.Log("Game folders: PKHeX's folder list: " + e.Message); }
    }

    private static bool HasFiles(string dir)
    {
        try { return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(); }
        catch { return false; }
    }

    private static bool Same(string a, string b)
    {
        try { return Path.GetFullPath(a).TrimEnd('\\', '/').Equals(Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>Deletes the folder and its sub-folders if no file is left in them (a README of its own doesn't count when asked).</summary>
    private static void RemoveEmpty(string dir, bool keepReadme = false)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var d in Directory.EnumerateDirectories(dir).ToList()) RemoveEmpty(d);
            var left = Directory.EnumerateFileSystemEntries(dir).ToList();
            if (keepReadme && left.Count == 1 && Path.GetFileName(left[0]).Equals("README.txt", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(left[0]);
                left.Clear();
            }
            if (left.Count == 0) Directory.Delete(dir);
        }
        catch { }
    }
}

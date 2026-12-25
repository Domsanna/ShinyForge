using System.Collections.Concurrent;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.EventTrade;
using ShinyForge.Services.OpenHome;

namespace ShinyForge.Services;

/// <summary>
/// Where the Pokémon inspector keeps the Pokémon it looked at (Switch and 3DS), and how they reach the Collection Tracker
/// spreadsheet and DexTracker.
/// <para>Every inspection starts by asking the player's trainer name in the game (remembered per game). The first name typed
/// for a game uses the Inspected Pokémon folder; a new name is another player / save file with a folder of its own inside it.
/// Within a trainer's folder:</para>
/// <list type="bullet">
/// <item>Event / distribution Pokémon (shiny or not): Event</item>
/// <item>the trainer's own shiny Pokémon: Shiny; another trainer's: Shiny\&lt;their OT&gt;</item>
/// <item>the trainer's own other Pokémon: the folder itself; another trainer's: &lt;their OT&gt;</item>
/// </list>
/// Each folder has its Reports folder. The trackers read the whole folder of the trainer typed last; a Pokémon with that OT
/// is the player's own (OT = Y). A Pokémon in both the save and the folder (same encryption constant and PID) counts once.
/// </summary>
public static class InspectedTracker
{
    public const string ShinyFolder = "Shiny", EventFolder = "Event", ReportsFolder = "Reports";
    private static readonly string[] Reserved = { ShinyFolder, EventFolder, ReportsFolder };

    /// <summary>The ShinyForge game (page) a game version belongs to.</summary>
    public static Game? GameOf(GameVersion v) => GameCatalog.All.FirstOrDefault(g => g.Versions.Contains(v));

    /// <summary>The trainer name typed last for the game (null before the first inspection).</summary>
    public static string? CurrentTrainer(Game game) => AppSettings.Current.For(game.Id).InspectTrainer is { Length: > 0 } t ? t : null;

    /// <summary>The trainer names typed for the game so far.</summary>
    public static IReadOnlyList<string> Trainers(Game game) => AppSettings.Current.For(game.Id).InspectTrainerFolders.Keys.ToList();

    /// <summary>The trainer typed at the start of an inspection: remembered, and a new name becomes a new player (folder).</summary>
    public static void UseTrainer(Game game, string name)
    {
        var gs = AppSettings.Current.For(game.Id);
        if (!gs.InspectTrainerFolders.ContainsKey(name))   // exact: "dom" is someone else than "Dom"
            gs.InspectTrainerFolders[name] = gs.InspectTrainerFolders.Count == 0 ? "" : NewTrainerFolder(game, name);
        gs.InspectTrainer = name;
        AppSettings.Current.Save();
    }

    /// <summary>
    /// A trainer's folder: the first name typed for the game is the Inspected Pokémon folder itself, any other one a folder named
    /// after it inside (chosen when the name is first typed, so it never clashes with what's there: "dom" next to "DOM" or an
    /// OT folder "dom" gets " (2)").
    /// </summary>
    public static string FolderFor(GameVersion v, string? trainer) => FolderFor(GameFolders.GameOf(v), trainer);

    /// <summary>The same by game: FireRed on the GBA and on the Switch are the same version but two games with their own folders.</summary>
    public static string FolderFor(Game game, string? trainer)
    {
        var root = GameFolders.Sub(game, GameFolders.Inspected);
        if (string.IsNullOrEmpty(trainer)) return root;
        var map = AppSettings.Current.For(game.Id).InspectTrainerFolders;
        if (map.TryGetValue(trainer, out var sub)) return sub.Length == 0 ? root : Path.Combine(root, sub);
        return map.Count == 0 ? root : Path.Combine(root, NewTrainerFolder(game, trainer));   // not typed yet: where it would go
    }

    private static string NewTrainerFolder(Game game, string name)
    {
        var used = new HashSet<string>(AppSettings.Current.For(game.Id).InspectTrainerFolders.Values, StringComparer.OrdinalIgnoreCase);
        foreach (var d in Directory.GetDirectories(GameFolders.Sub(game, GameFolders.Inspected))) used.Add(Path.GetFileName(d));
        var b = Safe(name);
        if (Reserved.Contains(b, StringComparer.OrdinalIgnoreCase)) b += " (trainer)";
        var folder = b;
        for (var n = 2; used.Contains(folder); n++) folder = $"{b} ({n})";
        return folder;
    }

    private static string Safe(string n)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(n.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "_" : s;
    }

    /// <summary>The other trainers' folders inside a trainer's folder (only the first trainer's, Inspected Pokémon itself, has them).</summary>
    private static HashSet<string> OtherTrainerFolders(Game game, string? trainer)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (FolderFor(game, trainer) == GameFolders.Sub(game, GameFolders.Inspected))
            foreach (var sub in AppSettings.Current.For(game.Id).InspectTrainerFolders.Values.Where(s => s.Length > 0)) set.Add(sub);
        return set;
    }

    private static readonly ConcurrentDictionary<(string, ushort), bool> EventCache = new();

    /// <summary>
    /// Which Pokémon this is, the same after it levels up or evolves: its encryption constant and PID. When both are 0 (every
    /// Game Boy Pokémon, a few others) it's its trainer, DVs / IVs and evolution family.
    /// </summary>
    public static string Identity(PKM pk)
    {
        if (pk.EncryptionConstant != 0 || pk.PID != 0) return $"{pk.EncryptionConstant:X8}:{pk.PID:X8}";
        var family = pk.Species;
        try { family = EvolutionTree.GetEvolutionTree(pk is GBPKM ? EntityContext.Gen2 : pk.Context).GetBaseSpeciesForm(pk.Species, pk.Form).Species; } catch { }
        var ivs = pk is GBPKM gb ? gb.DV16.ToString("X4") : $"{pk.IV_HP}.{pk.IV_ATK}.{pk.IV_DEF}.{pk.IV_SPA}.{pk.IV_SPD}.{pk.IV_SPE}";
        return $"0:{pk.TID16:X4}{pk.SID16:X4}:{pk.OriginalTrainerName}:{ivs}:{family}";
    }

    /// <summary>
    /// An event / distribution Pokémon: PKHeX matches it to a Mystery Gift (Wonder Card, Pokémon Link, serial code, HOME
    /// gift...); when PKHeX can't match it to anything, its "fateful encounter" flag decides.
    /// </summary>
    public static bool IsEvent(PKM pk) => EventCache.GetOrAdd((Identity(pk) + pk.OriginalTrainerName, pk.Species), _ =>
    {
        try
        {
            var la = new LegalityAnalysis(pk);
            return la.EncounterMatch is MysteryGift || (la.EncounterMatch is null or EncounterInvalid && pk.FatefulEncounter);
        }
        catch { return pk.FatefulEncounter; }
    });

    /// <summary>The folder a Pokémon belongs in, inside the trainer's folder (see the class summary).</summary>
    public static string PlaceFor(PKM pk, GameVersion v, string? trainer) => PlaceFor(pk, GameFolders.GameOf(v), trainer);
    public static string PlaceFor(PKM pk, Game v, string? trainer)
    {
        var t = FolderFor(v, trainer);
        if (IsEvent(pk)) return Path.Combine(t, EventFolder);
        var dir = pk.IsShiny ? Path.Combine(t, ShinyFolder) : t;
        if (string.IsNullOrEmpty(trainer) || pk.OriginalTrainerName == trainer) return dir;
        // another trainer's: a folder named after their OT (never one of the folders above or another player's folder)
        var ot = pk.OriginalTrainerName is { Length: > 0 } o ? Safe(o) : "(no OT)";
        if (Reserved.Contains(ot, StringComparer.OrdinalIgnoreCase) || (dir == t && OtherTrainerFolders(v, trainer).Contains(ot))) ot += " (OT)";
        return Path.Combine(dir, ot);
    }

    /// <summary>The report next to a Pokémon file: Reports\&lt;same name&gt;.txt in its folder (the Reports folder is made).</summary>
    public static string ReportOf(string file)
    {
        var reports = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(file)!, ReportsFolder)).FullName;
        return Path.Combine(reports, Path.GetFileNameWithoutExtension(file) + ".txt");
    }

    /// <summary>Deletes a Pokémon file and its report.</summary>
    public static void Delete(string file)
    {
        try
        {
            File.Delete(file);
            var report = Path.Combine(Path.GetDirectoryName(file)!, ReportsFolder, Path.GetFileNameWithoutExtension(file) + ".txt");
            if (File.Exists(report)) File.Delete(report);
        }
        catch (Exception e) { AppPaths.Log($"Pokémon inspector: couldn't remove {Path.GetFileName(file)}: {e.Message}"); }
    }

    /// <summary>Every Pokémon file in a trainer's folder and its Event / Shiny / OT folders (not the reports, not other players').</summary>
    public static List<(string File, PKM Pk)> TreeFiles(GameVersion v, string? trainer) => TreeFiles(GameFolders.GameOf(v), trainer);
    public static List<(string File, PKM Pk)> TreeFiles(Game v, string? trainer)
    {
        var top = FolderFor(v, trainer);
        var list = new List<(string, PKM)>();
        if (!Directory.Exists(top)) return list;
        var others = OtherTrainerFolders(v, trainer);
        void Walk(string dir, bool isTop)
        {
            list.AddRange(GameFolders.PokemonFiles(dir));
            foreach (var d in Directory.GetDirectories(dir))
            {
                var name = Path.GetFileName(d);
                if (name.Equals(ReportsFolder, StringComparison.OrdinalIgnoreCase) || (isTop && others.Contains(name))) continue;
                Walk(d, false);
            }
        }
        Walk(top, true);
        return list;
    }

    /// <summary>
    /// Moves every Pokémon of a trainer's folders (and its report) to where it belongs - copies saved before the folders were
    /// sorted, or in the wrong one. Returns how many moved.
    /// </summary>
    public static int Organize(GameVersion v, string? trainer) => Organize(GameFolders.GameOf(v), trainer);
    public static int Organize(Game v, string? trainer)
    {
        var moved = 0;
        foreach (var (file, pk) in TreeFiles(v, trainer))
        {
            try
            {
                var place = PlaceFor(pk, v, trainer);
                var from = Path.GetDirectoryName(file)!;
                if (string.Equals(Path.GetFullPath(from).TrimEnd('\\'), Path.GetFullPath(place).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                var report = Path.Combine(from, ReportsFolder, Path.GetFileNameWithoutExtension(file) + ".txt");
                var to = GameFolders.SavePokemon(pk, Directory.CreateDirectory(place).FullName);   // same bytes: same file
                if (File.Exists(report)) File.Copy(report, ReportOf(to), overwrite: true);
                else File.WriteAllText(ReportOf(to), PokemonReport.Text(PokemonReport.Of(pk)));
                Delete(file);
                moved++;
            }
            catch (Exception e) { AppPaths.Log($"Pokémon inspector: couldn't sort {Path.GetFileName(file)}: {e.Message}"); }
        }
        if (moved == 0) return 0;
        // folders left empty by the move (and their empty Reports folders) go, deepest first
        var top = FolderFor(v, trainer);
        var others = OtherTrainerFolders(v, trainer);
        var dirs = Directory.GetDirectories(top, "*", SearchOption.AllDirectories)
            .Where(d => !others.Contains(Path.GetRelativePath(top, d).Split(Path.DirectorySeparatorChar)[0]))
            .OrderByDescending(d => d.Length);
        foreach (var d in dirs)
            try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
        AppPaths.Log($"Pokémon inspector: sorted {moved} Pokémon into the Event / Shiny / trainer folders.");
        return moved;
    }

    /// <summary>Every Pokémon file the inspector keeps for the game's current trainer (all its versions).</summary>
    public static List<PKM> Files(Game game)
    {
        var trainer = CurrentTrainer(game);
        return TreeFiles(game, trainer).Select(x => x.Pk).Where(p => !p.IsEgg).ToList();
    }

    /// <summary>
    /// Adds the current trainer's inspected Pokémon to <paramref name="c"/> (those not in it already); the ones with that trainer
    /// name as OT count as the player's own. Returns how many were added.
    /// </summary>
    public static int AddTo(Collection c, Game game)
    {
        var trainer = CurrentTrainer(game);
        var have = c.Mons.Select(m => Identity(m.Pk)).ToHashSet();
        var n = 0;
        foreach (var pk in Files(game))
        {
            if (!have.Add(Identity(pk))) continue;
            c.Add(pk, trainer != null && pk.OriginalTrainerName == trainer, "Inspected Pokémon");
            n++;
        }
        return n;
    }

    /// <summary>The save the Collection Tracker uses for a game: the one chosen on its card, else the first one found.</summary>
    public static FoundSave? TrackerSave(Game game)
    {
        var gs = AppSettings.Current.For(game.Id);
        if (!string.IsNullOrWhiteSpace(gs.SaveFilePath) && File.Exists(gs.SaveFilePath) && SaveUtil.TryGetSaveFile(gs.SaveFilePath, out var chosen) && chosen != null)
            return new FoundSave(gs.SaveFilePath, chosen);
        try { return SaveService.FindSaves(game, gs).FirstOrDefault(); } catch { return null; }
    }

    /// <summary>
    /// The game's collection: its save (if one is found) plus the current trainer's inspected Pokémon - or only those when
    /// there's no save. Null when there's neither.
    /// </summary>
    public static Collection? Build(Game game, Action<string>? log)
    {
        var save = TrackerSave(game);
        if (save != null && !game.Versions.Contains(save.Save.Version)) save = null;   // another game's save: never mixed in
        var c = save != null ? Collection.FromSave(save.Save, save.Path) : new Collection { Source = FolderFor(game, CurrentTrainer(game)) };
        var added = AddTo(c, game);
        if (added > 0) log?.Invoke($"Added {added} Pokémon from the inspector's Inspected Pokémon folder{(CurrentTrainer(game) is { } t ? $" ({t})" : "")}.");
        return c.Total > 0 ? c : null;
    }

    /// <summary>
    /// After the inspector saved Pokémon: fills DexTracker and the game's tracker spreadsheet (when there is one and Excel can
    /// update it) from the save and the inspected Pokémon, and the game's bank in OpenHome from the inspected Pokémon. Only empty
    /// slots / N cells are filled, as with Sync now. Never throws.
    /// </summary>
    public static async Task SyncAsync(Game game, Action<string> log)
    {
        await SyncTrackersAsync(game, log);
        await OpenHomeBanks.FillAsync(game, log);
    }

    private static async Task SyncTrackersAsync(Game game, Action<string> log)
    {
        try
        {
            var c = await Task.Run(() => Build(game, log));
            if (c == null) { log("Collection Tracker: nothing to add yet."); return; }
            if (DexTrackerService.Installed) await Task.Run(() => DexTrackerService.MarkCollection(c, game, log));
            if (SpreadsheetService.CanUpdate && SpreadsheetService.FindWorkbook(game) is { } wb)
            {
                await Task.Run(() => BackupService.Backup(wb, spreadsheet: true));
                var r = await SpreadsheetService.UpdateAsync(wb, c, log);
                log($"Spreadsheet {Path.GetFileName(wb)}: {r.MarkedInBox} new 'In Box', {r.MarkedOT} new 'OT', {r.MarkedShiny} new 'Shiny'.");
            }
        }
        catch (Exception e) { log("Collection Tracker: couldn't update - " + e.Message); AppPaths.Log("InspectedTracker: " + e); }
    }
}

using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.Services.Achievements;

/// <summary>One pop-up: a ShinyForge achievement or a RetroAchievements unlock.</summary>
public sealed record Toast(long Seq, string Name, string Description, Tier Tier, string Game, DateTime When,
    string? IconUrl = null, bool Retro = false, int Points = 0, bool Summary = false);

/// <summary>
/// Keeps track of the achievements while you play: it watches each game's save folder (and the live FireRed / LeafGreen on
/// the Switch, and the hunters' logs), checks every achievement of that game when something changes and raises a pop-up for
/// each new one. The first time a game is checked, what's already done is recorded quietly with one summary pop-up.
/// </summary>
public static class AchievementTracker
{
    public sealed class Store
    {
        /// <summary>Achievement key ("xy/first_steps") → when it was earned.</summary>
        public Dictionary<string, DateTime> Unlocked { get; set; } = new();
        /// <summary>Sets checked at least once (their earlier achievements were recorded without pop-ups).</summary>
        public HashSet<string> Synced { get; set; } = new();
        /// <summary>Achievement key → [have, need] the last time it was checked.</summary>
        public Dictionary<string, long[]> Progress { get; set; } = new();
        /// <summary>Set id → where it was last read from, and when.</summary>
        public Dictionary<string, string> Sources { get; set; } = new();
        /// <summary>RetroAchievements unlocks already shown (achievement ids).</summary>
        public HashSet<int> RaShown { get; set; } = new();
    }

    private static readonly object Gate = new();
    private static Store? _store;
    private static readonly List<Toast> Toasts = new();
    private static long _seq;
    private static readonly Dictionary<string, string> Stamps = new();
    private static readonly List<FileSystemWatcher> Watchers = new();
    private static System.Threading.Timer? _timer;
    private static readonly SemaphoreSlim Checking = new(1, 1);
    private static readonly Dictionary<string, DateTime> LastLive = new();

    /// <summary>A new pop-up (on any thread).</summary>
    public static event Action<Toast>? Unlocked;
    /// <summary>Progress / unlocks changed (on any thread).</summary>
    public static event Action? Changed;

    public static string FilePath => Path.Combine(AppPaths.DataDir, "achievements.json");
    /// <summary>For the self-test: keep the store somewhere else.</summary>
    public static string? FileOverride { get; set; }

    public static Store Data
    {
        get
        {
            lock (Gate)
            {
                if (_store != null) return _store;
                var path = FileOverride ?? FilePath;
                try { _store = File.Exists(path) ? JsonSerializer.Deserialize<Store>(File.ReadAllText(path)) : null; }
                catch (Exception e) { AppPaths.Log("Achievements: couldn't read " + path + ": " + e.Message); SafeFile.KeepUnreadable(path); }
                return _store ??= new Store();
            }
        }
    }

    internal static void SaveStore()
    {
        lock (Gate)
        {
            try { SafeFile.WriteAllText(FileOverride ?? FilePath, JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception e) { AppPaths.Log("Achievements: couldn't save: " + e.Message); }
        }
    }

    public static bool IsUnlocked(Achievement a) { lock (Gate) return Data.Unlocked.ContainsKey(a.Key); }
    public static DateTime? WhenUnlocked(Achievement a) { lock (Gate) return Data.Unlocked.TryGetValue(a.Key, out var d) ? d : null; }
    public static (long Have, long Need)? LastProgress(Achievement a) { lock (Gate) return Data.Progress.TryGetValue(a.Key, out var p) && p.Length == 2 ? (p[0], p[1]) : null; }
    public static string? SourceOf(AchievementSet s) { lock (Gate) return Data.Sources.GetValueOrDefault(s.Id); }

    /// <summary>The pop-ups raised after <paramref name="seq"/> (the stream overlay asks for these).</summary>
    public static List<Toast> ToastsAfter(long seq) { lock (Toasts) return Toasts.Where(t => t.Seq > seq).ToList(); }
    public static long LastSeq { get { lock (Toasts) return _seq; } }

    /// <summary>Shows a pop-up (also used for RetroAchievements unlocks and the overlay's test button).</summary>
    public static Toast Push(string name, string description, Tier tier, string game, string? icon = null, bool retro = false, int points = 0, bool summary = false)
    {
        Toast t;
        lock (Toasts)
        {
            t = new Toast(++_seq, name, description, tier, game, DateTime.Now, icon, retro, points, summary);
            Toasts.Add(t);
            if (Toasts.Count > 60) Toasts.RemoveAt(0);
        }
        if (AppSettings.Current.AchievementPopups) Unlocked?.Invoke(t);
        return t;
    }

    // ================================================================== watching
    /// <summary>Starts (or restarts, after the settings changed) watching every game that has achievements.</summary>
    public static void Start()
    {
        Stop();
        if (!AppSettings.Current.AchievementsEnabled) return;
        _folders = FolderSignature();
        foreach (var game in GameCatalog.All.Where(g => AchievementSets.ForGame(g.Id) != null))
        {
            var gs = AppSettings.Current.For(game.Id);
            var folder = Directory.Exists(gs.GameFolder) ? gs.GameFolder
                : File.Exists(gs.SaveFilePath) ? Path.GetDirectoryName(gs.SaveFilePath)
                : Directory.Exists(GameSaveFolders.For(game)) ? GameSaveFolders.For(game) : null;
            if (folder == null) continue;
            try
            {
                var w = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
                var g = game;
                w.Changed += (_, e) => OnFile(g, e.FullPath);
                w.Created += (_, e) => OnFile(g, e.FullPath);
                w.Renamed += (_, e) => OnFile(g, e.FullPath);
                w.EnableRaisingEvents = true;
                Watchers.Add(w);
            }
            catch (Exception e) { AppPaths.Log($"Achievements: can't watch {folder}: {e.Message}"); }
        }
        HuntService.Found += OnHuntFound;
        // a slow look at everything (hunt logs grow, saves copied by FTP, the live game): only what changed is checked again
        _timer = new System.Threading.Timer(_ =>
        {
            // a game folder / save chosen since: watch it too
            if (FolderSignature() != _folders) { Start(); return; }
            _ = CheckAllAsync(force: false);
        }, null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(3));
    }

    private static string _folders = "";

    private static string FolderSignature() => string.Join("|", GameCatalog.All.Where(g => AchievementSets.ForGame(g.Id) != null)
        .Select(g => AppSettings.Current.For(g.Id)).Select(gs => gs.GameFolder + ">" + gs.SaveFilePath)) + "|" + GameFolders.Root;

    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        foreach (var w in Watchers) w.Dispose();
        Watchers.Clear();
        HuntService.Found -= OnHuntFound;
    }

    private static readonly Dictionary<string, DateTime> Pending = new();

    private static void OnFile(Game game, string path)
    {
        if (path.Contains("Pokemon Home for", StringComparison.OrdinalIgnoreCase) || path.Contains(GameFolders.HomeExports, StringComparison.OrdinalIgnoreCase) || path.Contains(GameFolders.EditedSaves, StringComparison.OrdinalIgnoreCase) || path.EndsWith(".txt") || path.EndsWith(".tmp")) return;
        lock (Pending)
        {
            var first = !Pending.ContainsKey(game.Id);
            Pending[game.Id] = DateTime.Now;
            if (!first) return;
        }
        // wait until the save has been written completely (5 s of quiet)
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(2000);
                lock (Pending) if ((DateTime.Now - Pending[game.Id]).TotalSeconds >= 5) { Pending.Remove(game.Id); break; }
            }
            await CheckGameAsync(game, force: false);
        });
    }

    private static void OnHuntFound(string species, bool shiny)
    {
        var games = GameCatalog.All.Where(g => g.Bot == BotKind.FrlgSwitch && AppSettings.Current.LastHuntGames.GetValueOrDefault("python") == g.Id);
        foreach (var g in games) _ = CheckGameAsync(g, force: true);
    }

    /// <summary>Checks every game with achievements (force: even when nothing seems to have changed).</summary>
    public static async Task CheckAllAsync(bool force)
    {
        if (!AppSettings.Current.AchievementsEnabled) return;
        foreach (var game in GameCatalog.All.Where(g => AchievementSets.ForGame(g.Id) != null))
            await CheckGameAsync(game, force);
    }

    /// <summary>Checks one game: reads its save / live game, updates the progress and raises pop-ups. Returns a status line.</summary>
    public static async Task<string> CheckGameAsync(Game game, bool force)
    {
        if (AchievementSets.ForGame(game.Id) is not { } set) return "This game uses RetroAchievements.";
        await Checking.WaitAsync();
        try { return await Task.Run(() => Check(game, set, force)); }
        catch (Exception e) { AppPaths.Log($"Achievements ({game.Title}): {e.Message}"); return "Couldn't check: " + e.Message; }
        finally { Checking.Release(); }
    }

    private static string Check(Game game, AchievementSet set, bool force)
    {
        var state = ReadState(game, set, force, out var stamp);
        if (state == null) return stamp; // why not
        lock (Gate)
        {
            if (!force && Stamps.GetValueOrDefault(game.Id) == stamp) return "Nothing changed since the last check.";
            Stamps[game.Id] = stamp;
        }
        return Evaluate(set, state);
    }

    /// <summary>Checks a set against a state (the self-test calls this too). Returns a status line.</summary>
    public static string Evaluate(AchievementSet set, GameState state)
    {
        var store = Data;
        var fresh = new List<Achievement>();
        bool firstSync;
        lock (Gate)
        {
            var legacy = AchievementSets.LegacyId(set.Id);
            firstSync = !store.Synced.Contains(set.Id) && (legacy == null || !store.Synced.Contains(legacy));
            state.Unlocked.Clear();
            foreach (var k in store.Unlocked.Keys) state.Unlocked.Add(k);
            // twice: "earn every other achievement" sees the ones earned in the first pass
            for (var pass = 0; pass < 2; pass++)
                foreach (var a in set.List)
                {
                    var (have, need) = a.Req.Progress(state);
                    store.Progress[a.Key] = new[] { have, need };
                    if (have < need || store.Unlocked.ContainsKey(a.Key)) continue;
                    state.Unlocked.Add(a.Key);
                    // earned before both versions got their own sets: keep its date, no second pop-up
                    if (legacy != null && store.Unlocked.TryGetValue(legacy + "/" + a.Id, out var before)) { store.Unlocked[a.Key] = before; continue; }
                    store.Unlocked[a.Key] = DateTime.Now;
                    fresh.Add(a);
                }
            // "seen" only once Pokémon were read (a save or the live game): the hunter's log alone doesn't count
            if (state.Mons.Count > 0 || state.DexCaught.Count > 0) store.Synced.Add(set.Id);
            store.Sources[set.Id] = $"{state.Source} ({DateTime.Now:g})";
        }
        SaveStore();
        Changed?.Invoke();
        if (fresh.Count == 0) return $"{set.Title}: no new achievements ({Count(set)} of {set.List.Count}).";
        // the first look at a game (or many at once, such as an older save loaded again): one summary instead of a pop-up each
        if (firstSync && fresh.Count > 2 || fresh.Count > 5)
        {
            Push($"{fresh.Count} achievements {(firstSync ? "already earned" : "earned")}",
                $"{string.Join(", ", fresh.OrderByDescending(a => a.Tier).Take(3).Select(a => a.Name))}{(fresh.Count > 3 ? "..." : "")} - {Count(set)} of {set.List.Count} done.",
                fresh.Max(a => a.Tier), set.Title, points: fresh.Sum(a => Achievement.Points(a.Tier)), summary: true);
        }
        else
        {
            foreach (var a in fresh) Push(a.Name, a.Description, a.Tier, set.Title, points: Achievement.Points(a.Tier));
            if (AppSettings.Current.AchievementSound && AppSettings.Current.AchievementPopups) { try { Sounds.Play(); } catch { } }
        }
        AppPaths.Log($"Achievements ({set.Title}): {fresh.Count} new - " + string.Join(", ", fresh.Select(a => a.Name)));
        return $"{set.Title}: {fresh.Count} new achievement(s)! ({Count(set)} of {set.List.Count})";
    }

    public static int Count(AchievementSet set) { lock (Gate) return set.List.Count(a => Data.Unlocked.ContainsKey(a.Key)); }
    public static int Points(AchievementSet set) { lock (Gate) return set.List.Where(a => Data.Unlocked.ContainsKey(a.Key)).Sum(a => Achievement.Points(a.Tier)); }

    /// <summary>Forget one game's achievements (they're read again from the save, quietly).</summary>
    public static void Reset(AchievementSet set)
    {
        lock (Gate)
        {
            foreach (var a in set.List) { Data.Unlocked.Remove(a.Key); Data.Progress.Remove(a.Key); }
            Data.Synced.Remove(set.Id);
            Stamps.Clear();
        }
        SaveStore();
        Changed?.Invoke();
    }

    // ================================================================== reading the game
    /// <summary>
    /// The game's state: its save (the one chosen for the Collection Tracker, else the newest in its game folder), else for
    /// FireRed / LeafGreen on the Switch the live game over sys-botbase. <paramref name="stamp"/>: what was read (for "did it
    /// change?"), or why nothing could be read.
    /// </summary>
    private static GameState? ReadState(Game game, AchievementSet set, bool force, out string stamp)
    {
        var gs = AppSettings.Current.For(game.Id);
        var hunt = HuntCounts(game);
        FoundSave? save = null;
        if (File.Exists(gs.SaveFilePath) && SaveUtil.TryGetSaveFile(gs.SaveFilePath, out var chosen) && chosen != null)
            save = new FoundSave(gs.SaveFilePath, chosen);
        else
            save = SaveService.FindSaves(game, gs).FirstOrDefault();

        // a 3DS game running on the 3DS: its Pokémon read live are the newest (a catch the PC save hasn't got yet)
        var live3ds = game.Platform == Platform.N3DS ? Live3DS(game, force) : null;
        if (save != null && live3ds != null)
        {
            // the live party and boxes, plus what only the save has: badges, money, play time, the bag and the Pokédex flags
            var fromSave = FromSave(set, save.Save, save.Path);
            var st = FromCollection(set, live3ds, game.Versions[0]);
            st.Money = fromSave.Money; st.Hours = fromSave.Hours; st.Badges = fromSave.Badges; st.Items = fromSave.Items;
            st.DexCaught.UnionWith(fromSave.DexCaught);
            st.Source = $"the live game on the 3DS + {fromSave.Source}";
            st.HuntEncounters = hunt.Encounters;
            st.HuntShinies = hunt.Shinies;
            stamp = $"{save.Path}|{File.GetLastWriteTimeUtc(save.Path).Ticks}|{LiveStamp(live3ds)}|{hunt.Encounters}|{hunt.Shinies}";
            return st;
        }
        if (save != null)
        {
            stamp = $"{save.Path}|{File.GetLastWriteTimeUtc(save.Path).Ticks}|{hunt.Encounters}|{hunt.Shinies}";
            var st = FromSave(set, save.Save, save.Path);
            st.HuntEncounters = hunt.Encounters;
            st.HuntShinies = hunt.Shinies;
            return st;
        }
        if (game.Bot == BotKind.FrlgSwitch && !gs.TrackerSource.StartsWith("Save") && LiveAllowed(game, force))
        {
            try
            {
                var s = AppSettings.Current;
                var owned = new LiveFrlg(s.SwitchIP, s.SwitchPort).Using(l => l.ReadCollection(game));
                var st = FromCollection(set, owned, game.Versions[0]);
                st.Source = "the live game on the Switch";
                st.HuntEncounters = hunt.Encounters;
                st.HuntShinies = hunt.Shinies;
                stamp = $"live|{owned.Total}|{owned.Mons.Count(m => m.Pk.IsShiny)}|{owned.Mons.Sum(m => m.Pk.CurrentLevel)}|{hunt.Encounters}|{hunt.Shinies}";
                return st;
            }
            catch (Exception e)
            {
                // no connection any more: the Switch may be off or restarting, so what runs there isn't known
                if (e is IOException or System.Net.Sockets.SocketException) OpenSwitchGame.Saw(null);
                AppPaths.Log($"Achievements ({game.Title}): live read failed: {e.Message}");
            }
        }
        if (live3ds != null)
        {
            var st = FromCollection(set, live3ds, game.Versions[0]);
            st.Source = "the live game on the 3DS";
            st.HuntEncounters = hunt.Encounters;
            st.HuntShinies = hunt.Shinies;
            stamp = $"live3ds|{LiveStamp(live3ds)}|{hunt.Encounters}|{hunt.Shinies}";
            return st;
        }
        if (hunt.Encounters > 0)
        {
            // no save yet: the hunter's own achievements still count
            stamp = $"hunt|{hunt.Encounters}|{hunt.Shinies}";
            return new GameState { Set = set, Version = game.Versions[0], HuntEncounters = hunt.Encounters, HuntShinies = hunt.Shinies, Source = "the hunter's log" };
        }
        stamp = "No save found - set the game folder or choose a save on the game's page (Saves tab / Collection tab).";
        return null;
    }

    private static string LiveStamp(Collection c) =>
        $"{c.Mons.Count}|{c.Mons.Count(m => m.Pk.IsShiny)}|{c.Mons.Sum(m => m.Pk.CurrentLevel)}|" +
        string.Join(",", c.Mons.Select(m => m.Pk.Species * 100 + m.Pk.Form).Distinct().Order());

    /// <summary>The last live read of each 3DS game this session: used again while a new one can't be made (5-minute limit, the Link busy).</summary>
    private static readonly Dictionary<string, Collection> Live3dsSeen = new();

    // the 3DS: one look tells which game runs, so the other 3DS games don't each try to connect (the 3DS is often off)
    private static DateTime _look3ds = DateTime.MinValue;
    private static string? _running3ds;

    /// <summary>
    /// A 3DS game running on the 3DS: its party and boxes read live through ShinyForge Link (like the inspector's "Read my
    /// Pokémon"), so a Pokémon just caught counts. Only when nothing else in ShinyForge uses the Link (a bot, the controller
    /// window) - the Link serves one connection - and at most every 5 minutes per game unless asked. Null = nothing read.
    /// </summary>
    private static Collection? Live3DS(Game game, bool force)
    {
        var ip = AppSettings.Current.ThreeDSIP?.Trim();
        var want = Games3DS.All.FirstOrDefault(g => g.ShinyForgeId == game.Id);
        if (string.IsNullOrEmpty(ip) || want == null || !Boxes3DS.Supported(want)) return null;
        Collection? Seen() { lock (LastLive) return Live3dsSeen.GetValueOrDefault(game.Id); }
        if (ShinyForgeLink.InUse(ip)) return Seen();
        lock (LastLive)
        {
            if (!force && (DateTime.Now - _look3ds).TotalMinutes < 5 && _running3ds != game.Id) return Live3dsSeen.GetValueOrDefault(game.Id);   // another game (or none) runs
            if (!force && LastLive.TryGetValue(game.Id, out var t) && (DateTime.Now - t).TotalMinutes < 5) return Live3dsSeen.GetValueOrDefault(game.Id);
            _look3ds = DateTime.Now;
            _running3ds = null;
        }
        var link = ShinyForgeLink.TryConnectShared(ip, 1500);
        if (link == null) return Seen();   // the 3DS is off or the Link isn't started - quietly
        using var mem = new LinkMemory(link, ownsLink: true);
        try
        {
            var procs = mem.ListProcesses();
            var running = Games3DS.Detect(procs, game.Id);
            lock (LastLive) _running3ds = running?.ShinyForgeId;
            if (running?.ShinyForgeId != game.Id || Games3DS.FindProcess(procs, running) is not { } proc) return Seen();
            lock (LastLive) LastLive[game.Id] = DateTime.Now;
            mem.Attach(proc.Pid);
            var id = mem.Read(running.TrainerTID, 4);
            var (tid, sid) = (BitConverter.ToUInt16(id, 0), BitConverter.ToUInt16(id, 2));
            var slots = Boxes3DS.Read(mem, running, Boxes3DS.Find(mem, running, null));
            if (slots.Count == 0) return Seen();   // title screen
            var c = new Collection { Source = $"Live from the 3DS (TID {tid})" };
            foreach (var s in slots) c.Add(s.Pokemon, s.Pokemon.TID16 == tid && s.Pokemon.SID16 == sid, s.Where + " (live)");
            lock (LastLive) Live3dsSeen[game.Id] = c;
            AppPaths.Log($"Achievements ({game.Title}): read live from the 3DS - {c.Mons.Count} Pokémon in the party and boxes");
            return c;
        }
        catch (Exception e)
        {
            AppPaths.Log($"Achievements ({game.Title}): live 3DS read failed: {e.Message}");
            return Seen();
        }
    }

    private static bool LiveAllowed(Game game, bool force)
    {
        // never while a hunt uses sys-botbase (sys-botbase-cpp serves one connection at a time); at most every 5 minutes unless asked
        if (HuntService.IsPythonHuntRunning()) { OpenSwitchGame.StillOpen(game); return false; }
        if (EncounterBotService.IsRunning) return false;
        // not asked for: only while this game is known to be open - looking could crash the Switch while a game starts
        if (!force && !OpenSwitchGame.IsOpen(game)) return false;
        lock (LastLive)
        {
            if (!force && LastLive.TryGetValue(game.Id, out var t) && (OpenSwitchGame.Now() - t).TotalMinutes < 5) return false;
            if (!HealthMonitor.SwitchReachable(1500)) return false;
            LastLive[game.Id] = OpenSwitchGame.Now();
        }
        return true;
    }

    private static (int Encounters, int Shinies) HuntCounts(Game game)
    {
        try
        {
            if (HuntStats.SourceFor(game) is not { } src || !File.Exists(src.CsvPath)) return (0, 0);
            var r = HuntStats.Compute(src, false);
            return (r.Total, r.ShiniesFound);
        }
        catch { return (0, 0); }
    }

    public static GameState FromSave(AchievementSet set, SaveFile sav, string path)
    {
        var st = FromCollection(set, Collection.FromSave(sav, path), sav.Version);
        st.Source = Path.GetFileName(path);
        try { st.Money = sav.Money; } catch { }
        try { st.Hours = sav.PlayedHours; } catch { }
        try
        {
            if (sav.GetType().GetProperty("Badges") is { } p && p.GetValue(sav) is { } b)
                st.Badges = System.Numerics.BitOperations.PopCount(Convert.ToUInt32(b));
        }
        catch { }
        try
        {
            var items = new Dictionary<int, int>();
            foreach (var pouch in sav.Inventory.Pouches)
                foreach (var it in pouch.Items)
                    if (it.Index > 0 && it.Count > 0) items[it.Index] = items.GetValueOrDefault(it.Index) + it.Count;
            st.Items = items;
        }
        catch { }
        return st;
    }

    public static GameState FromCollection(AchievementSet set, Collection c, GameVersion version)
    {
        var st = new GameState { Set = set, Version = version, Source = c.Source };
        foreach (var o in c.Mons) st.Mons.Add(new Mon(o.Pk, o.OwnOT, o.Where.StartsWith("Party")));
        foreach (var sp in c.DexCaught) st.DexCaught.Add(sp);
        return st;
    }

    private static T Using<TD, T>(this TD d, Func<TD, T> f) where TD : IDisposable { using (d) return f(d); }
}

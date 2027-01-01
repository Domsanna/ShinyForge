using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.OpenHome;

/// <summary>
/// Fills the user's OpenHome (github.com/andrewbenington/OpenHome) with the Pokémon of a game's Inspected Pokémon folder: each
/// game has its own bank, the user's own one with the game's name when there is one. Runs when a scan finishes.
/// <list type="bullet">
/// <item>OpenHome has no way to be told about new Pokémon and writes its whole bank file from memory, so ShinyForge only writes
/// while OpenHome is closed. If it's open, the game waits and is filled as soon as it's closed.</item>
/// <item>A Pokémon already anywhere in OpenHome is never added twice, and one the user put there is never changed. The ones
/// ShinyForge added are remembered, so one that levelled up is updated and one the user released or moved out isn't put back.</item>
/// <item>A Pokémon that left the game stays in its bank, as it does in the Inspected Pokémon folder.</item>
/// <item>Rescan and sort (only when the user asks) does the same and then puts the game's bank in National Dex order.</item>
/// <item>The bank file and every Pokémon file that changes are copied to Data\Backups\OpenHome first.</item>
/// </list>
/// </summary>
public static class OpenHomeBanks
{
    private const int BoxSlots = 120, NewBankBoxes = 30, BackupsToKeep = 20;

    /// <summary>Tests: OpenHome's folder, and where ShinyForge keeps its list and backups. Never the user's own.</summary>
    public static string? TestDataDir, TestStateDir;
    /// <summary>Is OpenHome open? (Replaced by tests.)</summary>
    public static Func<bool> IsOpen = () =>
    {
        var all = Process.GetProcessesByName("OpenHome");
        foreach (var p in all) p.Dispose();
        return all.Length > 0;
    };

    /// <summary>Checked on Windows only: where OpenHome keeps its data elsewhere hasn't been tried.</summary>
    public static bool Supported(Game game) => OsInfo.IsWindows && !game.AutomationOnly;

    /// <summary>OpenHome's data folder, also when the user moved it in OpenHome's settings. Null when it was never opened here.</summary>
    public static string? DataDir()
    {
        var dir = TestDataDir ?? Path.Combine(OsInfo.DataRoot, "OpenHome");
        try
        {
            var config = Path.Combine(dir, "startup-config.json");
            if (File.Exists(config) && (string?)JsonNode.Parse(File.ReadAllText(config))?["data_dir_path"] is { Length: > 0 } moved) dir = moved;
        }
        catch (Exception e) { AppPaths.Log("OpenHome: couldn't read startup-config.json: " + e.Message); return null; }
        return File.Exists(BanksFile(dir)) && Directory.Exists(MonsDir(dir)) ? dir : null;
    }

    private static string BanksFile(string dir) => Path.Combine(dir, "storage", "banks.json");
    private static string MonsDir(string dir) => Path.Combine(dir, "storage", "mons_v2");
    private static string StateDir => TestStateDir ?? AppPaths.DataDir;
    private static string StateFile => Path.Combine(StateDir, "OpenHome", "added.json");
    public static string BackupsDir => Path.Combine(StateDir, "Backups", "OpenHome");

    /// <summary>What ShinyForge remembers: the games waiting for OpenHome to close, and the Pokémon it added.</summary>
    private sealed class State
    {
        public HashSet<string> Waiting { get; set; } = new();
        /// <summary>The waiting games that are also to be sorted.</summary>
        public HashSet<string> Sorting { get; set; } = new();
        public Dictionary<string, Added> Mons { get; set; } = new();
    }

    /// <summary>How far a Pokémon got: its files may be missing (Planned), written but maybe overwritten by an OpenHome opened meanwhile (Written), or in OpenHome for sure.</summary>
    private enum Step { Planned, Written, Stored }

    private sealed class Added
    {
        public string Game { get; set; } = "";
        public Step Step { get; set; }
        /// <summary>A Game Boy Pokémon's <see cref="OpenHomeFile.GameBoyKey(PKM)"/>: its OpenHome name can't be worked out again after it levelled up.</summary>
        public string? Key { get; set; }
        /// <summary>The game's Pokémon and the OpenHome file as they were when ShinyForge last wrote it.</summary>
        public string Source { get; set; } = "";
        public string File { get; set; } = "";
    }

    public sealed record Result(int Added, int Updated, int Already, int Left, int Failed, string Bank)
    {
        /// <summary>Pokémon that got another place by sorting; null = not asked to sort.</summary>
        public int? Moved { get; init; }
        /// <summary>Files in the folder that can't go into OpenHome: a format it doesn't keep, or unreadable.</summary>
        public int Older { get; init; }
        public int Unreadable { get; init; }
        /// <summary>Not added because OpenHome has another Pokémon under the same name (see <see cref="OpenHomeFile.IsSame"/>).</summary>
        public IReadOnlyList<string> Twins { get; init; } = [];
    }

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Timer? _timer;

    /// <summary>
    /// Fills the game's bank now, or as soon as OpenHome is closed. Never throws; says nothing when the user doesn't use OpenHome
    /// or turned it off (<paramref name="asked"/> = the user pressed the button, so every answer is said).
    /// </summary>
    public static Task FillAsync(Game game, Action<string> log, bool asked = false) => FillAsync(game, log, asked, false, null);

    /// <summary>
    /// The user's Rescan and sort: reads each game's Inspected Pokémon folder again, with whatever the user put there, adds what
    /// OpenHome doesn't have yet and puts the game's bank in National Dex order. Never throws.
    /// </summary>
    public static async Task RescanAsync(IReadOnlyList<Game> games, Action<string> log)
    {
        var list = games.Where(g => Supported(g) && Directory.Exists(Path.Combine(GameFolders.For(g), GameFolders.Inspected))).ToList();
        if (list.Count == 0) { log("OpenHome: there are no Inspected Pokémon folders to read yet."); return; }
        if (await Task.Run(DataDir) == null) { log("OpenHome: its data wasn't found on this PC. Install OpenHome and open it once, then try again."); return; }
        var run = DateTime.Now.ToString(RunName);
        foreach (var g in list) await FillAsync(g, log, true, true, run);
        if (list.Count > 1) log($"OpenHome: {list.Count} games done.");
    }

    private static async Task FillAsync(Game game, Action<string> log, bool asked, bool sort, string? run)
    {
        if (!asked && (!AppSettings.Current.OpenHomeFill || !Supported(game))) return;
        await Gate.WaitAsync();
        try
        {
            if (!Supported(game)) { log("OpenHome: this only works on Windows so far."); return; }
            if (await Task.Run(DataDir) is not { } dir)
            {
                if (asked) log("OpenHome: its data wasn't found on this PC. Install OpenHome and open it once, then try again.");
                return;
            }
            sort |= Load().Sorting.Contains(game.Id);
            if (IsOpen())
            {
                SetWaiting(game, true, sort);
                Start();
                log(sort ? $"OpenHome is open: the {game.Title} bank is filled and sorted as soon as you close it." : "OpenHome is open: its bank is filled as soon as you close it.");
                return;
            }
            var r = await Task.Run(() => Fill(game, dir, sort, run));
            // opened while ShinyForge was writing: it may save the banks it read before, so look again when it's closed
            var opened = IsOpen();
            SetWaiting(game, opened, sort);
            if (opened) Start();
            log(Describe(r, game));
        }
        catch (Exception e)
        {
            log("OpenHome: couldn't fill its bank - " + e.Message);
            AppPaths.Log($"OpenHome: {game.Title}: {e}");
        }
        finally { Gate.Release(); }
    }

    private static string Describe(Result r, Game game)
    {
        if (r.Added + r.Updated + r.Already + r.Left + r.Failed + r.Older + r.Unreadable + r.Twins.Count + (r.Moved ?? 0) == 0) return $"OpenHome: no inspected Pokémon for {game.Title} yet.";
        return $"OpenHome, bank \"{r.Bank}\": {r.Added} added, {r.Updated} updated, {r.Already} already there" +
               (r.Left > 0 ? $", {r.Left} left out (you released or moved them in OpenHome)" : "") +
               (r.Twins.Count > 0 ? $", {r.Twins.Count} not added ({string.Join(", ", r.Twins)}: OpenHome already has another one with the same ID, like the same event Pokémon from another game, and can only keep one)" : "") +
               (r.Failed > 0 ? $", {r.Failed} couldn't be added (see ShinyForge's log)" : "") +
               (r.Moved == null ? "" : (r.Older > 0 ? $", {r.Older} skipped (OpenHome doesn't keep that kind of file)" : "") + (r.Unreadable > 0 ? $", {r.Unreadable} files couldn't be read" : "") +
                                       (r.Moved > 0 ? $"; sorted by National Dex number, {r.Moved} moved" : "; already in National Dex order")) + ".";
    }

    /// <summary>Fills the games that were waiting for OpenHome to close. Called at start and when a game starts waiting.</summary>
    public static void Start()
    {
        if (!OsInfo.IsWindows) return;
        lock (Gate) _timer ??= new Timer(async _ => await CheckWaiting(), null, TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
    }

    private static async Task CheckWaiting()
    {
        var again = false;
        try
        {
            var waiting = Load().Waiting;
            if (waiting.Count > 0)
            {
                if (!IsOpen())
                    foreach (var g in GameCatalog.All.Where(g => waiting.Contains(g.Id)))
                        await FillAsync(g, s => AppPaths.Log(s), asked: true);
                else again = true;
            }
            // a fill that found OpenHome open again is still waiting; one that failed is tried at the next scan or start
            again |= IsOpen() && Load().Waiting.Count > 0;
        }
        catch (Exception e) { AppPaths.Log("OpenHome: " + e.Message); }
        lock (Gate)
        {
            if (again) _timer?.Change(TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);
            else { _timer?.Dispose(); _timer = null; }
        }
    }

    public static bool IsWaiting(Game game) { try { return Load().Waiting.Contains(game.Id); } catch { return false; } }

    /// <summary>Automatic filling was turned off: nothing waits any more.</summary>
    public static void StopWaiting() { try { var s = Load(); if (s.Waiting.Count > 0) { s.Waiting.IntersectWith(s.Sorting); Save(s); } } catch (Exception e) { AppPaths.Log("OpenHome: " + e.Message); } }

    private static void SetWaiting(Game game, bool on, bool sort)
    {
        var s = Load();
        var changed = on ? s.Waiting.Add(game.Id) : s.Waiting.Remove(game.Id);
        changed |= on && sort ? s.Sorting.Add(game.Id) : !on && s.Sorting.Remove(game.Id);
        if (changed) Save(s);
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>Held while a file is replaced and while the page reads one: Windows doesn't replace a file somebody has open.</summary>
    private static readonly object FileLock = new();
    private static string ReadShared(string file) { lock (FileLock) return File.ReadAllText(file); }

    private static State Load() => File.Exists(StateFile) ? JsonSerializer.Deserialize<State>(ReadShared(StateFile), Json) ?? new() : new();
    private static void Save(State s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
        Replace(StateFile, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(s, Json)));
    }

    /// <summary>The whole file or none of it, also when the PC turns off in between.</summary>
    private static void Replace(string file, byte[] data)
    {
        var tmp = file + ".shinyforge.tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { f.Write(data); f.Flush(flushToDisk: true); }
        for (var tries = 1; ; tries++)
            try { lock (FileLock) File.Move(tmp, file, overwrite: true); return; }
            catch (Exception e) when (tries < 10 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(50); }   // a virus scanner or backup program has it open for a moment
    }

    private static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data), 0, 12);

    /// <summary>Bank names are compared without "Pokémon", accents, spaces and punctuation, and with the common misspelling "Brillant".</summary>
    private static string Plain(string? name)
    {
        var s = new string((name ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return (s.StartsWith("pokemon") ? s["pokemon".Length..] : s).Replace("brillant", "brilliant");
    }

    private static JsonArray Banks(JsonObject doc)
    {
        // anything that isn't the bank file ShinyForge knows is left alone
        if (doc["banks"] is not JsonArray { Count: > 0 } banks || banks.Any(b => b is not JsonObject o || o["index"] is null || o["boxes"] is not JsonArray boxes
                || boxes.Any(x => x is not JsonObject bo || bo["index"] is null || bo["identifiers"] is not JsonObject)))
            throw new InvalidDataException("this OpenHome version keeps its banks in a way ShinyForge doesn't know yet. Its files weren't touched.");
        return banks;
    }

    private static JsonObject? BankOf(JsonArray banks, Game game)
    {
        // FireRed / LeafGreen on the Switch: a bank of their own if there is one, else the user's one FireRed bank
        var names = new[] { Plain(GameFolders.Name(game)), Plain(game.Title), Plain(game.Title.Replace("(Switch)", "")) };
        var byIndex = banks.Cast<JsonObject>().OrderBy(b => (int)b["index"]!).ToList();
        return names.Select(n => byIndex.FirstOrDefault(b => Plain((string?)b["name"]) == n)).FirstOrDefault(b => b != null);
    }

    private static Result Fill(Game game, string dir, bool sort, string? run)
    {
        // every trainer's folder of the game: one bank holds the whole game
        var folder = GameFolders.Sub(game, GameFolders.Inspected);
        var files = new List<(string File, PKM Pk)>();
        var named = 0;
        foreach (var d in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).Prepend(folder)
                     .Where(d => !Path.GetFileName(d).Equals(InspectedTracker.ReportsFolder, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
        {
            files.AddRange(GameFolders.PokemonFiles(d).OrderBy(f => f.File, StringComparer.OrdinalIgnoreCase).Select(f => (f.File, OpenHomeFile.Usable(f.Pk))));
            named += Directory.EnumerateFiles(d).Count(GameFolders.IsPokemonFile);
        }
        var (older, unreadable) = (files.Count(f => !OpenHomeFile.CanConvert(f.Pk)), named - files.Count);
        // the same Pokémon saved twice (two trainers looked at it): the one that's further along
        var mons = files.Where(f => OpenHomeFile.CanConvert(f.Pk)).GroupBy(f => OpenHomeFile.GameBoyKey(f.Pk) ?? OpenHomeFile.IdOf(f.Pk) + (f.Pk.Format < 6 ? "" : $"-{f.Pk.EncryptionConstant:x8}"))
            .Select(g => (Id: "", Mon: g.OrderByDescending(f => f.Pk.EXP).ThenByDescending(f => File.GetLastWriteTimeUtc(f.File)).First())).ToList();
        if (mons.Count == 0 && !sort) return new(0, 0, 0, 0, 0, "");

        var (banksFile, monsDir) = (BanksFile(dir), MonsDir(dir));
        var before = File.ReadAllBytes(banksFile);
        var doc = JsonNode.Parse(before) as JsonObject ?? throw new InvalidDataException("OpenHome's bank file couldn't be read.");
        var banks = Banks(doc);
        if (Directory.EnumerateFiles(monsDir, "*.ohpkm").FirstOrDefault() is { } sample && !OpenHomeFile.IsKnownFormat(File.ReadAllBytes(sample)))
            throw new InvalidDataException("this OpenHome version keeps its Pokémon in a way ShinyForge doesn't know yet. Its files weren't touched.");
        var placed = banks.SelectMany(b => b!["boxes"]!.AsArray()).SelectMany(x => x!["identifiers"]!.AsObject())
            .Select(i => (string?)i.Value ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);

        var state = Load();
        // Game Boy Pokémon: the name they got in OpenHome, whoever added them; the ones that left it are only on ShinyForge's list
        var gameBoy = new Dictionary<string, string>();
        if (mons.Any(m => m.Mon.Pk is GBPKM))
        {
            foreach (var (id, a) in state.Mons) if (a.Key != null) gameBoy[a.Key] = id;
            foreach (var f in Directory.EnumerateFiles(monsDir, "*.ohpkm").Order(StringComparer.Ordinal))
                if (OpenHomeFile.GameBoyKey(File.ReadAllBytes(f)) is { } key) gameBoy[key] = Path.GetFileNameWithoutExtension(f);
        }
        mons = mons.Select(m => (OpenHomeFile.GameBoyKey(m.Mon.Pk) is { } key && gameBoy.TryGetValue(key, out var known) ? known : OpenHomeFile.IdOf(m.Mon.Pk), m.Mon)).ToList();
        var version = game.Versions[0];
        var keys = mons.DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => OpenHomeFile.GameBoyKey(m.Mon.Pk));
        foreach (var (id, a) in state.Mons.Where(m => placed.Contains(m.Key)).ToList())
        {
            // planned but never written, and it's there anyway: the user added it, so it's theirs
            if (a.Step == Step.Planned && (!File.Exists(Path.Combine(monsDir, id + ".ohpkm")) || Hash(File.ReadAllBytes(Path.Combine(monsDir, id + ".ohpkm"))) != a.File))
                state.Mons.Remove(id);
            else a.Step = Step.Stored;
        }
        var write = new List<(string Id, byte[] File, string Source, bool New)>();
        var place = new List<string>();
        int already = 0, left = 0, failed = 0;
        var (seen, twins) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new List<string>());
        foreach (var (id, (file, pk)) in mons)
        {
            try
            {
                var target = Path.Combine(monsDir, id + ".ohpkm");
                var source = Hash(pk.Data);
                var met = DateOnly.FromDateTime(File.GetLastWriteTime(file));
                var ours = state.Mons.GetValueOrDefault(id);
                if (File.Exists(target) && !OpenHomeFile.IsSame(File.ReadAllBytes(target), pk) || !seen.Add(id) && !placed.Contains(id))
                { twins.Add(SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English)); continue; }
                if (placed.Contains(id))
                {
                    if (ours != null && ours.Source != source && File.Exists(target) && OpenHomeFile.Update(File.ReadAllBytes(target), pk, met, version) is { } newer)
                        write.Add((id, newer, source, false));
                    else already++;
                }
                else if (ours == null)
                {
                    if (File.Exists(target)) already++;   // the user's own, in one of OpenHome's saves
                    else { write.Add((id, OpenHomeFile.Create(pk, met, version), source, true)); place.Add(id); }
                }
                // written by ShinyForge, but it never reached the bank (stopped halfway, or OpenHome was opened at that moment)
                else if (ours.Step == Step.Planned || (ours.Step == Step.Written && File.Exists(target) && Hash(File.ReadAllBytes(target)) == ours.File))
                { write.Add((id, OpenHomeFile.Create(pk, met, version), source, true)); place.Add(id); }
                else left++;
            }
            catch (Exception e) { failed++; AppPaths.Log($"OpenHome: {Path.GetFileName(file)}: {e.Message}"); }
        }

        var bank = BankOf(banks, game);
        var bankName = (string?)bank?["name"] ?? GameFolders.Name(game);
        Result Done(int added, int updated, int moved) => new(added, updated, already, left, failed, bankName) { Moved = sort ? moved : null, Older = older, Unreadable = unreadable, Twins = twins };
        if (write.Count == 0 && (!sort || bank == null)) { Save(state); return Done(0, 0, 0); }

        if (place.Count > 0)
        {
            if (bank == null) banks.Add(bank = NewBank(bankName, banks.Max(b => (int)b!["index"]!) + 1));
            Place(bank, place, skipNamed: sort);
        }
        var moved = 0;
        if (sort && bank != null)
        {
            var fresh = write.ToDictionary(w => w.Id, w => w.File, StringComparer.OrdinalIgnoreCase);
            moved = Sort(bank, id => fresh.TryGetValue(id, out var f) ? OpenHomeFile.DexOf(f)
                : Path.Combine(monsDir, id + ".ohpkm") is var file && File.Exists(file) ? OpenHomeFile.DexOf(File.ReadAllBytes(file)) : null, place);
        }
        if (write.Count == 0 && moved == 0) { Save(state); return Done(0, 0, 0); }
        Backup(run == null ? DateTime.Now.ToString(RunName) : $"{run} {game.Id}", banksFile, write.Where(w => !w.New).Select(w => Path.Combine(monsDir, w.Id + ".ohpkm")).Where(File.Exists));

        // the list first, then the Pokémon, the bank file last: whatever stops this, the next scan finishes it
        foreach (var w in write.Where(w => w.New)) state.Mons[w.Id] = new Added { Game = game.Id, Step = Step.Planned, Source = w.Source, File = Hash(w.File), Key = keys.GetValueOrDefault(w.Id) };
        Save(state);
        if (IsOpen())
        {
            SetWaiting(game, true, sort);
            Start();
            throw new IOException("it was opened just now. The bank is filled as soon as you close it.");
        }
        foreach (var w in write) Replace(Path.Combine(monsDir, w.Id + ".ohpkm"), w.File);
        if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(banksFile))) throw new IOException("OpenHome changed its banks at the same moment. Try again.");
        if (place.Count > 0 || moved > 0) Replace(banksFile, JsonSerializer.SerializeToUtf8Bytes(doc));
        var safe = !IsOpen();   // opened since: it may still save the banks it read before
        foreach (var w in write)
        {
            var a = state.Mons[w.Id];
            if (w.New) a.Step = safe ? Step.Stored : Step.Written;
            (a.Source, a.File) = (w.Source, Hash(w.File));
        }
        Save(state);
        var r = Done(place.Count, write.Count - place.Count, moved);
        AppPaths.Log($"OpenHome: {game.Title} -> \"{bankName}\": {r.Added} added, {r.Updated} updated, {already} already there, {left} left out, {failed} failed{(twins.Count > 0 ? $", not added (same ID as another): {string.Join(", ", twins)}" : "")}{(sort ? $", {moved} moved by sorting" : "")}.");
        return r;
    }

    private static JsonObject NewBox(int index) => new()
    { ["id"] = Guid.NewGuid().ToString(), ["name"] = null, ["index"] = index, ["identifiers"] = new JsonObject() };

    private static JsonObject NewBank(string name, int index) => new()
    {
        ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["index"] = index,
        ["boxes"] = new JsonArray(Enumerable.Range(0, NewBankBoxes).Select(i => (JsonNode)NewBox(i)).ToArray()), ["current_box"] = 0,
    };

    /// <summary>A box the user gave a name: they decide what's in it.</summary>
    private static bool IsNamed(JsonNode? box) => !string.IsNullOrWhiteSpace((string?)box!["name"]);

    /// <summary>
    /// Puts the bank in National Dex order (then by form; the same ones keep their order), from the first box on without gaps.
    /// Boxes with a name stay as they are. Returns how many that were already there got another place.
    /// </summary>
    private static int Sort(JsonObject bank, Func<string, (int Species, int Form)?> dex, IReadOnlyCollection<string> added)
    {
        var boxes = bank["boxes"]!.AsArray().Where(b => !IsNamed(b)).OrderBy(b => (int)b!["index"]!).ToList();
        var all = new List<(string Id, int Box, int Slot)>();
        for (var b = 0; b < boxes.Count; b++)
            foreach (var (slot, id) in boxes[b]!["identifiers"]!.AsObject())
                all.Add(int.TryParse(slot, out var n) && n is >= 0 and < BoxSlots && (string?)id is { Length: > 0 } s ? (s, b, n)
                    : throw new InvalidDataException("this OpenHome version keeps its boxes in a way ShinyForge doesn't know yet. Its files weren't touched."));
        // one OpenHome has no readable file for goes last
        var sorted = all.OrderBy(m => m.Box).ThenBy(m => m.Slot).Select(m => (m, Dex: dex(m.Id) ?? (int.MaxValue, 0))).OrderBy(x => x.Dex).Select(x => x.m).ToList();
        foreach (var b in boxes) b!["identifiers"] = new JsonObject();
        for (var i = 0; i < sorted.Count; i++) boxes[i / BoxSlots]!["identifiers"]![(i % BoxSlots).ToString()] = sorted[i].Id;
        var isNew = added.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return sorted.Where((m, i) => !isNew.Contains(m.Id) && (m.Box, m.Slot) != (i / BoxSlots, i % BoxSlots)).Count();
    }

    /// <summary>Puts the Pokémon in the bank's free slots in order; a full bank gets another box.</summary>
    private static void Place(JsonObject bank, List<string> ids, bool skipNamed)
    {
        var boxes = bank["boxes"]!.AsArray();
        var next = 0;
        foreach (var slots in boxes.Where(b => !skipNamed || !IsNamed(b)).OrderBy(b => (int)b!["index"]!).Select(b => b!["identifiers"]!.AsObject()).ToList())
            for (var i = 0; i < BoxSlots && next < ids.Count; i++)
                if (!slots.ContainsKey(i.ToString())) slots[i.ToString()] = ids[next++];
        while (next < ids.Count)
        {
            var box = NewBox(boxes.Count == 0 ? 0 : boxes.Max(b => (int)b!["index"]!) + 1);
            for (var i = 0; i < BoxSlots && next < ids.Count; i++) box["identifiers"]![i.ToString()] = ids[next++];
            boxes.Add(box);
        }
    }

    private const string RunName = "yyyyMMdd-HHmmss-fff";

    /// <summary>Copies what's about to change; without a copy nothing is changed.</summary>
    private static void Backup(string name, string banksFile, IEnumerable<string> mons)
    {
        var to = Directory.CreateDirectory(Path.Combine(BackupsDir, name)).FullName;
        File.Copy(banksFile, Path.Combine(to, "banks.json"));
        foreach (var m in mons) File.Copy(m, Path.Combine(Directory.CreateDirectory(Path.Combine(to, "mons_v2")).FullName, Path.GetFileName(m)));
        // a rescan of all games is one time, with a folder for each game that changed
        foreach (var old in Directory.GetDirectories(BackupsDir).GroupBy(d => Path.GetFileName(d).Split(' ')[0]).OrderByDescending(g => g.Key, StringComparer.Ordinal).Skip(BackupsToKeep).SelectMany(g => g))
            try { Directory.Delete(old, recursive: true); } catch { }
    }

    /// <summary>One line for the game's Collection tab.</summary>
    public static string StatusLine(Game game)
    {
        try
        {
            if (DataDir() is not { } dir) return "OpenHome wasn't found on this PC. Install it and open it once, and its banks are filled from then on.";
            if (IsWaiting(game)) return "Waiting for you to close OpenHome.";
            var bank = BankOf(Banks(JsonNode.Parse(ReadShared(BanksFile(dir)))!.AsObject()), game);
            if (bank == null) return $"OpenHome has no bank for this game yet: ShinyForge makes \"{GameFolders.Name(game)}\".";
            var ids = bank["boxes"]!.AsArray().SelectMany(b => b!["identifiers"]!.AsObject()).Select(i => (string?)i.Value ?? "").ToList();
            var ours = Load().Mons;
            return $"Bank \"{(string?)bank["name"]}\": {ids.Count} Pokémon, {ids.Count(ours.ContainsKey)} of them added by ShinyForge.";
        }
        catch (Exception e) { return "OpenHome: " + e.Message; }
    }
}

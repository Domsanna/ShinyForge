using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.Services.EventTrade;

/// <summary>A Pokémon the inspector looked at: the file it was saved as and the Pokémon.</summary>
public sealed record InspectedPokemon(string File, PKM Pokemon);

/// <summary>
/// The Pokémon inspector: the player trades a Pokémon to ShinyForge, ShinyForge reads everything about it with PKHeX
/// (<see cref="PokemonReport"/>) and gives it back unchanged - it never keeps or edits it.
/// - Local wireless (the ESP32 board with pokeldn): a touch trade. The board offers a stand-in Pokémon, the console sends
///   theirs, then pokeldn's trade back offers it back byte for byte and the player trades the stand-in back.
/// - Online (sys-botbase on a Switch): nothing is traded at all - the bot opens a Link Trade, reads the Pokémon the
///   player offers from the trade screen and leaves the trade.
/// - 3DS (Ultra Sun / Ultra Moon, in person): the bot 3DS runs ShinyForge Link; ShinyForge reads the Pokémon the other 3DS
///   offers on the Link Trade screen from the bot 3DS's memory (<see cref="TradeOffer3DS"/>) - nothing is traded.
/// A copy of what was looked at (and its report as text) is kept in Event Trades\Inspected.
/// </summary>
public sealed class PokemonInspector
{
    public const string Feature = "Pokémon inspector";
    public event Action<string>? Log;
    public event Action<string>? Status;
    /// <summary>A Pokémon arrived (its copy is saved) - the window shows its report.</summary>
    public event Action<InspectedPokemon>? Inspected;

    /// <summary>The game's "Inspected Pokémon" folder in its master folder (GameFolders).</summary>
    public static string Folder(GameVersion v) => GameFolders.Sub(v, GameFolders.Inspected);

    private void Say(string s) { Log?.Invoke($"{DateTime.Now:HH:mm:ss}  {s}"); AppPaths.Log("Pokémon inspector: " + s); }

    /// <summary>Why a game can't be inspected the chosen way, or null when it can.</summary>
    public static string? CantInspect(GameVersion v, bool online)
    {
        var t = TradeGames.For(v);
        if (t.Link) return null;   // the 3DS way: no board, no online
        if (!t.CanTrade) return t.Note.Replace("the events can still be saved as files", "use Open a file with a PKHeX file of it instead");
        if (online && !t.Online) return $"Pokémon {TradeGames.Name(v)} can't be traded online by ShinyForge - use local wireless (the ESP32 board).";
        if (!online && !t.Board) return $"Pokémon {TradeGames.Name(v)} can't be traded over local wireless - tick online.";
        return null;
    }

    /// <summary>The bot 3DS (ShinyForge Link) for the 3DS games.</summary>
    public string ThreeDSHost { get; set; } = "";
    /// <summary>3DS: learn again where the game keeps the offered Pokémon (the remembered spot shows nothing).</summary>
    public bool Relearn { get; set; }
    /// <summary>The player's trainer name typed at the start: which player's folder the Pokémon go in (InspectedTracker).</summary>
    public string? Trainer { get; set; }

    public Task RunAsync(GameVersion v, bool online, string linkCode, int waitSeconds, CancellationToken ct) =>
        Task.Run(() =>
        {
            if (TradeGames.For(v).Link) ThreeDS(v, ct);
            else if (online) Online(v, linkCode, waitSeconds, ct);
            else Board(v, linkCode, ct);
        }, ct);

    // ------------------------------------------------------------------------------------------------ 3DS (ShinyForge Link)
    /// <summary>ShinyForge Link on <paramref name="host"/>, attached to the game <paramref name="v"/> (which must be running).</summary>
    internal static LinkMemory Connect3DS(GameVersion v, string host, out Game3DS game)
    {
        var want = Games3DS.All.FirstOrDefault(g => g.Name == "Pokémon " + TradeGames.Name(v))
                   ?? throw new InvalidOperationException($"Pokémon {TradeGames.Name(v)} isn't a 3DS game ShinyForge Link can read.");
        var link = ShinyForgeLink.TryConnectShared(host, 2500)
                   ?? throw new InvalidOperationException($"ShinyForge Link doesn't answer at {host}. On the 3DS, start it with the " +
                                                          "ShinyForge Link launcher (Homebrew Launcher), and check the 3DS IP in Settings.");
        var mem = new LinkMemory(link, ownsLink: true);
        try
        {
            var procs = mem.ListProcesses();
            var running = Games3DS.Detect(procs, want.ShinyForgeId);
            if (running == null || running.ShinyForgeId != want.ShinyForgeId || Games3DS.FindProcess(procs, running) is not { } proc)
                throw new InvalidOperationException($"Pokémon {TradeGames.Name(v)} isn't running on the 3DS" +
                                                    (running != null ? $" ({running.Name} is)" : "") + ". Open it and load your save first.");
            mem.Attach(proc.Pid);
            game = running;
            return mem;
        }
        catch { mem.Dispose(); throw; }
    }

    /// <summary>
    /// One 3DS, no trade: every Pokémon in the running game's party and boxes, read through ShinyForge Link.
    /// </summary>
    public static Task<List<BoxSlot>> ReadOwnAsync(GameVersion v, string host, Action<string>? say) => Task.Run(() =>
    {
        using var mem = Connect3DS(v, host, out var game);
        var at = Boxes3DS.Find(mem, game, say);
        var list = Boxes3DS.Read(mem, game, at);
        AppPaths.Log($"Pokémon inspector: read {list.Count} Pokémon from {game.Name}'s party and boxes (boxes at 0x{at:X8}).");
        return list;
    });

    /// <summary>What <see cref="SaveNew"/> did: new copies, copies of changed Pokémon replaced, Pokémon already saved, ones that couldn't be saved.</summary>
    public sealed record SaveCount(int New, int Updated, int Already, int Failed);

    /// <summary><see cref="SaveNew"/>, returning how many files were written.</summary>
    public static int SaveAll(IReadOnlyList<PKM> pokemon, GameVersion v, string? trainer, Action<int, int>? progress, CancellationToken ct = default)
    {
        var r = SaveNew(pokemon, GameFolders.GameOf(v), trainer, progress, ct);
        return r.New + r.Updated;
    }

    /// <summary>
    /// Saves a copy and the report of every Pokémon read from the game's party and boxes, like <see cref="Save"/> one by one but
    /// reading the folder once: a Pokémon whose copy is already there unchanged (and has its report) is left alone, an older
    /// copy of a changed one (levelled up, evolved...) is replaced with its report.
    /// </summary>
    public static SaveCount SaveNew(IReadOnlyList<PKM> pokemon, Game game, string? trainer, Action<int, int>? progress, CancellationToken ct = default)
    {
        InspectedTracker.Organize(game, trainer);   // copies saved before (or in the wrong folder) go where they belong first
        var have = InspectedTracker.TreeFiles(game, trainer).GroupBy(x => InspectedTracker.Identity(x.Pk)).ToDictionary(g => g.Key, g => g.ToList());
        // Pokémon of this read that are the same one twice (a cloned pair) are all kept, side by side
        var groups = pokemon.GroupBy(InspectedTracker.Identity).ToList();
        int added = 0, updated = 0, already = 0, failed = 0, done = 0;
        foreach (var g in groups)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(done, pokemon.Count);
            done += g.Count();
            try
            {
                // copies of each other are one file
                var unique = g.DistinctBy(p => Convert.ToBase64String(Kept(p))).ToList();
                already += g.Count() - unique.Count;
                var old = have.GetValueOrDefault(g.Key) ?? new();
                bool SavedAs(PKM p, (string File, PKM Pk) o) => o.Pk.GetType() == p.GetType() && Kept(p).AsSpan().SequenceEqual(Kept(o.Pk));
                var fresh = unique.Where(p => !old.Any(o => SavedAs(p, o))).ToList();
                foreach (var o in old.Where(o => !File.Exists(InspectedTracker.ReportOf(o.File))))
                    File.WriteAllText(InspectedTracker.ReportOf(o.File), PokemonReport.Text(PokemonReport.Of(o.Pk)));
                already += unique.Count - fresh.Count;
                var stale = old.Where(o => !unique.Any(p => SavedAs(p, o))).ToList();
                // a changed Pokémon replaces the one copy it can have grown from; any other copy (a clone, two Game Boy Pokémon
                // that look like the same one) stays
                bool noId = g.First() is { EncryptionConstant: 0, PID: 0 };
                var replace = new List<(string File, PKM Pk)>();
                foreach (var p in fresh)
                {
                    var o = stale.Where(o => !replace.Contains(o) && o.Pk.EXP <= p.EXP && (!noId || o.Pk.Nickname == p.Nickname || !o.Pk.IsNicknamed))
                        .OrderByDescending(o => o.Pk.EXP).FirstOrDefault();
                    if (o.File != null) replace.Add(o);
                }
                stale = replace;
                // the new copy is written before the old one goes, so stopping or failing here never loses one
                foreach (var pk in fresh)
                {
                    var file = GameFolders.SavePokemon(pk, Directory.CreateDirectory(InspectedTracker.PlaceFor(pk, game, trainer)).FullName);
                    File.WriteAllText(InspectedTracker.ReportOf(file), PokemonReport.Text(PokemonReport.Of(pk)));
                    stale.RemoveAll(o => string.Equals(o.File, file, StringComparison.OrdinalIgnoreCase));
                }
                foreach (var o in stale) InspectedTracker.Delete(o.File);
                var replaced = Math.Min(stale.Count, fresh.Count);
                updated += replaced;
                added += fresh.Count - replaced;
            }
            catch (Exception e)
            {
                failed += g.Count();
                AppPaths.Log($"Pokémon inspector: couldn't save {ReceivedPokemon.NameOf(g.First())}: {e.Message}");
            }
        }
        progress?.Invoke(pokemon.Count, pokemon.Count);
        return new(added, updated, already, failed);
    }

    /// <summary>
    /// What makes a saved copy the same as a Pokémon just read: its stored data without the battle stats behind it (a box slot has
    /// none, a party slot has) and without its HP and status condition, which newer games keep in the stored part - so moving,
    /// hurting or healing a Pokémon changes nothing.
    /// </summary>
    private static byte[] Kept(PKM pk)
    {
        var p = pk.Clone();
        p.Stat_HPCurrent = 0;
        p.Status_Condition = 0;
        p.RefreshChecksum();
        return Bytes.PlainParty(p)[..Math.Min(p.SIZE_STORED, p.SIZE_PARTY)];
    }

    private void ThreeDS(GameVersion v, CancellationToken ct)
    {
        Status?.Invoke($"Connecting to ShinyForge Link on the 3DS at {ThreeDSHost}...");
        using var mem = Connect3DS(v, ThreeDSHost, out var game);
        var gameId = game.ShinyForgeId;
        ushort tid = 0, sid = 0;
        string? ot = null;
        try
        {
            var id = mem.Read(game.TrainerTID, 4);
            (tid, sid) = (BitConverter.ToUInt16(id, 0), BitConverter.ToUInt16(id, 2));
            ot = System.Text.Encoding.Unicode.GetString(mem.Read(game.TrainerName, 26)).Split('\0')[0];
            Say($"Connected to {game.Name} on the bot 3DS (trainer {ot}).");
        }
        catch (Exception e) { Say("Couldn't read the bot 3DS's trainer card: " + e.Message); }

        var spots = Relearn ? Array.Empty<uint>() : TradeOffer3DS.Learned(gameId);
        string? last = null;
        var count = 0;
        if (spots.Length == 0)
        {
            spots = Learn(mem, game, gameId, tid, sid, ot, ct, out var first);
            if (first != null) { last = first.Key; count = 1; Report3DS(first.Pokemon, v); }
        }
        else
        {
            // what's there now was offered before Start: not reported again
            var stale = spots.Select(a => TradeOffer3DS.ReadAt(mem, game, a)).FirstOrDefault(p => p != null);
            last = stale != null ? new FoundPokemon(0, stale).Key : null;
            Say($"Reading the offer from the {spots.Length} spot(s) learned before" + (stale != null ? $" - {ReceivedPokemon.NameOf(stale)} from an earlier offer is still there (not shown again)." : "."));
        }

        Status?.Invoke(PickNow(v, count));
        var quiet = DateTime.UtcNow;
        while (!ct.IsCancellationRequested)
        {
            ct.WaitHandle.WaitOne(700);
            if (ct.IsCancellationRequested) break;
            PKM? now = null;
            foreach (var a in spots) if ((now = TradeOffer3DS.ReadAt(mem, game, a)) != null) break;
            if (now == null)
            {
                if (count == 0 && DateTime.UtcNow - quiet > TimeSpan.FromMinutes(3))
                {
                    Status?.Invoke("Nothing offered has shown up yet. If the other 3DS has picked one, stop, tick \"Learn again\" and start again.");
                    quiet = DateTime.UtcNow;
                }
                continue;
            }
            var key = new FoundPokemon(0, now).Key;
            if (key == last) continue;
            last = key;
            count++;
            Report3DS(now, v);
            Status?.Invoke(PickNow(v, count));
        }
        Status?.Invoke(count > 0 ? $"Done - looked at {count} Pokémon, nothing was traded." : "Stopped - nothing was offered.");
    }

    private static string PickNow(GameVersion v, int count) => count == 0
        ? $"Waiting: on the other 3DS, pick the Pokémon to look at on the Link Trade screen. Don't confirm the trade on the bot 3DS."
        : $"Looked at {count} - back out on the bot 3DS (B) so nothing is traded; the other 3DS can pick another one, or press Stop.";

    /// <summary>
    /// First time for a game: scan everything while nothing is offered, then scan until a Pokémon that wasn't there shows up -
    /// the other 3DS's offer - and remember where it was.
    /// </summary>
    private uint[] Learn(I3DSMemory mem, Game3DS game, string gameId, ushort tid, ushort sid, string? ot, CancellationToken ct, out FoundPokemon? offer)
    {
        Say("First time: ShinyForge learns where the game keeps the Pokémon the other 3DS offers. This takes a few scans of the game's memory.");
        var pct = -1;
        void Progress(string what, double f)
        {
            var p = (int)(f * 100);
            if (p == pct) return;
            pct = p;
            Status?.Invoke($"{what} ({p}%)");
        }
        var before = TradeOffer3DS.Scan(mem, game, f => Progress("Learning, step 1 of 2: on the other 3DS DON'T pick a Pokémon yet - reading the game's memory", f), ct);
        Say($"Step 1 done: {before.Count} Pokémon copies in memory (your boxes and party).");
        for (var round = 1; ; round++)
        {
            ct.ThrowIfCancellationRequested();
            pct = -1;
            var now = TradeOffer3DS.Scan(mem, game, f => Progress(
                "Learning, step 2 of 2: NOW pick a Pokémon on the other 3DS (don't confirm the trade) - looking for it" + (round > 1 ? $", scan {round}" : ""), f), ct);
            var found = TradeOffer3DS.Appeared(before, now, tid, sid, ot);
            if (found.Count == 0) { before = before.Concat(now).ToList(); continue; }   // nothing offered yet: all of it is the background
            // the Pokémon offered most often in memory is the offer (a stray new one elsewhere is ignored)
            var best = found.GroupBy(f => f.Key).OrderByDescending(g => g.Count()).First().ToList();
            // one more scan picks up every copy of it (the game may have written another while the scan was past it)
            pct = -1;
            var confirm = TradeOffer3DS.Scan(mem, game, f => Progress("Found it - checking every copy of it in memory", f), ct);
            var spots = best.Concat(confirm.Where(f => f.Key == best[0].Key)).Select(f => f.Address).Distinct().ToArray();
            TradeOffer3DS.Remember(gameId, spots);
            offer = best[0];
            Say($"Learned: the offered Pokémon is at {string.Join(", ", spots.Select(a => $"0x{a:X8}"))} - remembered for next time." +
                (found.Count > best.Count ? $" ({found.Count - best.Count} other new Pokémon copies were ignored.)" : ""));
            return spots;
        }
    }

    private void Report3DS(PKM pk, GameVersion v)
    {
        var seen = new InspectedPokemon(Save(pk, v, Trainer), pk);
        Report(seen, v, viaBoard: false);
        var evo = TradeEvolution.Check(pk, v, botIsGame: false);
        if (evo.OnPlayer) Say($"⚠ It evolves by trade into {evo.IntoName}: don't confirm the trade on the bot 3DS.");
    }

    // ------------------------------------------------------------------------------------------------ local wireless
    private void Board(GameVersion v, string linkCode, CancellationToken ct)
    {
        if (CantInspect(v, false) is { } why) throw new InvalidOperationException(why);
        var code = string.IsNullOrWhiteSpace(linkCode) ? (int?)null : EventTradeRunner.ParseCode(linkCode)
                   ?? throw new InvalidOperationException("The Link Trade code must have 8 digits (or leave it blank).");
        var trainer = EventTradeRunner.FallbackTrainer(AppSettings.Current.EventTrade, v);
        var bait = StandIn(v, trainer);
        var baitName = TradeEvolutionInfo.SpeciesName(bait.Species);
        Say($"Stand-in on the trade screen: {baitName} (level {bait.CurrentLevel}, legal) - only traded if the player confirms a trade.");
        var o = new EventTradeOptions { TouchTrade = true, MaxTrades = 1, LgpeCode = AppSettings.Current.EventTrade.LgpeCode };
        InspectedPokemon? theirs = null;
        var back = false;
        // pokeldn writes what the console shows on the trade screen here, before anything is confirmed: look, then back out
        var shown = new ShownWatcher(Directory.CreateDirectory(Path.Combine(EventTradeRunner.OutputDir, ".shown")).FullName, v, Trainer);
        var board = new BoardDistributor(o, v, code, Say, s => Status?.Invoke(s), _ => { })
        {
            Grace = TimeSpan.FromMinutes(10),
            ShownDir = shown.Dir,
            Tick = () =>
            {
                foreach (var (seen, again) in shown.Poll())
                {
                    if (again) Inspected?.Invoke(seen);   // the cursor went back to one already looked at: show it, no new copy
                    else Report(seen, v, viaBoard: false);
                    Status?.Invoke($"Looked at {ReceivedPokemon.NameOf(seen.Pokemon)} - press B on the console to back out: nothing is traded. " +
                                   (FollowsCursor(v) ? "Move the cursor to look at another one" : "Back out and pick another to look at it too") +
                                   ", or press Stop when you're done.");
                }
            },
            Keep = (file, pk, isBack) =>
            {
                pk ??= ReceivedPokemon.Read(file);
                if (!isBack)
                {
                    if (pk == null) { Say("PKHeX can't read what arrived - it stays in the staging folder."); return null; }
                    var looked = shown.Seen(pk);
                    var saved = looked?.File ?? Save(pk, v, Trainer);
                    theirs = new InspectedPokemon(saved, pk);
                    if (looked == null) Report(theirs, v, viaBoard: true);
                    Say($"The player confirmed the trade - ShinyForge has their {ReceivedPokemon.NameOf(pk)} now; the board offers it back.");
                    var evo = TradeEvolution.Check(pk, v, botIsGame: false);
                    Status?.Invoke($"Got the player's {ReceivedPokemon.NameOf(pk)} - trade again on the console to get it back (offer the {baitName})." +
                                   (evo.OnPlayer ? $"\n⚠ It evolves by trade: when it comes back, PRESS B as soon as it starts evolving into {evo.IntoName}, or it won't be the same Pokémon." : ""));
                    return saved;
                }
                back = true;
                if (pk != null && pk.EncryptionConstant == bait.EncryptionConstant && pk.PID == bait.PID)
                {
                    Say($"The {baitName} came back - the player has their own Pokémon again, unchanged.");
                    return file; // the stand-in: nothing to keep
                }
                // the player traded something else back: never lose it
                var other = pk != null ? Save(pk, v, Trainer) : file;
                Say($"The player sent {(pk != null ? ReceivedPokemon.NameOf(pk) : "a Pokémon")} back instead of the {baitName} - it's kept in {other}.");
                return other;
            },
        };
        board.RunWith(new TradeOffer($"{baitName} (ShinyForge's stand-in)", "Pokémon inspector stand-in", "inspector stand-in", bait), ct);
        if (theirs == null)
        {
            Status?.Invoke(shown.Count > 0 ? $"Done - looked at {shown.Count} Pokémon, nothing was traded." : "Stopped - nothing was shown or traded.");
            return;
        }
        if (!back)
        {
            Say($"⚠ The trade back didn't happen: ShinyForge still has the player's {ReceivedPokemon.NameOf(theirs.Pokemon)} (saved as {theirs.File}) and the player has the {baitName}. " +
                "Inspect again and the board offers a new stand-in - or put the file back with PKHeX.");
            Status?.Invoke($"⚠ Not traded back - the player's Pokémon is saved in {theirs.File}");
        }
        else Status?.Invoke($"Done - {ReceivedPokemon.NameOf(theirs.Pokemon)} looked at and traded back.");
    }

    // ------------------------------------------------------------------------------------------------ online
    private void Online(GameVersion v, string linkCode, int waitSeconds, CancellationToken ct)
    {
        if (CantInspect(v, true) is { } why) throw new InvalidOperationException(why);
        var fixedCode = string.IsNullOrWhiteSpace(linkCode) ? (int?)null : EventTradeRunner.ParseCode(linkCode)
                        ?? throw new InvalidOperationException("The Link Trade code must have 8 digits (or leave it blank for a random code).");
        var s = AppSettings.Current;
        Status?.Invoke("Connecting to the Switch...");
        using var sb = new SysBotSession(s.SwitchIP, s.SwitchPort);
        var title = sb.TitleId();
        var game = TradeRoutine.Create(v, title, sb, Say)
                   ?? throw new InvalidOperationException($"Pokémon {TradeGames.Name(v)} isn't running on the Switch" + (title != null ? $" (title {title} is)" : "") + ". Open the game and load your save first.");
        var need = TradeGames.For(v).GameVersion;
        if (sb.GameVersionText() is { } gameVer && need != null && gameVer != need)
            throw new InvalidOperationException($"The game is on update {gameVer}; ShinyForge only knows update {need}'s memory layout. Update the game to {need}.");
        game.Init();
        var trainer = game.ReadTrainer() ?? EventTradeRunner.FallbackTrainer(s.EventTrade, v);
        var bait = StandIn(v, trainer);
        PKM? got = null;
        game.Inspect = pk => got = pk;
        var original = game.ReadSlotRaw();
        if (original != null)
        {
            var backup = Path.Combine(EventTradeRunner.OutputDir, $"box1slot1-backup-{DateTime.Now:yyyyMMdd-HHmmss}.bin");
            File.WriteAllBytes(backup, original);
            Say("Saved what was in box 1 slot 1 (put back at the end): " + Path.GetFileName(backup));
        }
        try
        {
            while (!ct.IsCancellationRequested && got == null)
            {
                var code = fixedCode ?? EventTradeRunner.RandomCode();
                Status?.Invoke($"Link Trade code {code / 10000:0000} {code % 10000:0000} - offer the Pokémon to look at (nothing is traded)");
                Say($"Link Trade with code {code / 10000:0000} {code % 10000:0000}: the player offers their Pokémon; ShinyForge reads it and leaves the trade.");
                var r = game.Trade(bait, code, waitSeconds, ct);
                if (got == null) Say(r.Message);
                if (r.Fatal) throw new InvalidOperationException(r.Message);
            }
        }
        finally
        {
            try { if (original != null) { game.WriteSlotRaw(original); Say("Box 1 slot 1 is back to what it was."); } }
            catch (Exception ex) { Say("Couldn't put box 1 slot 1 back: " + ex.Message + " - the backup file is in the Event Trades folder."); }
        }
        if (got == null) { Status?.Invoke("Stopped - nothing was looked at."); return; }
        var seen = new InspectedPokemon(Save(got, v, Trainer), got);
        Report(seen, v, viaBoard: false);
        Status?.Invoke($"Done - {ReceivedPokemon.NameOf(got)} looked at; it never left the player's game.");
    }

    // ------------------------------------------------------------------------------------------------ shared
    private void Report(InspectedPokemon seen, GameVersion v, bool viaBoard)
    {
        var pk = seen.Pokemon;
        var legal = PokemonReport.Legal(pk);
        Say($"Looked at {ReceivedPokemon.NameOf(pk)} (OT {pk.OriginalTrainerName}): " +
            (legal == true ? "PKHeX says LEGAL." : legal == false ? "PKHeX says NOT LEGAL - see the report." : "PKHeX couldn't check it."));
        if (viaBoard)
        {
            var evo = TradeEvolution.Check(pk, v, botIsGame: false);
            if (evo.OnPlayer) Say($"⚠ It evolves by trade: when it comes back the console starts evolving it into {evo.IntoName} - press B during the evolution to keep it as it is.");
        }
        Inspected?.Invoke(seen);
    }

    /// <summary>
    /// Saves the Pokémon the way PKHeX exports one into the player's inspected Pokémon folder, and its report as text in the
    /// Reports folder inside it (same name); returns the Pokémon file.
    /// </summary>
    internal static string Save(PKM pk, GameVersion v, string? trainer)
    {
        // the newest look at a Pokémon replaces an older one (and its report), wherever in the trainer's folders it is
        foreach (var (old, _) in InspectedTracker.TreeFiles(v, trainer).Where(x => InspectedTracker.Identity(x.Pk) == InspectedTracker.Identity(pk)))
            InspectedTracker.Delete(old);
        var dir = Directory.CreateDirectory(InspectedTracker.PlaceFor(pk, v, trainer)).FullName;
        var file = GameFolders.SavePokemon(pk, dir);
        try { File.WriteAllText(InspectedTracker.ReportOf(file), PokemonReport.Text(PokemonReport.Of(pk))); }
        catch (Exception e) { AppPaths.Log("Pokémon inspector: couldn't write the report: " + e.Message); }
        return file;
    }

    /// <summary>
    /// Whether the game sends its trade partner the Pokémon under the box cursor (Legends: Z-A, Legends: Arceus), so the report
    /// follows the cursor; the others send a Pokémon only once it's picked (pokeldn docs/architecture.md, "Shown").
    /// </summary>
    public static bool FollowsCursor(GameVersion v) => v is GameVersion.ZA or GameVersion.PLA;

    /// <summary>
    /// The files pokeldn's --save-shown writes (named by encryption constant; a Pokémon shown again - the console's cursor
    /// back on it - rewrites its file): <see cref="Poll"/> hands back each file written since the last poll, oldest first, so
    /// the last one is where the cursor is. A new Pokémon is saved once with its report; one shown again comes back as Again.
    /// </summary>
    internal sealed class ShownWatcher
    {
        private readonly GameVersion _v;
        private readonly Dictionary<uint, InspectedPokemon> _seen = new();
        private readonly Dictionary<string, DateTime> _written = new();
        public string Dir { get; }
        public int Count => _seen.Count;

        private readonly string? _trainer;

        public ShownWatcher(string dir, GameVersion v, string? trainer)
        {
            (Dir, _v, _trainer) = (dir, v, trainer);
            foreach (var f in Directory.EnumerateFiles(dir)) try { File.Delete(f); } catch { }   // last session's
        }

        /// <summary>The copy of a Pokémon already looked at (same encryption constant and PID), or null.</summary>
        public InspectedPokemon? Seen(PKM pk) =>
            _seen.TryGetValue(pk.EncryptionConstant, out var s) && s.Pokemon.PID == pk.PID ? s : null;

        public List<(InspectedPokemon Seen, bool Again)> Poll()
        {
            var found = new List<(InspectedPokemon, bool)>();
            foreach (var (f, at) in Directory.EnumerateFiles(Dir).Select(f => (f, File.GetLastWriteTimeUtc(f))).OrderBy(x => x.Item2))
            {
                if (_written.TryGetValue(f, out var was) && was == at) continue;
                if (ReceivedPokemon.Read(f) is not { Species: > 0 } pk || !pk.ChecksumValid) continue;   // half-written: next poll
                _written[f] = at;
                if (Seen(pk) is { } before) { found.Add((before, true)); continue; }
                var seen = new InspectedPokemon(Save(pk, _v, _trainer), pk);
                _seen[pk.EncryptionConstant] = seen;
                found.Add((seen, false));
            }
            return found;
        }
    }

    /// <summary>Common species the stand-in is made of, the first one the game has.</summary>
    private static readonly Species[] StandIns = { Species.Lechonk, Species.Skwovet, Species.Bidoof, Species.Pidgey, Species.Magikarp, Species.Rattata, Species.Pikachu };

    /// <summary>
    /// The Pokémon the board offers while it holds the player's: a plain wild Pokémon of the game, made by PKHeX for
    /// <paramref name="trainer"/> and legal (a console refuses a Pokémon that isn't).
    /// </summary>
    internal static PKM StandIn(GameVersion v, ITrainerInfo trainer)
    {
        foreach (var sp in StandIns)
        {
            try
            {
                var blank = EntityBlank.GetBlank(new SimpleTrainerInfo(v));
                blank.Species = (ushort)sp;
                blank.Gender = blank.PersonalInfo.Genderless ? (byte)2 : (byte)0;
                var tr = new SimpleTrainerInfo(v) { OT = trainer.OT, TID16 = trainer.TID16, SID16 = trainer.SID16, Gender = trainer.Gender, Language = trainer.Language };
                foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(blank, ReadOnlyMemory<ushort>.Empty, v)
                             .Where(e => e is not MysteryGift && !e.IsEgg && !e.IsShiny).Take(10))
                {
                    var pk = enc.ConvertToPKM(tr);
                    if (pk.IsShiny) continue;
                    pk.RefreshChecksum();
                    if (new LegalityAnalysis(pk).Valid) return pk;
                }
            }
            catch (Exception e) { AppPaths.Log($"Pokémon inspector: no stand-in {sp} for {v}: {e.Message}"); }
        }
        throw new InvalidOperationException($"PKHeX couldn't make a legal stand-in Pokémon for {TradeGames.Name(v)}.");
    }
}

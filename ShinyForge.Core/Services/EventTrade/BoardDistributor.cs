using System.Diagnostics;
using System.Text;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// Local wireless (offline) event distribution through the ESP32 board with pokeldn (Decryptu/pokeldn, AGPL-3.0, run as its own
/// program - nothing of it is bundled or linked). The board plays the trade partner: pokeldn's trade host for the game is run
/// headless (<c>pokeldn.exe --module pokeldn --radio esp32:PORT &lt;game&gt;-host -- ...</c>, the same presets its app uses) with
/// up to six legal event files queued per session, one per trade; the console of whoever wants the event searches nearby and
/// trades with it. When a session ends (time up or queue done) the next one starts with the next events. Each Pokémon the
/// console sends back is a finished trade. Touch trades use pokeldn's own trade back (<c>--trade-back</c>): every queued trade
/// is followed by one that offers the console's Pokémon back byte for byte - the board is no game, so a trade evolution
/// evolves on the player's screen when it arrives home.
/// </summary>
internal sealed class BoardDistributor
{
    /// <summary>pokeldn trades a party's worth per session.</summary>
    public const int Queue = 6;
    private const int SessionSeconds = 900;
    /// <summary>Pokédex trade: species per pokeldn session (a long run; the console searches again between sessions).</summary>
    public const int DexChunk = 100;
    private const int DexSessionSeconds = 3 * 3600;
    /// <summary>How long the board stays up after the last trade for the console to finish (animation, save, trade back) and leave.</summary>
    private static readonly TimeSpan LastTradeGrace = TimeSpan.FromMinutes(3);

    /// <summary>How long the board waits for the console to leave after the last trade (the inspector waits longer: the player reads first).</summary>
    public TimeSpan Grace { get; init; } = LastTradeGrace;
    /// <summary>
    /// What happens to each file pokeldn wrote (file, the Pokémon if read, whether it's a trade back's) - returns the file
    /// kept, or null to leave it in the staging folder. Default: kept in Received under the Pokémon's name.
    /// </summary>
    public Func<string, PKM?, bool, string?>? Keep { get; init; }
    /// <summary>
    /// pokeldn's --save-shown: every Pokémon the console shows on the trade screen is written into this folder before any trade
    /// is confirmed (the Pokémon inspector reads it there, so the player can back out). Only used when the installed pokeldn has it.
    /// </summary>
    public string? ShownDir { get; init; }
    /// <summary>Called about once a second while a session runs, and once after it (the inspector looks for shown files).</summary>
    public Action? Tick { get; init; }

    /// <summary>How pokeldn's trade host for a game takes its offers, code and received Pokémon.</summary>
    internal sealed record Host(string Tool, string OfferFlag, string? MoreFlag, string? CodeFlag, string? DefaultCode, string ReceivedFlag,
                                string Extension, bool ReceivedIsPrefix, string ConsoleSteps);

    public static Host? HostFor(GameVersion v) => v switch
    {
        GameVersion.SW or GameVersion.SH => new("swsh-host", "--offer-file", null, "--code", null, "--received", "pk8", false,
            "Y-Comm, Link Trade, local communication (the same Link Code if one is set), press A on both messages, then wait in the overworld."),
        GameVersion.BD or GameVersion.SP => new("bdsp-host", "--offer", null, "--password", null, "--save-theirs", "pb8", true,
            "Pokémon Center 2F, left attendant, enter the Union Room (the same password if one is set); Y, Communicate, Trade Pokémon."),
        GameVersion.PLA => new("pla-host", "--trade-box-record", null, "--code", "00000000", "--offer-out", "pa8", false,
            "Talk to the trade NPC in Jubilife Village: trade, local, past the warning; enter the same eight-digit code and press + to search."),
        // Scarlet/Violet's local search runs without a code in pokeldn's preset (a code changes the advertisement it sends)
        GameVersion.SL or GameVersion.VL => new("sv-host", "--trade-offer", null, null, null, "--offer-out", "pk9", false,
            "X, Poké Portal, Link Trade, offline, no Link Code, then search."),
        GameVersion.ZA => new("za-host", "--trade-offer", null, "--code", "00000000", "--offer-out", "pa9", false,
            "X, Link Play, Link Trade, Nearby Players, the same code, then search."),
        GameVersion.GP or GameVersion.GE => new("lgpe-host", "--offer", "--next-offer", "--code", null, "--received", "pb7", false,
            "X, Communicate, Local Communication, Trade, enter the link code, then search."),
        _ => null,
    };

    private readonly EventTradeOptions _o;
    private readonly GameVersion _v;
    private readonly int? _code;
    private readonly Action<string> _say;
    private readonly Action<string> _status;
    private readonly Action<TradeRecord> _traded;
    private int _successes;

    public BoardDistributor(EventTradeOptions o, GameVersion v, int? code, Action<string> say, Action<string> status, Action<TradeRecord> traded)
    {
        (_o, _v, _code, _say, _status, _traded) = (o, v, code, say, status, traded);
    }

    /// <summary>The link code the console enters, as the window shows it.</summary>
    public static string CodeText(GameVersion v, EventTradeOptions o, int? code)
    {
        var host = HostFor(v);
        if (host == null) return "";
        if (v is GameVersion.GP or GameVersion.GE) return string.Join(", ", o.LgpeCode.Split(',').Select(p => p.Trim()));
        if (host.CodeFlag == null) return "no Link Code";
        var c = code is { } n ? $"{n:00000000}" : host.DefaultCode;
        return c == null ? "no code" : $"{c[..4]} {c[4..]}";
    }

    /// <summary>
    /// A warning when a Link Trade code is set but the game's board trade runs without one (Scarlet/Violet: pokeldn's search has no
    /// code) - a console that searches with the code looks for another group and never finds the board. Null = nothing to warn.
    /// </summary>
    public static string? UnusedCode(GameVersion v, int? code) =>
        code is { } c && HostFor(v) is { CodeFlag: null } && v is not (GameVersion.GP or GameVersion.GE)
            ? $"The Link Code {c / 10000:0000} {c % 10000:0000} isn't used in {(v is GameVersion.SL or GameVersion.VL ? "Pokémon Scarlet and Violet" : $"Pokémon {TradeGames.Name(v)}")} local trades - search on the console with NO Link Code, or it never finds the board."
            : null;

    public void Run(CancellationToken ct)
    {
        var (exe, port, host, receivedDir) = Prepare();
        if (_o.DexStyle) { RunDex(exe, port, host, receivedDir, ct); return; }

        var trainer = EventTradeRunner.FallbackTrainer(_o, _v);
        var offers = OfferQueue.Create(_o, _v, trainer, _say);
        if (_o.TouchTrade) _say("Touch trades on: after each trade the board offers the player's Pokémon back (pokeldn's trade back).");
        var offersDir = Directory.CreateDirectory(Path.Combine(EventTradeRunner.OutputDir, "Offers")).FullName;
        var idle = 0;
        while (!ct.IsCancellationRequested && (_o.MaxTrades <= 0 || _successes < _o.MaxTrades))
        {
            // the next session's queue: up to six offers in turn (fewer when only that many trades are left)
            var room = _o.MaxTrades > 0 ? Math.Min(Queue, _o.MaxTrades - _successes) : Queue;
            var queue = new List<(TradeOffer Offer, string File)>();
            while (queue.Count < room)
            {
                var offer = offers.Next();
                var file = Path.Combine(offersDir, Safe($"{offer.FileName}.{host.Extension}"));
                var data = new byte[offer.Pk.SIZE_PARTY];
                offer.Pk.WriteDecryptedDataParty(data);
                File.WriteAllBytes(file, data);
                queue.Add((offer, file));
            }

            var traded = RunSession(exe, port, host, queue, receivedDir, ct);
            idle = traded == 0 ? idle + 1 : 0;
            if (traded == 0 && !ct.IsCancellationRequested) _say("Nobody traded in this session - starting a new one.");
            // pokeldn starts the next queue where the console left off: offers not traded in this session come again first
            for (var i = queue.Count - 1; i >= traded; i--) offers.PutBack(queue[i].Offer);
            if (idle >= 3 && SessionFailedFast) throw new InvalidOperationException(
                "pokeldn's trade host keeps stopping right after it starts - check the log above (board, firmware or prod.keys).");
        }
        _status($"Stopped - {_successes} successful trade(s).");
    }

    /// <summary>One session with just <paramref name="offer"/> queued (the Pokémon inspector's stand-in).</summary>
    public void RunWith(TradeOffer offer, CancellationToken ct)
    {
        var (exe, port, host, receivedDir) = Prepare();
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(EventTradeRunner.OutputDir, "Offers")).FullName, Safe($"{offer.FileName}.{host.Extension}"));
        File.WriteAllBytes(file, Bytes.PlainParty(offer.Pk));
        RunSession(exe, port, host, new() { (offer, file) }, receivedDir, ct);
    }

    /// <summary>The checks before a session: pokeldn installed and closed, trade back supported, the board found.</summary>
    private (string Exe, string Port, Host Host, string ReceivedDir) Prepare()
    {
        var host = HostFor(_v) ?? throw new InvalidOperationException($"Pokémon {TradeGames.Name(_v)} can't be traded over local wireless.");
        if (UnusedCode(_v, _code) is { } unused) _say(unused);
        var exe = PokeldnService.FindApp() ?? throw new InvalidOperationException(
            "pokeldn isn't installed - open a Switch game's page → Wireless trades (pokeldn) and install it and flash the board; choose prod.keys in Settings → Folders.");
        if (Process.GetProcessesByName("pokeldn").Length > 0)
            throw new InvalidOperationException("pokeldn is open - close it first (the board can only be used by one program at a time).");
        _keys = PokeldnService.FindKeys() ?? throw new InvalidOperationException(
            "ShinyForge doesn't know where your Switch's prod.keys is - choose it in Settings → Folders → Switch prod.keys (pokeldn needs it for the local wireless).");
        if (PokeldnService.MissingKeys(_keys) is { Count: > 0 } missing)
            _say($"Your prod.keys ({_keys}) lacks {string.Join(", ", missing)} - pokeldn needs them; dump the keys from your Switch again if the session stops at once.");
        if (Touch && !SupportsTradeBack(exe, host))
            throw new InvalidOperationException($"Your pokeldn ({PokeldnService.InstalledAppTag(exe) ?? "unknown version"}) can't trade back in Pokémon {TradeGames.Name(_v)} yet - " +
                                                "update pokeldn (Switch game page → Wireless trades (pokeldn)) or untick Touch trade.");
        _status("Looking for the ESP32 board...");
        var (port, firmware) = FindRadio();
        _say($"ESP32 board with pokeldn's radio firmware {firmware.Version} on {port}.");
        _ = Task.Run(async () =>        // the trade doesn't wait for GitHub
        {
            if (await BoardFirmware.NewerThan(new BoardAnswer(false, firmware.Version, firmware.Target)) is { } newer)
                _say($"The board's firmware is old: {firmware.Version}, and {newer} is the newest. If trades fail, stop the bot and update it (Switch game page → Saves → Wireless trades (pokeldn)).");
        });
        // pokeldn writes what it receives into a staging folder; each file is then kept under the Pokémon's name in the game's folder
        ReceivedPokemon.Organize(_v);
        return (exe, port, host, ReceivedPokemon.IncomingDir);
    }

    /// <summary>The prod.keys handed to pokeldn's trade host (its headless run doesn't read the path from pokeldn's own settings).</summary>
    private string? _keys;
    private bool SessionFailedFast { get; set; }
    /// <summary>Touch trades and the trade limit don't apply to a Pokédex trade.</summary>
    private bool Touch => _o.TouchTrade && !_o.DexStyle;
    private int Max => _o.DexStyle ? 0 : _o.MaxTrades;

    /// <summary>
    /// The Pokédex trade through the board: sessions of up to <see cref="DexChunk"/> species in National Dex order, the player
    /// trading each one back for the next; their own Pokémon (the first trade's) goes up in a session of its own once every
    /// species was given. Progress is saved after every trade.
    /// </summary>
    private void RunDex(string exe, string port, Host host, string receivedDir, CancellationToken ct)
    {
        var plan = DexPlan(_o, _v, _say, _status);
        var progress = DexTrade.Progress.Load(_v);
        var dir = DexTrade.Folder(_v);
        var idle = 0;
        while (!ct.IsCancellationRequested && !progress.Returned)
        {
            var theirs = progress.GivingTheirs(plan);
            var queue = new List<(TradeOffer Offer, string File)>();
            if (!theirs)
            {
                for (var i = progress.Given; i < Math.Min(plan.Count, progress.Given + DexChunk); i++)
                {
                    var g = plan[i];
                    // numbered by place in the list: two forms of one species are two files
                    var file = Path.Combine(dir, Safe($"{i + 1:0000} {g.Name.Replace(" ★", " shiny")}.{host.Extension}"));
                    File.WriteAllBytes(file, Bytes.PlainParty(g.Pk));
                    queue.Add((new TradeOffer($"{g.Name} ({i + 1} of {plan.Count})", $"Pokédex trade {i + 1} of {plan.Count}: {g.Name}", Path.GetFileNameWithoutExtension(file), g.Pk), file));
                }
            }
            else
            {
                var mine = progress.PlayerPokemon() ?? throw new InvalidOperationException(
                    "Every Pokémon was given, but the player's own Pokémon (from the first trade) isn't in the Pokédex trade folder any more.");
                var name = TradeEvolutionInfo.SpeciesName(mine.Species);
                _say($"Every Pokémon on the list was given - the player's own {name} goes back now (search again on the console if the last session ended).");
                queue.Add((new TradeOffer($"their own {name}", $"Pokédex trade: the player's own {name} back", "player", mine), progress.PlayerFile!));
            }
            var traded = RunSession(exe, port, host, queue, receivedDir, ct, DexSessionSeconds, (got, file) =>
            {
                progress.Traded(_v, plan, got, file, theirs);
                _status(progress.Returned ? "Pokédex trade finished - the player's own Pokémon went back."
                      : progress.GivingTheirs(plan) ? $"All {plan.Count} given - next: the player's own Pokémon back"
                      : $"Pokédex trade: {progress.Given} of {plan.Count} given");
            });
            idle = traded == 0 ? idle + 1 : 0;
            if (traded == 0 && !ct.IsCancellationRequested) _say("Nobody traded in this session - starting a new one.");
            else if (!progress.Returned && !ct.IsCancellationRequested)
                _say($"Session over after {traded} trade(s) - {progress.Given} of {plan.Count} given. The console searches again to carry on.");
            if (idle >= 3 && SessionFailedFast) throw new InvalidOperationException(
                "pokeldn's trade host keeps stopping right after it starts - check the log above (board, firmware or prod.keys).");
        }
        if (progress.Returned)
        {
            _say($"Pokédex trade finished: {plan.Count} Pokémon given, and the player's own Pokémon went back.");
            DexTrade.Progress.Reset(_v);
        }
        _status(progress.Returned ? "Pokédex trade finished." : $"Stopped - {progress.Given} of {plan.Count} given (Start carries on from there).");
    }

    /// <summary>
    /// The Pokédex-style run's list for the game, from the RoCs-PC folder in the options: one per species, every form and gender,
    /// or the chosen Pokémon. A run under way with another list is not carried on with this one.
    /// </summary>
    internal static List<Giveaway> DexPlan(EventTradeOptions o, GameVersion v, Action<string> say, Action<string> status)
    {
        var gameId = Giveaways.GameIdOf(v) ?? throw new InvalidOperationException($"No ShinyForge page for Pokémon {TradeGames.Name(v)}.");
        var root = Giveaways.FindRoot(o.GiveawayFolder)
                   ?? throw new InvalidOperationException("Choose your RoCs-PC folder for the Pokédex trade (the folder with \"38 - Gen IX - SV Collection\" and the others).");
        if (o.Pick && o.PickedFor(v).Count == 0) throw new InvalidOperationException("No Pokémon chosen - tick the ones to trade in the list.");
        status(o.Pick ? "Loading the chosen Pokémon..." : o.DexForms ? "Making the Pokédex list: one legal Pokémon per form and gender..." : "Making the Pokédex list: one legal Pokémon per species...");
        var skipped = new List<string>();
        var plan = DexTrade.PlanFor(o, root, gameId, v, out var key, skipped.Add);
        if (plan.Count == 0) throw new InvalidOperationException(o.Pick ? "None of the chosen Pokémon has a legal file in the RoCs-PC folder." : $"The RoCs-PC folder has no legal Pokémon for {TradeGames.Name(v)}.");
        var progress = DexTrade.Progress.Load(v);
        if (progress.OtherPlan(key))
            throw new InvalidOperationException($"A trade for {DexTrade.Describe(progress.PlanKey)} is under way in {TradeGames.Name(v)} ({progress.Given} given) - " +
                                                "choose the same again to carry on, or press Start over (new player) first.");
        if (progress.Given == 0 && progress.PlanKey != key) { progress.PlanKey = key; progress.Save(v); }
        if (o.Pick) foreach (var s in skipped) say($"Skipped {s} (no legal file).");
        say((o.Pick ? $"Chosen Pokémon, traded back one for the next: {plan.Count} for {TradeGames.Name(v)}" : $"Pokédex trade: {plan.Count} {(o.DexForms ? "forms and genders" : "species")} for {TradeGames.Name(v)} from RoCs-PC") +
            (skipped.Count > 0 && !o.Pick ? $" ({skipped.Count} skipped as not legal)" : "") + ". " +
            (progress.Given > 0 ? $"Carrying on: {progress.Given} given so far." :
             "The player trades the Pokémon in their box 1 slot 1 first, then trades each Pokémon they get back for the next; theirs comes back after the last one."));
        return plan;
    }

    /// <summary>One pokeldn session; returns how many trades went through.</summary>
    private int RunSession(string exe, string port, Host host, List<(TradeOffer Offer, string File)> queue, string receivedDir, CancellationToken ct,
                           int seconds = SessionSeconds, Action<PKM?, string>? onTrade = null)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var received = Path.Combine(receivedDir, $"{host.Tool.Split('-')[0]}-{stamp}" + (host.ReceivedIsPrefix ? "" : "." + host.Extension));
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe)!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "--module", "pokeldn", "--radio", "esp32:" + port, host.Tool, "--" }) psi.ArgumentList.Add(a);
        for (var i = 0; i < queue.Count; i++)
        {
            psi.ArgumentList.Add(i > 0 && host.MoreFlag != null ? host.MoreFlag : host.OfferFlag);
            psi.ArgumentList.Add(queue[i].File);
        }
        if (host.CodeFlag != null)
        {
            var code = _v is GameVersion.GP or GameVersion.GE ? _o.LgpeCode : _code is { } c ? $"{c:00000000}" : host.DefaultCode;
            if (code != null) { psi.ArgumentList.Add(host.CodeFlag); psi.ArgumentList.Add(code); }
        }
        if (_keys != null) { psi.ArgumentList.Add("--keys"); psi.ArgumentList.Add(_keys); }
        if (Touch) psi.ArgumentList.Add("--trade-back");
        if (ShownDir != null && SupportsSaveShown(exe, host)) { psi.ArgumentList.Add("--save-shown"); psi.ArgumentList.Add(ShownDir); }
        psi.ArgumentList.Add("--seconds"); psi.ArgumentList.Add(seconds.ToString());
        psi.ArgumentList.Add(host.ReceivedFlag); psi.ArgumentList.Add(received);
        psi.Environment["POKELDN_MANAGED_RUN"] = "1";   // closing stdin stops it cleanly (pokeldn.app.runner)
        psi.Environment["PYTHONIOENCODING"] = "utf-8";

        var codeText = CodeText(_v, _o, _code);
        _status($"Waiting for a trainer nearby - {queue[0].Offer.Name}; link code: {codeText}" + (Touch ? " (touch trades on)" : ""));
        _say($"pokeldn session: {queue.Count} trade(s) queued ({string.Join(", ", queue.Take(8).Select(q => q.Offer.Name))}{(queue.Count > 8 ? ", ..." : "")}). " +
             $"On the console: {HostFor(_v)!.ConsoleSteps} Link code: {codeText}.");
        var started = DateTime.UtcNow;
        using var p = Process.Start(psi) ?? throw new IOException("pokeldn didn't start.");
        p.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) _say("pokeldn: " + l); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) _say("pokeldn: " + l); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        // received files in trade order: without touch trades one per queued offer; with them the queued trade and its trade back
        // alternate (file 1: what the console sent for offer 1, file 2: what it sent to get that back, file 3: for offer 2 ...)
        var step = Touch ? 2 : 1;
        DateTime? finished = null;
        var files = 0;
        var counted = 0;
        PKM? theirs = null;
        var notKept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Count()
        {
            var list = ReceivedFiles(received, host);
            while (files < list.Count && files < queue.Count * step)
            {
                PKM? got = null;
                got = ReceivedPokemon.Read(list[files]);
                var back = Touch && files % 2 == 1;
                var kept = Keep != null ? Keep(list[files], got, back) : ReceivedPokemon.Store(list[files], got, _v);
                if (kept == null) notKept.Add(list[files]);
                var path = kept ?? list[files];
                files++;
                if (back)
                {
                    var name = theirs == null ? "their Pokémon" : TradeEvolutionInfo.SpeciesName(theirs.Species);
                    var evo = theirs == null ? null : TradeEvolution.Check(theirs, _v, botIsGame: false);
                    _say($"Touch trade done: {name} went back to {theirs?.OriginalTrainerName ?? "the player"}" +
                         (evo is { OnPlayer: true } ? $" and evolves into {evo.IntoName} on their screen" : "") +
                         (got != null ? $"; they sent {TradeEvolutionInfo.SpeciesName(got.Species)} for it." : "."));
                    continue;
                }
                var o = queue[counted].Offer;
                counted++;
                _successes++;
                theirs = got;
                _say($"Traded! {o.Name} went to {got?.OriginalTrainerName ?? "someone"} ({_successes} so far).");
                _traded(new TradeRecord(DateTime.Now, o.Label, codeText, true, "Traded (local wireless)", got?.OriginalTrainerName));
                onTrade?.Invoke(got, path);
                if (Touch && got != null)
                    _say($"Touch trade: {TradeEvolution.Check(got, _v, botIsGame: false).Why}. The player trades again to get it back, or leaves to keep the {o.Name}.");
                if (Max > 0 && _successes >= Max && !Touch) break;
            }
        }
        try
        {
            while (!p.HasExited)
            {
                if (ct.WaitHandle.WaitOne(1000)) break;
                Count();
                Tick?.Invoke();
                // The last trade: pokeldn's "trade complete" comes when the Pokémon are swapped, but the console still plays the trade
                // animation and saves (about 30 s). Stopping the board then cuts the console off mid-trade and it shows a
                // communication error. The queue only held the trades that were left, so pokeldn closes by itself once the console
                // leaves (or, with touch trades, after the trade back); it is only stopped if the console never leaves.
                if (Max > 0 && _successes >= Max)
                {
                    finished ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - finished > Grace) { _say("The console didn't leave after the last trade - closing the board's session."); break; }
                }
            }
        }
        finally
        {
            Stop(p);
        }
        Count();
        Tick?.Invoke();
        // anything past the queue is kept too, then the staging files go (a file that couldn't be kept stays for the next Organize)
        var staged = ReceivedFiles(received, host);
        foreach (var f in staged.Skip(files)) if ((Keep != null ? Keep(f, null, true) : ReceivedPokemon.Store(f, null, _v)) == null) notKept.Add(f);
        foreach (var f in staged.Where(f => !notKept.Contains(f))) try { File.Delete(f); } catch { }
        SessionFailedFast = DateTime.UtcNow - started < TimeSpan.FromSeconds(20) && counted == 0;
        return counted;
    }

    /// <summary>Whether the installed pokeldn's trade host for the game takes --trade-back (older releases lack it for some games).</summary>
    internal static bool SupportsTradeBack(string exe, Host host)
    {
        var script = Path.Combine(Path.GetDirectoryName(exe)!, "_internal", "bin", host.Tool.Replace('-', '_') + ".py");
        try { return !File.Exists(script) || File.ReadAllText(script).Contains("trade_back.add_arguments"); }
        catch { return true; }   // can't tell: let pokeldn itself answer
    }

    /// <summary>Whether the installed pokeldn's trade host for the game takes --save-shown (the Pokémon the console shows, traded or not).</summary>
    internal static bool SupportsSaveShown(string exe, Host host)
    {
        var script = Path.Combine(Path.GetDirectoryName(exe)!, "_internal", "bin", host.Tool.Replace('-', '_') + ".py");
        try { return File.Exists(script) && File.ReadAllText(script).Contains("save_shown"); }
        catch { return false; }
    }

    /// <summary>The files the host wrote for the Pokémon it received, in trade order.</summary>
    internal static List<string> ReceivedFiles(string received, Host host)
    {
        var dir = Path.GetDirectoryName(received)!;
        var stem = host.ReceivedIsPrefix ? Path.GetFileName(received) : Path.GetFileNameWithoutExtension(received);
        // single file for trade 1, then FILE-2, FILE-3 ... (bdsp: PREFIX_1.pb8, PREFIX_2.pb8 ...)
        return Directory.EnumerateFiles(dir, stem + "*")
            .Select(f => (File: f, N: TradeNumber(Path.GetFileNameWithoutExtension(f), stem)))
            .Where(x => x.N > 0).OrderBy(x => x.N).Select(x => x.File).ToList();
    }

    private static int TradeNumber(string name, string stem)
    {
        if (name == stem) return 1;
        var rest = name[stem.Length..].TrimStart('-', '_');
        return int.TryParse(rest, out var n) ? n : 0;
    }

    /// <summary>Closing stdin is pokeldn's own Stop (the managed run ends like Ctrl-C); it is killed if it doesn't end.</summary>
    private static void Stop(Process p)
    {
        try { if (!p.HasExited) p.StandardInput.Close(); } catch { }
        try { if (!p.WaitForExit(15000)) p.Kill(entireProcessTree: true); } catch { }
    }

    /// <summary>The serial port of a board that answers as pokeldn's radio firmware.</summary>
    private (string Port, FirmwareInfo Firmware) FindRadio()
    {
        var boards = PokeldnService.FindBoards();
        if (boards.Count == 0) throw new InvalidOperationException("No ESP32 board is plugged in - connect it with a USB data cable to its native USB port.");
        var why = new List<string>();
        foreach (var b in boards)
        {
            var info = PokeldnService.QueryFirmware(b.Port);
            if (info.Answered) return (b.Port, info);
            why.Add($"{b.Port}: {info.Error}");
        }
        throw new InvalidOperationException("No board answers as pokeldn's radio (" + string.Join("; ", why) + "). Flash pokeldn's Wireless firmware on it " +
                                            "(Switch game page → Wireless trades (pokeldn) → Install firmware on the board) - a board flashed for the HOME Box Sorter " +
                                            "(Pokémon Automation's firmware) has to be flashed back first.");
    }

    private static string Safe(string name) => string.Concat(name.Split(Path.GetInvalidFileNameChars()));
}

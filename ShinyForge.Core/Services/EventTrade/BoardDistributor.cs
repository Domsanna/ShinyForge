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
/// console sends back is a finished trade.
/// </summary>
internal sealed class BoardDistributor
{
    /// <summary>pokeldn trades a party's worth per session.</summary>
    public const int Queue = 6;
    private const int SessionSeconds = 900;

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
    private readonly IReadOnlyList<EventEntry> _events;
    private readonly int? _code;
    private readonly Action<string> _say;
    private readonly Action<string> _status;
    private readonly Action<TradeRecord> _traded;
    private int _successes;

    public BoardDistributor(EventTradeOptions o, GameVersion v, IReadOnlyList<EventEntry> events, int? code,
                            Action<string> say, Action<string> status, Action<TradeRecord> traded)
    {
        (_o, _v, _events, _code, _say, _status, _traded) = (o, v, events, code, say, status, traded);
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

    public void Run(CancellationToken ct)
    {
        var host = HostFor(_v) ?? throw new InvalidOperationException($"Pokémon {TradeGames.Name(_v)} can't be traded over local wireless.");
        var exe = PokeldnService.FindApp() ?? throw new InvalidOperationException(
            "pokeldn isn't installed - open a Switch game's page → Wireless trades (pokeldn) and install it, flash the board and choose prod.keys there.");
        if (Process.GetProcessesByName("pokeldn").Length > 0)
            throw new InvalidOperationException("pokeldn is open - close it first (the board can only be used by one program at a time).");
        if (string.IsNullOrWhiteSpace(AppSettings.Current.ProdKeysPath) || !File.Exists(AppSettings.Current.ProdKeysPath))
            _say("ShinyForge doesn't know where prod.keys is - pokeldn uses the one set in its own Settings.");
        _status("Looking for the ESP32 board...");
        var port = FindRadio();
        _say($"ESP32 board with pokeldn's radio firmware on {port}.");

        var trainer = EventTradeRunner.FallbackTrainer(_o, _v);
        var filter = EventTradeRunner.Filter(_o);
        var order = _o.RandomOrder ? _events.OrderBy(_ => Random.Shared.Next()).ToList() : _events.ToList();
        var made = new Dictionary<string, string>();   // event key -> file
        var offersDir = Directory.CreateDirectory(Path.Combine(EventTradeRunner.OutputDir, "Offers")).FullName;
        var receivedDir = Directory.CreateDirectory(Path.Combine(EventTradeRunner.OutputDir, "Received")).FullName;
        var next = 0;
        var idle = 0;
        while (!ct.IsCancellationRequested && (_o.MaxTrades <= 0 || _successes < _o.MaxTrades))
        {
            // the next session's queue: up to six events in turn (fewer when only that many trades are left)
            var room = _o.MaxTrades > 0 ? Math.Min(Queue, _o.MaxTrades - _successes) : Queue;
            var queue = new List<(EventEntry Event, string File)>();
            for (var tries = 0; queue.Count < room && tries < order.Count * 2 && order.Count > 0; tries++)
            {
                var e = order[next % order.Count];
                next++;
                if (!made.TryGetValue(e.Key, out var file))
                {
                    var pk = EventCatalog.Generate(e, _v, trainer, EventCatalog.LanguageFor(e, filter), out var problem);
                    if (pk == null)
                    {
                        _say($"Skipped {e}: PKHeX says it isn't legal ({problem}).");
                        order.Remove(e);
                        continue;
                    }
                    file = Path.Combine(offersDir, Safe($"{e.CardID:0000} {e.SpeciesName}{(e.Shiny ? " shiny" : "")}.{host.Extension}"));
                    var data = new byte[pk.SIZE_PARTY];
                    pk.WriteDecryptedDataParty(data);
                    File.WriteAllBytes(file, data);
                    made[e.Key] = file;
                }
                queue.Add((e, file));
            }
            if (queue.Count == 0) throw new InvalidOperationException("None of the chosen events could be made legal.");

            var traded = RunSession(exe, port, host, queue, receivedDir, ct);
            idle = traded == 0 ? idle + 1 : 0;
            if (traded == 0 && !ct.IsCancellationRequested) _say("Nobody traded in this session - starting a new one.");
            // pokeldn starts the next queue where the console left off: events not traded in this session come again first
            next -= queue.Count - traded;
            if (idle >= 3 && SessionFailedFast) throw new InvalidOperationException(
                "pokeldn's trade host keeps stopping right after it starts - check the log above (board, firmware or prod.keys).");
        }
        _status($"Stopped - {_successes} successful trade(s).");
    }

    private bool SessionFailedFast { get; set; }

    /// <summary>One pokeldn session; returns how many trades went through.</summary>
    private int RunSession(string exe, string port, Host host, List<(EventEntry Event, string File)> queue, string receivedDir, CancellationToken ct)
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
        psi.ArgumentList.Add("--seconds"); psi.ArgumentList.Add(SessionSeconds.ToString());
        psi.ArgumentList.Add(host.ReceivedFlag); psi.ArgumentList.Add(received);
        psi.Environment["POKELDN_MANAGED_RUN"] = "1";   // closing stdin stops it cleanly (pokeldn.app.runner)
        psi.Environment["PYTHONIOENCODING"] = "utf-8";

        var codeText = CodeText(_v, _o, _code);
        _status($"Waiting for a trainer nearby - {queue[0].Event.FullName}{(queue[0].Event.Shiny ? " ★" : "")}; link code: {codeText}");
        _say($"pokeldn session: {queue.Count} trade(s) queued ({string.Join(", ", queue.Select(q => q.Event.FullName + (q.Event.Shiny ? " ★" : "")))}). " +
             $"On the console: {HostFor(_v)!.ConsoleSteps} Link code: {codeText}.");
        var started = DateTime.UtcNow;
        using var p = Process.Start(psi) ?? throw new IOException("pokeldn didn't start.");
        p.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) _say("pokeldn: " + l); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } l) _say("pokeldn: " + l); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        var counted = 0;
        void Count()
        {
            var files = ReceivedFiles(received, host);
            while (counted < files.Count && counted < queue.Count)
            {
                var e = queue[counted].Event;
                PKM? got = null;
                try { got = EntityFormat.GetFromBytes(File.ReadAllBytes(files[counted])); } catch { }
                counted++;
                _successes++;
                _say($"Traded! {e.FullName}{(e.Shiny ? " ★" : "")} went to {got?.OriginalTrainerName ?? "someone"} ({_successes} so far).");
                _traded(new TradeRecord(DateTime.Now, e.ToString(), codeText, true, "Traded (local wireless)", got?.OriginalTrainerName));
                if (_o.MaxTrades > 0 && _successes >= _o.MaxTrades) break;
            }
        }
        try
        {
            while (!p.HasExited)
            {
                if (ct.WaitHandle.WaitOne(1000)) break;
                Count();
                if (_o.MaxTrades > 0 && _successes >= _o.MaxTrades) { Thread.Sleep(3000); break; }   // let the last trade's save finish
            }
        }
        finally
        {
            Stop(p);
        }
        Count();
        SessionFailedFast = DateTime.UtcNow - started < TimeSpan.FromSeconds(20) && counted == 0;
        return counted;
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
    private string FindRadio()
    {
        var boards = PokeldnService.FindBoards();
        if (boards.Count == 0) throw new InvalidOperationException("No ESP32 board is plugged in - connect it with a USB data cable to its native USB port.");
        var why = new List<string>();
        foreach (var b in boards)
        {
            var info = PokeldnService.QueryFirmware(b.Port);
            if (info.Answered) return b.Port;
            why.Add($"{b.Port}: {info.Error}");
        }
        throw new InvalidOperationException("No board answers as pokeldn's radio (" + string.Join("; ", why) + "). Flash pokeldn's Wireless firmware on it " +
                                            "(Switch game page → Wireless trades (pokeldn) → Install firmware on the board) - a board flashed for the HOME Box Sorter " +
                                            "(Pokémon Automation's firmware) has to be flashed back first.");
    }

    private static string Safe(string name) => string.Concat(name.Split(Path.GetInvalidFileNameChars()));
}

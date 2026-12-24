using System.Diagnostics;
using ShinyForge.Core;
using ShinyForge.Services.HomeSorter;
using Pad = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services;

/// <summary>The Turbo button page's choices.</summary>
public sealed class TurboOptions
{
    /// <summary>"esp32" = the controller board (any Switch / Switch 2), "wifi" = sys-botbase (modded Switch).</summary>
    public string Connection { get; set; } = TurboService.Esp32;
    /// <summary>The board's serial port ("" = find it).</summary>
    public string ComPort { get; set; } = "";
    /// <summary>The buttons to press: <see cref="TurboButton.Key"/>s.</summary>
    public List<string> Buttons { get; set; } = new();
    public int PressesPerSecond { get; set; } = 8;
    /// <summary>Several buttons: one after another instead of all at the same time.</summary>
    public bool InTurn { get; set; }
}

/// <summary>One controller button: its sys-botbase name, what it's called on the page, and its bit on the board.</summary>
public sealed record TurboButton(string Key, string Label, Pad Bit)
{
    public static readonly TurboButton[] All =
    {
        new("A", "A", Pad.A), new("B", "B", Pad.B), new("X", "X", Pad.X), new("Y", "Y", Pad.Y),
        new("DUP", "D-Pad Up", Pad.Up), new("DDOWN", "D-Pad Down", Pad.Down), new("DLEFT", "D-Pad Left", Pad.Left), new("DRIGHT", "D-Pad Right", Pad.Right),
        new("L", "L", Pad.L), new("R", "R", Pad.R), new("ZL", "ZL", Pad.ZL), new("ZR", "ZR", Pad.ZR),
        new("LSTICK", "Left stick click", Pad.LStick), new("RSTICK", "Right stick click", Pad.RStick),
        new("PLUS", "+", Pad.Plus), new("MINUS", "−", Pad.Minus), new("HOME", "HOME", Pad.Home), new("CAPTURE", "Capture", Pad.Capture),
    };
}

/// <summary>
/// A turbo controller: presses the chosen buttons again and again until it's stopped, through the ESP32 controller board
/// (a wired Pro Controller, so it works on every Switch and Switch 2) or over WiFi through sys-botbase (modded Switch only).
/// It runs on its own thread and keeps going while other pages are used.
/// </summary>
public static class TurboService
{
    public const string Esp32 = "esp32", Wifi = "wifi";
    /// <summary>The board times presses itself; 15 a second is 2 frames down, 2 up at 60 fps - games miss anything faster.</summary>
    public const int MaxEsp32 = 15;
    /// <summary>Over WiFi a press and its release can bunch up, so presses are kept longer.</summary>
    public const int MaxWifi = 8;
    public static int MaxFor(string connection) => connection == Wifi ? MaxWifi : MaxEsp32;

    private static readonly object Gate = new();
    private static CancellationTokenSource? _cts;
    private static Task _run = Task.CompletedTask;
    private static long _presses;

    public static bool Running { get { lock (Gate) return _cts != null; } }
    public static string Status { get; private set; } = "";
    /// <summary>The last run ended because something went wrong (<see cref="Status"/> says what).</summary>
    public static bool Failed { get; private set; }
    /// <summary>Rounds pressed in this run.</summary>
    public static long Presses => Interlocked.Read(ref _presses);
    /// <summary>The name for "Running now" and the closing question, null when it's off.</summary>
    public static string? Describe() => Running ? "The turbo button" : null;
    /// <summary>Started, stopped, or the status changed (raised on any thread).</summary>
    public static event Action? Changed;

    /// <summary>Starts pressing (connecting first). Throws a readable reason when the choices can't work.</summary>
    public static void Start(TurboOptions o)
    {
        var buttons = TurboButton.All.Where(b => o.Buttons.Contains(b.Key)).ToList();
        if (buttons.Count == 0) throw new InvalidOperationException("Pick at least one button first.");
        var wifi = o.Connection == Wifi;
        var rounds = o.InTurn ? buttons.Select(b => new[] { b }).ToArray() : new[] { buttons.ToArray() };
        var period = TimeSpan.FromSeconds(1.0 / Math.Clamp(o.PressesPerSecond, 1, MaxFor(o.Connection)));
        var port = o.ComPort;
        lock (Gate)
        {
            if (_cts != null) throw new InvalidOperationException("The turbo button is already running.");
            var cts = _cts = new CancellationTokenSource();
            Failed = false;
            Interlocked.Exchange(ref _presses, 0);
            Set("Connecting...");
            _run = Task.Factory.StartNew(() => Run(wifi, port, rounds, period, cts), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    /// <summary>Stops and waits until the buttons are let go (a few seconds at most).</summary>
    public static void Stop()
    {
        Task run;
        lock (Gate) { _cts?.Cancel(); run = _run; }
        run.Wait(TimeSpan.FromSeconds(8));
    }

    private static void Set(string status)
    {
        Status = status;
        Changed?.Invoke();
    }

    private static void Run(bool wifi, string port, TurboButton[][] rounds, TimeSpan period, CancellationTokenSource cts)
    {
        string end;
        var failed = false;
        try
        {
            if (wifi) RunWifi(rounds, period, cts.Token); else RunBoard(port, rounds, period, cts.Token);
            end = $"Stopped after {Presses:N0} presses.";
        }
        catch (OperationCanceledException) { end = $"Stopped after {Presses:N0} presses."; }
        catch (Exception e)
        {
            failed = true;
            var s = AppSettings.Current;
            end = "Stopped: " + (wifi && e.GetBaseException() is System.Net.Sockets.SocketException
                ? Presses > 0 ? "lost the connection to the Switch (asleep, turned off or off the WiFi)."
                              : $"no Switch answers at {s.SwitchIP}:{s.SwitchPort}. Check its IP address and that sys-botbase is running."
                : e.GetBaseException().Message);
            AppPaths.Log("Turbo button: " + e.GetBaseException().Message);
        }
        lock (Gate) { _cts = null; Failed = failed; }
        cts.Dispose();
        Set(end);
    }

    // ---------------------------------------------------------------- ESP32 board
    private static void RunBoard(string comPort, TurboButton[][] rounds, TimeSpan period, CancellationToken ct)
    {
        if (!ConsoleKeepAwake.BoardGate.Wait(TimeSpan.FromSeconds(10), ct))
            throw new IOException("The controller board is busy (the HOME Box Sorter is using it).");
        try
        {
            using var pad = ConnectBoard(comPort, ct);
            for (var i = 0; pad.ConsoleConnected() == false; i++)
            {
                if (i == 10)
                    throw new IOException(pad.ConsoleProblem ?? "The board works, but the Switch isn't talking to it. Plug the board's other USB port into the dock or console, and wake the console.");
                Wait(ct, TimeSpan.FromMilliseconds(500));
            }
            Set("Pressing through " + pad.DeviceName + ".");
            PressOnBoard(pad, rounds, period, ct);
        }
        finally { ConsoleKeepAwake.BoardGate.Release(); }
    }

    internal static PaBotBase2 ConnectBoard(string comPort, CancellationToken ct)
    {
        // the port the HOME sorter found is tried first; only ports with a known board on them are tried after it
        var saved = AppSettings.Current.HomeSorter.ComPort;
        var boards = PokeldnService.FindBoards().Select(b => b.Port).ToList();
        var ports = comPort.Length > 0 ? new List<string> { comPort }
            : boards.Where(p => p == saved).Concat(boards).Distinct().ToList();
        if (ports.Count == 0)
            throw new IOException("No ESP32 board was found. Plug it into this PC, or pick its port if you know it.");
        Exception? last = null;
        foreach (var p in ports)
        {
            ct.ThrowIfCancellationRequested();
            try { return PaBotBase2.Connect(p); }
            catch (Exception e) when (e is IOException or TimeoutException) { last = e; }
        }
        throw new IOException(last!.Message, last);
    }

    private static void PressOnBoard(PaBotBase2 pad, TurboButton[][] rounds, TimeSpan period, CancellationToken ct)
    {
        var ms = (int)period.TotalMilliseconds;
        var hold = Math.Min(ms / 2, 80);
        // fast: the next press is queued while this one runs, so the board keeps exact time. Slow: the PC waits in between,
        // so Stop takes effect at once instead of after the queued second
        var queued = ms <= 200;
        byte? previous = null;
        var check = Stopwatch.StartNew();
        var clock = Stopwatch.StartNew();
        for (long n = 0; !ct.IsCancellationRequested; n++)
        {
            var bits = rounds[n % rounds.Length].Aggregate(Pad.None, (a, b) => a | b.Bit);
            pad.Queue(bits, hold);
            var end = pad.Queue(Pad.None, queued ? ms - hold : 20);
            if (previous is { } p) pad.WaitFor(p);
            previous = end;
            Interlocked.Increment(ref _presses);
            if (!queued) Wait(ct, period * (n + 1) - clock.Elapsed, quiet: true);
            if (check.Elapsed < TimeSpan.FromSeconds(5)) continue;
            check.Restart();
            if (pad.ConsoleConnected() == false)
                throw new IOException(pad.ConsoleProblem ?? "The Switch stopped talking to the board (asleep, turned off or unplugged).");
        }
        if (previous is { } q) pad.WaitFor(q);
    }

    // ---------------------------------------------------------------- WiFi (sys-botbase)
    private static void RunWifi(TurboButton[][] rounds, TimeSpan period, CancellationToken ct)
    {
        // sys-botbase has ONE virtual controller: a bot that presses buttons on the same Switch would be disturbed
        if (SwitchBot() is { } busy) throw new IOException($"{busy} is using the Switch over WiFi. Stop it first.");
        var s = AppSettings.Current;
        using var bot = new SysBotSession(new WifiLink(s.SwitchIP, s.SwitchPort, noDelay: true));
        if (!bot.Answers()) throw new IOException("sys-botbase accepted the connection but doesn't answer. Restart the Switch and try again.");
        ct.ThrowIfCancellationRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string? stopFor = null;
        // a bot started later takes the controller: looked for beside the pressing (it lists processes, which takes a moment)
        var watching = 0;
        using var watch = new Timer(_ =>
        {
            if (Interlocked.Exchange(ref watching, 1) == 1) return;
            try { if (SwitchBot() is { } b) { stopFor = b; linked.Cancel(); } }
            catch (ObjectDisposedException) { }
            finally { Interlocked.Exchange(ref watching, 0); }
        }, null, 2000, 2000);
        Set($"Pressing over WiFi ({s.SwitchIP}).");
        try { PressOverWifi(bot, rounds, period, linked.Token); }
        catch (OperationCanceledException) when (stopFor != null && !ct.IsCancellationRequested) { }
        if (stopFor != null && !ct.IsCancellationRequested) throw new IOException($"{stopFor} started and needs the controller.");
    }

    /// <summary>Turbo presses of one button for a time, over a connection a bot has open already.</summary>
    internal static void PressFor(SysBotSession bot, string key, int perSecond, TimeSpan time, CancellationToken ct, double clock = 1)
    {
        bot.NoDelay = true;
        PressOverWifi(bot, [[TurboButton.All.First(b => b.Key == key)]], TimeSpan.FromSeconds(clock / Math.Clamp(perSecond, 1, MaxWifi)), ct, time * clock);
    }

    private static void PressOverWifi(SysBotSession bot, TurboButton[][] rounds, TimeSpan period, CancellationToken ct, TimeSpan? time = null)
    {
        var hold = TimeSpan.FromMilliseconds(Math.Min(period.TotalMilliseconds / 2, 100));
        var refused = 0;
        var clock = Stopwatch.StartNew();
        var next = TimeSpan.Zero;
        for (long n = 0; time == null || clock.Elapsed < time; n++)
        {
            ct.ThrowIfCancellationRequested();
            var round = rounds[n % rounds.Length];
            try
            {
                foreach (var b in round) bot.Hold(b.Key);
                Wait(ct, hold);
            }
            finally { foreach (var b in round) bot.Release(b.Key); }   // also when stopped in the middle of a press
            if (bot.PressRefused())
            {
                if (++refused > 3) throw new IOException("The Switch keeps refusing the presses (its virtual controller is stuck). Restart the Switch and try again.");
                bot.ResetController();
            }
            else { refused = 0; Interlocked.Increment(ref _presses); }
            next += period;
            // a hiccup in the WiFi isn't caught up with a burst of presses
            if (next < clock.Elapsed) next = clock.Elapsed + period / 2;
            Wait(ct, next - clock.Elapsed);
        }
    }

    /// <summary>The ShinyForge bot that drives the Switch over WiFi right now, or null.</summary>
    private static string? SwitchBot()
    {
        if (EncounterBotService.RunningGame != null) return "The encounter bot";
        if (HuntService.IsPythonHuntRunning()) return "The shiny hunter";
        if (HuntService.SysBotProcesses().Count > 0) return "SysBot.exe";
        return RunningParts.FindRegistered().FirstOrDefault(n => n is "The trade bot" or "The Pokémon inspector");
    }

    /// <summary>Waits, or ends at once when stopped (<paramref name="quiet"/>: without an exception).</summary>
    private static void Wait(CancellationToken ct, TimeSpan time, bool quiet = false)
    {
        if (time > TimeSpan.Zero) ct.WaitHandle.WaitOne(time);
        if (!quiet) ct.ThrowIfCancellationRequested();
    }
}

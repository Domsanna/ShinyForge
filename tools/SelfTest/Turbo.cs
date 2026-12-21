using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ShinyForge.Core;
using ShinyForge.Services;

/// <summary>The turbo button over WiFi against a made-up sys-botbase; with "board", the real ESP32 (presses nothing unless TURBO_KEYS is set).</summary>
static class TurboTest
{
    public static void Run(Action<bool, string> check)
    {
        var s = AppSettings.Current;
        var got = new ConcurrentQueue<(double Ms, string Line)>();
        var clock = Stopwatch.StartNew();
        var refuse = false;
        var clients = new ConcurrentBag<TcpClient>();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var c = await listener.AcceptTcpClientAsync();
                clients.Add(c);
                _ = Task.Run(() =>
                {
                    try
                    {
                        using var st = c.GetStream();
                        using var r = new StreamReader(st);
                        while (r.ReadLine() is { } line)
                        {
                            got.Enqueue((clock.Elapsed.TotalMilliseconds, line));
                            if (line == "getTitleID") st.Write("0000000000000000\n"u8);
                            if (refuse && line.StartsWith("press")) st.Write("hiddbgSetHdlsState: 0x1\n"u8);
                        }
                    }
                    catch (Exception e) when (e is IOException or ObjectDisposedException) { }
                });
            }
        });
        (s.SwitchIP, s.SwitchPort) = ("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        bool Until(Func<bool> f, int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(20); } return f(); }
        List<(double Ms, string Line)> Go(TurboOptions o, int ms)
        {
            got.Clear();
            TurboService.Start(o);
            Until(() => TurboService.Presses > 0 || !TurboService.Running, 8000);
            Thread.Sleep(ms);
            TurboService.Stop();
            Until(() => got.Any(g => g.Line == "detachController") && got.Last().Line == "detachController", 2000);
            return got.ToList();
        }

        if (HuntService.IsPythonHuntRunning() || HuntService.SysBotProcesses().Count > 0) { Console.WriteLine("   a Switch bot runs on this PC - WiFi part skipped"); }
        else
        {
            var log = Go(new TurboOptions { Connection = TurboService.Wifi, Buttons = { "A", "ZR" }, PressesPerSecond = 8 }, 3000);
            var a = log.Where(g => g.Line == "press A").Select(g => g.Ms).ToList();
            var rate = (a.Count - 1) * 1000 / (a[^1] - a[0]);
            check(rate is > 7 and < 9, $"WiFi: A pressed {rate:0.0} times a second (asked 8)");
            var held = a.Select(t => log.First(g => g.Line == "release A" && g.Ms > t).Ms - t).ToList();
            check(held.Min() > 35, $"WiFi: every press is held ({held.Min():0}-{held.Max():0} ms)");
            check(log.Count(g => g.Line == "press ZR") == a.Count, "WiFi: both buttons pressed together");
            check(log.FindLastIndex(g => g.Line == "release A") > log.FindLastIndex(g => g.Line == "press A") && log[^1].Line == "detachController", "WiFi: everything let go and the controller detached at the end");
            check(!TurboService.Running && !TurboService.Failed && TurboService.Describe() == null, "stopped: " + TurboService.Status);

            log = Go(new TurboOptions { Connection = TurboService.Wifi, Buttons = { "B", "A", "LSTICK" }, InTurn = true, PressesPerSecond = 99 }, 1500);
            var order = log.Where(g => g.Line.StartsWith("press")).Select(g => g.Line[6..]).ToList();
            check(order.Count >= 9 && order.Select((k, i) => k == new[] { "A", "B", "LSTICK" }[i % 3]).All(x => x), "one after another: " + string.Join(" ", order.Take(7)));

            // stopped in the middle of a slow wait, and while a round is held
            TurboService.Start(new TurboOptions { Connection = TurboService.Wifi, Buttons = { "A" }, PressesPerSecond = 1 });
            Until(() => TurboService.Presses > 0, 8000);
            var sw = Stopwatch.StartNew();
            check(RunningParts.Find().Any(p => p.Name == "The turbo button"), "Running now lists it");
            TurboService.Stop();
            check(sw.ElapsedMilliseconds < 2500 && !TurboService.Running, $"stops at once ({sw.ElapsedMilliseconds} ms)");

            refuse = true;
            TurboService.Start(new TurboOptions { Connection = TurboService.Wifi, Buttons = { "A" }, PressesPerSecond = 8 });
            check(Until(() => !TurboService.Running, 15000) && TurboService.Failed && TurboService.Status.Contains("refusing"), "refused presses end it: " + TurboService.Status);
            refuse = false;

            TurboService.Start(new TurboOptions { Connection = TurboService.Wifi, Buttons = { "A" }, PressesPerSecond = 8 });
            Until(() => TurboService.Presses > 2, 8000);
            listener.Stop();
            foreach (var c in clients) c.Close();
            check(Until(() => !TurboService.Running, 8000) && TurboService.Failed, "a dropped connection ends it: " + TurboService.Status);
            TurboService.Start(new TurboOptions { Connection = TurboService.Wifi, Buttons = { "A" } });
            check(Until(() => !TurboService.Running, 12000) && TurboService.Failed, "no Switch there: " + TurboService.Status);
        }
        try { TurboService.Start(new TurboOptions()); check(false, "no buttons refused"); }
        catch (InvalidOperationException e) { check(true, "no buttons: " + e.Message); }
        check(TurboButton.All.Select(b => b.Bit).Distinct().Count() == 18 && TurboButton.All.Select(b => b.Key).Distinct().Count() == 18, "18 different buttons");
    }

    /// <summary>The real board: connects and asks whether the console is there. No button is pressed.</summary>
    public static void Board(Action<bool, string> check)
    {
        var port = PokeldnService.FindBoards().Select(b => b.Port).FirstOrDefault();
        if (port == null) { check(false, "no board plugged in"); return; }
        using var pad = ShinyForge.Services.HomeSorter.PaBotBase2.Connect(port, Console.WriteLine);
        Console.WriteLine($"   console connected: {pad.ConsoleConnected()}  {pad.ConsoleProblem}");
        // empty presses through the turbo's queue: the board's timing, with nothing pressed
        var sw = Stopwatch.StartNew();
        byte? last = null;
        for (var i = 0; i < 45; i++)
        {
            pad.Queue(0, 33);
            var end = pad.Queue(0, 33);
            if (last is { } l) pad.WaitFor(l);
            last = end;
        }
        pad.WaitFor(last!.Value);
        check(sw.Elapsed.TotalSeconds is > 2.8 and < 3.3, $"board: 45 rounds at 15 a second took {sw.Elapsed.TotalSeconds:0.00} s (2.97 expected)");
    }
}

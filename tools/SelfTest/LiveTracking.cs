using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.Achievements;

/// <summary>
/// The achievements' reads nobody asked for: nothing may reach the Switch unless the game is known to be open, because a command
/// while a game with a cheat file starts can crash it (see OpenSwitchGame).
/// </summary>
static class LiveTrackingTest
{
    private const string FireRed = "0100554023408000", Sword = "0100ABF008968000";

    /// <summary>Answers like sys-botbase 2.4 and counts every command. The save isn't loaded: which game runs is all that matters here.</summary>
    private sealed class Console2 : IDisposable
    {
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        public volatile string? Title;
        public volatile string Version = "2.4";
        public int Connections;
        private readonly ConcurrentBag<TcpClient> _open = new();
        public readonly ConcurrentQueue<string> Got = new();
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;

        public Console2()
        {
            _l.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await _l.AcceptTcpClientAsync(); } catch { return; }
                    _open.Add(c);
                    Interlocked.Increment(ref Connections);
                    _ = Task.Run(() => Serve(c));
                }
            });
        }

        private void Serve(TcpClient c)
        {
            try
            {
                using var r = new StreamReader(c.GetStream(), Encoding.ASCII);
                while (r.ReadLine() is { } line)
                {
                    Got.Enqueue(line);
                    var p = line.Split(' ');
                    var answer = p[0] switch
                    {
                        "getTitleID" => Title ?? new string('0', 16),
                        "getVersion" => Version,
                        "peek" => new string('0', 2 * int.Parse(p[2])),
                        _ => null,
                    };
                    if (answer != null) c.GetStream().Write(Encoding.ASCII.GetBytes(answer + "\n"));
                }
            }
            catch { }
            c.Dispose();
        }

        /// <summary>The commands since the last look.</summary>
        public int Take() { Thread.Sleep(150); var n = Got.Count; Got.Clear(); return n; }
        public void Drop() { while (_open.TryTake(out var c)) try { c.Client.LingerState = new(true, 0); c.Close(); } catch { } Thread.Sleep(100); }
        public void Dispose() => _l.Stop();
    }

    private sealed class NoSwitch : EncounterReader
    {
        public override string Source => "test";
        public override EncounterSnapshot Read() => new();
        public override void Dispose() { }
    }

    public static void Run(Action<bool, string> check)
    {
        var s = AppSettings.Current;
        var (ip, port, usb, on) = (s.SwitchIP, s.SwitchPort, s.SwitchConnection, s.AchievementsEnabled);
        var game = GameCatalog.ForSwitch.First(g => SwitchGameLauncher.TitleIds(g).Contains(FireRed));
        var other = GameCatalog.ForSwitch.First(g => g.Bot == BotKind.FrlgSwitch && g.Id != game.Id);
        var gs = s.For(game.Id);
        var known = s.SysBotBaseSeen;
        var (folder, save, source) = (gs.GameFolder, gs.SaveFilePath, gs.TrackerSource);
        using var sw = new Console2();
        var now = DateTime.UtcNow;
        OpenSwitchGame.Now = () => now;
        AchievementTracker.FileOverride = Path.Combine(Path.GetTempPath(), $"sf_livetracking_{Environment.ProcessId}.json");
        void Tick(Game g) { now = now.AddMinutes(6); AchievementTracker.CheckGameAsync(g, force: false).Wait(); }
        string? Ask() { using var bot = new SysBotSession("127.0.0.1", sw.Port, controller: false); return bot.TitleId(); }
        try
        {
            (s.SwitchIP, s.SwitchPort, s.SwitchConnection, s.AchievementsEnabled) = ("127.0.0.1", sw.Port, "WiFi", true);
            (gs.GameFolder, gs.SaveFilePath, gs.TrackerSource) = ("", "", "");
            if (SaveService.FindSaves(game, gs).Count > 0) { check(false, "the test needs a folder without FireRed saves"); return; }

            // the update check, at the start and every hour
            int Updates() { sw.Take(); var before = sw.Connections; var n = DependencyService.CheckSwitchSysBotBase().Result.Count; return sw.Take() + sw.Connections - before == 0 ? n : -1; }
            s.SysBotBaseSeen = "";
            check(Updates() == 0, "update check: the version isn't known yet, nothing is sent or connected");
            SysBotBaseInstaller.InstalledVersion("127.0.0.1", sw.Port);
            check(SysBotBaseInstaller.KnownVersion() == "2.4", "update check: the version is remembered when the Switch is used");
            check(Updates() == 1, "update check: offers the update for the remembered 2.4 without contacting the Switch");
            sw.Version = "99.0";
            SysBotBaseInstaller.InstalledVersion("127.0.0.1", sw.Port);
            check(SysBotBaseInstaller.KnownVersion() == "99.0" && Updates() == 0, "update check: a newer version on the Switch replaces it, no update offered");
            s.SwitchPort++;
            check(SysBotBaseInstaller.KnownVersion() == null && Updates() == 0, "update check: another Switch address, nothing is assumed");
            s.SwitchPort--;
            sw.Version = "2.4";
            sw.Take();

            OpenSwitchGame.Saw(null);
            sw.Title = FireRed;
            for (var i = 0; i < 3; i++) Tick(game);
            check(sw.Take() == 0, "ShinyForge just started: the timer sends nothing");

            AchievementTracker.CheckGameAsync(game, force: true).Wait();
            check(sw.Take() > 0 && OpenSwitchGame.IsOpen(game), "Check now reads the Switch and remembers FireRed is open");
            var read = 0;
            for (var i = 0; i < 5; i++) { Tick(game); if (sw.Take() > 0) read++; }
            check(read == 5, $"FireRed stays open: every timed check still reads it ({read} of 5)");
            now = now.AddMinutes(-3);
            Tick(game);
            check(sw.Take() == 0, "not more often than every 5 minutes");
            now = now.AddMinutes(3);
            Tick(other);
            check(sw.Take() == 0, $"{other.Title} isn't read while {game.Title} is open");

            sw.Title = Sword;
            Tick(game);
            var once = sw.Take();
            for (var i = 0; i < 5; i++) Tick(game);
            check(once > 0 && sw.Take() == 0, "another game opened by hand: seen once, then nothing is sent any more");

            sw.Title = FireRed;
            Ask();
            sw.Take();
            check(OpenSwitchGame.IsOpen(game), "any part of ShinyForge that sees FireRed turns the timed checks on again");
            sw.Title = null;
            Ask();
            sw.Take();
            for (var i = 0; i < 5; i++) Tick(game);
            check(sw.Take() == 0, "ShinyForge closed the game to open another one: nothing is sent while that one starts");

            sw.Title = FireRed;
            Ask();
            sw.Take();
            now = now.AddHours(8);
            Tick(game);
            check(sw.Take() == 0, "the PC slept: nothing is sent before the game is seen again");
            Ask();
            for (var i = 0; i < 8; i++) { now = now.AddMinutes(10); OpenSwitchGame.StillOpen(game); }
            sw.Take();
            Tick(game);
            check(sw.Take() > 0, "after a long hunt in FireRed the timed checks go on");

            // the encounter viewer, every 2 seconds
            using var view = new EncounterWatch(game, () => EncounterReader.Open(game, "127.0.0.1", sw.Port, ""));
            string See(bool asked = false) { now = now.AddSeconds(2); try { return view.Read(asked) == null ? "waits" : "read"; } catch (Exception e) { return e.GetType().Name; } }
            See(asked: true);
            sw.Take();
            var seen = Enumerable.Range(0, 5).Count(_ => See() == "read");
            check(seen == 5 && sw.Take() > 0, $"viewer: FireRed open, every 2-second read goes out ({seen} of 5)");
            sw.Title = null;
            var closed = See();
            sw.Take();
            var after = Enumerable.Range(0, 20).Select(_ => See()).Distinct().ToList();
            check(closed == "IOException" && after is ["waits"] && sw.Take() == 0, $"viewer: the game was closed ({closed}), then nothing is sent any more");
            sw.Title = Sword;
            check(See() == "waits" && sw.Take() == 0, "viewer: nothing is sent while the next game starts");
            sw.Title = FireRed;
            check(See() == "waits" && sw.Take() == 0, "viewer: it doesn't look by itself whether the game is back");
            Ask();
            check(See() == "read", "viewer: goes on by itself when a bot or the opener saw the game again");
            now = now.AddHours(1);
            sw.Take();
            check(See() == "waits" && sw.Take() == 0, "viewer: the PC slept, nothing is sent");
            check(See(asked: true) == "read" && See() == "read", "viewer: Read now starts it again");
            sw.Drop();
            var lost = See();
            sw.Take();
            check(lost != "read" && See() == "waits" && sw.Take() == 0, $"viewer: connection lost ({lost}), it doesn't connect again by itself");
            See(asked: true);
            sw.Title = Sword;
            var swapped = See();
            sw.Take();
            check(swapped == "InvalidOperationException" && See() == "waits" && sw.Take() == 0, $"viewer: another game is open ({swapped}), nothing more is sent");
            // 3DS and demo readers aren't a Switch: they always read
            using var demo = new EncounterWatch(game, () => new NoSwitch());
            demo.Read(true);
            OpenSwitchGame.Saw(null);
            check(demo.Read(false) != null, "viewer: a reader that isn't a Switch keeps reading");
        }
        finally
        {
            (s.SwitchIP, s.SwitchPort, s.SwitchConnection, s.AchievementsEnabled) = (ip, port, usb, on);
            (gs.GameFolder, gs.SaveFilePath, gs.TrackerSource) = (folder, save, source);
            s.SysBotBaseSeen = known;
            s.Save();
            OpenSwitchGame.Now = () => DateTime.UtcNow;
            OpenSwitchGame.Saw(null);
            try { File.Delete(AchievementTracker.FileOverride!); } catch { }
            AchievementTracker.FileOverride = null;
        }
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>
/// The 3.9.3 fixes, offline: a new installation's encounter bot looks for shinies, the stats in its log are calculated, and the encounter
/// viewer keeps one line per Pokémon on the map and saves the game through its own connection.
/// </summary>
static class EncounterFixesTest
{
    /// <summary>
    /// sys-botbase-cpp 3.33 as it behaved on the real Switch (2027-01-01): a second connection is accepted but not answered, nor are its
    /// commands run, while the first one is open. X, R, A, B (in that order) saves the game: the map list in memory changes then.
    /// </summary>
    private sealed class OneClientSwitch : IDisposable
    {
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        public readonly ConcurrentQueue<string> Got = new();
        public readonly ConcurrentDictionary<uint, byte[]> Heap = new();
        public Action? Saved;
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;

        public OneClientSwitch()
        {
            _l.Start();
            new Thread(() => { try { while (true) Serve(_l.AcceptTcpClient()); } catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { } }) { IsBackground = true }.Start();
        }

        private void Serve(TcpClient c)
        {
            using var _ = c;
            try
            {
                var s = c.GetStream();
                using var r = new StreamReader(s);
                var presses = "";
                while (r.ReadLine() is { } line)
                {
                    Got.Enqueue(line);
                    var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    string? answer = p[0] switch
                    {
                        "getTitleID" => "0100ABF008968000", "getVersion" => "3.33", "isProgramRunning" => "01",
                        "peek" => Convert.ToHexString(Read(Convert.ToUInt32(p[1][2..], 16), int.Parse(p[2]))),
                        _ => null,
                    };
                    if (p[0] == "press") { presses += p[1]; if (presses.EndsWith("XRAB")) Saved?.Invoke(); }
                    if (answer != null) s.Write(Encoding.ASCII.GetBytes(answer + "\n"));
                }
            }
            catch (IOException) { }
        }

        private byte[] Read(uint at, int size)
        {
            var b = new byte[size];
            foreach (var (from, d) in Heap)
                for (var i = 0; i < d.Length; i++)
                    if (from + i >= at && from + i < at + size) b[from + i - at] = d[i];
            return b;
        }
        public void Dispose() => _l.Stop();
    }

    private static byte[] OnMap(Species species, uint seed, bool shiny = false)
    {
        var e = new byte[192];
        BitConverter.GetBytes((ushort)species).CopyTo(e, 0);
        if (shiny) e[6] = 1;
        e[12] = 1; e[22] = 255; e[0x39] = 255;
        BitConverter.GetBytes(seed).CopyTo(e, 0x18);
        return e;
    }

    public static void Run(Action<bool, string> check)
    {
        StopConditions(check);
        Stats(check);
        Viewer(check);
    }

    private static void StopConditions(Action<bool, string> check)
    {
        int[] min = new int[6], max = { 31, 31, 31, 31, 31, 31 };
        PK8 Mon(bool shiny) { var p = new PK8 { Species = 25, PID = 0x12345678, EncryptionConstant = 1 }; if (shiny) p.SetShiny(); return p; }
        bool Stops(StopConditionSettings s, bool shiny) => StopConditionSettings.EncounterFound(Mon(shiny), min, max, s, null, null);

        var fresh = new PokeBotHubConfig();
        check(!Stops(fresh.StopConditions, false) && Stops(fresh.StopConditions, true), "new installation: the bot passes an ordinary Pokémon and stops at a shiny");

        PokeBotHubConfig Old(string stop)
        {
            var c = JsonSerializer.Deserialize<PokeBotHubConfig>("{\"StopConditions\":{" + stop + "}}", new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
            EncounterBotService.Upgrade(c);
            return c;
        }
        const string off = "\"ShinyTarget\":\"DisableOption\"";
        var old = Old(off);
        check(old.StopConditions.ShinyTarget == TargetShinyType.AnyShiny, "settings from 3.9.2 without any condition now look for a shiny");
        check(Old(off + ",\"TargetMinIVs\":\"x/x/x/x/x/x\"").StopConditions.ShinyTarget == TargetShinyType.AnyShiny, "IVs that are all x aren't a condition");
        foreach (var (kept, what) in new[] { ("\"StopOnSpecies\":\"Pikachu\"", "a species"), ("\"TargetMinIVs\":\"31/x/x/x/x/x\"", "minimum IVs"), ("\"TargetMaxIVs\":\"x/0/x/x/x/x\"", "maximum IVs"),
                     ("\"TargetNatures\":\"Timid\"", "a nature"), ("\"MarkOnly\":true", "marks"), ("\"TargetGender\":\"Female\"", "a gender"), ("\"StopOnForm\":1", "a form") })
            check(Old(off + "," + kept).StopConditions.ShinyTarget == TargetShinyType.DisableOption, $"settings that stop on {what} stay as they are");
        check(Old("\"ShinyTarget\":\"SquareOnly\"").StopConditions.ShinyTarget == TargetShinyType.SquareOnly, "square shinies only stays as it is");
        old.StopConditions.ShinyTarget = TargetShinyType.DisableOption;
        EncounterBotService.Upgrade(old);
        check(old.StopConditions.ShinyTarget == TargetShinyType.DisableOption && old.StopConditions.MatchesEverything(), "turned off by the user afterwards: it stays off");
    }

    private static void Stats(Action<bool, string> check)
    {
        var mon = new PK8 { Species = (ushort)Species.Electrike, CurrentLevel = 14, PID = 0x12345678, EncryptionConstant = 1, IV_HP = 20, IV_SPE = 11 };
        mon.ResetPartyStats();
        int hp = mon.Stat_HPMax, spe = mon.Stat_SPE;
        mon.Stat_HPCurrent = hp - 5;
        check(EncounterLog.FormatStats(mon).Contains($"HP {hp - 5}/{hp} "), $"real battle stats: the HP left is logged ({hp - 5}/{hp})");
        mon.Stat_HPMax = 54823; mon.Stat_HPCurrent = 54823; mon.Stat_SPE = 60001;
        var text = EncounterLog.FormatStats(mon);
        check(hp is > 20 and < 60 && text.Contains($"HP {hp} ") && text.Contains($"Spe {spe}") && !text.Contains("54823"), "other data behind the Pokémon: the log has the calculated stats");
        check(mon.Stat_HPMax == 54823, "the Pokémon itself isn't changed");
        var csv = Path.Combine(Path.GetTempPath(), $"sf_enc_{Environment.ProcessId}.csv");
        try
        {
            EncounterLog.AppendCsv(csv, "SWSH", 1, mon, m => check(false, m));
            check(File.ReadAllLines(csv)[1].Split(',')[5] == hp.ToString(), "the same in the encounter log file");
        }
        finally { File.Delete(csv); }
    }

    private static void Viewer(Action<bool, string> check)
    {
        var s = AppSettings.Current;
        var (ip, port, connection) = (s.SwitchIP, s.SwitchPort, s.SwitchConnection);
        using var sw = new OneClientSwitch();
        sw.Heap[0x4505B640] = OnMap(Species.Dunsparce, 0xAAAA0001);
        sw.Heap[0x4505B640 + 192] = OnMap(Species.Dunsparce, 0xAAAA0002);
        sw.Heap[0x4505B640 + 384] = OnMap(Species.Electrike, 0xAAAA0003, shiny: true);
        sw.Saved = () => sw.Heap[0x4505B640 + 192] = OnMap(Species.Dunsparce, 0xBBBB0002);
        try
        {
            (s.SwitchIP, s.SwitchPort, s.SwitchConnection) = ("127.0.0.1", sw.Port, "WiFi");
            using (var reader = EncounterReader.Open(GameCatalog.Get("sw_sword"), "127.0.0.1", sw.Port, ""))
            {
                var seen = new HashSet<string>();
                for (var i = 0; i < 5; i++) foreach (var slot in reader.Read().Slots) seen.Add(EncounterReader.Key(slot));
                check(seen.Count == 3, $"five reads of the same three Pokémon on the map: three lines under This session ({seen.Count})");
                var slots = reader.Read().Slots;
                check(slots.Count(x => x.Pokemon.IsShiny) == 1 && !slots.Any(x => EncounterReader.IsRareForm(x.Pokemon)), "a Dunsparce on the map isn't called the rare Three-Segment one");
                check(slots.All(x => x.Pokemon.EncryptionConstant == 0), "a Pokémon on the map has no made-up encryption constant");
                Console.WriteLine("   PIDs " + string.Join(" ", slots.Select(x => $"{x.Pokemon.PID:X8}")));

                sw.Got.Clear();
                var save = Task.Run(reader.SaveGame);
                check(save.Wait(30000), "saving ends");
                var got = sw.Got.ToList();
                check(string.Concat(got.Where(l => l.StartsWith("press ")).Select(l => l[6..])) == "XRAB", "the save's presses reach the Switch while the viewer is connected");
                check(got.Count > 0 && got[^1] == "detachController", "the virtual controller is let go afterwards");
                foreach (var slot in reader.Read().Slots) seen.Add(EncounterReader.Key(slot));
                check(seen.Count == 4, $"after the save only the new Pokémon is added ({seen.Count})");
                sw.Got.Clear();
            }
            Thread.Sleep(300);
            check(!sw.Got.Any(l => l.Contains("detach") || l.StartsWith("release")), "closing the viewer leaves the controller alone");
        }
        finally { (s.SwitchIP, s.SwitchPort, s.SwitchConnection) = (ip, port, connection); }

        // Scarlet / Violet: another Pokémon left, so this one moved up in the list
        var pk = new PK9 { Species = 25, PID = 5, EncryptionConstant = 6 };
        check(EncounterReader.Key(new("On the map 3", pk)) == EncounterReader.Key(new("On the map 2", pk)), "Scarlet/Violet: a Pokémon that moved up in the list isn't a new one");
        check(EncounterReader.Key(new("On the map 3", pk)) != EncounterReader.Key(new("On the map 3", new PK9 { Species = 25, PID = 7, EncryptionConstant = 6 })), "another Pokémon is a new one");
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.EventTrade;
using ShinyForge.Services.Extract;
using ShinyForge.Services.ThreeDS;

/// <summary>
/// Extract Pokémon, offline: a simulated sys-botbase serves every Switch game's party and boxes at their addresses, a simulated
/// 3DS holds a Virtual Console game, an emulator save is read; then all are saved twice (the second time nothing is written).
/// The addresses themselves can only be proven on a console.
/// </summary>
static class ExtractTest
{
    private static readonly Random Rnd = new(11);

    public static void Run(Action<bool, string> check, string work, string devFiles)
    {
        var root = Path.Combine(Path.GetFullPath(work), "ShinyForge Games");
        if (Directory.Exists(root)) Directory.Delete(root, true);   // the work folder's, set by Program.cs
        AppSettings.Current.GamesRoot = root;
        AppSettings.Current.SwitchConnection = "WiFi";
        foreach (var g in GameCatalog.All)
        {
            var ways = PokemonExtractor.Ways(g);
            if (!g.AutomationOnly && (ways.Count == 0 || ways.Any(w => PokemonExtractor.Steps(g, w).Length < 40) || PokemonExtractor.NotHacked(g).Length < 40))
                check(false, $"{g.Title} has a way to be read and says what it needs");
        }
        check(GameCatalog.All.Where(g => !g.AutomationOnly).All(g => PokemonExtractor.Ways(g).Count > 0), $"every game ({GameCatalog.All.Count(g => !g.AutomationOnly)}) can be extracted");
        // each game says where it won't work: the ones trade inspection can do instead name it, the others never promise it
        var trade = GameCatalog.All.Where(g => PokemonExtractor.WontWork(g).Contains("Trade inspection")).Select(g => g.Id).ToHashSet();
        check(trade.SetEquals(new[] { "sw_lgp", "sw_lge", "sw_sword", "sw_shield", "sw_bd", "sw_sp", "sw_pla", "sw_scarlet", "sw_violet", "sw_za" })
              && GameCatalog.All.Where(g => trade.Contains(g.Id)).All(g => PokemonExtractor.NotHacked(g).Contains(g.Title) && PokemonExtractor.HasTradeInspection(g)),
              $"the {trade.Count} games that need trade inspection on a console that isn't hacked say so");
        check(GameCatalog.All.Where(g => !g.AutomationOnly && PokemonExtractor.Ways(g).All(w => w == ExtractWay.Emulator)).All(g => PokemonExtractor.WontWork(g).Contains("Play tab")),
              "games no console can be read for point to the Play tab");
        Switch(check);
        RealParties(check, devFiles);
        VirtualConsole(check, devFiles);
        Emulator(check, work, devFiles);
        Saving(check);
    }

    private static T Make<T>(T pk, ushort species) where T : PKM
    {
        pk.Species = species; pk.CurrentLevel = 20; pk.PID = (uint)Rnd.Next(1, int.MaxValue);
        if (pk.Format >= 6) pk.EncryptionConstant = (uint)Rnd.Next(1, int.MaxValue);
        pk.TID16 = 12345; pk.SID16 = 54321; pk.OriginalTrainerName = "DOM"; pk.Language = 2; pk.Move1 = 1; pk.IV_HP = 31;
        pk.RefreshChecksum();
        return pk;
    }
    private static byte[] Party(PKM pk) { var b = new byte[pk.SIZE_PARTY]; pk.WriteEncryptedDataParty(b); return b; }
    private static byte[] Stored(PKM pk) { var b = new byte[pk.SIZE_STORED]; pk.WriteEncryptedDataStored(b); return b; }

    private static void Switch(Action<bool, string> check)
    {
        using var sw = new FakeSwitch();
        List<BoxSlot>? Read(string id, int party, int box, string what)
        {
            var g = GameCatalog.Get(id);
            sw.Title = SwitchBoxes.TitleIds(g)[0];
            sw.GameVersion = SwitchBoxes.NeededUpdate(g) ?? "1.0.0";
            try
            {
                var r = PokemonExtractor.ReadAsync(g, ExtractWay.Switch, "127.0.0.1", sw.Port, null, CancellationToken.None).GetAwaiter().GetResult();
                var (p, b) = (r.Pokemon.Count(x => x.InParty), r.Pokemon.Count(x => !x.InParty));
                check(p == party && b == box, $"{g.Title}: {what} ({p} party, {b} boxed)" + string.Concat(r.Notes.Select(n => "\n        note: " + n)));
                return r.Pokemon;
            }
            catch (Exception e) { check(false, $"{g.Title}: {e.Message}"); return null; }
        }
        string Fails(string id)
        {
            try { PokemonExtractor.ReadAsync(GameCatalog.Get(id), ExtractWay.Switch, "127.0.0.1", sw.Port, null, CancellationToken.None).GetAwaiter().GetResult(); return ""; }
            catch (Exception e) { return e.Message; }
        }
        bool At(List<BoxSlot>? l, int box, int slot, PKM pk) => l?.Any(s => s.Box == box && s.Slot == slot && s.Pokemon.PID == pk.PID && s.Pokemon.Species == pk.Species) == true;

        // Sword: party behind the boxes
        const uint box8 = 0x45075880;
        var a = Make(new PK8(), 133); var b = Make(new PK8(), 25); var c = Make(new PK8(), 810); var d = Make(new PK8(), 813);
        sw.Heap(box8, Party(a)); sw.Heap(box8 + 0x158 * (31 * 30 + 29), Party(b));
        sw.Heap(box8 + 960 * 0x158 + 0x24, Party(c)); sw.Heap(box8 + 960 * 0x158 + 0x24 + 0x158, Party(d)); sw.Heap(box8 + 960 * 0x158 + 0x24 + 6 * 0x158, new byte[] { 2 });
        var l = Read("sw_sword", 2, 2, "party and the first and last box slot");
        check(At(l, 0, 0, a) && At(l, 31, 29, b) && At(l, -1, 0, c) && At(l, -1, 1, d), "Sword: every Pokémon in its place");
        sw.GameVersion = "1.3.1"; check(Fails("sw_sword").Contains("1.3.2"), "another game update is refused");
        sw.GameVersion = "1.3.2"; check(Fails("sw_shield").Contains("isn't the game running"), "another game running is refused");
        sw.Title = "0000000000000000"; check(Fails("sw_sword").Contains("No game is running"), "no game running is refused");
        sw.Clear();

        void Sw(string id, Action place, int party, int box, string what, Action<List<BoxSlot>?>? more = null)
        { sw.Clear(); place(); var got = Read(id, party, box, what); more?.Invoke(got); }

        // a party of 3 whose count says 2 is not a party
        Sw("sw_shield", () => { sw.Heap(box8, Party(a)); for (var i = 0; i < 3; i++) sw.Heap((uint)(box8 + (960 + i) * 0x158), Party(Make(new PK8(), 25))); sw.Heap(box8 + 966 * 0x158, new byte[] { 2 }); },
            0, 1, "a party list that doesn't add up isn't believed");

        foreach (var (id, save) in new[] { ("sw_bd", 0x4C64DC0L), ("sw_sp", 0x4E7BE98L) })
        {
            var m = Enumerable.Range(0, 24).Select(i => Make(new PB8(), (ushort)(387 + i))).ToList();
            Sw(id, () =>
            {
                for (var i = 0; i < 2; i++) { var at = sw.Fresh(); sw.Ptr(new[] { save, 0xB8, 0x10, 0x808, 0x10, 0x20 + 8 * i, 0x20, 0x18, 0x20 }, at); sw.Abs(at, Party(m[i])); }
                for (var i = 2; i < 24; i++)
                { var at = sw.Fresh(); sw.Ptr(new[] { save, 0xB8, 0x10, 0xA0, 0x20 + 8 * (i == 23 ? 39 : 0), 0x20 + 8 * (i == 23 ? 29 : i), 0x20 }, at); sw.Abs(at, Party(m[i])); }
            }, 2, 22, "every slot an object of its own", got => check(At(got, 39, 29, m[23]) && At(got, 0, 2, m[2]) && At(got, -1, 1, m[1]), $"{id}: every Pokémon in its place"));
        }

        var pa = Enumerable.Range(0, 4).Select(i => Make(new PA8(), (ushort)(155 + i))).ToList();
        Sw("sw_pla", () =>
        {
            var boxes = sw.Fresh(); sw.Ptr(new long[] { 0x42BA6B0, 0x1F0, 0x68 }, boxes); sw.Abs(boxes, Stored(pa[0])); sw.Abs(boxes + 0x168 * 45, Stored(pa[1]));
            var party = sw.Fresh(); sw.Ptr(new long[] { 0x42BA6B0, 0x210, 0x68 }, party); sw.Abs(party, Party(pa[2])); sw.Abs(party + 0x178, Party(pa[3])); sw.Abs(party + 6 * 0x178, new byte[] { 2 });
        }, 2, 2, "pastures and party", got => check(At(got, 1, 15, pa[1]) && At(got, -1, 1, pa[3]), "Legends: Arceus: every Pokémon in its place"));

        var p9 = Enumerable.Range(0, 4).Select(i => Make(new PK9(), (ushort)(906 + i))).ToList();
        foreach (var id in new[] { "sw_scarlet", "sw_violet" })
            Sw(id, () =>
            {
                var boxes = sw.Fresh(); sw.Ptr(new long[] { 0x47350D8, 0xD8, 0x8, 0xB8, 0x30, 0x9D0, 0x0 }, boxes); sw.Abs(boxes, Party(p9[0])); sw.Abs(boxes + 0x158 * 31, Party(p9[1]));
                // the party in the save data also has Pokémon 1, which was put in a box since
                var party = new byte[6 * 0x158 + 8]; Party(p9[1]).CopyTo(party, 0); Party(p9[2]).CopyTo(party, 0x158); Party(p9[3]).CopyTo(party, 2 * 0x158); party[6 * 0x158] = 3;
                sw.SvBlock(0x3AA1A9AD, party);
            }, 2, 2, "boxes live, party from the save data, nothing twice", got => check(At(got, 1, 1, p9[1]) && At(got, -1, 0, p9[2]), id + ": every Pokémon in its place"));

        foreach (var step in new[] { 0x198, 0x158 })
        {
            var za = Enumerable.Range(0, 5).Select(i => Make(new PA9(), (ushort)(152 + i))).ToList();
            Sw("sw_za", () =>
            {
                var boxes = sw.Fresh(); sw.Ptr(new long[] { 0x610A710, 0xB0, 0x978, 0x0 }, boxes); sw.Abs(boxes, Stored(za[0])); sw.Abs(boxes + 0x198 * 959, Stored(za[1]));
                var party = sw.Fresh(); sw.Ptr(new long[] { 0x610A710, 0x18, 0x1B0, 0xF0, 0x50, 0x30, 0x0 }, party); for (var i = 0; i < 3; i++) sw.Abs(party + (ulong)(i * step), Stored(za[2 + i]));
            }, 3, 2, $"boxes and a party {step:X} apart", got => check(At(got, 31, 29, za[1]) && At(got, -1, 2, za[4]), "Legends: Z-A: every Pokémon in its place"));
        }

        foreach (var id in new[] { "sw_lgp", "sw_lge" })
        {
            var lg = new[] { Make(new PB7(), 25), Make(new PB7(), 133) };
            Sw(id, () =>
            {
                foreach (var (pk, slot) in new[] { (lg[0], 0), (lg[1], 999) })
                { var raw = Party(pk); sw.Heap((uint)(0x533675B0 + slot * 0x280), raw[..0xE8]); sw.Heap((uint)(0x533675B0 + slot * 0x280 + 0xE8 + 0x70), raw[0xE8..]); }
            }, 0, 2, "the Pokémon Box, party included", got => check(At(got, 39, 24, lg[1]), id + ": every Pokémon in its place"));
        }

        foreach (var shift in new uint[] { 0, 0x44, 0x64, 0x7C })
        {
            var fr = Enumerable.Range(0, 6).Select(i => Make(new PK3(), (ushort)(1 + i))).ToList();
            Sw(shift == 0x44 ? "sw_frlg_lg" : "sw_frlg_fr", () =>
            {
                sw.Heap(0x120C280, Party(fr[0])); sw.Heap(0x120C280 + 100, Party(fr[1]));
                var boxes = 0x1211310 + shift + 4;
                sw.Heap(boxes + 80 * 3, Stored(fr[2])); sw.Heap(boxes + 80 * 40, Stored(fr[3])); sw.Heap(boxes + 80 * 41, Stored(fr[4])); sw.Heap(boxes + 80 * 419, Stored(fr[5]));
                if (shift == 0x64) sw.Heap(0xBD68D2E0, BitConverter.GetBytes(0x02020000 + (boxes - 4) - 0x1208000));
            }, 2, 4, $"boxes moved by {shift}", got => check(At(got, 0, 3, fr[2]) && At(got, 1, 10, fr[3]) && At(got, 13, 29, fr[5]), $"FireRed / LeafGreen: every Pokémon in its place"));
        }
    }

    /// <summary>The "six slots, then how many" rule on the party of real Switch saves (their blocks are what the game has in memory).</summary>
    private static void RealParties(Action<bool, string> check, string devFiles)
    {
        foreach (var g in GameCatalog.All.Where(g => g.IsSwitch && !g.AutomationOnly))
        {
            var dir = Path.Combine(devFiles, "ShinyForge Games", GameFolders.Name(g), "Save files");
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Where(f => new FileInfo(f).Length is > 0x10000 and < 0x1000000))
            {
                if (!SaveUtil.TryGetSaveFile(File.ReadAllBytes(f), out var sav) || sav == null || SaveService.Party(sav).Count() is not (> 0 and var n)) continue;
                var (block, stored, slot) = sav switch
                {
                    SAV8SWSH s => (s.Blocks.GetBlock(0x2985FE5D).Data.ToArray(), 0x148, 0x158),
                    SAV8LA s => (s.Blocks.GetBlock(0x2985FE5D).Data.ToArray(), 0x168, 0x178),
                    SAV9SV s => (s.Blocks.GetBlock(0x3AA1A9AD).Data.ToArray(), 0x148, 0x158),
                    _ => (null!, 0, 0),
                };
                if (block == null) { Console.WriteLine($"   {g.Title}: {n} in the party ({sav.GetType().Name})"); continue; }
                PKM Make(byte[] b) => sav switch { SAV8SWSH => new PK8(b), SAV8LA => new PA8(b), _ => new PK9(b) };
                var got = SwitchBoxes.FindParty(new byte[0x24].Concat(block).Concat(new byte[8]).ToArray(), stored, slot, Make);
                if (got?.Count != n)
                    for (var i = 0; i < 6; i++)
                    { var pk = Make(block.AsSpan(i * slot, stored).ToArray()); Console.WriteLine($"        slot {i + 1}: species {pk.Species}, EC {pk.EncryptionConstant:X8}, checksum {pk.ChecksumValid}, level {pk.CurrentLevel}"); }
                check(got?.Count == n, $"real {g.Title} save: the party of {n} is found by its slots and count ({got?.Count ?? 0}, block of 0x{block.Length:X})");
            }
        }
    }

    private static void VirtualConsole(Action<bool, string> check, string devFiles)
    {
        foreach (var (id, name) in new[] { ("gb_red", "Red"), ("gbc_gold", "Gold"), ("gbc_silver", "Silver"), ("gbc_crystal", "Crystal") })
        {
            var file = Path.Combine(devFiles, "ShinyForge Games", "Pokemon " + name, "Save files", $"Pokemon {name}.sav");
            if (!File.Exists(file)) { Console.WriteLine($"   (no {name} save here - skipped)"); continue; }
            var sram = File.ReadAllBytes(file)[..0x8000];
            if (!SaveUtil.TryGetSaveFile(sram.ToArray(), out var sav) || sav == null) { check(false, $"{name}: sample save opens"); continue; }
            var game = GameCatalog.Get(id);
            var map = Games3DS.All.First(g => g.ShinyForgeId == id).Gb!;
            var wram = new byte[0x2000];
            int partyAt = id == "gbc_crystal" ? 0x2865 : map.Gen == 2 ? 0x288A : 0x2F2C;
            Array.Copy(sram, partyAt, wram, map.PartyCount - GbMap.WramStart, map.Gen == 1 ? 0x194 : 428);
            Array.Copy(sram, map.Gen == 1 ? 0x2598 : 0x200B, wram, map.PlayerName - GbMap.WramStart, 11);
            wram[map.PlayerId - GbMap.WramStart] = (byte)(sav.TID16 >> 8); wram[map.PlayerId - GbMap.WramStart + 1] = (byte)sav.TID16;
            if (map.Gen == 1) Array.Copy(sram, 0x30C0, wram, 0xDA80 - GbMap.WramStart, 0x462);
            var want = SaveService.Party(sav).Count() + SaveService.Boxes(sav).Count();
            using var mem = new FakeMemory(0x200000);
            wram.CopyTo(mem.Data, 0x12340); sram.CopyTo(mem.Data, 0x15F7F4);   // the save across two search steps
            for (var again = 0; again < 2; again++)
            {
                var r = VirtualConsoleBoxes.ReadFrom(mem, game, null, CancellationToken.None);
                check(r.Pokemon.Count == want && want > 0, $"Virtual Console {name}: {r.Pokemon.Count} of {want} Pokémon{(again == 1 ? " (save found where it was last time)" : "")}");
            }
            Array.Clear(mem.Data, 0x15F7F4, 0x8000);
            var only = VirtualConsoleBoxes.ReadFrom(mem, game, null, CancellationToken.None);
            check(only.Notes.Any(n => n.StartsWith('⚠')) && only.Pokemon.Count(p => p.InParty) == SaveService.Party(sav).Count(), $"Virtual Console {name}: without the save the party is read, and it says so");
            var first = PokemonInspector.SaveNew(SaveService.Party(sav).Concat(SaveService.Boxes(sav).Select(x => x.Pk)).ToList(), game, null, null);
            var second = PokemonInspector.SaveNew(SaveService.Party(sav).Concat(SaveService.Boxes(sav).Select(x => x.Pk)).ToList(), game, null, null);
            var files = InspectedTracker.TreeFiles(game, null).Count;
            check(first.New == files && first.New + first.Already == want && first.Failed == 0 && second is { New: 0, Updated: 0, Failed: 0 } && second.Already == want,
                $"{name}: {first.New} saved ({first.Already} exact copies), the second time {second.Already} skipped and {second.New + second.Updated} written");
        }
    }

    private static void Emulator(Action<bool, string> check, string work, string devFiles)
    {
        // copies of real saves of the games in the Play tab, as the emulator's .srm
        var n = 0;
        foreach (var g in GameCatalog.All.Where(g => PokemonExtractor.Ways(g).Contains(ExtractWay.Emulator)))
        {
            var dir = Path.Combine(devFiles, "ShinyForge Games", GameFolders.Name(g), "Save files");
            var file = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.sav").FirstOrDefault() : null;
            if (file == null) continue;
            var srm = Path.Combine(work, "extract_" + g.Id + ".srm");
            File.Copy(file, srm, true);
            if (!SaveUtil.TryGetSaveFile(File.ReadAllBytes(srm), out var sav) || sav == null) continue;
            var want = SaveService.Party(sav).Count() + SaveService.Boxes(sav).Count();
            try { check(PokemonExtractor.FromSave(g, srm).Pokemon.Count == want, $"emulator save, {g.Title}: {want} Pokémon"); n++; }
            catch (Exception e) { check(false, $"emulator save, {g.Title}: {e.Message}"); }
        }
        check(n > 0, $"{n} emulator saves read");
        var game = GameCatalog.Get("gba_emerald");
        try { PokemonExtractor.ReadAsync(game, ExtractWay.Emulator, "", 0, null, CancellationToken.None).GetAwaiter().GetResult(); check(false, "a game that isn't playing is refused"); }
        catch (InvalidOperationException e) { check(e.Message.Contains("isn't open"), "a game that isn't playing is refused"); }
    }

    private static void Saving(Action<bool, string> check)
    {
        var game = GameCatalog.Get("sw_sword");
        var mons = Enumerable.Range(0, 40).Select(i => (PKM)Make(new PK8(), (ushort)(810 + i % 9))).ToList();
        var one = PokemonInspector.SaveNew(mons, game, null, null);
        var files = InspectedTracker.TreeFiles(game, null).Select(f => f.File).ToList();
        var stamp = files.ToDictionary(f => f, File.GetLastWriteTimeUtc);
        // the same ones as party Pokémon (battle stats filled in) are still the same
        foreach (var m in mons) m.ResetPartyStats();
        var two = PokemonInspector.SaveNew(mons, game, null, null);
        check(one is { New: 40, Failed: 0 } && two is { New: 0, Updated: 0, Already: 40 } && files.All(f => File.GetLastWriteTimeUtc(f) == stamp[f]) && files.All(f => File.Exists(InspectedTracker.ReportOf(f))),
            $"40 saved with reports, then 40 skipped and no file touched ({two})");
        mons[0].CurrentLevel = 36; mons[0].Species = 811; mons[0].RefreshChecksum();
        mons.Add(Make(new PK8(), 133));
        var three = PokemonInspector.SaveNew(mons, game, null, null);
        check(three is { New: 1, Updated: 1, Already: 39 } && InspectedTracker.TreeFiles(game, null).Count == 41, $"an evolved one replaces its copy, a new one is added ({three})");
        var twin = mons[3].Clone(); twin.HeldItem = 1; twin.RefreshChecksum(); mons.Add(twin);
        var four = PokemonInspector.SaveNew(mons, game, null, null); var five = PokemonInspector.SaveNew(mons, game, null, null);
        check(four.New == 1 && five is { New: 0, Updated: 0 } && InspectedTracker.TreeFiles(game, null).Count == 42, $"a clone with another item is kept beside it, once ({four}, {five})");
        File.Delete(InspectedTracker.ReportOf(InspectedTracker.TreeFiles(game, null)[5].File));
        PokemonInspector.SaveNew(mons, game, null, null);
        check(InspectedTracker.TreeFiles(game, null).All(f => File.Exists(InspectedTracker.ReportOf(f.File))), "a missing report is written again");
        // the clone left the game: its copy stays
        mons.Remove(twin); PokemonInspector.SaveNew(mons, game, null, null);
        check(InspectedTracker.TreeFiles(game, null).Count == 42, "a copy of a Pokémon that's no longer in the game is kept");
        // a hurt Pokémon is still the same one; two without an encryption constant or PID are two
        mons[5].Stat_HPCurrent = 1; mons[5].RefreshChecksum();
        var zero = new List<PKM> { Make(new PK8(), 1), Make(new PK8(), 4) }; foreach (var z in zero) { z.EncryptionConstant = z.PID = 0; z.RefreshChecksum(); }
        var six = PokemonInspector.SaveNew(mons.Concat(zero).ToList(), game, null, null); var seven = PokemonInspector.SaveNew(mons.Concat(zero).ToList(), game, null, null);
        check(six is { New: 2, Updated: 0 } && seven is { New: 0, Updated: 0 }, $"Pokémon without an ID are told apart, a hurt one is skipped ({six}, {seven})");
        // FireRed on the GBA and on the Switch
        var fr = new List<PKM> { Make(new PK3(), 4) };
        PokemonInspector.SaveNew(fr, GameCatalog.All.First(g => g.Platform == Platform.GBA && g.Versions.Contains(GameVersion.FR)), null, null);
        var sw = GameCatalog.Get("sw_frlg_fr");
        check(InspectedTracker.TreeFiles(sw, null).Count == 0 && PokemonInspector.SaveNew(fr, sw, null, null).New == 1, "FireRed on the GBA and on the Switch have their own folders");
    }

    private sealed class FakeMemory(int size) : I3DSMemory
    {
        private const uint Start = 0x08000000;
        public readonly byte[] Data = new byte[size];
        public int Pid { get; private set; } = -1;
        public List<GdbProcess> ListProcesses() => new() { new(0x2C, "QBRA", "QBRA") };
        public void Attach(int pid) => Pid = pid;
        public void Detach() => Pid = -1;
        public byte[] Read(uint address, int length) => address >= Start && address + length <= Start + Data.Length ? Data.AsSpan((int)(address - Start), length).ToArray() : throw new IOException("bad address");
        public List<GdbRegion> MemoryRegions() => new() { new(Start, Start + (uint)Data.Length, "RW-", "Private") };
        public void Dispose() { }
    }

    /// <summary>A sys-botbase with a game's memory: pages that hold something, everything else is zero.</summary>
    private sealed class FakeSwitch : IDisposable
    {
        public string Title = "", GameVersion = "";
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        private readonly List<(ulong At, byte[] Data)> _heap = new(), _abs = new(), _main = new();
        private readonly Dictionary<ulong, ulong> _ptr = new(), _mainPtr = new();
        private ulong _fresh = 0x9000000000;
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
        public ulong Fresh() => _fresh += 0x200000;
        public void Heap(uint at, byte[] d) => _heap.Add((at, d));
        public void Abs(ulong at, byte[] d) => _abs.Add((at, d));
        public void Clear() { _heap.Clear(); _abs.Clear(); _main.Clear(); _ptr.Clear(); _mainPtr.Clear(); }

        public void Ptr(long[] c, ulong target)
        {
            if (!_mainPtr.TryGetValue((ulong)c[0], out var cur)) { _mainPtr[(ulong)c[0]] = cur = Fresh(); _main.Add(((ulong)c[0], BitConverter.GetBytes(cur))); }
            for (var i = 1; i < c.Length - 1; i++)
            {
                var slot = cur + (ulong)c[i];
                if (!_ptr.TryGetValue(slot, out var next)) { _ptr[slot] = next = i == c.Length - 2 ? target - (ulong)c[^1] : Fresh(); _abs.Add((slot, BitConverter.GetBytes(next))); }
                cur = next;
            }
        }

        public void SvBlock(uint key, byte[] payload)
        {
            var block = new byte[5 + payload.Length]; block[0] = 4; BitConverter.GetBytes((uint)payload.Length).CopyTo(block, 1); payload.CopyTo(block, 5);
            var xr = new SCXorShift32(key); for (var i = 0; i < block.Length; i++) block[i] ^= xr.Next();
            ulong at = Fresh(), root = Fresh(), table = Fresh();
            Ptr(new long[] { 0x47350D8, 0xD8, 0x0, 0x0, 0x30, 0x0 }, root);
            var t = new byte[48]; BitConverter.GetBytes(key).CopyTo(t, 0); BitConverter.GetBytes(at).CopyTo(t, 8);
            Abs(root + 8, BitConverter.GetBytes(table)); Abs(root + 16, BitConverter.GetBytes(table + 48)); Abs(table, t); Abs(at, block);
        }

        private static byte[] Mem(List<(ulong At, byte[] Data)> space, ulong a, int n)
        {
            var r = new byte[n];
            foreach (var (at, d) in space)
            {
                ulong from = Math.Max(a, at), to = Math.Min(a + (ulong)n, at + (ulong)d.Length);
                if (from < to) Array.Copy(d, (long)(from - at), r, (long)(from - a), (long)(to - from));
            }
            return r;
        }

        public FakeSwitch() { _l.Start(); _ = Task.Run(() => { try { while (true) { var c = _l.AcceptTcpClient(); _ = Task.Run(() => Serve(c)); } } catch { } }); }

        private void Serve(TcpClient c)
        {
            using (c)
                try
                {
                    var st = c.GetStream(); using var r = new StreamReader(st);
                    void W(string s) { var b = Encoding.ASCII.GetBytes(s + "\n"); st.Write(b, 0, b.Length); }
                    static ulong Hex(string s) => Convert.ToUInt64(s[2..], 16);
                    while (r.ReadLine() is { } line)
                    {
                        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length == 0) continue;
                        switch (p[0])
                        {
                            case "getTitleID": W(Title); break;
                            case "getVersion": W("2.5"); break;
                            case "isProgramRunning": W("01"); break;
                            case "game" when p[1] == "version": W(GameVersion); break;
                            case "peek" or "peekAbsolute" or "peekMain":
                                var n = int.Parse(p[2]);
                                if (n > 0x4000) throw new InvalidOperationException("a read too big for sys-botbase-cpp: " + n);
                                W(Convert.ToHexString(Mem(p[0] == "peek" ? _heap : p[0] == "peekMain" ? _main : _abs, Hex(p[1]), n))); break;
                            case "peekAbsoluteMulti":
                                W(string.Concat(Enumerable.Range(0, (p.Length - 1) / 2).Select(i => Convert.ToHexString(Mem(_abs, Hex(p[1 + 2 * i]), int.Parse(p[2 + 2 * i])))))); break;
                            case "poke" or "pokeAbsolute" or "pokeMain" or "press" or "click": Console.WriteLine("FAIL  extracting must never write or press: " + line); Environment.Exit(3); break;
                        }
                    }
                }
                catch (IOException) { }
                catch (Exception e) { Console.WriteLine("   fake Switch: " + e.Message); }
        }
        public void Dispose() => _l.Stop();
    }
}

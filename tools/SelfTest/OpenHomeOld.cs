using System.Text;
using System.Text.Json.Nodes;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.OpenHome;

/// <summary>Game Boy to DS Pokémon in OpenHome's format, next to what OpenHome itself made of the same ones.</summary>
static class OpenHomeOldTest
{
    public static byte[]? Section(byte[] f, ushort tag)
    {
        for (var i = 0; i < BitConverter.ToUInt16(f, 6); i++)
            if (BitConverter.ToUInt16(f, 8 + i * 6) == tag) return f.AsSpan(BitConverter.ToUInt16(f, 10 + i * 6), BitConverter.ToUInt16(f, 12 + i * 6)).ToArray();
        return null;
    }

    /// <summary>OH_REAL = OpenHome's mons_v2 folder (only read): every Game Boy Pokémon there is made again from the original inside it.</summary>
    public static void Real(Action<bool, string> check)
    {
        var (n, same) = (0, 0);
        var diffs = new Dictionary<string, List<string>>();
        foreach (var f in Directory.GetFiles(Environment.GetEnvironmentVariable("OH_REAL")!, "*.ohpkm"))
        {
            var theirs = File.ReadAllBytes(f);
            var o = Section(theirs, 13);
            if (o == null || o[0] is not (1 or 2 or 5)) continue;
            n++;
            var one = o[0] == 1;
            var list = new byte[] { 1, one ? o[2] : o[2], 0xFF }.Concat(o.Skip(2).Take(one ? 66 : 70)).ToArray();
            PKM pk = o[0] == 5 ? new PK5(o[2..]) : one ? PokeList1.ReadFromSingle(list) : PokeList2.ReadFromSingle(list);
            var mine = OpenHomeFile.Create(pk, new DateOnly(2026, 10, 27), one ? GameVersion.RD : GameVersion.C);
            var id = OpenHomeFile.IdOf(pk);
            void Diff(string what, string detail) { if (!diffs.TryGetValue(what, out var l)) diffs[what] = l = new(); l.Add($"{pk.Species} {pk.Nickname}: {detail}"); }
            var before = diffs.Values.Sum(l => l.Count);
            if (id != Path.GetFileNameWithoutExtension(f)) Diff("name", $"{id} / {Path.GetFileNameWithoutExtension(f)}");
            if (OpenHomeFile.GameBoyKey(pk) != OpenHomeFile.GameBoyKey(theirs)) Diff("key", $"{OpenHomeFile.GameBoyKey(pk)} / {OpenHomeFile.GameBoyKey(theirs)}");
            foreach (var t in new ushort[] { 0, 1, 2, 13, 16 }.Where(t => Section(theirs, t) != null && Section(mine, t) != null))
            {
                var (a, b) = (Section(mine, t)!, Section(theirs, t)!);
                if (a.Length != b.Length) { Diff($"section {t} length", $"{a.Length} / {b.Length}"); continue; }
                for (var i = 0; i < a.Length; i++)
                    if (a[i] != b[i] && !(t == 0 && i is 24 or 242 or >= 223 and < 231 or >= 125 and < 128)) Diff($"section {t} byte {i}", $"{a[i]} / {b[i]}");
            }
            if (diffs.Values.Sum(l => l.Count) == before) same++;
        }
        foreach (var (what, l) in diffs) Console.WriteLine($"   {what}: {l.Count}x, {string.Join("; ", l.Take(4))}");
        check(n > 0 && same == n, $"{same} of {n} of the Pokémon OpenHome converted itself come out byte for byte the same (without the game, language and dates)");
    }

    /// <summary>OH_SRC = OpenHome's own tables (gen1.rs, gen2.rs, gen3.rs, meta.rs): every held item, and every species' abilities.</summary>
    public static void Tables(Action<bool, string> check)
    {
        var src = Environment.GetEnvironmentVariable("OH_SRC")!;
        var day = new DateOnly(2026, 1, 1);
        int U16(byte[] b, int at) => BitConverter.ToUInt16(b, at);
        for (var gen = 1; gen <= 3; gen++)
        {
            var theirs = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(src, $"gen{gen}.rs")), @"\bid: (\d+),\s+modern_id: (?:Some\((\d+)\)|None)")
                .ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0);
            var (bad, tried) = (new List<string>(), 0);
            for (var i = 1; i < (gen == 3 ? 377 : 256); i++)
            {
                PKM pk = gen switch { 1 => new PK1 { Species = 25, CatchRate = (byte)i }, 2 => new PK2 { Species = 25, HeldItem = i }, _ => new PK3 { Species = 25, HeldItem = i, PID = 77 } };
                if (gen > 1 && !ItemRestrictions.IsHeldItemAllowed(pk)) continue;   // key items and empty numbers
                tried++;
                var mine = U16(Section(OpenHomeFile.Create(pk, day), 0)!, 36);
                if (mine != theirs.GetValueOrDefault(i)) bad.Add($"{i}: {mine}/{theirs.GetValueOrDefault(i)}");
            }
            check(tried > 100 && bad.Count == 0, $"Gen {gen}: every held item is OpenHome's ({tried}): {string.Join(", ", bad)}");
        }
        var species = 0;
        var wrong = new List<string>();
        var seen = 0;
        foreach (var part in File.ReadAllText(Path.Combine(src, "meta.rs")).Split("level_up_type: LevelUpType::").Skip(1))
        {
            species++;
            if (species > 386) break;
            var m = System.Text.RegularExpressions.Regex.Match(part, @"form_index: 0,.*?abilities: \(unsafe \{ AbilityIndexBounded::new_unchecked\((\d+)\) \}, unsafe \{\s*AbilityIndexBounded::new_unchecked\((\d+)\).*?hidden_ability: (?:Some\(unsafe \{ AbilityIndexBounded::new_unchecked\((\d+)\)|None)", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (!m.Success) { wrong.Add($"{species}: not read"); continue; }
            seen++;
            int a1 = int.Parse(m.Groups[1].Value), a2 = int.Parse(m.Groups[2].Value), h = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            foreach (var two in new[] { false, true })
            {
                var pk = new PK3 { Species = (ushort)species, PID = 78, AbilityBit = two };
                var want = two ? a2 : a1; if (want > 76) want = a1;
                var got = U16(Section(OpenHomeFile.Create(pk, day), 0)!, 20);
                if (got != want) wrong.Add($"{species} slot {(two ? 2 : 1)}: {got}/{want}");
            }
            if (species > 251) continue;
            var gb = U16(Section(OpenHomeFile.Create(new PK2 { Species = (ushort)species }, day), 0)!, 20);
            if (gb != (h == 0 ? a1 : h)) wrong.Add($"{species} hidden: {gb}/{h} ({a1})");
        }
        check(seen == 386 && wrong.Count == 0, $"every species' abilities are OpenHome's: {string.Join(", ", wrong)}");
    }

    private static string _banks = "", _mons = "";
    private static List<string> InBank(string name) => JsonNode.Parse(File.ReadAllText(_banks))!["banks"]!.AsArray().Where(b => (string?)b!["name"] == name)
        .SelectMany(b => b!["boxes"]!.AsArray()).SelectMany(b => b!["identifiers"]!.AsObject()).Select(i => (string)i.Value!).ToList();
    private static byte[] Mon(string id) => File.ReadAllBytes(Path.Combine(_mons, id + ".ohpkm"));
    private static string Save(Game g, PKM pk, string sub = "") =>
        GameFolders.SavePokemon(pk, Directory.CreateDirectory(Path.Combine(GameFolders.Sub(g, GameFolders.Inspected), sub)).FullName);
    private static int Xor(uint pid, int tid, int sid) => (int)(pid >> 16) ^ (int)(pid & 0xFFFF) ^ tid ^ sid;

    /// <summary>Every game ShinyForge has, each with Pokémon PKHeX makes for that game; then Game Boy Pokémon that level up, evolve and leave.</summary>
    public static void Run(Action<bool, string> check, string work)
    {
        var games = Path.Combine(Path.GetFullPath(work), "OpenHome all games");
        if (Directory.Exists(games)) Directory.Delete(games, true);
        foreach (var d in new[] { OpenHomeBanks.TestDataDir!, OpenHomeBanks.TestStateDir! })
        {
            check(Path.GetFullPath(d).StartsWith(Path.GetFullPath(work), StringComparison.OrdinalIgnoreCase), "OpenHome test folders are in the work folder");
            if (Directory.Exists(d)) Directory.Delete(d, true);
        }
        AppSettings.Current.GamesRoot = games;
        AppSettings.Current.OpenHomeFill = true;
        OpenHomeBanks.IsOpen = () => false;
        _banks = Path.Combine(OpenHomeBanks.TestDataDir!, "storage", "banks.json");
        _mons = Directory.CreateDirectory(Path.Combine(OpenHomeBanks.TestDataDir!, "storage", "mons_v2")).FullName;
        JsonObject Bank(string name, int i) => new() { ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["index"] = i, ["current_box"] = 0, ["boxes"] = new JsonArray(new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["name"] = null, ["index"] = 0, ["identifiers"] = new JsonObject() }) };
        File.WriteAllText(_banks, new JsonObject { ["banks"] = new JsonArray(Bank("Pokemon Red", 0), Bank("Pokemon LeafGreen", 1)), ["current_bank"] = 0 }.ToJsonString());

        foreach (var g in GameCatalog.All)
        {
            var sav = BlankSaveFile.Get(g.Versions[0], "Tester");
            var made = new List<PKM>();
            foreach (var species in Enumerable.Range(1, sav.MaxSpeciesID).Where(s => sav.Personal.IsSpeciesInGame((ushort)s)).Where((_, i) => i % 9 == g.Mascot % 9))
            {
                var blank = sav.BlankPKM; blank.Species = (ushort)species;
                try
                {
                    var e = EncounterMovesetGenerator.GenerateEncounters(blank, sav, ReadOnlyMemory<ushort>.Empty, g.Versions[0]).FirstOrDefault();
                    if (e?.ConvertToPKM(sav) is { Species: > 0 } pk && pk.GetType() == blank.GetType()) made.Add(pk);
                }
                catch (Exception x) when (x is ArgumentException or InvalidOperationException) { }
                if (made.Count == 30) break;
            }
            foreach (var pk in made) Save(g, pk);
            var distinct = made.DistinctBy(p => OpenHomeFile.GameBoyKey(p) ?? OpenHomeFile.IdOf(p)).Count();
            var leaf = g.Id.StartsWith("sw_frlg") ? InBank(g.Id == "sw_frlg_lg" ? "Pokemon LeafGreen" : "Pokemon FireRed").Count : 0;
            var said = OpenHomeTest.Fill(g);
            var bank = said.Split('"').ElementAtOrDefault(1) ?? "";
            var ids = InBank(bank);
            var good = ids.Count(id =>
            {
                var m = Section(Mon(id), 0)!;
                return id[^8..] == BitConverter.ToUInt32(m, 0).ToString("x8") && BitConverter.ToUInt32(m, 256) == BitConverter.ToUInt32(m, 0) && BitConverter.ToUInt16(m, 250) == int.Parse(id[..4]) && m[126] is > 0 and < 13 && m[127] > 0;
            });
            check(made.Count > 5 && said.Contains($"{distinct} added") && ids.Count - leaf == distinct && good == ids.Count && !said.Contains("couldn't"), $"{g.Title}: {said}");
            foreach (var pk in made)
            {
                var id = OpenHomeFile.GameBoyKey(pk) is { } k ? ids.First(i => OpenHomeFile.GameBoyKey(Mon(i)) == k) : OpenHomeFile.IdOf(pk);
                var m = Section(Mon(id), 0)!;
                var shiny = Xor(BitConverter.ToUInt32(m, 0), pk.TID16, pk.SID16) < 16;
                if (BitConverter.ToUInt16(m, 8) != pk.Species || shiny != pk.IsShiny || m[34] != pk.Gender || (pk.Format is 3 or 4 or 5 && m[32] != (byte)pk.Nature)
                    || !Section(Mon(id), 13)!.AsSpan(2, pk is GBPKM ? 40 : 80).SequenceEqual(pk.Data[..(pk is GBPKM ? 40 : 80)]) && distinct == made.Count)
                    check(false, $"{g.Title}: {pk.Species} {pk.Nickname} shiny {shiny}/{pk.IsShiny}, gender {m[34]}/{pk.Gender}, nature {m[32]}/{pk.Nature}");
            }
            check(OpenHomeTest.Fill(g).Contains(" 0 added, 0 updated"), $"{g.Title}: again, nothing changes");
        }
        var names = JsonNode.Parse(File.ReadAllText(_banks))!["banks"]!.AsArray().Select(b => (string)b!["name"]!).ToList();
        check(names.Count(n => n.Contains("LeafGreen")) == 1 && names.Contains("Pokemon FireRed"), "FireRed / LeafGreen on the Switch use the bank that's there: " + string.Join(", ", names));

        // a Game Boy Pokémon levels up and evolves (its made-up number would be another one), then is released
        var red = GameCatalog.Get("gb_red");
        var mon = new PK1 { Species = 4, TID16 = 4711, DV16 = 0x2AAA, EXP = 1000, OriginalTrainerName = "ASH", Move1 = 10, Move1_PP = 35, CatchRate = 45 };
        mon.Nickname = "CHARMANDER"; mon.EV_HP = 1234;
        Save(red, mon);
        OpenHomeTest.Fill(red);
        string Find() => InBank("Pokemon Red").FirstOrDefault(i => OpenHomeFile.GameBoyKey(Mon(i)) == OpenHomeFile.GameBoyKey(mon)) ?? "";
        var first = Find();
        var main = Section(Mon(first), 0)!;
        check(mon.IsShiny && Xor(BitConverter.ToUInt32(main, 0), 4711, 0) < 8 && main[24] == (byte)GameVersion.RD && main[242] == 2 && Encoding.Unicode.GetString(main, 96, 20) == "Charmander" && main[151] >> 7 == 0, "a shiny Game Boy Pokémon is shiny in OpenHome, with its game and name");
        foreach (var f in GameFolders.SameIn(GameFolders.Sub(red, GameFolders.Inspected), mon)) File.Delete(f);
        var was = Mon(first);
        mon.Species = 5; mon.Nickname = "CHARMELEON"; mon.EXP = 5003; mon.Move1 = 52; mon.Move1_PP = 25;
        Save(red, mon);
        var fresh = OpenHomeFile.IdOf(mon);
        var up = OpenHomeTest.Fill(red);
        main = Section(Mon(first), 0)!;
        check(fresh != first && up.Contains("0 added, 1 updated") && Find() == first && BitConverter.ToUInt16(main, 8) == 5 && BitConverter.ToUInt32(main, 16) == 5003 && main.AsSpan(0, 4).SequenceEqual(Section(was, 0).AsSpan(0, 4)) && main[32] == Section(was, 0)![32] && main.AsSpan(125, 3).SequenceEqual(Section(was, 0).AsSpan(125, 3)), "it evolved: updated in its place, the same number and nature - " + up);
        check(Section(Mon(first), 16)!.AsSpan().SequenceEqual(new byte[] { 2, 0, 10, 0, 52, 0 }), "the moves it knew before are remembered");
        var doc = JsonNode.Parse(File.ReadAllText(_banks))!;
        foreach (var slots in doc["banks"]!.AsArray().SelectMany(b => b!["boxes"]!.AsArray()).Select(b => b!["identifiers"]!.AsObject()))
            foreach (var k in slots.Where(s => (string?)s.Value == first).Select(s => s.Key).ToList()) slots.Remove(k);
        File.WriteAllText(_banks, doc.ToJsonString());
        File.Delete(Path.Combine(_mons, first + ".ohpkm"));
        foreach (var f in GameFolders.SameIn(GameFolders.Sub(red, GameFolders.Inspected), mon)) File.Delete(f);
        mon.EXP = 6001; Save(red, mon);
        up = OpenHomeTest.Fill(red);
        check(up.Contains("0 added") && up.Contains("1 left out") && Find() == "", "released in OpenHome: not put back, also after another level - " + up);

        // the user's own, put there by OpenHome (without a game), isn't added again or changed
        var own = new PK1 { Species = 25, TID16 = 99, DV16 = 0x1234, EXP = 200, OriginalTrainerName = "GARY", Nickname = "PIKACHU" };
        var ownFile = OpenHomeFile.Create(own, new DateOnly(2024, 5, 6)); ownFile[BitConverter.ToUInt16(ownFile, 10) + 24] = 0;
        var ownId = OpenHomeFile.IdOf(own);
        File.WriteAllBytes(Path.Combine(_mons, ownId + ".ohpkm"), ownFile);
        own.EXP = 9000; Save(red, own);
        up = OpenHomeTest.Fill(red);
        check(up.Contains("0 added, 0 updated") && Mon(ownId).AsSpan().SequenceEqual(ownFile), "the user's own Game Boy Pokémon is recognised and left alone: " + up);

        // the same event Pokémon in two games: one OpenHome name, two Pokémon
        PK9 Ruin(uint ec, uint exp) { var p = new PK9 { Species = 1003, PID = 0x9EB32802, EncryptionConstant = ec, TID16 = 7, SID16 = 9, EXP = exp, OriginalTrainerName = "Paldea", Language = 2, Version = GameVersion.VL, MetDate = new DateOnly(2025, 5, 1) }; p.RefreshChecksum(); return p; }
        var (vl, sl) = (GameCatalog.Get("sw_violet"), GameCatalog.Get("sw_scarlet"));
        var (violets, scarlets) = (Ruin(111, 500000), Ruin(222, 600000));
        var ruinId = OpenHomeFile.IdOf(violets);
        Save(vl, violets); OpenHomeTest.Fill(vl);
        var ruin = Mon(ruinId);
        Save(scarlets.PID == violets.PID ? sl : vl, scarlets);
        up = OpenHomeTest.Fill(sl);
        check(OpenHomeFile.IdOf(scarlets) == ruinId && up.Contains("0 added, 0 updated") && up.Contains("1 not added (Ting-Lu") && Mon(ruinId).AsSpan().SequenceEqual(ruin), "the other game's one of the same event isn't overwritten: " + up);
        check(OpenHomeTest.Rescan(sl).Contains("1 not added (Ting-Lu") && Mon(ruinId).AsSpan().SequenceEqual(ruin), "nor by a rescan");
        foreach (var f in GameFolders.SameIn(GameFolders.Sub(vl, GameFolders.Inspected), violets)) File.Delete(f);
        violets.EXP = 700000; violets.RefreshChecksum(); Save(vl, violets);
        up = OpenHomeTest.Fill(vl);
        check(up.Contains("1 updated") && BitConverter.ToUInt32(Section(Mon(ruinId), 0)!, 16) == 700000, "it's still updated when it levels up itself: " + up);
        var (one, two) = (Ruin(333, 5000), Ruin(444, 6000)); one.PID = two.PID = 0x12345678; one.RefreshChecksum(); two.RefreshChecksum();
        Save(sl, one); Save(sl, two, "Event");
        up = OpenHomeTest.Fill(sl);
        check(up.Contains("1 added") && up.Contains("2 not added") && InBank("Pokemon Scarlet").Count(i => i == OpenHomeFile.IdOf(one)) == 1, "two in one game: one is added, once: " + up);
        check(OpenHomeTest.Fill(sl) is var twice && twice.Contains("0 added, 0 updated") && twice.Contains("2 not added"), "and again: " + twice);

        // Generation 3: would be shiny in later games, so its number is turned as Poké Transporter does it
        var almost = new PK3 { Species = 252, PID = 0x0000000A, TID16 = 1, SID16 = 1, Language = 2, OriginalTrainerName = "MAY", Nickname = "TREECKO", Version = GameVersion.R, EXP = 500 };
        almost.RefreshChecksum();
        main = Section(OpenHomeFile.Create(almost, new DateOnly(2024, 5, 6)), 0)!;
        check(BitConverter.ToUInt32(main, 0) == 0x8000000A && (main[22] & 0x80) != 0 && BitConverter.ToUInt32(main, 4) == 10 && OpenHomeFile.IdOf(almost) == "0252-00010001-8000000a", "one that isn't shiny doesn't become it");
        var ribbons = new PK3 { Species = 252, PID = 5, RibbonCountG3Cool = 2, RibbonCountG3Tough = 4, RibbonEffort = true, RibbonWinning = true, RibbonChampionG3 = true };
        main = Section(OpenHomeFile.Create(ribbons, new DateOnly(2024, 5, 6)), 0)!;
        check(main.AsSpan(54, 6).SequenceEqual(new byte[] { 1, 3, 0, 15, 0, 0 }) && main[60] == 0x82, "Generation 3 ribbons: " + Convert.ToHexString(main.AsSpan(54, 22)));
        var four = new PK4 { Species = 387, PID = 5, RibbonChampionSinnoh = true, RibbonAbility = true, RibbonG4Cool = true, RibbonG3Beauty = true, RibbonClassic = true, RibbonWorld = true };
        main = Section(OpenHomeFile.Create(four, new DateOnly(2024, 5, 6)), 0)!;
        check(main.AsSpan(54, 6).SequenceEqual(new byte[] { 4, 16, 0, 16, 0, 0 }) && main.AsSpan(60, 4).SequenceEqual(new byte[] { 4, 0, 0, 6 }) && main[52] == 2 && main[53] == 1, "Generation 4 ribbons: " + Convert.ToHexString(main.AsSpan(52, 24)));
        check(OpenHomeTest.Rescan(GameCatalog.All.ToArray()) is var all && !all.Contains("couldn't") && all.Contains($"{GameCatalog.All.Length} games done"), "rescan and sort, all games");
    }
}

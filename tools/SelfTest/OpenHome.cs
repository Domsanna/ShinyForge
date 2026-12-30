using System.Buffers.Binary;
using System.Text.Json.Nodes;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.OpenHome;

/// <summary>
/// Filling OpenHome's banks, offline: a made-up OpenHome folder in the work folder with the user's own banks and Pokémon.
/// Program.cs points OpenHomeBanks at the work folder for every test, so none can reach a real OpenHome.
/// </summary>
static class OpenHomeTest
{
    private static readonly Random Rnd = new(5);
    private static string _dir = "", _banks = "", _mons = "";
    private static bool _open;

    private static T Make<T>(T pk, ushort species, uint exp = 1000) where T : PKM
    {
        pk.Species = species; pk.PID = (uint)Rnd.Next(1, int.MaxValue); pk.EncryptionConstant = (uint)Rnd.Next(1, int.MaxValue);
        pk.TID16 = 12345; pk.SID16 = 54321; pk.OriginalTrainerName = "TEST"; pk.Nickname = "Testmon"; pk.IsNicknamed = true; pk.Language = 2;
        pk.Move1 = 33; pk.Move1_PP = 20; pk.Move1_PPUps = 1; pk.IV_HP = 31; pk.IV_SPE = 7; pk.EV_SPA = 100; pk.EXP = exp; pk.Ball = 4; pk.AbilityNumber = 2;
        pk.MetDate = new DateOnly(2025, 3, 4); pk.MetLevel = 5; pk.MetLocation = 12; pk.HandlingTrainerName = "OTHER"; pk.CurrentHandler = 1;
        pk.RefreshChecksum();
        return pk;
    }

    private static string Save(Game g, PKM pk, string sub = "")
    {
        var dir = Directory.CreateDirectory(Path.Combine(GameFolders.Sub(g, GameFolders.Inspected), sub)).FullName;
        var file = Path.Combine(dir, $"{pk.PID:X8}.{pk.Extension}");
        File.WriteAllBytes(file, pk.Data.ToArray());
        return file;
    }

    private static JsonObject Bank(string name, int index, int boxes = 30) => new()
    {
        ["id"] = Guid.NewGuid().ToString(), ["name"] = name, ["index"] = index, ["current_box"] = 0,
        ["boxes"] = new JsonArray(Enumerable.Range(0, boxes).Select(i => (JsonNode)new JsonObject
            { ["id"] = Guid.NewGuid().ToString(), ["name"] = null, ["index"] = i, ["identifiers"] = new JsonObject() }).ToArray()),
    };

    private static List<string> InBank(string name) => JsonNode.Parse(File.ReadAllText(_banks))!["banks"]!.AsArray().Where(b => (string?)b!["name"] == name)
        .SelectMany(b => b!["boxes"]!.AsArray()).SelectMany(b => b!["identifiers"]!.AsObject()).Select(i => (string)i.Value!).ToList();

    private static void Edit(Action<JsonArray> change)
    {
        var doc = JsonNode.Parse(File.ReadAllText(_banks))!;
        change(doc["banks"]!.AsArray());
        File.WriteAllText(_banks, doc.ToJsonString());
    }

    private static void Release(string id, bool file = true)
    {
        Edit(banks =>
        {
            foreach (var slots in banks.SelectMany(b => b!["boxes"]!.AsArray()).Select(b => b!["identifiers"]!.AsObject()))
                foreach (var k in slots.Where(s => (string?)s.Value == id).Select(s => s.Key).ToList()) slots.Remove(k);
        });
        if (file) File.Delete(MonFile(id));
    }

    private static string MonFile(string id) => Path.Combine(_mons, id + ".ohpkm");
    private static byte[] Section(byte[] f, ushort tag)
    {
        for (var i = 0; i < BitConverter.ToUInt16(f, 6); i++)
            if (BitConverter.ToUInt16(f, 8 + i * 6) == tag) return f.AsSpan(BitConverter.ToUInt16(f, 10 + i * 6), BitConverter.ToUInt16(f, 12 + i * 6)).ToArray();
        return [];
    }
    /// <summary>What OpenHome does when the user writes a note or puts the Pokémon in a save: one more section.</summary>
    private static byte[] With(byte[] f, ushort tag, byte[] data)
    {
        var n = BitConverter.ToUInt16(f, 6);
        var r = new List<byte>(f.AsSpan(0, 6).ToArray());
        r.AddRange(BitConverter.GetBytes((ushort)(n + 1)));
        for (var i = 0; i < n; i++)
        {
            r.AddRange(f.AsSpan(8 + i * 6, 2).ToArray());
            r.AddRange(BitConverter.GetBytes((ushort)(BitConverter.ToUInt16(f, 10 + i * 6) + 6)));
            r.AddRange(f.AsSpan(12 + i * 6, 2).ToArray());
        }
        r.AddRange(BitConverter.GetBytes(tag)); r.AddRange(BitConverter.GetBytes((ushort)(f.Length + 6))); r.AddRange(BitConverter.GetBytes((ushort)data.Length));
        r.AddRange(f.AsSpan(8 + n * 6).ToArray());
        r.AddRange(data);
        return r.ToArray();
    }

    private static string Rescan(params Game[] games)
    {
        var said = new List<string>();
        OpenHomeBanks.RescanAsync(games, said.Add).GetAwaiter().GetResult();
        return string.Join(" | ", said);
    }

    private static List<(int Box, int Slot, string Id)> Slots(string bank) => JsonNode.Parse(File.ReadAllText(_banks))!["banks"]!.AsArray().Where(b => (string?)b!["name"] == bank)
        .SelectMany(b => b!["boxes"]!.AsArray()).SelectMany(b => b!["identifiers"]!.AsObject().Select(i => ((int)b["index"]!, int.Parse(i.Key), (string)i.Value!))).Order().ToList();
    private static (int Species, int Form) Dex(string id) => OpenHomeFile.DexOf(File.ReadAllBytes(MonFile(id)))!.Value;
    /// <summary>In National Dex order, and from the first slot on without gaps.</summary>
    private static bool Sorted(List<(int Box, int Slot, string Id)> slots) =>
        slots.Select(s => Dex(s.Id)).SequenceEqual(slots.Select(s => Dex(s.Id)).Order()) && slots.Select((s, i) => s.Box * 120 + s.Slot == i).All(x => x);

    /// <summary>Rescan and sort: files the user put in the folders, and the banks in National Dex order.</summary>
    private static void Rescans(Action<bool, string> check, Game shield, Game bd, Game violet)
    {
        var red = Slots("Pokemon Red");
        var before = Slots("Pokemon Shield");
        var kept = before.ToDictionary(m => m.Id, m => File.ReadAllBytes(MonFile(m.Id)));
        // put there by hand: a new folder of the user's own, forms, an older game's Pokémon and a broken file
        var hand = new PKM[] { Make(new PK8(), 1), Make(new PK8(), 865), Make(new PK8(), 52), Make(new PK8(), 52), Make(new PK8(), 52) };
        hand[2].Form = 2; hand[4].Form = 1;
        foreach (var pk in hand) { pk.RefreshChecksum(); Save(shield, pk, "My own folder"); }
        Save(shield, Make(new PK5(), 495), "My own folder");
        File.WriteAllBytes(Path.Combine(GameFolders.Sub(shield, GameFolders.Inspected), "broken.pk8"), new byte[7]);
        // the user's own in that bank, with a gap; and one OpenHome has no file for
        var theirs = Make(new PK8(), 10);
        var theirFile = OpenHomeFile.Create(theirs, new DateOnly(2024, 1, 1));
        File.WriteAllBytes(MonFile(OpenHomeFile.IdOf(theirs)), theirFile);
        Edit(banks => { var b = banks.First(b => (string?)b!["name"] == "Pokemon Shield")!["boxes"]!; b[2]!["identifiers"]!["50"] = OpenHomeFile.IdOf(theirs); });
        var backups = Directory.GetDirectories(OpenHomeBanks.BackupsDir).Length;
        var said = Rescan(shield);
        var now = Slots("Pokemon Shield");
        check(said.Contains("5 added") && said.Contains("1 skipped (from a game before X and Y)") && said.Contains("1 files couldn't be read") && said.Contains("1 left out") && said.Contains("sorted by National Dex"), "rescan: " + said);
        check(now.Count == before.Count + 6 && Sorted(now) && hand.All(p => now.Any(m => m.Id == OpenHomeFile.IdOf(p))), "files put in the folder by hand are added, and the bank is in National Dex order: " + string.Join(" ", now.Select(m => Dex(m.Id)).Select(d => d.Form > 0 ? $"{d.Species}-{d.Form}" : $"{d.Species}")));
        check(before.All(m => now.Any(n => n.Id == m.Id) && File.ReadAllBytes(MonFile(m.Id)).AsSpan().SequenceEqual(kept[m.Id])) && File.ReadAllBytes(MonFile(OpenHomeFile.IdOf(theirs))).AsSpan().SequenceEqual(theirFile), "sorting loses none and changes no Pokémon's file");
        check(Slots("Pokemon Red").SequenceEqual(red), "another bank isn't sorted");
        check(Directory.GetDirectories(OpenHomeBanks.BackupsDir).Length == backups + 1, "a backup was made first");
        var same = File.ReadAllBytes(_banks);
        said = Rescan(shield);
        check(said.Contains("0 added, 0 updated") && said.Contains("already in National Dex order") && File.ReadAllBytes(_banks).AsSpan().SequenceEqual(same) && Directory.GetDirectories(OpenHomeBanks.BackupsDir).Length == backups + 1, "again: nothing changes - " + said);

        // the fill after a scan works as before: the next free slot, nothing else moves
        var scanned = Make(new PK8(), 4);
        Save(shield, scanned);
        said = Fill(shield);
        var after = Slots("Pokemon Shield");
        check(said.Contains("1 added") && !said.Contains("National") && !said.Contains("skipped") && after.SkipLast(1).SequenceEqual(now) && after[^1].Id == OpenHomeFile.IdOf(scanned), "a normal scan only fills the next free slot: " + said);

        // a box with a name stays as it is, a missing file goes last
        Edit(banks =>
        {
            var b = banks.First(b => (string?)b!["name"] == "Pokemon Shield")!["boxes"]!;
            b[0]!["name"] = "Favourites";
            b[1]!["identifiers"]!["3"] = "0001-00000000-0badf00d"; b[1]!["identifiers"]!["9"] = OpenHomeFile.IdOf(theirs);
            b[0]!["identifiers"]!.AsObject().Where(i => (string?)i.Value == OpenHomeFile.IdOf(theirs)).Select(i => i.Key).ToList().ForEach(k => b[0]!["identifiers"]!.AsObject().Remove(k));
        });
        var named = Slots("Pokemon Shield").Where(m => m.Box == 0).ToList();
        Save(shield, Make(new PK8(), 7));
        said = Rescan(shield);
        now = Slots("Pokemon Shield");
        var rest = now.Where(m => m.Box > 0).ToList();
        check(now.Where(m => m.Box == 0).SequenceEqual(named) && rest.Select(m => (m.Box, m.Slot)).SequenceEqual([(1, 0), (1, 1), (1, 2)]) && Dex(rest[0].Id).Species == 7 && Dex(rest[1].Id).Species == 10 && rest[2].Id.EndsWith("0badf00d"),
            "a box with a name isn't touched, and one without a file goes last: " + said);
        Release("0001-00000000-0badf00d", file: false);
        Edit(banks => banks.First(b => (string?)b!["name"] == "Pokemon Shield")!["boxes"]![0]!["name"] = null);

        // an evolved one moves to its new number in the same go
        var evolves = hand[0];
        File.Delete(GameFolders.PokemonFiles(Path.Combine(GameFolders.Sub(shield, GameFolders.Inspected), "My own folder")).First(f => f.Pk.PID == evolves.PID).File);
        evolves.Species = 3; evolves.EXP += 5000; evolves.RefreshChecksum(); Save(shield, evolves, "My own folder");
        said = Rescan(shield);
        now = Slots("Pokemon Shield");
        check(said.Contains("1 updated") && Sorted(now) && Dex(now[0].Id).Species == 3, "one that evolved goes by its new number: " + said);

        // all games, with OpenHome open: they wait, also when a scan comes in between or the automatic filling is turned off
        Save(violet, Make(new PK9(), 25)); Save(bd, Make(new PB8(), 1));
        _open = true;
        same = File.ReadAllBytes(_banks);
        said = Rescan(GameCatalog.All.ToArray());
        Fill(violet);
        OpenHomeBanks.StopWaiting();
        check(said.Contains("filled and sorted as soon as you close it") && OpenHomeBanks.IsWaiting(violet) && OpenHomeBanks.IsWaiting(bd) && File.ReadAllBytes(_banks).AsSpan().SequenceEqual(same), "OpenHome open: the rescan waits");
        _open = false;
        for (var i = 0; i < 150 && GameCatalog.All.Any(OpenHomeBanks.IsWaiting); i++) Thread.Sleep(100);
        check(!GameCatalog.All.Any(OpenHomeBanks.IsWaiting) && Sorted(Slots("Pokemon Violet")) && Slots("Pokemon Violet").Count == 2 && Sorted(Slots("Pokemon Brillant Diamond")) && Dex(Slots("Pokemon Brillant Diamond")[0].Id).Species == 1, "filled and sorted by itself once it's closed");
        Save(violet, Make(new PK9(), 1));
        said = Fill(violet);
        check(Dex(Slots("Pokemon Violet")[^1].Id).Species == 1 && !said.Contains("sorted"), "and only that once: the next scan doesn't sort");
        said = Rescan(GameCatalog.All.ToArray());
        check(new[] { "Pokemon Shield", "Pokemon Brillant Diamond", "Ultra Moon", "Pokemon Violet" }.All(b => Sorted(Slots(b))) && said.Contains("games done") && Slots("Pokemon Red").SequenceEqual(red), "all games at once: " + said);
        // the Collection tab reads the list and the banks while they're being saved: Windows refuses to replace a file that's open
        var stop = false;
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() => { while (!Volatile.Read(ref stop)) { OpenHomeBanks.IsWaiting(shield); OpenHomeBanks.StatusLine(shield); } })).ToArray();
        var failed = new List<string>();
        for (var i = 0; i < 25; i++)
        {
            Save(shield, Make(new PK8(), (ushort)(200 - i)));
            if (Rescan(shield) is var r && !r.Contains("1 added")) failed.Add(r);
        }
        Volatile.Write(ref stop, true);
        Task.WaitAll(readers);
        check(failed.Count == 0 && Sorted(Slots("Pokemon Shield")), $"works while the page is reading ({failed.Count} of 25 failed): {failed.FirstOrDefault()}");
        check(!Directory.Exists(Path.Combine(GameFolders.For(GameCatalog.Get("sw_za")), GameFolders.Inspected)), "no folders are made for games without one");
        for (var i = 0; i < 25; i++) Directory.CreateDirectory(Path.Combine(OpenHomeBanks.BackupsDir, $"20200101-0000{i:00}-000 sw_shield"));
        Save(violet, Make(new PK9(), 2)); Fill(violet);
        check(Directory.GetDirectories(OpenHomeBanks.BackupsDir).Select(d => Path.GetFileName(d).Split(' ')[0]).Distinct().Count() == 20, "the last 20 times are kept");
        foreach (var d in Directory.GetDirectories(OpenHomeBanks.BackupsDir, "20200101-*")) Directory.Delete(d, true);
    }

    private static string Fill(Game g)
    {
        var said = new List<string>();
        OpenHomeBanks.FillAsync(g, said.Add).GetAwaiter().GetResult();
        return string.Join(" | ", said);
    }

    /// <summary>
    /// Fills a COPY of a real OpenHome folder (work\\OpenHome) from a games folder (OH_GAMES, only read), twice; OH_SAMPLES = a folder
    /// of Pokémon files to convert next to each other (name.mine) for a comparison with what OpenHome made of them.
    /// </summary>
    public static void Copy(Action<bool, string> check)
    {
        if (Environment.GetEnvironmentVariable("OH_SAMPLES") is { Length: > 0 } samples)
            foreach (var (file, pk) in GameFolders.PokemonFiles(samples)) File.WriteAllBytes(file + ".mine", OpenHomeFile.Create(pk, new DateOnly(2020, 1, 1)));
        AppSettings.Current.GamesRoot = Environment.GetEnvironmentVariable("OH_GAMES")!;
        AppSettings.Current.OpenHomeFill = true;
        OpenHomeBanks.IsOpen = () => false;
        if (Environment.GetEnvironmentVariable("OH_RESCAN") == "1")
        {
            _dir = OpenHomeBanks.DataDir()!;
            (_banks, _mons) = (Path.Combine(_dir, "storage", "banks.json"), Path.Combine(_dir, "storage", "mons_v2"));
            List<string> Names() => JsonNode.Parse(File.ReadAllText(_banks))!["banks"]!.AsArray().Select(b => (string)b!["name"]!).ToList();
            var was = Names().ToDictionary(n => n, Slots);
            var files = Directory.GetFiles(_mons).ToDictionary(f => f, f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
            var t = System.Diagnostics.Stopwatch.StartNew();
            foreach (var line in Rescan(GameCatalog.All.ToArray()).Split(" | ")) Console.WriteLine("   " + line);
            Console.WriteLine($"   took {t.Elapsed.TotalSeconds:0.0} s; new files: {Directory.GetFiles(_mons).Length - files.Count}, changed files: {files.Count(f => !File.Exists(f.Key) || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f.Key))) != f.Value)}");
            foreach (var n in Names())
            {
                var (old, now) = (was.GetValueOrDefault(n) ?? [], Slots(n));
                check(old.All(m => now.Any(x => x.Id == m.Id)) && now.Select(m => m.Id).Distinct().Count() == now.Count, $"{n}: none lost or doubled ({old.Count} -> {now.Count})");
                if (old.SequenceEqual(now)) continue;
                check(Sorted(now), $"{n} is in National Dex order");
            }
            check(Rescan(GameCatalog.All.ToArray()) is var again && !again.Contains(" moved") && !System.Text.RegularExpressions.Regex.IsMatch(again, "[1-9][0-9]* added"), "a second rescan changes nothing");
            return;
        }
        for (var run = 1; run <= 2; run++)
            foreach (var g in GameCatalog.All.Where(g => Directory.Exists(Path.Combine(GameFolders.For(g), GameFolders.Inspected))))
            {
                var said = Fill(g);
                if (said.Length > 0) check(!said.Contains("couldn't") && (run == 1 || said.Contains(" 0 added, 0 updated") || said.Contains("no inspected")), $"run {run}: {said}");
            }
    }

    public static void Run(Action<bool, string> check, string work)
    {
        var games = Path.Combine(Path.GetFullPath(work), "OpenHome test games");
        if (Directory.Exists(games)) Directory.Delete(games, true);
        AppSettings.Current.GamesRoot = games;
        AppSettings.Current.OpenHomeFill = true;
        foreach (var d in new[] { OpenHomeBanks.TestDataDir!, OpenHomeBanks.TestStateDir! })
        {
            check(Path.GetFullPath(d).StartsWith(Path.GetFullPath(work), StringComparison.OrdinalIgnoreCase), "OpenHome test folders are in the work folder");
            if (Directory.Exists(d)) Directory.Delete(d, true);
        }
        OpenHomeBanks.IsOpen = () => _open;
        var (shield, bd, umoon, violet) = (GameCatalog.Get("sw_shield"), GameCatalog.Get("sw_bd"), GameCatalog.Get("3ds_umoon"), GameCatalog.Get("sw_violet"));

        Save(shield, Make(new PK8(), 25));
        check(Fill(shield) == "" && !Directory.Exists(OpenHomeBanks.TestDataDir), "without OpenHome nothing is said or made");

        // the data folder was moved in OpenHome's settings
        _dir = Path.Combine(OpenHomeBanks.TestDataDir!, "moved");
        (_banks, _mons) = (Path.Combine(_dir, "storage", "banks.json"), Path.Combine(_dir, "storage", "mons_v2"));
        Directory.CreateDirectory(_mons);
        File.WriteAllText(Path.Combine(OpenHomeBanks.TestDataDir!, "startup-config.json"), new JsonObject { ["data_dir_path"] = _dir }.ToJsonString());
        var own = Make(new PK8(), 133, 5000);   // the user's own, also seen in Shield since, further along
        var ownFile = OpenHomeFile.Create(own, new DateOnly(2024, 1, 1));
        File.WriteAllBytes(MonFile(OpenHomeFile.IdOf(own)), ownFile);
        own.EXP = 9000; own.RefreshChecksum(); Save(shield, own);
        var mine = Bank("Pokemon Red", 0);
        mine["boxes"]![0]!["identifiers"]!["7"] = OpenHomeFile.IdOf(own);
        File.WriteAllText(_banks, new JsonObject { ["banks"] = new JsonArray(mine, Bank("Pokemon Shield", 1), Bank("Pokemon Brillant Diamond", 2), Bank("Ultra Moon", 3, 1)), ["current_bank"] = 2, ["unknown"] = "kept" }.ToJsonString());

        Formats(check);

        // first fill
        var shieldMons = Enumerable.Range(0, 5).Select(i => Make(new PK8(), (ushort)(25 + i * 3))).ToList();
        foreach (var (pk, i) in shieldMons.Select((p, i) => (p, i))) Save(shield, pk, i == 0 ? "" : i == 1 ? "Shiny" : "Someone else");
        var twin = shieldMons[1].Clone(); twin.EXP += 500; twin.RefreshChecksum(); Save(shield, twin, "Someone else");   // the same one, seen twice
        var said = Fill(shield);
        var bank = InBank("Pokemon Shield");
        check(said.Contains("6 added") && said.Contains("1 already there") && bank.Count == 6 && shieldMons.All(p => bank.Contains(OpenHomeFile.IdOf(p))), "first fill: " + said);
        check(BinaryPrimitives.ReadUInt32LittleEndian(Section(File.ReadAllBytes(MonFile(OpenHomeFile.IdOf(twin))), 0).AsSpan(16)) == twin.EXP, "a Pokémon saved twice goes in once, the one further along");
        check(File.ReadAllBytes(MonFile(OpenHomeFile.IdOf(own))).AsSpan().SequenceEqual(ownFile) && InBank("Pokemon Red").Count == 1, "the user's own Pokémon isn't changed or moved, also when the game has it further along");
        var root = JsonNode.Parse(File.ReadAllText(_banks))!;
        check((int)root["current_bank"]! == 2 && (string?)root["unknown"] == "kept", "the rest of the bank file is kept");
        check(Directory.GetDirectories(OpenHomeBanks.BackupsDir).Length == 1, "a backup was made first");

        var same = File.ReadAllBytes(_banks);
        said = Fill(shield);
        check(said.Contains("0 added, 0 updated, 7 already there") && File.ReadAllBytes(_banks).AsSpan().SequenceEqual(same) && Directory.GetDirectories(OpenHomeBanks.BackupsDir).Length == 1, "scanning again changes nothing: " + said);

        // levelled up and evolved, after the user made it a favorite and wrote a note
        var up = shieldMons[0];
        var id = OpenHomeFile.IdOf(up);
        var edited = With(File.ReadAllBytes(MonFile(id)), 0xA, "my note"u8.ToArray());
        edited[BitConverter.ToUInt16(edited, 10) + 22] |= 8;
        File.WriteAllBytes(MonFile(id), edited);
        var gone = GameFolders.PokemonFiles(GameFolders.Sub(shield, GameFolders.Inspected)).First(f => f.Pk.PID == up.PID).File;
        File.Delete(gone);
        up.Species = 26; up.EXP += 4000; up.RefreshChecksum(); Save(shield, up);
        said = Fill(shield);
        var now = File.ReadAllBytes(MonFile(id));
        var main = Section(now, 0);
        check(OpenHomeFile.IdOf(up) == id && said.Contains("0 added, 1 updated") && BitConverter.ToUInt16(main, 8) == 26 && BitConverter.ToUInt32(main, 16) == up.EXP, "levelled up and evolved: updated in place - " + said);
        check((main[22] & 8) != 0 && Section(now, 0xA).AsSpan().SequenceEqual("my note"u8), "its favorite mark and note are kept");
        check(File.Exists(Directory.GetFiles(OpenHomeBanks.BackupsDir, id + ".ohpkm", SearchOption.AllDirectories).FirstOrDefault() ?? "-"), "its old file is in the backup");

        // OpenHome put it in another save since: its copy is the newer one
        File.WriteAllBytes(MonFile(id), With(now, 0xB, new byte[31]));
        var kept = File.ReadAllBytes(MonFile(id));
        up.EXP += 100; up.RefreshChecksum(); Save(shield, up);
        said = Fill(shield);
        check(said.Contains("0 updated") && File.ReadAllBytes(MonFile(id)).AsSpan().SequenceEqual(kept), "one that OpenHome has moved between games isn't touched");

        // it left the game (its file here is gone): it stays
        File.Delete(GameFolders.PokemonFiles(GameFolders.Sub(shield, GameFolders.Inspected)).First(f => f.Pk.PID == up.PID).File);
        Fill(shield);
        check(InBank("Pokemon Shield").Contains(id), "a Pokémon that left the game stays in the bank");

        // released in OpenHome
        var released = OpenHomeFile.IdOf(shieldMons[2]);
        Release(released);
        said = Fill(shield);
        check(said.Contains("1 left out") && !InBank("Pokemon Shield").Contains(released) && !File.Exists(MonFile(released)), "one released in OpenHome isn't put back: " + said);

        // OpenHome is open
        _open = true;
        Save(bd, Make(new PB8(), 387));
        same = File.ReadAllBytes(_banks);
        said = Fill(bd);
        check(said.Contains("as soon as you close it") && OpenHomeBanks.IsWaiting(bd) && File.ReadAllBytes(_banks).AsSpan().SequenceEqual(same), "OpenHome open: nothing is written, the game waits");
        Thread.Sleep(6500);
        check(File.ReadAllBytes(_banks).AsSpan().SequenceEqual(same), "still nothing while it's open");
        _open = false;
        for (var i = 0; i < 100 && OpenHomeBanks.IsWaiting(bd); i++) Thread.Sleep(100);
        check(!OpenHomeBanks.IsWaiting(bd) && InBank("Pokemon Brillant Diamond").Count == 1, "filled by itself once OpenHome is closed, in the bank with the misspelled name");

        // OpenHome is opened while ShinyForge writes, and saves the banks it read before
        var late = Make(new PB8(), 390);
        Save(bd, late);
        same = File.ReadAllBytes(_banks);
        var asked = 0;
        OpenHomeBanks.IsOpen = () => asked++ >= 2;
        said = Fill(bd);
        check(InBank("Pokemon Brillant Diamond").Count == 2 && OpenHomeBanks.IsWaiting(bd), "opened during the write: looks again later - " + said);
        File.WriteAllBytes(_banks, same);
        OpenHomeBanks.IsOpen = () => false;
        said = Fill(bd);
        check(InBank("Pokemon Brillant Diamond").Contains(OpenHomeFile.IdOf(late)) && !OpenHomeBanks.IsWaiting(bd), "and puts back what OpenHome overwrote: " + said);
        OpenHomeBanks.IsOpen = () => _open;

        // a full bank, and a game without one
        for (var i = 0; i < 130; i++) Save(umoon, Make(new PK7(), 25));
        said = Fill(umoon);
        check(InBank("Ultra Moon").Count == 130 && InBank("Ultra Moon").Distinct().Count() == 130, "a full bank gets another box: " + said);
        Save(violet, Make(new PK9(), 906));
        said = Fill(violet);
        check(InBank("Pokemon Violet").Count == 1, "a game without a bank gets one: " + said);
        check(Fill(GameCatalog.Get("gb_red")) == "", "older games are left alone");

        Rescans(check, shield, bd, violet);

        // turned off
        var inViolet = InBank("Pokemon Violet").Count;
        AppSettings.Current.OpenHomeFill = false;
        Save(violet, Make(new PK9(), 909));
        check(Fill(violet) == "" && InBank("Pokemon Violet").Count == inViolet, "turned off: nothing is added");
        AppSettings.Current.OpenHomeFill = true;

        // a newer OpenHome that keeps things differently
        same = File.ReadAllBytes(_banks);
        var first = Directory.EnumerateFiles(_mons, "*.ohpkm").First();
        var was = File.ReadAllBytes(first);
        var v3 = was.ToArray(); v3[4] = 3; File.WriteAllBytes(first, v3);
        var count = Directory.GetFiles(_mons).Length;
        said = Fill(violet);
        check(said.Contains("doesn't know yet") && File.ReadAllBytes(_banks).AsSpan().SequenceEqual(same) && Directory.GetFiles(_mons).Length == count, "an unknown Pokémon format: nothing is touched - " + said);
        File.WriteAllBytes(first, was);
        File.WriteAllText(_banks, "{\"banks\":{\"new\":1}}");
        said = Fill(violet);
        check(said.Contains("doesn't know yet") && File.ReadAllText(_banks) == "{\"banks\":{\"new\":1}}", "an unknown bank format: nothing is touched");
        check(!Directory.EnumerateFiles(OpenHomeBanks.TestDataDir!, "*.tmp", SearchOption.AllDirectories).Any(), "no temporary files left behind");
    }

    /// <summary>OH_TABLE = lines of "species family forms" made from OpenHome's own species table: every species' family and forms compared.</summary>
    private static void Table(Action<bool, string> check, string file)
    {
        var (families, forms) = (new List<string>(), new List<string>());
        foreach (var line in File.ReadAllLines(file).Select(l => l.Split(' ')))
        {
            var species = ushort.Parse(line[0]);
            foreach (var pk in new PKM[] { new PK6(), new PK7(), new PB7(), new PK8(), new PB8(), new PA8(), new PK9(), new PA9() })
            {
                if (!GameData.GetPersonal(pk switch { PK6 => GameVersion.OR, PK7 => GameVersion.US, PB7 => GameVersion.GP, PK8 => GameVersion.SW, PB8 => GameVersion.BD, PA8 => GameVersion.PLA, PK9 => GameVersion.SL, _ => GameVersion.ZA }).IsSpeciesInGame(species)) continue;
                pk.Species = species;
                var count = FormConverter.GetFormList(species, GameInfo.Strings.Types, GameInfo.Strings.forms, GameInfo.GenderSymbolASCII, pk.Context).Length;
                for (var f = 0; f < count; f++)
                {
                    pk.Form = (byte)f;
                    if (OpenHomeFile.IdOf(pk)[..4] != line[1].PadLeft(4, '0')) families.Add($"{pk.Extension} {species}-{f}: {OpenHomeFile.IdOf(pk)[..4]}, OpenHome {line[1]}");
                    // nobody can own these: the noble Pokémon of Legends: Arceus and Ogerpon's battle forms
                    if (pk is PA8 && (species is 59 or 101 or 549 or 713 or 900) && f == int.Parse(line[2]) || species == 1017 && f >= 4) continue;
                    if (f >= int.Parse(line[2])) forms.Add($"{pk.Extension} {species}-{f} (OpenHome has {line[2]})");
                }
            }
        }
        check(families.Count == 0, "every family is OpenHome's: " + string.Join("; ", families));
        check(forms.Count == 0, "every form is known by OpenHome: " + string.Join("; ", forms));
    }

    private static void Formats(Action<bool, string> check)
    {
        if (Environment.GetEnvironmentVariable("OH_TABLE") is { Length: > 0 } table) Table(check, table);
        // OpenHome shows "Tracking Data Missing" for a Pokémon whose family it sees differently
        var cap = Make(new PK7(), 25); cap.Form = 7;
        check(OpenHomeFile.IdOf(cap).StartsWith("0172-"), "a cap Pikachu belongs to Pichu's family, as in OpenHome");
        check(OpenHomeFile.IdOf(Make(new PK8(), 122)).StartsWith("0439-") && OpenHomeFile.IdOf(Make(new PA9(), 866)).StartsWith("0439-") && OpenHomeFile.IdOf(Make(new PK9(), 900)).StartsWith("0123-"),
            "a family is found when the game doesn't have all of it");
        PKM[] all = [Make(new PK6(), 25), Make(new PK7(), 25), Make(new PB7(), 25), Make(new PK8(), 25), Make(new PB8(), 25), Make(new PA8(), 25), Make(new PK9(), 25), Make(new PA9(), 25)];
        foreach (var pk in all)
        {
            if (pk is IRibbonSetEvent3 r) r.RibbonEarth = true;
            if (pk is IAppliedMarkings<MarkingColor> c) c.SetMarking(1, MarkingColor.Pink);
            if (pk is IHomeTrack t) t.Tracker = 0x1122334455667788;
            if (pk is IAlpha a) a.IsAlpha = true;
            pk.RefreshChecksum();
            var f = OpenHomeFile.Create(pk, new DateOnly(2020, 1, 1));
            var m = Section(f, 0);
            var original = Section(f, 0xD);
            var id = OpenHomeFile.IdOf(pk);
            var ok = OpenHomeFile.IsKnownFormat(f) && m.Length == 305 && BitConverter.ToUInt32(m, 0) == pk.PID && BitConverter.ToUInt32(m, 4) == pk.EncryptionConstant
                     && BitConverter.ToUInt16(m, 8) == 25 && m[126] == 3 && (BitConverter.ToUInt32(m, 148) & 31) == 31 && (BitConverter.ToUInt32(m, 148) >> 15 & 31) == 7
                     && System.Text.Encoding.Unicode.GetString(m, 96, 14) == "Testmon" && System.Text.Encoding.Unicode.GetString(m, 272, 8) == "TEST"
                     && m[42] == (pk is PB7 ? pk.EV_SPA : 100) && id == $"0172-3039d431-{pk.PID:x8}"
                     && original.Length == 2 + pk.SIZE_PARTY && original.AsSpan(2, pk.SIZE_STORED).SequenceEqual(pk.Data[..pk.SIZE_STORED])
                     && (pk is PB7 or not IRibbonSetEvent3 || (m[60 + (int)RibbonIndex.Earth / 8] >> (int)RibbonIndex.Earth % 8 & 1) == 1)
                     && (pk is not IAppliedMarkings<MarkingColor> || (m[26] >> 2 & 3) == (int)MarkingColor.Pink)
                     && (pk is not IAlpha || (m[60 + 13] >> 3 & 1) == 1)
                     && (pk is not IHomeTrack || BitConverter.ToUInt64(m, 172) == (pk is PK8 or PK9 ? 0x1122334455667788u : 0x8877665544332211u));
            check(ok, $".{pk.Extension} becomes an OpenHome file");
        }
    }
}

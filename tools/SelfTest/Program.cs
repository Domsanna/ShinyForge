using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.EventTrade;

// Usage: SelfTest <workdir> [saves|sheet|record|live|deps|render]...
// a second process started to check a PKHeX library (the "nightly" test's check runs this exe like ShinyForge.exe)
if (PkhexLibrary.IsCheckRun(args)) return PkhexLibrary.RunCheckProcess(args);
var work = args[0];
// every test keeps the per-game folders in the work folder, never the user's games folder
AppSettings.Current.GamesRoot = Path.Combine(Path.GetFullPath(work), "ShinyForge Games");
// and never fills the user's own OpenHome
ShinyForge.Services.OpenHome.OpenHomeBanks.TestDataDir = Path.Combine(Path.GetFullPath(work), "OpenHome");
ShinyForge.Services.OpenHome.OpenHomeBanks.TestStateDir = Path.Combine(Path.GetFullPath(work), "OpenHome state");
Directory.CreateDirectory(work);
var tests = args.Skip(1).ToHashSet();
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); if (!ok) failures++; }
// Dev test files (test saves, trackers, Python bot): SHINYFORGE_FILES, else D:\ShinyForge Files, else the Desktop.
var devFiles = Environment.GetEnvironmentVariable("SHINYFORGE_FILES") is { Length: > 0 } sfEnv ? sfEnv
    : Directory.Exists(@"D:\ShinyForge Files") ? @"D:\ShinyForge Files" : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
// the PKHeX folder with the sample saves (Gen 1/2 backups, a Shield save): in the dev files (any version), or in the portable
// copy's Backup Tools
var oldPkhex = new[] { devFiles, Path.Combine(devFiles, "Updated app", "ShinyForge", "ShinyForge Portable", "Backup Tools") }
    .Where(Directory.Exists).SelectMany(d => Directory.EnumerateDirectories(d, "PKHeX (*)")).FirstOrDefault(d => Directory.Exists(Path.Combine(d, "shield")))
    ?? Path.Combine(devFiles, "PKHeX (26.12.02)");
var uiReady = false;
void InitUi() { if (uiReady) return; ApplicationConfiguration.Initialize(); uiReady = true; } // WinForms: once per process

if (tests.Contains("turbo")) TurboTest.Run(Check);
if (tests.Contains("backups")) SafeKeepingTest.Backups(Check, work);
if (tests.Contains("emulatorkept")) SafeKeepingTest.Emulator(Check, work, devFiles);
if (tests.Contains("gameboyshiny")) SafeKeepingTest.GameBoyShiny(Check);
if (tests.Contains("hunterkept")) SafeKeepingTest.Hunter(Check, work);
if (args is ["swsheyes", var pictures]) return AlcremieEyes.Print(pictures);
if (args is ["swshboard", var boardIp, var boardStep]) return AlcremieEyes.Live(boardIp, boardStep);
if (tests.Contains("eggs")) EggTest.Run(Check);
if (tests.Contains("boardfirmwarelive")) BoardFirmwareTest.Live(Check);
if (tests.Contains("boardfirmware")) await BoardFirmwareTest.Run(Check);
if (tests.Contains("vivillon")) VivillonTest.Run(Check, work, devFiles);
if (tests.Contains("picniceggs")) PicnicEggTest.Run(Check);
if (args.Length > 2 && args[1] == "denslive") return await AntiqueDenLive.Run(args[2], args.Skip(3).ToArray());
if (tests.Contains("dens")) AntiqueDenTest.Run(Check);
if (tests.Contains("raidmoves")) AntiqueDenTest.RaidMoves(Check);
if (tests.Contains("livetracking")) LiveTrackingTest.Run(Check);
if (tests.Contains("encounterfixes")) EncounterFixesTest.Run(Check);
if (tests.Contains("opener")) AntiqueDenTest.Opener(Check);
if (tests.Contains("swshrestart")) AntiqueDenTest.Restarts(Check);
if (tests.Contains("alcremieboard")) EggTest.RunBoard(Check);
// EGG_IP=<Switch>: only reads the open game (party, boxes, overworld) the way the egg box program does; presses nothing
if (tests.Contains("eggread")) await EggTest.Read(Check);
if (tests.Contains("alcremielive")) await EggTest.Evolve(Check);
if (tests.Contains("turboboard")) TurboTest.Board(Check);
if (tests.Contains("extract")) ExtractTest.Run(Check, work, devFiles);
if (tests.Contains("openhome")) OpenHomeTest.Run(Check, work);
if (tests.Contains("openhomegames")) OpenHomeOldTest.Run(Check, work);
if (tests.Contains("openhometables")) OpenHomeOldTest.Tables(Check);
if (tests.Contains("openhomereal")) OpenHomeOldTest.Real(Check);
if (tests.Contains("openhomecopy")) OpenHomeTest.Copy(Check);
if (tests.Contains("achievements"))
{
    // ShinyForge's achievement sets: at least 50 per game, unique names, and every one possible in every version of its set
    // (PKHeX encounter data: no shiny-locked or event-only Pokémon). ACH_SETS=xy,sv limits the obtainability check.
    var sets = ShinyForge.Services.Achievements.AchievementSets.All;
    var only = (Environment.GetEnvironmentVariable("ACH_SETS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    var names = sets.SelectMany(s => s.List).GroupBy(a => a.Name.ToLowerInvariant()).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
    Check(names.Count == 0, "achievement names are unique across all games" + (names.Count > 0 ? ": " + string.Join(", ", names) : ""));
    foreach (var s in sets)
    {
        var tiers = string.Join(" ", Enum.GetValues<ShinyForge.Services.Achievements.Tier>().Select(t => $"{t}={s.List.Count(a => a.Tier == t)}"));
        Check(s.List.Count >= 50, $"{s.Title}: {s.List.Count} achievements ({tiers}, {s.MaxPoints} points)");
        var ids = s.List.GroupBy(a => a.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Check(ids.Count == 0 && s.List.All(a => a.Description.Length > 10), $"{s.Title}: ids unique, every achievement described" + (ids.Count > 0 ? ": " + string.Join(", ", ids) : ""));
        Check(s.GameIds.All(id => GameCatalog.All.Any(g => g.Id == id)), $"{s.Title}: its games exist");
        if (only.Count > 0 && !only.Contains(s.Id)) continue;
        var problems = ShinyForge.Services.Achievements.EncounterObtainable.Problems(s, Console.WriteLine);
        foreach (var p in problems) Console.WriteLine("   IMPOSSIBLE " + p);
        Check(problems.Count == 0, $"{s.Title}: every achievement can be done in {string.Join(" and ", s.Versions)}");
    }
    // names and descriptions only mention their own game's region (no "Kalos" achievement in Scarlet & Violet)
    var regions = new Dictionary<string, string[]>
    {
        ["Kanto"] = new[] { "fr_switch", "lg_switch", "lgp", "lge", "x", "y" }, ["Kalos"] = new[] { "x", "y", "za" }, ["Hoenn"] = new[] { "or", "as" },
        ["Alola"] = new[] { "sun", "moon", "us", "um", "lgp", "lge" },
        ["Galar"] = new[] { "sword", "shield" }, ["Sinnoh"] = new[] { "bd", "sp" }, ["Hisui"] = new[] { "pla" }, ["Paldea"] = new[] { "scarlet", "violet" },
        ["Lumiose"] = new[] { "za", "x", "y" },
    };
    var wrong = sets.SelectMany(st => st.List.SelectMany(a => regions.Where(r => (a.Name + " " + a.Description).Contains(r.Key) && !r.Value.Contains(st.Id))
        .Select(r => $"{st.Id}/{a.Id} \"{a.Name}\" mentions {r.Key}"))).ToList();
    Check(wrong.Count == 0, "every achievement only names its own game's region" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong) : ""));
    // the checker itself: known shiny locks and missing Pokémon must be refused
    {
        ShinyForge.Services.Achievements.EncounterObtainable Ob(string set, GameVersion v) => ShinyForge.Services.Achievements.EncounterObtainable.For(sets.First(x => x.Id == set), v);
        var x = Ob("x", GameVersion.X); var sv = Ob("scarlet", GameVersion.SL); var la = Ob("pla", GameVersion.PLA); var fr = Ob("fr_switch", GameVersion.FR);
        Check(x.Has((ushort)Species.Xerneas, 0, false) && !x.Has((ushort)Species.Xerneas, 0, true), "checker: Xerneas in X yes, shiny Xerneas no (shiny-locked)");
        Check(sv.Has((ushort)Species.Koraidon, 0, false) && !sv.Has((ushort)Species.Koraidon, 0, true), "checker: Koraidon in Scarlet yes, shiny no");
        Check(la.Has((ushort)Species.Dialga, 1, false) && !la.Has((ushort)Species.Dialga, 1, true), "checker: Origin Dialga in Legends: Arceus yes, shiny no");
        Check(!fr.Has((ushort)Species.Treecko, 0, false) && fr.Has((ushort)Species.Charizard, 0, true), "checker: no Treecko in FireRed; shiny Charizard yes");
        var bad = new ShinyForge.Services.Achievements.Own(new ShinyForge.Services.Achievements.F { Species = new[] { (ushort)Species.Xerneas }, Shiny = true });
        Check(bad.Check(x).Any(), "checker: a \"shiny Xerneas\" achievement would be refused");
        var za = Ob("za", GameVersion.ZA);
        Console.WriteLine("   Z-A Zygarde forms: " + string.Join(", ", Enumerable.Range(0, 6).Select(f => $"{f}:{(za.Has((ushort)Species.Zygarde, (byte)f, false) ? za.Has((ushort)Species.Zygarde, (byte)f, true) ? "shiny ok" : "shiny-locked" : "-")}")));
    }
    // every game has a set of its own (no pair shares one), and a version's own Pokémon can't be had in the other version
    Check(GameCatalog.All.All(g => ShinyForge.Services.Achievements.AchievementSets.All.Count(st => st.GameIds.Contains(g.Id)) <= 1)
          && sets.All(st => st.GameIds.Length == 1 && st.Versions.Length == 1), $"every game has its own set ({sets.Count} sets)");
    {
        var partner = new Dictionary<string, (string Set, GameVersion V)>
        {
            ["fr_switch"] = ("lg_switch", GameVersion.LG), ["lg_switch"] = ("fr_switch", GameVersion.FR), ["x"] = ("y", GameVersion.Y), ["y"] = ("x", GameVersion.X),
            ["or"] = ("as", GameVersion.AS), ["as"] = ("or", GameVersion.OR), ["sun"] = ("moon", GameVersion.MN), ["moon"] = ("sun", GameVersion.SN),
            ["us"] = ("um", GameVersion.UM), ["um"] = ("us", GameVersion.US), ["lgp"] = ("lge", GameVersion.GE), ["lge"] = ("lgp", GameVersion.GP),
            ["bd"] = ("sp", GameVersion.SP), ["sp"] = ("bd", GameVersion.BD),
        };
        // "exclusive" / "only <game> has" claims, checked against the other version's encounter data (Sword/Shield and Scarlet/Violet
        // say "version exclusive": raids and the DLCs let PKHeX find almost everything in both, so those are left out)
        var claims = new List<string>();
        foreach (var own in sets.Where(o => partner.ContainsKey(o.Id) && (only.Count == 0 || only.Contains(o.Id))))
        {
            var other = ShinyForge.Services.Achievements.EncounterObtainable.For(sets.First(o => o.Id == partner[own.Id].Set), partner[own.Id].V);
            foreach (var a in own.List.Where(a => a.Description.Contains("exclusive") || System.Text.RegularExpressions.Regex.IsMatch(a.Description, @"only [^.]+ ha(s|ve)|'s own Pokémon|'s Ultra Beasts|Wormhole legends|(is|are) (Brilliant Diamond|Shining Pearl)'s")))
                if (!a.Req.Check(other).Any()) claims.Add($"{own.Id}/{a.Id} \"{a.Name}\" can be done in {partner[own.Id].V} too");
        }
        foreach (var c in claims) Console.WriteLine("   NOT EXCLUSIVE " + c);
        Check(claims.Count == 0, "every \"exclusive\" achievement is impossible in the other version");
    }

    // RetroAchievements games are the rest: every game has either a ShinyForge set or RetroAchievements
    var ra = GameCatalog.All.Where(g => ShinyForge.Services.Achievements.AchievementSets.ForGame(g.Id) == null).Select(g => g.Id).ToList();
    Check(ra.All(id => !id.StartsWith("3ds_") && !id.StartsWith("sw_")), "every 3DS / Switch game has a ShinyForge set; the rest (" + ra.Count + ") use RetroAchievements");

    // the tracker on a made-up Sword save: first look = quiet sync + one summary, later catches = their own pop-ups
    var store = Path.Combine(work, "achievements-test.json");
    if (File.Exists(store)) File.Delete(store);
    ShinyForge.Services.Achievements.AchievementTracker.FileOverride = store;
    var toasts = new List<ShinyForge.Services.Achievements.Toast>();
    ShinyForge.Services.Achievements.AchievementTracker.Unlocked += t => toasts.Add(t);
    var swsh = ShinyForge.Services.Achievements.AchievementSets.ForGame("sw_sword")!;
    var sav = BlankSaveFile.Get(GameVersion.SW, "Ach");
    PKM Mk(ushort sp, int lv, bool shiny = false)
    {
        var pk = EntityBlank.GetBlank(sav);
        pk.Species = sp; pk.CurrentLevel = (byte)lv; pk.OriginalTrainerName = sav.OT; pk.TID16 = sav.TID16; pk.SID16 = sav.SID16;
        pk.Version = GameVersion.SW; pk.Language = 2; pk.Ball = 4;
        pk.PID = 0x12345678; pk.EncryptionConstant = 0x1234;
        if (shiny) pk.SetShiny();
        pk.RefreshChecksum();
        return pk;
    }
    for (var i = 0; i < 5; i++) sav.SetBoxSlotAtIndex(Mk((ushort)Species.Wooloo, 10 + i), i);
    sav.SetBoxSlotAtIndex(Mk((ushort)Species.Grookey, 12), 5);
    var st = ShinyForge.Services.Achievements.AchievementTracker.FromSave(swsh, sav, "test.sav");
    var r1 = ShinyForge.Services.Achievements.AchievementTracker.Evaluate(swsh, st);
    Console.WriteLine("   " + r1);
    var got = ShinyForge.Services.Achievements.AchievementTracker.Count(swsh);
    Check(got >= 3 && toasts.Count == 1 && toasts[0].Summary, $"first look: {got} earned quietly (first catch, Wooloo, starter), one summary pop-up ({toasts.Count})");
    sav.SetBoxSlotAtIndex(Mk((ushort)Species.Corviknight, 40, shiny: true), 6);
    st = ShinyForge.Services.Achievements.AchievementTracker.FromSave(swsh, sav, "test.sav");
    var r2 = ShinyForge.Services.Achievements.AchievementTracker.Evaluate(swsh, st);
    Console.WriteLine("   " + r2);
    Check(toasts.Count(t => !t.Summary) >= 2 && toasts.Any(t => t.Name == "Galarian Glimmer") && toasts.Any(t => t.Name == "Flying Taxi"),
        "a new shiny Corviknight: its own pop-ups (" + string.Join(", ", toasts.Skip(1).Select(t => t.Name)) + ")");
    var corv = swsh.List.First(a => a.Id == "shiny10");
    Check(ShinyForge.Services.Achievements.AchievementTracker.LastProgress(corv) is { Have: 1, Need: 10 }, "progress is kept (1 of 10 shinies)");
    // the hunter's log first (no Pokémon read yet), then the save: the save's many achievements still come as one summary
    var store2 = Path.Combine(work, "achievements-test2.json");
    if (File.Exists(store2)) File.Delete(store2);
    ShinyForge.Services.Achievements.AchievementTracker.FileOverride = store2;
    typeof(ShinyForge.Services.Achievements.AchievementTracker).GetField("_store", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, null);
    toasts.Clear();
    var frlg = ShinyForge.Services.Achievements.AchievementSets.ForGame("sw_frlg_lg")!;
    ShinyForge.Services.Achievements.AchievementTracker.Evaluate(frlg, new ShinyForge.Services.Achievements.GameState { Set = frlg, Version = GameVersion.LG, HuntEncounters = 1500, HuntShinies = 1 });
    var lg = BlankSaveFile.Get(GameVersion.LG, "Ach");
    for (var i = 0; i < 12; i++)
    {
        var pk = EntityBlank.GetBlank(lg);
        pk.Species = (ushort)(1 + i * 3); pk.CurrentLevel = (byte)(20 + i * 3); pk.OriginalTrainerName = lg.OT; pk.TID16 = lg.TID16; pk.SID16 = lg.SID16; pk.Language = 2; pk.Ball = 4;
        pk.RefreshChecksum();
        lg.SetBoxSlotAtIndex(pk, i);
    }
    ShinyForge.Services.Achievements.AchievementTracker.Evaluate(frlg, ShinyForge.Services.Achievements.AchievementTracker.FromSave(frlg, lg, "lg.sav"));
    Check(toasts.Count == 2 && toasts.All(t => t.Summary), $"hunter log first, then the save: {toasts.Count} summary pop-ups, no flood ({string.Join(" | ", toasts.Select(t => t.Name))})");
    // progress from 2.1.2 and older (one shared FireRed & LeafGreen set): kept with its dates, no pop-ups again
    var store3 = Path.Combine(work, "achievements-test3.json");
    var earned = new DateTime(2026, 11, 30, 12, 0, 0);
    File.WriteAllText(store3, System.Text.Json.JsonSerializer.Serialize(new ShinyForge.Services.Achievements.AchievementTracker.Store
    {
        Unlocked = { ["frlg_switch/hunt100"] = earned, ["frlg_switch/hunt1000"] = earned, ["frlg_switch/first_catch"] = earned },
        Synced = { "frlg_switch" },
    }));
    ShinyForge.Services.Achievements.AchievementTracker.FileOverride = store3;
    typeof(ShinyForge.Services.Achievements.AchievementTracker).GetField("_store", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, null);
    toasts.Clear();
    ShinyForge.Services.Achievements.AchievementTracker.Evaluate(frlg, new ShinyForge.Services.Achievements.GameState { Set = frlg, Version = GameVersion.LG, HuntEncounters = 1500, HuntShinies = 1 });
    var kept = ShinyForge.Services.Achievements.AchievementTracker.WhenUnlocked(frlg.List.First(a => a.Id == "hunt1000"));
    Check(kept == earned && toasts.Count == 1 && !toasts[0].Summary && toasts[0].Name == frlg.List.First(a => a.Id == "hunt_shiny").Name,
        $"older shared-set progress carried over: date kept ({kept:g}), only the new one pops up ({string.Join(" | ", toasts.Select(t => t.Name))})");
    ShinyForge.Services.Achievements.AchievementTracker.FileOverride = null;
}

if (tests.Contains("achoverlay"))
{
    // the stream pop-up page, served on port 8799 for 60 s with a pop-up every 8 s (look at it in a browser)
    var s = AppSettings.Current;
    s.WebPort = 8799; s.OverlayEnabled = true; s.RemoteEnabled = false;
    WebServer.Apply();
    Console.WriteLine("   serving " + WebServer.AchievementsUrl);
    // real achievements, each with its own game's name
    var picks = new[] { ("scarlet", "spiritomb108"), ("x", "shiny1"), ("lg_switch", "first_catch"), ("lgp", "lucky_star") }
        .Select(x => ShinyForge.Services.Achievements.AchievementSets.All.First(s2 => s2.Id == x.Item1) is var set
            ? (Set: set, A: set.List.First(a2 => a2.Id == x.Item2)) : default).ToList();
    for (var i = 0; i < 8; i++)
    {
        Thread.Sleep(i == 0 ? 6000 : 8000);
        var (set, ach) = picks[i % picks.Count];
        ShinyForge.Services.Achievements.AchievementTracker.Push(ach.Name, ach.Description, ach.Tier, set.Title, points: ShinyForge.Services.Achievements.Achievement.Points(ach.Tier));
    }
    Thread.Sleep(4000);
    WebServer.Stop();
    Check(true, "overlay served");
}

if (tests.Contains("achreal"))
{
    // the achievements on real saves (read-only): RoCs' living dex collections and the user's own saves in the PKHeX folder
    var roots = new[] { Path.Combine(devFiles, "RoCs-PC-master"), oldPkhex };
    var seen = 0;
    foreach (var file in roots.Where(Directory.Exists).SelectMany(r => Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
                 .Where(f => (Path.GetFileName(f) is "main" or "SaveData.bin") && new FileInfo(f).Length < 8_000_000))
    {
        if (!SaveUtil.TryGetSaveFile(file, out var sav) || sav == null) continue;
        var set = ShinyForge.Services.Achievements.AchievementSets.All.FirstOrDefault(s => s.Versions.Contains(sav.Version));
        if (set == null) continue;
        seen++;
        try
        {
            var st = ShinyForge.Services.Achievements.AchievementTracker.FromSave(set, sav, file);
            var met = set.List.Where(a => a.Req is not ShinyForge.Services.Achievements.EveryOther && a.Req.Met(st)).ToList();
            Console.WriteLine($"   {set.Id,-12} {sav.Version,-4} {st.Mons.Count,5} mons, dex {st.Dex,4}, badges {st.Badges?.ToString() ?? "-"}, ₽{st.Money}, {st.Hours}h: " +
                              $"{met.Count}/{set.List.Count} met  ({Path.GetRelativePath(devFiles, file)})");
            Console.WriteLine("      " + string.Join(", ", met.Take(14).Select(a => a.Name)) + (met.Count > 14 ? ", ..." : ""));
        }
        catch (Exception e) { Check(false, $"{file}: {e.GetType().Name}: {e.Message}"); }
    }
    Check(seen >= 5, $"achievements checked on {seen} real saves without an error");
}

if (tests.Contains("saves"))
{
    foreach (var (ver, id, species) in new[] { (GameVersion.SL, "sw_scarlet", (ushort)1007), (GameVersion.X, "3ds_x", (ushort)716), (GameVersion.SW, "sw_sword", (ushort)888) })
    {
        var game = GameCatalog.Get(id);
        var folder = Path.Combine(work, "saves", id);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);

        var sav = BlankSaveFile.Get(ver, "Dom");
        sav.TID16 = 7397; sav.SID16 = 9996;
        var pk = EntityBlank.GetBlank(sav);
        pk.Species = species; pk.CurrentLevel = 50; pk.OriginalTrainerName = "Dom"; pk.TID16 = 7397; pk.SID16 = 9996;
        pk.Version = ver; pk.Language = 2; pk.PID = 0x12345678; pk.EncryptionConstant = 0x12345678;
        pk.SetShiny();
        pk.RefreshChecksum();
        sav.SetPartySlotAtIndex(pk, 0);
        var boxed = pk.Clone(); boxed.Species = 25; boxed.SetPIDGender(0); boxed.SetShiny(); boxed.RefreshChecksum(); // gender first: it rerolls the PID
        sav.SetBoxSlotAtIndex(boxed, 0, 3);
        var path = Path.Combine(folder, "nested", $"{id}.sav");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, sav.Write().ToArray());

        var found = SaveService.FindSaves(folder, game);
        // PKHeX doesn't recognise every freshly made BLANK save once it's written to disk (Scarlet, X, Sword): the sub-folder
        // search is then checked with real saves in the "checkpoint" test, and the rest uses the save in memory.
        if (SaveUtil.TryGetSaveFile(path, out _)) Check(found.Count == 1, $"{id}: save found in a sub-folder ({found.Count})");
        else Console.WriteLine($"   {id}: PKHeX doesn't detect a blank save file of this game - sub-folder search covered by the checkpoint test");
        var save = found.Count > 0 ? found[0] : new FoundSave(path, sav);
        var (outDir, count) = SaveService.ExportPokemon(save.Save, game, Path.Combine(folder, GameFolders.HomeExports));
        var files = Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories).ToList();
        Check(count == 2 && files.Count == 2, $"{id}: exported {count} Pokémon -> {Path.GetFileName(outDir)} ({string.Join(", ", files.Select(Path.GetFileName))})");
        var reread = EntityFormat.GetFromBytes(File.ReadAllBytes(files[0]));
        Check(reread != null && reread.Species != 0, $"{id}: exported file re-opens with PKHeX ({reread?.GetType().Name} species {reread?.Species})");
        var info = SaveService.WriteGameInfo(save.Save, game, save.Path, folder);
        var text = File.ReadAllText(info);
        Check(text.Contains("Dom") && text.Contains(save.Save.DisplayTID.ToString()), $"{id}: game info.txt written (TID {save.Save.DisplayTID})");
        if (id == "3ds_x") Console.WriteLine(text);
        var col = Collection.FromSave(save.Save, path);
        Check(col.BySpecies.Count == 2 && col.BySpecies.Values.All(e => e.OwnOT && e.Shiny), $"{id}: collection {string.Join(", ", col.BySpecies.Values.Select(e => $"{e.Name}(OT={e.OwnOT},shiny={e.Shiny})"))}");
    }
}

if (tests.Contains("realsaves"))
{
    var desk = devFiles;
    var roc = Path.Combine(desk, @"RoCs-PC-master\RoCs-PC-master");
    var pk = oldPkhex;
    var cases = new (string Game, string Src)[]
    {
        ("gbc_crystal", $@"{roc}\03 - Gen II - GSC Collection\Save Data\Pokemon Crystal.sav"),
        ("gba_firered", $@"{roc}\06 - Gen III - FRLG Collection\Save Data\Pokemon Fire Red.sav"),
        ("gba_leafgreen", $@"{pk}\LeafGreen_e.sav"),
        ("gba_emerald", $@"{roc}\05 - Gen III - RSE Collection\Save Data\Pokemon Emerald.sav"),
        ("nds_heartgold", $@"{pk}\Pokemon HeartGold.sav"),
        ("nds_black", $@"{pk}\Pokemon Black.sav"),
        ("nds_white2", $@"{roc}\15 - Gen V - B2W2 Collection\Save Data\Pokemon White 2.sav"),
        ("3ds_x", $@"{roc}\19 - Gen VI - XY Collection\Save Data\20180219163039 - X\0000055d\main"),
        ("3ds_or", $@"{roc}\20 - Gen VI - ORAS Collection\Save Data\20180219163050 - OR\000011c4\main"),
        ("3ds_usun", $@"{roc}\25 - Gen VII - USUM Collection\Save Data\20180228134249 - Ultra Sun\00001b50\main"),
        ("sw_bd", $@"{roc}\33 - Gen VIII - BDSP Collection\Save Data\0100000011D90000 - BD\SaveData.bin"),
        ("sw_shield", $@"{pk}\shield\20210420-120931 Dom\main"),
        ("sw_pla", $@"{pk}\arceus\20220123-152959 Dom\main"),
        ("sw_violet", $@"{pk}\violet\OG Playthrough\main"),
        ("sw_za", $@"{pk}\legends za\main"),
    };
    foreach (var (id, src) in cases)
    {
        var game = GameCatalog.Get(id);
        if (!File.Exists(src)) { Console.WriteLine($"SKIP  {id}: {src} missing"); continue; }
        var folder = Path.Combine(work, "real", id);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(Path.Combine(folder, "exported"));
        File.Copy(src, Path.Combine(folder, "exported", Path.GetFileName(src)));
        var found = SaveService.FindSaves(folder, game);
        if (found.Count == 0)
        {
            SaveUtil.TryGetSaveFile(Path.Combine(folder, "exported", Path.GetFileName(src)), out var any);
            Check(false, $"{id}: save not matched (PKHeX sees {any?.Version.ToString() ?? "nothing"})");
            continue;
        }
        var sav = found[0].Save;
        var (outDir, count) = SaveService.ExportPokemon(sav, game, Path.Combine(folder, GameFolders.HomeExports));
        var files = Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories).ToList();
        var info = File.ReadAllText(SaveService.WriteGameInfo(sav, game, found[0].Path, folder));
        var col = Collection.FromSave(sav, src);
        var reopen = files.Count == 0 || EntityFormat.GetFromBytes(File.ReadAllBytes(files[0])) is { Species: > 0 };
        Check(count == files.Count && reopen && info.Contains(sav.OT),
            $"{id,-14} {sav.Version,-4} OT {sav.OT,-8} TID {sav.DisplayTID,-6} -> {count} Pokémon exported, {col.BySpecies.Count} species, {col.BySpecies.Values.Count(e => e.Shiny)} shiny");
        if (id == "sw_shield") Console.WriteLine(info);
    }
}

if (tests.Contains("sheet"))
{
    var src = SpreadsheetService.FindWorkbook(GameCatalog.Get("gb_red"), AppSettings.Current.SpreadsheetRoot)!;
    Check(src != null, $"Red tracker located: {src}");
    var copy = Path.Combine(work, "Red Pokedex Tracker (TEST COPY).xlsm");
    File.Copy(src!, copy, true);
    var col = new Collection();
    col.BySpecies[Collection.Normalize("Bulbasaur")] = new Collection.Entry { Name = "Bulbasaur", Owned = true, OwnOT = true, Shiny = true };
    col.BySpecies[Collection.Normalize("Nidoran♀")] = new Collection.Entry { Name = "Nidoran♀", Owned = true };
    col.BySpecies[Collection.Normalize("Mr. Mime")] = new Collection.Entry { Name = "Mr. Mime", Owned = true, OwnOT = true };
    var t = new Thread(() =>
    {
        var r = SpreadsheetService.Update(copy, col, s => Console.WriteLine("   " + s));
        Console.WriteLine($"   result: inBox+{r.MarkedInBox} OT+{r.MarkedOT} shiny+{r.MarkedShiny} sheets={r.Sheets}");
        Check(r.MarkedInBox >= 3 && r.MarkedOT >= 2, "Red tracker copy updated through Excel");
    });
    t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
}

if (tests.Contains("sheet7"))
{
    // Gen 7 trackers: a copy of each is updated through Excel (the Let's Go ones with a small hand-made collection).
    foreach (var id in new[] { "sw_lgp", "3ds_usun" })
    {
        var src = SpreadsheetService.FindWorkbook(GameCatalog.Get(id), AppSettings.Current.SpreadsheetRoot)!;
        Check(src != null, $"{id} tracker located: {src}");
        if (src == null) continue;
        var copy = Path.Combine(work, Path.GetFileNameWithoutExtension(src) + " (TEST COPY).xlsm");
        File.Copy(src, copy, true);
        var col = new Collection();
        foreach (var n in new[] { "Bulbasaur", "Pikachu", "Mewtwo" })
            col.BySpecies[Collection.Normalize(n)] = new Collection.Entry { Name = n, Owned = true, OwnOT = true, Shiny = n == "Pikachu" };
        var t7 = new Thread(() =>
        {
            var r = SpreadsheetService.Update(copy, col, s => Console.WriteLine("   " + s));
            Console.WriteLine($"   result: inBox+{r.MarkedInBox} OT+{r.MarkedOT} shiny+{r.MarkedShiny} sheets={r.Sheets}");
            Check(r.MarkedInBox + r.MarkedOT + r.MarkedShiny > 0 || r.Sheets > 0, $"{id} tracker copy updated through Excel");
        });
        t7.SetApartmentState(ApartmentState.STA); t7.Start(); t7.Join();
        try { File.Delete(copy); } catch { }
    }
}

if (tests.Contains("record"))
{
    var rec = new RecordingService();
    var dir = Path.Combine(work, "recordings");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    var (video, audio) = RecordingService.ListDevices();
    Console.WriteLine($"   video devices: {string.Join(" | ", video)}\n   audio devices: {string.Join(" | ", audio)}");
    rec.Status += s => Console.WriteLine("   rec: " + s);
    rec.Start(RecordingService.WindowPrefix + args.SkipWhile(a => a != "--window").Skip(1).FirstOrDefault() ?? "", RecordingService.NoAudio, dir, 1, 6);
    Thread.Sleep(14000);
    rec.Stop();
    var files = Directory.EnumerateFiles(dir, "Recording_*.mp4").OrderBy(f => f).ToList();
    Check(files.Count >= 2, $"segmented recording produced {files.Count} numbered files: {string.Join(", ", files.Select(f => $"{Path.GetFileName(f)} ({new FileInfo(f).Length / 1024} KB)"))}");
    Check(RecordingService.NextNumber(dir) == files.Count + 1, "next recording continues the numbering");
}

if (tests.Contains("framedcard"))
{
    // real capture card, Switch game, automatic frame: a few seconds, then one picture of the result
    var (video, _) = RecordingService.ListDevices();
    var card = video.FirstOrDefault(v => v.Contains("Game Capture")) ?? video.FirstOrDefault();
    Check(card != null, "capture card found: " + card);
    if (StreamlabsService.IsOpen)
    {
        // Streamlabs open at the same time (it shows the same card in its Switch 1 scene)
        using var sl = StreamlabsService.Connect();
        var scene = sl.ShowConsoleScene("switch1");
        Check(scene != null, "Streamlabs switched to its Switch 1 scene: " + scene);
    }
    if (card != null)
    {
        var rec = new RecordingService();
        var dir = Path.Combine(work, "framedcard");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        rec.Status += s => Console.WriteLine("   rec: " + s);
        // with the card's own sound, like a real recording (a sleeping Switch sends almost none: the case that failed)
        var (_, audios) = RecordingService.ListDevices();
        var cardAudio = audios.FirstOrDefault(a => a.StartsWith(card)) ?? RecordingService.NoAudio;
        rec.Start(new RecordingService.CaptureSpec(RecordingService.DevicePrefix + card, cardAudio, Platform.Switch, ConsoleFrames.Auto), dir, 1, 60);
        // the same check Start recording makes: the file must be seen being written within 20 seconds
        FileInfo? written = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (written == null && sw.Elapsed.TotalSeconds < 20 && rec.IsRecording) { Thread.Sleep(1000); written = rec.WrittenFile(); }
        Check(written != null, $"Start recording's check sees the file being written ({written?.Name} {written?.Length ?? 0} bytes after {sw.Elapsed.TotalSeconds:0} s, audio: {cardAudio})");
        Thread.Sleep(Math.Max(0, 8000 - (int)sw.ElapsedMilliseconds));
        rec.Stop();
        var file = Directory.EnumerateFiles(dir, "Recording_*.mp4").FirstOrDefault();
        Check(file != null, "recording written: " + file);
        if (file != null)
        {
            var png = Path.Combine(dir, "still.png");
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RecordingService.FindFfmpeg()!, $"-hide_banner -loglevel error -y -ss 3 -i \"{file}\" -frames:v 1 \"{png}\"") { UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit();
            using var bmp = new System.Drawing.Bitmap(png);
            Check(bmp.Width == 1920 && bmp.Height == 818, $"recording is the Switch frame's size ({bmp.Width}x{bmp.Height}): {png}");
        }
    }
}

if (tests.Contains("frames"))
{
    // every console frame: the screens are replaced by solid red test inputs; the red must fill each hole exactly
    var ff = RecordingService.FindFfmpeg()!;
    var dir = Path.Combine(work, "frames");
    Directory.CreateDirectory(dir);
    var cases = new (Platform P, string Source, string Overlay)[]
    {
        (Platform.GB, RecordingService.Top3DS, "gb"), (Platform.GBC, RecordingService.Top3DS, "gbc"), (Platform.GBA, RecordingService.Top3DS, "gba"),
        (Platform.NDS, RecordingService.Both3DS, "nds"), (Platform.N3DS, RecordingService.Both3DS, "3ds"),
        (Platform.Switch, RecordingService.DevicePrefix + "Test card", "switch1"), (Platform.Switch, RecordingService.DevicePrefix + "Test card", "switch2"),
        (Platform.N3DS, RecordingService.Both3DS, "none"), (Platform.NDS, RecordingService.Both3DS, "none"),
        // automatic: the game's console; a frame of another console is replaced by the right one
        (Platform.GB, RecordingService.Top3DS, "auto"), (Platform.GBC, RecordingService.Top3DS, ""), (Platform.GBA, RecordingService.Top3DS, "switch1"),
        (Platform.NDS, RecordingService.Both3DS, "auto"), (Platform.N3DS, RecordingService.Both3DS, "gba"),
        (Platform.Switch, RecordingService.DevicePrefix + "Game Capture 4K60 Pro MK.2", "auto"), (Platform.Switch, RecordingService.DevicePrefix + "USB Video", "auto"),
    };
    var expectedKey = new Dictionary<string, string> { ["GB_auto"] = "gb", ["GBC_"] = "gbc", ["GBA_switch1"] = "gba", ["NDS_auto"] = "nds", ["N3DS_gba"] = "3ds" };
    Check(ConsoleFrames.Pick("auto", Platform.Switch, RecordingService.DevicePrefix + "Game Capture 4K60 Pro MK.2")?.Key == "switch1", "auto frame: Switch game on the Game Capture card -> Switch 1");
    Check(ConsoleFrames.Pick("auto", Platform.Switch, RecordingService.DevicePrefix + "USB Video")?.Key == "switch2", "auto frame: Switch game on the USB Video (MS2109) card -> Switch 2");
    Check(ConsoleFrames.Pick("switch2", Platform.Switch, RecordingService.DevicePrefix + "Game Capture 4K60 Pro MK.2")?.Key == "switch2", "chosen Switch 2 frame is kept");
    Check(RecordingService.BuildCapture(new RecordingService.CaptureSpec(RecordingService.StreamlabsWindow, RecordingService.NoAudio, Platform.Switch, "auto"), false).Description.StartsWith("one screen"),
        "Streamlabs window: no second frame on top of Streamlabs' own scene");
    foreach (var (k, v) in expectedKey)
    {
        var parts = k.Split('_');
        Check(ConsoleFrames.Pick(parts[1], Enum.Parse<Platform>(parts[0]), "")?.Key == v, $"auto frame: {parts[0]} game with choice '{parts[1]}' -> {v}");
    }
    foreach (var (p, source, overlay) in cases)
        foreach (var pattern in new[] { "color=c=red", "testsrc2=rate=30" })
        {
            var cmd = RecordingService.BuildCapture(new RecordingService.CaptureSpec(source, RecordingService.NoAudio, p, overlay), false);
            // the 3DS windows: by any title (an open 3DS Capture gives its real one), or the stacked case's two grabbers (top, then bottom)
            var screen = 0;
            var args2 = System.Text.RegularExpressions.Regex.Replace(cmd.Args, "-f gdigrab .*?-i title=\"3DS Capture[^\"]*\"|-f nut -i tcp://127\\.0\\.0\\.1:\\d+",
                m => $"-f lavfi -i {pattern}:s={(m.Value.Contains("Bottom") || (m.Value.Contains("tcp:") && screen++ > 0) ? "320x240" : "400x240")}:r=30");
            args2 = System.Text.RegularExpressions.Regex.Replace(args2, "-f dshow .*?-i video=\"[^\"]+\"", $"-f lavfi -i {pattern}:s=1920x1080:r=30");
            var frameOf = ConsoleFrames.Pick(overlay, p, source);
            var name = $"{p}_{(overlay == "" ? "blank" : overlay)}_{source.Split(' ').Last()}_{(pattern.StartsWith("color") ? "red" : "pattern")}.png";
            var outPng = Path.Combine(dir, name);
            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, $"-hide_banner -loglevel error -y {args2} -frames:v 1 \"{outPng}\"")
            { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
            var err = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (!File.Exists(outPng)) { Check(false, $"{name}: ffmpeg failed: {err.Trim()}"); continue; }
            if (!pattern.StartsWith("color") || frameOf == null) { if (frameOf == null) Check(true, $"{name} rendered ({cmd.Description})"); continue; }
            var frame = frameOf;
            using var bmp = new System.Drawing.Bitmap(outPng);
            double sx = (double)bmp.Width / frame.Width, sy = (double)bmp.Height / frame.Height;
            bool Red(int x, int y) { var c = bmp.GetPixel(x, y); return c.R > 180 && c.G < 90 && c.B < 90; }
            int expected = RecordingService.HasTwoScreens(p) ? 2 : 1;
            foreach (var r in frame.Screens.Take(expected))
            {
                // inside (2 px in, away from the rounded corners): all red; 3 px outside the hole: the frame, not red
                int x0 = (int)Math.Ceiling(r.X * sx) + 2, y0 = (int)Math.Ceiling(r.Y * sy) + 2, x1 = (int)Math.Floor((r.X + r.Width) * sx) - 3, y1 = (int)Math.Floor((r.Y + r.Height) * sy) - 3;
                int bad = 0, total = 0;
                for (int x = x0 + 6; x <= x1 - 6; x += 3) { total += 2; if (!Red(x, y0)) bad++; if (!Red(x, y1)) bad++; }
                for (int y = y0 + 6; y <= y1 - 6; y += 3) { total += 2; if (!Red(x0, y)) bad++; if (!Red(x1, y)) bad++; }
                int leak = 0, ring = 0;
                for (int x = x0 + 6; x <= x1 - 6; x += 3) { ring += 2; if (Red(x, y0 - 5)) leak++; if (Red(x, y1 + 5)) leak++; }
                for (int y = y0 + 6; y <= y1 - 6; y += 3) { ring += 2; if (Red(x0 - 5, y)) leak++; if (Red(x1 + 5, y)) leak++; }
                Check(bad == 0 && leak == 0, $"{name} ({bmp.Width}x{bmp.Height}) {r.Name} screen fills its hole: {total - bad}/{total} edge pixels red, {leak}/{ring} outside");
            }
        }
    Console.WriteLine("   pictures: " + dir);
}

if (tests.Contains("streamlabs"))
{
    // the running Streamlabs Desktop: set up the console scenes (existing ones are updated)
    Check(StreamlabsService.IsOpen, "Streamlabs Desktop is open");
    if (StreamlabsService.IsOpen)
    {
        using var sl = StreamlabsService.Connect();
        var before = sl.Call("ScenesService", "getSceneNames")!.AsArray().Count;
        var report = sl.SetUpConsoleScenes(null, null);
        foreach (var r in report) Console.WriteLine("   " + r);
        var after = sl.Call("ScenesService", "getSceneNames")!.AsArray().Select(n => (string)n!).ToList();
        Check(after.Count == before, $"no duplicate scenes ({before} before, {after.Count} after)");
        foreach (var name in new[] { "Game Boy", "Game Boy Color", "Game Boy Advance", "Nintendo DS", "3DS", "Switch 1" })
            Check(after.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase)), $"scene {name}");
        Check(after.Any(a => a.Equals("switch 2", StringComparison.OrdinalIgnoreCase)), "scene Switch 2");
    }
}

if (tests.Contains("framesnow"))
{
    // the real 3DS Capture windows, through the real capture command, one picture per console frame
    var ff = RecordingService.FindFfmpeg()!;
    var dir = Path.Combine(work, "framesnow");
    Directory.CreateDirectory(dir);
    foreach (var (p, overlay) in new[] { (Platform.GB, "gb"), (Platform.GBC, "gbc"), (Platform.GBA, "gba"), (Platform.NDS, "nds"), (Platform.N3DS, "3ds"), (Platform.N3DS, "") })
    {
        var src = RecordingService.HasTwoScreens(p) ? RecordingService.Both3DS : RecordingService.Top3DS;
        var cmd = RecordingService.BuildCapture(new RecordingService.CaptureSpec(src, RecordingService.NoAudio, p, overlay), false);
        var outPng = Path.Combine(dir, $"{p}_{(overlay == "" ? "noframe" : overlay)}.png");
        using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, $"-hide_banner -loglevel error -y {cmd.Args} -frames:v 1 \"{outPng}\"")
        { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true })!;
        var err = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        Check(File.Exists(outPng), $"{Path.GetFileName(outPng)} ({cmd.Description}) {err.Trim()}");
    }
    Console.WriteLine("   pictures: " + dir);
}

if (tests.Contains("appaudio"))
{
    // one program's sound (here: ffplay playing a quiet tone for 4 s) captured through the pipe into FFmpeg
    var ff = RecordingService.FindFfmpeg()!;
    var bin = Path.GetDirectoryName(ff)!;
    var wav = Path.Combine(work, "appaudio.wav");
    using var player = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(bin, "ffplay.exe"),
        "-hide_banner -loglevel error -nodisp -autoexit -volume 15 -f lavfi -i sine=frequency=440:duration=5") { UseShellExecute = false, CreateNoWindow = true })!;
    Thread.Sleep(500);
    using var cap = new ProcessAudioCapture("ffplay");
    cap.Start();
    using var rec = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, $"-hide_banner -loglevel error -y {cap.FfmpegInput} -t 4 \"{wav}\"")
    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
    rec.WaitForExit(15000);
    cap.Dispose();
    Console.WriteLine("   capture error: " + (cap.Error ?? "none"));
    var vd = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, $"-hide_banner -i \"{wav}\" -af volumedetect -f null -")
    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
    var text = vd.StandardError.ReadToEnd();
    vd.WaitForExit();
    var max = System.Text.RegularExpressions.Regex.Match(text, @"max_volume: (-?[\d.]+) dB");
    Console.WriteLine("   " + string.Join(" ", text.Split('\n').Where(l => l.Contains("_volume")).Select(l => l.Trim()[(l.Trim().IndexOf(']') + 1)..].Trim())));
    Check(cap.Error == null && max.Success && double.Parse(max.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > -50, "the program's sound was captured");
}

if (tests.Contains("frameslive"))
{
    // real 3DS Capture windows + 3DS Capture's sound, 3DS frame, 8 seconds
    var rec = new RecordingService();
    var dir = Path.Combine(work, "frameslive");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    rec.Status += s => Console.WriteLine("   rec: " + s);
    rec.Start(new RecordingService.CaptureSpec(RecordingService.Both3DS, RecordingService.AppAudio3DS, Platform.N3DS, "3ds"), dir, 1, 60);
    Thread.Sleep(8000);
    rec.Stop();
    var file = Directory.EnumerateFiles(dir, "Recording_*.mp4").FirstOrDefault();
    Check(file != null, "3DS recording written: " + file);
    if (file != null)
    {
        var probe = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Path.GetDirectoryName(RecordingService.FindFfmpeg()!)!, "ffprobe.exe"),
            $"-v error -show_entries stream=codec_type,width,height,duration -of csv=p=0 \"{file}\"") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!;
        var info = probe.StandardOutput.ReadToEnd().Trim();
        probe.WaitForExit();
        Console.WriteLine("   streams: " + info.Replace("\n", " | "));
        Check(info.Contains("video") && info.Contains("audio"), "recording has the stacked picture and 3DS Capture's sound");
    }
}

if (tests.Contains("live"))
{
    using var live = new LiveFrlg(AppSettings.Current.SwitchIP, AppSettings.Current.SwitchPort);
    for (int i = 0; i < 40; i++)
    {
        try
        {
            var c = live.ReadCollection();
            Console.WriteLine($"   {c.Source}: {c.Total} Pokémon, {c.BySpecies.Count} species, {c.BySpecies.Values.Count(e => e.Shiny)} shiny species");
            Console.WriteLine("   e.g. " + string.Join(", ", c.BySpecies.Values.Take(8).Select(e => e.Name)));
            Check(c.Total > 6, "live party + PC boxes read from the Switch");
            break;
        }
        catch (InvalidOperationException) { Thread.Sleep(1500); } // title screen during the hunt's reset - retry
    }
}

if (tests.Contains("deps"))
{
    var updates = await DependencyService.CheckUpdates();
    await DependencyService.ReadVersions();
    foreach (var d in DependencyService.All) Console.WriteLine($"   {d.Name,-20} {d.Version ?? "-",-18} {d.State,-16} {d.Detail}");
    Check(DependencyService.All.Where(d => d.Path != null && d.Name != "Microsoft Excel").All(d => d.Version != null),
        "every installed tool's version was read: " + string.Join(", ", DependencyService.All.Where(d => d.Path != null && d.Version == null).Select(d => d.Name)));
    foreach (var u in updates) Console.WriteLine($"   UPDATE {u.Item}: {u.Message}");
    Check(DependencyService.All.First(d => d.Name == "FFmpeg").State != DepState.Missing, "FFmpeg detected");
    // version texts as the tools / GitHub really write them
    Check(DependencyService.ParseVersion("v0.71.6-beta") == new Version(0, 71, 6) && DependencyService.ParseVersion("3.32/3.33") == new Version(3, 33)
          && DependencyService.ParseVersion("esptool v5.6.0") == new Version(5, 6, 0) && DependencyService.ParseVersion("v2.5") == new Version(2, 5),
        "version texts parsed (v0.71.6-beta, 3.32/3.33, esptool v5.6.0, v2.5)");
    Check(DependencyService.IsNewer("v5.6.0", "5.5.1") && !DependencyService.IsNewer("v2.5", "2.5") && !DependencyService.IsNewer("v0.71.6-beta", "0.71.10")
          && !DependencyService.IsNewer("2.7.1", null), "newer / same / older / unknown compared correctly");
    Check(DependencyService.LibraryVersions(["19.12.10-pullrequest2591.18", "26.10.18", "26.12.2"]).Max() == new Version(26, 12, 2), "a test build in NuGet's list isn't taken for the newest PKHeX library");
    Check(PokemonAutomation.VersionOf(@"C:\x\PA-SerialPrograms-Windows-x64-0.71.6-20261029\SerialPrograms-Windows.cmd") == new Version(0, 71, 6)
          && PokemonAutomation.VersionOf(@"C:\x\PA-SerialPrograms-Windows-x64-0.70.2-20260901\inner\SerialPrograms-Windows.cmd") == new Version(0, 70, 2),
        "Pokémon Automation's version read from its folder name");
    // an outdated copy must be reported: a fake old Pokémon Automation folder, set in memory only (settings aren't saved)
    var fake = Path.Combine(work, "PA-SerialPrograms-Windows-x64-0.60.0-20250101", "SerialPrograms-Windows.cmd");
    Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
    File.WriteAllText(fake, "rem test");
    var keep = AppSettings.Current.PokemonAutomationPath;
    AppSettings.Current.PokemonAutomationPath = fake;
    try
    {
        var old = await DependencyService.CheckUpdates();
        var pa = old.FirstOrDefault(u => u.Item == "Pokémon Automation");
        Check(pa != null && pa.Message.Contains("0.60.0") && pa.Apply != null, $"an outdated Pokémon Automation is reported ({pa?.Message})");
        // ...unless the user keeps that copy (a self-built / patched Pokémon Automation)
        var keepFile = Path.Combine(Path.GetDirectoryName(fake)!, PokemonAutomation.KeepFile);
        File.WriteAllText(keepFile, "keep");
        var kept = await DependencyService.CheckUpdates();
        Check(kept.All(u => u.Item != "Pokémon Automation") && DependencyService.Checked.TryGetValue("Pokémon Automation", out var why) && why.Info?.Contains("skipped") == true,
            "a kept Pokémon Automation copy gets no update offer and says why");
        File.Delete(keepFile);
    }
    finally { AppSettings.Current.PokemonAutomationPath = keep; }

    // SysBot must be current before any hunt or tool: the real copy (2.7.1) is current; a fake older self-built copy isn't
    Check(await DependencyService.SysBotOutdated(fresh: true) == null, "the installed SysBot.exe is the latest release");
    var oldBot = Path.Combine(work, "Sys-EncounterBot.NET-2.6.0", "SysBot.Pokemon.WinForms", "bin", "Release", "SysBot.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(oldBot)!);
    File.WriteAllText(oldBot, "test");
    var keepBot = AppSettings.Current.SysBotPath;
    AppSettings.Current.SysBotPath = oldBot;
    try
    {
        var o = await DependencyService.SysBotOutdated(fresh: true);
        Check(o is { Installed: "2.6.0", SelfBuilt: true }, $"an outdated self-built SysBot is caught ({o})");
        Check(await DependencyService.SysBotOutdated() == o, "the answer is reused (no GitHub call per click)");
    }
    finally { AppSettings.Current.SysBotPath = keepBot; DependencyService.ForgetSysBotCheck(); }

    // the equipment checks done before outside programs open, on this PC's real hardware
    Console.WriteLine($"   3DS capture board: {Equipment.ThreeDSCaptureBoard()}, microcontroller: {Equipment.Microcontroller()}, " +
                      $"video sources: {string.Join(" | ", Equipment.VideoSources())}");
    Check(Equipment.VideoSources().Count > 0, "capture devices are listed (the recording / Pokémon Automation check)");
    Check(WinUsbDevice.IsVendorConnected(0x534D) && !WinUsbDevice.IsConnected(0x534D, 0x0001), "USB detection: the MS2109 capture card (534D:2109) is seen, a made-up product isn't");
    if (DependencyService.PathOf("Python 3") is { } py)
    {
        var missing = await DependencyService.MissingPythonPackages(py);
        Check(missing != null, $"the Python hunter's packages were checked (missing: {(missing is { Count: > 0 } ? string.Join(", ", missing) : "none")})");
    }
}

if (tests.Contains("3ds"))
{
    // ---- Simulated 3DS: Luma3DS GDB stub (TCP 4000) + InputRedirection receiver (UDP 4950) running Ultra Moon.
    var roc = Path.Combine(devFiles, @"RoCs-PC-master\RoCs-PC-master");
    SaveUtil.TryGetSaveFile($@"{roc}\25 - Gen VII - USUM Collection\Save Data\20180228134254 - Ultra Moon\00001b51\main", out var umSave);
    var pool = SaveService.Boxes(umSave!).Select(b => b.Pk).Where(p => !p.IsShiny).Take(5).Cast<PK7>().ToList();
    var rng = new Random(7);
    foreach (var p in pool) { do { p.PID = (uint)rng.Next(); } while (p.IsShiny); p.EncryptionConstant = (uint)rng.Next(); p.RefreshChecksum(); }
    var shinyMon = (PK7)pool[2].Clone(); shinyMon.SetShiny(); shinyMon.RefreshChecksum();
    var encounters = new List<PK7> { pool[0], pool[1], shinyMon };
    var memory = new Dictionary<uint, byte[]>();
    byte[] Enc(PKM pk) { var b = new byte[232]; pk.WriteEncryptedDataStored(b); return b; }
    memory[0x3254F4AC] = new byte[232];
    var trainer = new byte[4]; BitConverter.GetBytes((ushort)12345).CopyTo(trainer, 0); BitConverter.GetBytes((ushort)54321).CopyTo(trainer, 2);
    memory[0x33012818] = trainer;
    memory[0x33012850] = System.Text.Encoding.Unicode.GetBytes("Dom\0\0\0\0\0\0\0\0\0\0");
    int next = 0, aPresses = 0, resets = 0;
    bool inBattle = false;
    var udp = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 4950));
    var cts = new CancellationTokenSource();
    uint lastHid = 0xFFF;
    _ = Task.Run(() =>
    {
        var ep = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
        while (!cts.IsCancellationRequested)
        {
            byte[] p;
            try { p = udp.Receive(ref ep); } catch { break; }
            if (p.Length != 20) continue;
            var hid = BitConverter.ToUInt32(p, 0);
            var pressed = ~hid & lastHid & 0xFFF; // newly pressed (active-low)
            lastHid = hid;
            lock (memory)
            {
                if ((~hid & 0x30C) == 0x30C && (pressed & 0x30C) != 0) { inBattle = false; resets++; aPresses = 0; } // L+R+Start+Select
                else if ((pressed & 1) != 0 && !inBattle && ++aPresses >= 3 && next < encounters.Count)
                {
                    memory[0x3254F4AC] = Enc(encounters[next++]);
                    inBattle = true;
                }
            }
        }
    });
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 4000);
    listener.Start();
    _ = Task.Run(() =>
    {
        using var client = listener.AcceptTcpClient();
        var s = client.GetStream();
        void Send(string payload)
        {
            var sum = (payload.Sum(c => (int)c) & 0xFF).ToString("x2");
            var b = System.Text.Encoding.ASCII.GetBytes($"${payload}#{sum}");
            s.Write(b, 0, b.Length);
        }
        while (!cts.IsCancellationRequested)
        {
            int c;
            try { c = s.ReadByte(); } catch { break; }
            if (c < 0) break;
            if (c == 0x03) { Send("T02"); continue; }
            if (c != '$') continue;
            var sb = new System.Text.StringBuilder();
            while ((c = s.ReadByte()) != '#') sb.Append((char)c);
            s.ReadByte(); s.ReadByte(); s.WriteByte((byte)'+');
            var cmd = sb.ToString();
            if (cmd.StartsWith("qSupported")) Send("PacketSize=400;multiprocess+");
            else if (cmd == "!") Send("OK");
            else if (cmd.StartsWith("qXfer:osdata:read:processes"))
                Send("l<?xml version=\"1.0\"?><osdata type=\"processes\"><item><column name=\"pid\">0x10</column><column name=\"command\">pm</column></item>" +
                     "<item><column name=\"pid\">0x2b</column><column name=\"command\">momiji</column><column name=\"title\">00040000001B5100</column></item></osdata>");
            else if (cmd.StartsWith("vAttach")) Send("T05");
            else if (cmd.StartsWith("vCont")) { }
            else if (cmd.StartsWith("D")) Send("OK");
            else if (cmd.StartsWith("m"))
            {
                var parts = cmd[1..].Split(',');
                uint addr = Convert.ToUInt32(parts[0], 16); int len = Convert.ToInt32(parts[1], 16);
                var outb = new byte[len];
                lock (memory)
                    foreach (var (a, data) in memory)
                        for (int i = 0; i < len; i++)
                        {
                            long k = addr + i - (long)a;
                            if (k >= 0 && k < data.Length) outb[i] = data[k];
                        }
                Send(Convert.ToHexString(outb).ToLowerInvariant());
            }
            else Send("");
        }
    });

    var bot = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions
    {
        Host = "127.0.0.1", Mode = ShinyForge.Services.ThreeDS.Hunt3DSMode.Auto, ResetWaitMs = 500,
        LogFile = Path.Combine(work, "3ds_test_encounters.csv"),
    });
    if (File.Exists(Path.Combine(work, "3ds_test_encounters.csv"))) File.Delete(Path.Combine(work, "3ds_test_encounters.csv"));
    var shinySeen = false;
    bot.Log += s => Console.WriteLine("   3DS: " + s.Replace("\n", "\n        "));
    bot.Encounter += (pk, shiny) => shinySeen |= shiny;
    var game = bot.Connect("3ds_umoon");
    Check(game.Name == "Pokémon Ultra Moon", $"game detected from the process list: {game.Name}");
    Check(bot.Trainer.Name == "Dom" && bot.Trainer.TID == 12345, $"trainer read: {bot.Trainer.Name} {bot.Trainer.TID}/{bot.Trainer.SID}");
    var run = Task.Run(() => bot.Run(new CancellationTokenSource(TimeSpan.FromMinutes(3)).Token));
    run.Wait(TimeSpan.FromMinutes(3.5));
    bot.Close();
    cts.Cancel(); udp.Dispose(); listener.Stop();
    var rows = File.ReadAllLines(Path.Combine(work, "3ds_test_encounters.csv"));
    Check(shinySeen && next == 3, $"bot soft-reset through {next} encounters ({resets} resets) and stopped on the shiny");
    Check(rows.Length == 4, $"encounter log has {rows.Length - 1} rows: {string.Join(" | ", rows.Skip(1).Select(r => string.Join(",", r.Split(',').Skip(3).Take(3))))}");
}

if (tests.Contains("steer"))
{
    // ---- Steering along a taught path by the player's position, on a simulated map: the camera is turned (stick right
    // walks diagonally), a wall blocks part of the way, and the player gets shoved far off the path once. The player must
    // stay on the taught path, get round the wall, come back after the shove, and walk the path end to end.
    const double speed = 40;                                         // world units per second at full tilt
    double ang = 0.6;                                                // camera turn
    (double X, double Z) World(double sx, double sy) => (speed * (sx * Math.Cos(ang) + sy * Math.Sin(ang)), speed * (sx * Math.Sin(ang) - sy * Math.Cos(ang)));
    // the taught path: an L through the grass (0,0) -> (200,0) -> (200,150), with wobble like a hand on the stick
    var taughtPath = new List<ShinyForge.Services.ThreeDS.PathPoint>();
    for (int k = 0; k <= 40; k++) taughtPath.Add(new((float)(k * 5), (float)(Math.Sin(k * 0.7) * 3)));
    for (int k = 1; k <= 30; k++) taughtPath.Add(new((float)(200 + Math.Sin(k) * 3), (float)(k * 5)));
    // the stick map, measured as the hunt does: tilt right and up and watch the position
    var r = World(1, 0); var u = World(0, 1);
    var map = new ShinyForge.Services.ThreeDS.StickMap(r.X, r.Z, u.X, u.Z);
    var (tx, ty) = map.Stick(World(0.3, -0.8).X, World(0.3, -0.8).Z);
    Check(map.Valid && Math.Abs(map.Speed - speed) < 0.01 && Math.Abs(tx - 0.375) < 1e-6 && Math.Abs(ty + 1) < 1e-6,
          $"stick map: a direction on the map turns back into the stick that walks it ({tx:0.###}, {ty:0.###})");
    // the same map fitted from a teaching recording (stick samples + positions)
    var samples = new List<(long, double, double, ShinyForge.Services.ThreeDS.PathPoint)>();
    double fx = 0, fz = 0; var rnd = new Random(7);
    for (int k = 0; k < 120; k++)
    {
        double sx = Math.Round(Math.Sin(k * 0.13) * 1.0, 2), sy = Math.Round(Math.Cos(k * 0.21), 2);
        samples.Add((k * 100L, sx, sy, new((float)fx, (float)fz)));
        var w = World(sx, sy); fx += w.X * 0.1 + rnd.NextDouble() * 0.2 - 0.1; fz += w.Z * 0.1 + rnd.NextDouble() * 0.2 - 0.1;
    }
    var fit = ShinyForge.Services.ThreeDS.StickMap.Fit(samples);
    Check(fit != null && Math.Abs(fit.Rx - map.Rx) < 2 && Math.Abs(fit.Uz - map.Uz) < 2, $"stick map learned from the teaching walk (R {fit?.Rx:0.0},{fit?.Rz:0.0} U {fit?.Ux:0.0},{fit?.Uz:0.0} vs {map.Rx:0.0},{map.Rz:0.0} {map.Ux:0.0},{map.Uz:0.0})");

    // measured on the spot with a wall: "up" slid along it (nearly the same line as right), or was blocked - up is made
    // from right (a right angle, the game's way round), and right from up
    {
        var slid = ShinyForge.Services.ThreeDS.StickMap.FromAxes((r.X, r.Z), (r.X * 0.35 + 1, r.Z * 0.35), null);
        var noRight = ShinyForge.Services.ThreeDS.StickMap.FromAxes(null, (u.X, u.Z), null);
        bool Near(ShinyForge.Services.ThreeDS.StickMap? m) => m != null && Math.Abs(m.Rx - map.Rx) < 0.5 && Math.Abs(m.Rz - map.Rz) < 0.5 && Math.Abs(m.Ux - map.Ux) < 0.5 && Math.Abs(m.Uz - map.Uz) < 0.5;
        Check(map.Mirrored && Near(slid) && Near(noRight),
              $"a stick direction that slid along a wall or was blocked is made from the other one (U {slid?.Ux:0.0},{slid?.Uz:0.0} / R {noRight?.Rx:0.0},{noRight?.Rz:0.0})");
    }
    // walking one diagonal only shows one direction of the stick: that fit must be refused, not trusted
    var oneLine = new List<(long, double, double, ShinyForge.Services.ThreeDS.PathPoint)>();
    fx = 0; fz = 0;
    for (int k = 0; k < 60; k++)
    {
        oneLine.Add((k * 100L, 0.7, 0.7, new((float)fx, (float)fz)));
        var w = World(0.7, 0.7); fx += w.X * 0.1 + rnd.NextDouble() * 0.4 - 0.2; fz += w.Z * 0.1 + rnd.NextDouble() * 0.4 - 0.2;
    }
    var lineFit = ShinyForge.Services.ThreeDS.StickMap.Fit(oneLine);
    Check(lineFit != null && Math.Abs(lineFit.Rx - map.Rx) < 2 && Math.Abs(lineFit.Rz - map.Rz) < 2 && Math.Abs(lineFit.Ux - map.Ux) < 2 && Math.Abs(lineFit.Uz - map.Uz) < 2,
          $"a teaching walk along one line still gives the stick map (a turn and a speed: R {lineFit?.Rx:0.0},{lineFit?.Rz:0.0} U {lineFit?.Ux:0.0},{lineFit?.Uz:0.0})");
    // sliding along a wall for a few seconds (the stick pushes into it, the player moves along it) mustn't twist the map
    {
        var lw = new ShinyForge.Services.ThreeDS.StickLearner(map);
        double wallX = 1, wallZ = 0;                                   // the wall runs along x
        for (int k = 0; k < 60; k++)
        {
            var (sx, sy) = map.Stick(0.6, 1);                              // pushing up-right into it
            var w = World(sx, sy);
            var along = w.X * wallX + w.Z * wallZ;
            lw.Add(sx, sy, along * wallX, along * wallZ);
        }
        double Ang(ShinyForge.Services.ThreeDS.StickMap m) => Math.Abs(Math.Atan2(m.Rz, m.Rx) - Math.Atan2(map.Rz, map.Rx)) * 180 / Math.PI;
        Check(Ang(lw.Current) < 15 && Math.Abs(lw.Current.Speed - speed) < speed * 0.3 && lw.Current.Mirrored == map.Mirrored,
              $"sliding along a wall doesn't twist the learned stick map (off by {Ang(lw.Current):0.0} degrees, speed {lw.Current.Speed:0.0}, {lw.Rejected} of 60 steps left out)");
    }

    var steer = new ShinyForge.Services.ThreeDS.PathSteer(taughtPath, speed * 0.25);
    var pos = new ShinyForge.Services.ThreeDS.PathPoint(2, 1);
    long now = 0;
    double worstOn = 0, worstAfterShove = 0, nearCorner = double.MaxValue; int ends = 0, lastEnd = -1; bool shoved = false; long shoveAt = 0;
    var traceOff = new List<double>();
    var notes = new List<string>();
    for (int tick = 0; tick < 1500; tick++, now += 100)
    {
        var (target, note) = steer.Next(pos, now);
        if (note != null) notes.Add(note);
        var (sx, sy) = map.Stick(target.X - pos.X, target.Z - pos.Z);
        var w = World(sx, sy);
        double nx = pos.X + w.X * 0.1, nz = pos.Z + w.Z * 0.1;
        if (nx > 115 && nx < 135 && nz > -8 && nz < 8) { nx = pos.X; nz = pos.Z; }   // a rock sitting on the path
        pos = new((float)nx, (float)nz);
        if (tick == 700) { pos = new(pos.X + 60, pos.Z - 70); shoved = true; shoveAt = now; }   // pushed far off (a slope, a cutscene)
        var off = steer.DistanceFromPath(pos);
        if (shoved && now - shoveAt > 4000) worstAfterShove = Math.Max(worstAfterShove, off);
        else if (!shoved) worstOn = Math.Max(worstOn, off);
        if (!shoved && pos.DistanceTo(new(125, 0)) > 35) { traceOff.Add(off); nearCorner = Math.Min(nearCorner, pos.DistanceTo(new(200, 0))); }
        var end = pos.DistanceTo(taughtPath[0]) < 15 ? 0 : pos.DistanceTo(taughtPath[^1]) < 15 ? 1 : -1;
        if (end >= 0 && end != lastEnd) { ends++; lastEnd = end; }
    }
    Check(worstOn <= steer.OffPath, $"stays on the taught path while walking it (furthest {worstOn:0.0} units, limit {steer.OffPath:0.0})");
    Check(notes.Any(n => n.StartsWith("Blocked")), $"a wall is noticed and stepped round ({notes.Count(n => n.StartsWith("Blocked"))} time(s))");
    Check(notes.Any(n => n.StartsWith("Off the taught path")) && notes.Any(n => n.StartsWith("Back on")) && worstAfterShove <= steer.OffPath,
          $"shoved off the path, it steers back and stays (furthest afterwards {worstAfterShove:0.0})");
    Check(ends >= 4, $"walks the path end to end and back ({ends} ends reached in 150 s)");
    traceOff.Sort();
    var p95 = traceOff.Count == 0 ? 99 : traceOff[(int)(traceOff.Count * 0.95)];
    Check(p95 <= 3 && nearCorner <= 5, $"traces the taught line itself, corner included (95 % within {p95:0.0} units, closest to the corner {nearCorner:0.0})");

    // the real route: out and back over almost the same ground, and a battle every 3 seconds (the hunt starts again
    // where it stands after each one). It must keep its place - not jump to the other pass - and walk the whole route
    // over and over; a loop is walked round and round
    foreach (var loop in new[] { false, true })
    {
        var route = new List<ShinyForge.Services.ThreeDS.PathPoint>();
        if (!loop)
        {
            for (int k = 0; k <= 40; k++) route.Add(new(k * 5, 0));
            for (int k = 40; k >= 4; k--) route.Add(new(k * 5, 7));                 // back 7 units beside the way out (not quite to the start)
        }
        else
            for (int k = 0; k <= 60; k++) route.Add(new((float)(100 + 80 * Math.Cos(k * Math.PI * 2 / 60)), (float)(80 * Math.Sin(k * Math.PI * 2 / 60))));
        var st = new ShinyForge.Services.ThreeDS.PathSteer(route, speed * 0.25);
        var q = route[0];
        var jumps = 0; double worstR = 0; var visits = new List<int>();
        for (int tick = 0; tick < 1800; tick++)
        {
            long t = tick * 100L;
            if (tick % 30 == 0 && tick > 0)
            {
                var before = st.Progress;
                st.Start(q, t);                                                       // after a battle
                if (Math.Abs(st.Progress - before) > st.Lookahead * 6 && !(loop && Math.Abs(Math.Abs(st.Progress - before) - st.Length) < st.Lookahead * 6)) jumps++;
            }
            var (target, _) = st.Next(q, t);
            var (sx, sy) = map.Stick(target.X - q.X, target.Z - q.Z);
            var w = World(sx, sy);
            q = new((float)(q.X + w.X * 0.1), (float)(q.Z + w.Z * 0.1));
            worstR = Math.Max(worstR, st.DistanceFromPath(q));
            // which part of the route it's on: 0 = start, 1 = far end (x = 200 / the far side of the loop)
            var part = q.X < 30 ? 0 : q.X > 170 ? 1 : -1;
            if (part >= 0 && (visits.Count == 0 || visits[^1] != part)) visits.Add(part);
        }
        Check(jumps == 0 && visits.Count >= 6 && worstR < st.OffPath && (!loop || st.Closed) && st.Laps >= (loop ? 4 : 3),
              $"{(loop ? "a loop is walked round and round" : "an out-and-back route over the same ground is walked whole, over and over")} through a battle every 3 s " +
              $"({jumps} jumps to another part, {visits.Count} ends reached, {st.Laps} laps, furthest {worstR:0.0})");
    }

    // the hunt starts with a badly wrong stick map (camera turned 50 degrees more, speed off by a fifth): learning from its own
    // steps it must still trace the path
    {
        var bad0 = World(1, 0); var bad1 = World(0, 1);
        double ca = Math.Cos(0.9), sa = Math.Sin(0.9);
        var wrong = new ShinyForge.Services.ThreeDS.StickMap((bad0.X * ca - bad0.Z * sa) * 1.2, (bad0.X * sa + bad0.Z * ca) * 1.2,
                                                             (bad1.X * ca - bad1.Z * sa) * 1.2, (bad1.X * sa + bad1.Z * ca) * 1.2);
        var learner = new ShinyForge.Services.ThreeDS.StickLearner(wrong);
        var steer2 = new ShinyForge.Services.ThreeDS.PathSteer(taughtPath, speed * 0.25);
        var q = new ShinyForge.Services.ThreeDS.PathPoint(2, 1);
        var late = new List<double>(); double worst2 = 0;
        for (int tick = 0; tick < 900; tick++)
        {
            var (target, _) = steer2.Next(q, tick * 100L);
            var (sx, sy) = learner.Current.Stick(target.X - q.X, target.Z - q.Z);
            var w = World(sx, sy);
            var nq = new ShinyForge.Services.ThreeDS.PathPoint((float)(q.X + w.X * 0.1), (float)(q.Z + w.Z * 0.1));
            learner.Add(sx, sy, (nq.X - q.X) / 0.1, (nq.Z - q.Z) / 0.1);
            q = nq;
            var off = steer2.DistanceFromPath(q);
            worst2 = Math.Max(worst2, off);
            if (tick > 150) late.Add(off);
        }
        late.Sort();
        var lp = late[(int)(late.Count * 0.95)];
        Check(worst2 <= steer2.OffPath * 2 && lp <= 3, $"a wrong stick map is corrected while walking (worst {worst2:0.0}, then 95 % within {lp:0.0}; learned speed {learner.Current.Speed:0.0} vs {speed})");
    }
}

if (tests.Contains("screen7"))
{
    // ---- Sun / Moon / Ultra Sun / Ultra Moon screens from 3DS Capture: real frames from a 3DS running Ultra Moon, named
    // <expected state>-<n>_top.png / _bot.png (SF_FRAMES3DS=<folder> prints the reading of any other folder's frames)
    var dir = Environment.GetEnvironmentVariable("SF_FRAMES3DS") ?? Path.Combine(AppContext.BaseDirectory, "frames3ds");
    var tops = Directory.Exists(dir) ? Directory.GetFiles(dir, "*_top.png").OrderBy(f => f).ToList() : new List<string>();
    Check(tops.Count > 0, $"3DS frames in {dir}: {tops.Count}");
    foreach (var t in tops)
    {
        var name = Path.GetFileName(t)[..^"_top.png".Length];
        var b = t[..^"_top.png".Length] + "_bot.png";
        var r = ShinyForge.Services.ThreeDS.Screen7.Read(
            ShinyForge.Services.ThreeDS.Frame.Load(t, 400, 240), File.Exists(b) ? ShinyForge.Services.ThreeDS.Frame.Load(b, 320, 240) : null);
        var want = name.Split('-')[0];
        var shown = $"{r.State}{(r.RunSelected ? " (RUN selected)" : "")} [{r.Why}]";
        if (Enum.TryParse<ShinyForge.Services.ThreeDS.ScreenState>(want.Replace("run", ""), true, out var st) && name.Contains('-'))
            Check(r.State == st && r.RunSelected == want.EndsWith("run"), $"{name}: {shown}");
        else Console.WriteLine($"      {name}: {shown}");
    }
}

if (tests.Contains("sflink") || tests.Contains("inspect3ds"))
{
    int powerOffs = 0;
    // ---- Simulated ShinyForge Link (the protocol of ThreeDS/sflink/source/main.c) on TCP 4960: controller states go to a fake
    // Rosalina, memory is a dictionary. Checks the client, console-timed input, memory tools, freezes, cheats, the release on
    // disconnect, and a whole Ultra Moon hunt through the Link (no debugger on 4000, no UDP 4950 from the computer).
    const uint Magic = 0x314C4653;
    var neutral = new byte[] { 0xFF, 0x0F, 0, 0, 0, 0, 0, 0x02, 0xFF, 0xF7, 0x7F, 0, 0x81, 0, 0x80, 0x80, 0, 0, 0, 0 };
    var mem = new Dictionary<uint, byte[]>();                     // region start -> bytes
    short userPadX = 0, userPadY = 0;                             // the circle pad the "user" holds (seen in the game's HID page)
    var states = new List<(long Ms, byte[] State)>();             // what "Rosalina" got
    var freezes = new Dictionary<uint, byte[]>();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Action<byte[]>? onState = null;
    ulong gameTid = 0x00040000001B5100;                           // Ultra Moon
    var simTime = new DateTime(2026, 12, 2, 12, 0, 0);
    (ulong Tid, byte Media)? rebootedTo = null;
    bool keepAwake = true;
    int pings = 0;
    System.Net.Sockets.TcpClient? current = null;                // the connected computer (closed on purpose to test reconnects)
    void Cut() { try { current?.Client.Close(); } catch { } }
    const uint HidPage = 0x10002000;
    (uint Pid, uint Hid, uint MaxMs)? recArgs = null;
    void SetState(byte[] s) { lock (states) states.Add((sw.ElapsedMilliseconds, s.ToArray())); onState?.Invoke(s); }
    // after a soft reset the real Ultra Moon refuses reads of its high heap (the live party) with 0xD9001818 until the save loads
    int titleScreen = 0, titleRefusals = 0;
    bool Access(uint addr, byte[] buf, bool write)
    {
        lock (mem)
            foreach (var (start, data) in mem)
                if (addr >= start && addr + buf.Length <= start + data.Length)
                {
                    if (write) buf.CopyTo(data, addr - start); else data.AsSpan((int)(addr - start), buf.Length).CopyTo(buf);
                    return true;
                }
        return false;
    }
    var linkListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, ShinyForge.Services.ThreeDS.ShinyForgeLink.Port);
    linkListener.Start();
    var linkCts = new CancellationTokenSource();
    _ = Task.Run(async () =>   // freezes, like the sysmodule's input thread every 48 ms
    {
        while (!linkCts.IsCancellationRequested)
        {
            lock (freezes) foreach (var (a, v) in freezes) Access(a, v.ToArray(), true);
            await Task.Delay(48);
        }
    });
    _ = Task.Run(() =>
    {
        while (!linkCts.IsCancellationRequested)
        {
            System.Net.Sockets.TcpClient c;
            try { c = linkListener.AcceptTcpClient(); } catch { break; }
            using var client = c;
            current = c;
            var s = client.GetStream();
            byte[] ReadN(int n) { var b = new byte[n]; int got = 0; while (got < n) { var k = s.Read(b, got, n - got); if (k <= 0) throw new IOException("gone"); got += k; } return b; }
            try
            {
                while (true)
                {
                    var h = ReadN(16);
                    if (BitConverter.ToUInt32(h, 0) != Magic) break;
                    var cmd = BitConverter.ToUInt16(h, 4);
                    var seq = BitConverter.ToUInt32(h, 8);
                    var p = ReadN(BitConverter.ToInt32(h, 12));
                    int result = 0;
                    var outp = new List<byte>();
                    switch (cmd)
                    {
                        case 0x01: case 0x05:
                            outp.AddRange(BitConverter.GetBytes(4u)); outp.AddRange(BitConverter.GetBytes(0x0D050000u)); outp.AddRange(BitConverter.GetBytes(0x02340000u));
                            outp.AddRange(new byte[] { 1, 1, 87, 0 });
                            outp.AddRange(BitConverter.GetBytes(gameTid)); outp.AddRange(BitConverter.GetBytes(gameTid == 0 ? 0u : 0x2Bu));
                            outp.AddRange(new byte[] { 3, (byte)(keepAwake ? 1 : 0), (byte)freezes.Count, 0 });
                            outp.AddRange(BitConverter.GetBytes((ulong)(simTime - new DateTime(2000, 1, 1)).TotalMilliseconds));
                            break;
                        case 0x06: Interlocked.Increment(ref pings); break;
                        case 0x02: SetState(p[..20]); break;
                        case 0x04: SetState(neutral); break;
                        case 0x03:
                        {
                            var count = BitConverter.ToInt32(p, 0); var keepLast = (BitConverter.ToUInt32(p, 4) & 1) != 0;
                            for (int i = 0; i < count; i++)
                            {
                                SetState(p.AsSpan(8 + i * 24, 20).ToArray());
                                Thread.Sleep(BitConverter.ToInt32(p, 8 + i * 24 + 20));
                            }
                            if (!keepLast) SetState(neutral);
                            break;
                        }
                        case 0x10:
                            outp.AddRange(BitConverter.GetBytes(2u));
                            outp.AddRange(BitConverter.GetBytes(0x10u)); outp.AddRange(System.Text.Encoding.ASCII.GetBytes("pm\0\0\0\0\0\0")); outp.AddRange(BitConverter.GetBytes(0x0004013000001202ul));
                            outp.AddRange(BitConverter.GetBytes(0x2Bu)); outp.AddRange(System.Text.Encoding.ASCII.GetBytes("momiji\0\0")); outp.AddRange(BitConverter.GetBytes(gameTid));
                            break;
                        case 0x11:
                        {
                            var buf = new byte[BitConverter.ToInt32(p, 8)];
                            if (BitConverter.ToUInt32(p, 4) == HidPage)
                            {   // the game's HID page: a running tick and an index 0-7
                                BitConverter.GetBytes(sw.ElapsedTicks + 1).CopyTo(buf, 0);
                                var hidIdx = (int)(sw.ElapsedMilliseconds / 16 % 8);
                                BitConverter.GetBytes((uint)hidIdx).CopyTo(buf, 0x10);
                                if (buf.Length >= 0x28 + hidIdx * 0x10 + 16)
                                { BitConverter.GetBytes(userPadX).CopyTo(buf, 0x28 + hidIdx * 0x10 + 12); BitConverter.GetBytes(userPadY).CopyTo(buf, 0x28 + hidIdx * 0x10 + 14); }
                                outp.AddRange(buf);
                            }
                            else if (BitConverter.ToUInt32(p, 0) is not (0 or 0x2B)) result = unchecked((int)0xE0000002);
                            else if (titleScreen > 0 && BitConverter.ToUInt32(p, 4) >= 0x33F00000) { result = unchecked((int)0xD9001818); titleRefusals++; }
                            else if (!Access(BitConverter.ToUInt32(p, 4), buf, false)) result = unchecked((int)0xE0000003);
                            else outp.AddRange(buf);
                            break;
                        }
                        case 0x12:
                            if (!Access(BitConverter.ToUInt32(p, 4), p[8..], true)) result = unchecked((int)0xE0000003);
                            break;
                        case 0x13:
                            lock (mem)
                            {
                                outp.AddRange(BitConverter.GetBytes((uint)mem.Count));
                                outp.Clear();
                                outp.AddRange(BitConverter.GetBytes((uint)mem.Count + 1));
                                foreach (var (a, d) in mem.OrderBy(m => m.Key))
                                { outp.AddRange(BitConverter.GetBytes(a)); outp.AddRange(BitConverter.GetBytes((uint)d.Length)); outp.AddRange(BitConverter.GetBytes(3u)); outp.AddRange(BitConverter.GetBytes(5u)); }
                                outp.AddRange(BitConverter.GetBytes(HidPage)); outp.AddRange(BitConverter.GetBytes(0x1000u)); outp.AddRange(BitConverter.GetBytes(1u)); outp.AddRange(BitConverter.GetBytes(6u));
                            }
                            break;
                        case 0x14: lock (freezes) freezes[BitConverter.ToUInt32(p, 4)] = p[8..]; break;
                        case 0x15: lock (freezes) { var a = BitConverter.ToUInt32(p, 0); if (a == 0) freezes.Clear(); else freezes.Remove(a); } break;
                        case 0x22: outp.AddRange(BitConverter.GetBytes((ulong)(simTime - new DateTime(2000, 1, 1)).TotalMilliseconds)); break;
                        case 0x23: simTime = new DateTime(2000, 1, 1).AddMilliseconds(BitConverter.ToInt64(p, 0)); break;
                        case 0x24: rebootedTo = (BitConverter.ToUInt64(p, 0), p[8]); break;
                        case 0x25: keepAwake = p[0] != 0; break;
                        case 0x21: powerOffs++; break;
                        case 0x20: break;
                        case 0x30:
                            recArgs = (BitConverter.ToUInt32(p, 0), BitConverter.ToUInt32(p, 4), BitConverter.ToUInt32(p, 8));
                            SetState(neutral);
                            break;
                        case 0x31:
                            // the player: waits 0.3 s, walks up 1 s, runs (B) right 0.7 s, taps the D-pad Down, stops
                            var rec = new (uint Ms, uint Btn, short X, short Y)[] { (0, 0, 0, 0), (300, 0, 0, 152), (1300, 2, 152, 0), (2000, 0x80, 0, 0), (2200, 0, 0, 0) };
                            outp.AddRange(BitConverter.GetBytes((uint)rec.Length)); outp.AddRange(BitConverter.GetBytes(2u)); outp.AddRange(BitConverter.GetBytes(3000u));
                            foreach (var x in rec) { outp.AddRange(BitConverter.GetBytes(x.Ms)); outp.AddRange(BitConverter.GetBytes(x.Btn)); outp.AddRange(BitConverter.GetBytes(x.X)); outp.AddRange(BitConverter.GetBytes(x.Y)); }
                            break;
                        default: result = unchecked((int)0xE0000005); break;
                    }
                    var r = new List<byte>();
                    r.AddRange(BitConverter.GetBytes(Magic)); r.AddRange(BitConverter.GetBytes(cmd)); r.AddRange(new byte[2]);
                    r.AddRange(BitConverter.GetBytes(seq)); r.AddRange(BitConverter.GetBytes(result)); r.AddRange(BitConverter.GetBytes(outp.Count));
                    r.AddRange(outp);
                    s.Write(r.ToArray());
                }
            }
            catch { }
            SetState(neutral);   // the sysmodule releases everything when the computer goes away
        }
    });

    using (var link = ShinyForge.Services.ThreeDS.ShinyForgeLink.Connect("127.0.0.1"))
    {
        var st = link.Hello;
        Check(st.Protocol == 4 && st.LumaText == "13.5" && st.IsNew3DS && st.InputRedirectionOn && st.BatteryPercent == 87 && st.GameTitleId == gameTid && st.GamePid == 0x2B,
              $"status: Luma {st.LumaText}, battery {st.BatteryPercent}%, game {st.GameTitleId:X16} pid {st.GamePid}, IR {(st.InputRedirectionOn ? "on" : "off")}");

        // ---- Teach movement: record the player's own input on the 3DS, keep the circle pad and B, replay it in pieces
        {
            var hid = link.FindHidPage();
            Check(link.CanRecord && hid == HidPage, $"recording: the game's HID page is found ({hid:X8})");
            link.StartRecording(hid!.Value, 60_000);
            Check(recArgs == (0u, HidPage, 60_000u), $"recording starts on the 3DS for the game with the HID page and the time limit ({recArgs})");
            var rec = link.StopRecording();
            Check(rec.Samples.Count == 5 && rec.TotalMs == 3000 && rec.Samples[1] == new ShinyForge.Services.ThreeDS.InputSample(300, 0, 0, 152)
                  && rec.Samples[2].Buttons == ShinyForge.Services.ThreeDS.N3DSButton.B, $"recording comes back: {rec.Samples.Count} changes over {rec.TotalMs} ms");
            var tm = ShinyForge.Services.ThreeDS.TaughtMovement.From(rec, "um");
            Check(tm.Steps.Count == 2 && tm.Steps[0] == new ShinyForge.Services.ThreeDS.TaughtMovement.Step(1000, 0, 0, 152)
                  && tm.Steps[1] == new ShinyForge.Services.ThreeDS.TaughtMovement.Step(700, ShinyForge.Services.ThreeDS.N3DSButton.B, 152, 0)
                  && tm.Dropped.SequenceEqual(new[] { "Down" }) && tm.HasMovement,
                  $"taught movement: idle trimmed, D-pad left out, running kept - {tm.Describe()}");
            var chunks = tm.Chunks(250);
            Check(chunks.Count == 7 && chunks.All(c => c.Sum(x => x.Milliseconds) <= 250) && chunks.Sum(c => c.Sum(x => x.Milliseconds)) == 1700,
                  $"replayed in {chunks.Count} quarter-second pieces of 1.7 s in all (an encounter is checked after each)");
            var up = ShinyForge.Services.ThreeDS.TaughtMovement.StateOf(tm.Steps[0]);
            var walkBack = ShinyForge.Services.ThreeDS.TaughtMovement.Reversed(chunks[0]);
            var padUp = BitConverter.ToUInt32(up, 8); var padBack = BitConverter.ToUInt32(walkBack[0].State, 8);
            Check(((padUp >> 12) & 0xFFF) > 0x800 && ((padBack >> 12) & 0xFFF) < 0x800 && (padBack & 0xFFF) == (0x1000 - (padUp & 0xFFF) & 0xFFF)
                  && ShinyForge.Services.ThreeDS.TaughtMovement.Reversed(walkBack).Zip(chunks[0]).All(z => z.First.State.SequenceEqual(z.Second.State)),
                  $"walking a piece walkBack points the stick the other way (up {padUp:X6} → walkBack {padBack:X6})");
            var json = System.Text.Json.JsonSerializer.Serialize(tm);
            var again = System.Text.Json.JsonSerializer.Deserialize<ShinyForge.Services.ThreeDS.TaughtMovement>(json)!;
            Check(again.Steps.SequenceEqual(tm.Steps) && again.GameId == "um", "a taught movement saves and loads (JSON)");
            var player = new ShinyForge.Services.ThreeDS.InputRedirection("127.0.0.1", link);
            lock (states) states.Clear();
            player.Play(chunks[3]);
            List<(long Ms, byte[] State)> played;
            lock (states) played = states.ToList();
            Check(played.Any(x => BitConverter.ToUInt32(x.State, 8) == padUp) && played[^1].State.SequenceEqual(neutral),
                  $"a piece plays on the 3DS through the Link and lets go after ({played.Count} states)");
            player.Dispose();
        }

        // console-timed press: A held ~150 ms, then released, every packet the same layout as stock InputRedirection
        var udpRef = new ShinyForge.Services.ThreeDS.InputRedirection("127.0.0.1");
        var input = new ShinyForge.Services.ThreeDS.InputRedirection("127.0.0.1", link);
        Check(input.ViaLink, "the controller goes through the Link when it runs");
        lock (states) states.Clear();
        input.Press(ShinyForge.Services.ThreeDS.N3DSButton.A, 150, 100);
        List<(long Ms, byte[] State)> got;
        lock (states) got = states.ToList();
        var aDown = got.FindIndex(x => BitConverter.ToUInt32(x.State, 0) == 0xFFE);
        var aUp = got.FindIndex(aDown + 1, x => BitConverter.ToUInt32(x.State, 0) == 0xFFF);
        var held = aDown >= 0 && aUp > aDown ? got[aUp].Ms - got[aDown].Ms : -1;
        Check(got.Count == 2 && held is >= 140 and <= 260, $"Press(A) is one macro of 2 steps on the 3DS: A held {held} ms then released ({got.Count} state(s))");
        Check(got.All(x => x.State.Skip(4).SequenceEqual(neutral.Skip(4))), "the press leaves touch, circle pad, C-stick and HOME neutral");

        lock (states) states.Clear();
        input.Hold("ZR"); input.Hold("DPADUP"); input.CirclePad(1, 0);
        byte[] last; lock (states) last = states[^1].State;
        Check(BitConverter.ToUInt32(last, 0) == (0xFFFu & ~(uint)ShinyForge.Services.ThreeDS.N3DSButton.Up) && last[13] == 4 && BitConverter.ToUInt32(last, 8) != 0x007FF7FF,
              $"held ZR + Up + circle pad right reach the 3DS acknowledged ({Convert.ToHexString(last)})");
        input.ReleaseAll();
        lock (states) last = states[^1].State;
        Check(last.SequenceEqual(neutral), "ReleaseAll sends the neutral state");
        input.Hold("POWER");
        lock (states) last = states[^1].State;
        var pressed = last[16];
        input.PowerOff();
        lock (states) last = states[^1].State;
        Check(pressed == 2 && last.SequenceEqual(neutral) && powerOffs == 1, $"POWER through the Link: a press reaches the 3DS, PowerOff lets go and asks it to turn off once ({powerOffs})");

        lock (states) states.Clear();
        input.Swipe(10, 120, 300, 120, 200);
        lock (states) got = states.ToList();
        var xs = got.Where(x => (BitConverter.ToUInt32(x.State, 4) & 0x01000000) != 0).Select(x => (int)(BitConverter.ToUInt32(x.State, 4) & 0xFFF)).ToList();
        Check(xs.Count >= 10 && xs.SequenceEqual(xs.OrderBy(v => v)) && xs[0] < 200 && xs[^1] > 3700 && BitConverter.ToUInt32(got[^1].State, 4) == 0x02000000,
              $"Swipe moves the finger left to right in {xs.Count} steps on the 3DS and lifts it");
        input.Dispose();
        udpRef.Dispose();

        // memory: read / write / map / freeze
        lock (mem) { mem[0x08000000] = new byte[0x20000]; mem[0x30000000] = new byte[0x1000]; }
        var big = Enumerable.Range(0, 0x12000).Select(i => (byte)(i * 7)).ToArray();
        link.Write(0, 0x08001000, big);
        var back = link.Read(0, 0x08001000, big.Length);
        Check(back.SequenceEqual(big), $"write + read of {big.Length} bytes round-trips (split into {ShinyForge.Services.ThreeDS.ShinyForgeLink.MaxIo:X}-byte requests)");
        try { link.Read(0, 0x40000000, 4); Check(false, "reading an unmapped address fails"); }
        catch (ShinyForge.Services.ThreeDS.LinkException ex) { Check(ex.Message.Contains("isn't mapped"), "reading an unmapped address fails clearly: " + ex.Message); }
        var regions = link.Regions(0);
        Check(regions.Count == 3 && regions[0].Perm == "RW-" && regions[0].State == "Private" && regions[1].Start == 0x30000000 && regions[2] is { Perm: "R--", State: "Shared" }, $"memory map: {string.Join(", ", regions.Select(r => $"{r.Start:X8}-{r.End:X8} {r.Perm} {r.State}"))}");
        link.Freeze(0, 0x30000010, new byte[] { 0x0F, 0x27 });
        lock (mem) mem[0x30000000][0x10] = 0;   // the game changes it...
        Thread.Sleep(150);
        Check(link.Read(0, 0x30000010, 2).SequenceEqual(new byte[] { 0x0F, 0x27 }) && link.Status().FrozenValues == 1, "a frozen value is put back by the 3DS");
        link.Unfreeze();
        Check(link.Status().FrozenValues == 0, "Unfreeze clears every frozen value");

        // Action Replay codes, run from the computer through the Link
        var codes = ShinyForge.Services.ThreeDS.ActionReplay.Parse("""
            [Max money + loop]
            08000100 0098967F
            D3000000 08000200
            C0000000 00000004
            20000000 000000AA
            DC000000 00000001
            D2000000 00000000
            58000100 0098967F
            18000300 00001234
            D0000000 00000000
            58000100 00000001
            18000302 00005678
            D2000000 00000000
            """);
        var writes = ShinyForge.Services.ThreeDS.ActionReplay.Run(codes, (a, n) => link.Read(0, a, n), (a, b) => link.Write(0, a, b));
        var m = link.Read(0, 0x08000100, 0x210);
        Check(codes.Count == 12 && BitConverter.ToUInt32(m, 0) == 9999999 && m[0x100..0x104].All(b => b == 0xAA) && m[0x104] != 0xAA &&
              BitConverter.ToUInt16(m, 0x200) == 0x1234 && BitConverter.ToUInt16(m, 0x202) != 0x5678,
              $"Action Replay: 32-bit write, C/DC loop of 4 bytes, true and false 32-bit ifs ({writes} writes)");
        try { ShinyForge.Services.ThreeDS.ActionReplay.Run(ShinyForge.Services.ThreeDS.ActionReplay.Parse("DD000000 00000100"), (a, n) => new byte[n], (_, _) => { }); Check(false, "key codes are refused"); }
        catch (NotSupportedException) { Check(true, "an unsupported code type (DD key code) is refused with a message"); }

        // clock, keep awake, reboot into the game
        link.SetTime(new DateTime(2027, 3, 4, 5, 6, 7));
        Check(link.GetTime() == new DateTime(2027, 3, 4, 5, 6, 7), $"3DS clock set and read back: {link.GetTime():yyyy-MM-dd HH:mm:ss}");
        link.KeepAwake(false);
        Check(!link.Status().KeepAwake, "keep-awake can be turned off");
        link.RebootToTitle(gameTid, 1);
        Check(rebootedTo == (gameTid, (byte)1), "reboot into the running game sends its title id and media");
        var procs = new ShinyForge.Services.ThreeDS.LinkMemory(link).ListProcesses();
        Check(procs.Any(p => p.Name == "momiji" && p.Raw.Contains("00040000001B5100")), "process list (name + title id) for game detection");

        // connection strength: idle pings keep the link checked; a dropped connection heals by itself, puts the held
        // buttons back and repeats the request that failed
        Thread.Sleep(4300);   // pinged at the first once-a-second check after 3 s of quiet: 3-4 s
        Check(pings >= 1, $"an idle link is pinged ({pings} ping(s) in 4.3 s) - the 3DS drops a computer that goes quiet");
        var events = new List<string>();
        link.ConnectionChanged += e => { lock (events) events.Add(e); };
        var heldX = neutral.ToArray(); heldX[1] = 0x0B;               // X held (bit 10, active low)
        link.SetState(heldX);
        Cut();
        Thread.Sleep(100);
        var after = link.Status();                                    // fails on the dead socket, reconnects, repeats
        Thread.Sleep(100);
        lock (states) last = states[^1].State;
        lock (events)
            Check(after.Protocol == 4 && link.Reconnects == 1 && events.Any(e => e.StartsWith("Lost")) && events.Any(e => e.StartsWith("Reconnected")),
                  $"a dropped connection reconnects by itself and the request still answers ({string.Join(" | ", events)})");
        Check(last.SequenceEqual(heldX), "after the reconnect the held button is put back on the 3DS");
        link.Release();
        Cut();
        Thread.Sleep(100);
        lock (states) states.Clear();
        input = new ShinyForge.Services.ThreeDS.InputRedirection("127.0.0.1", link);
        input.Press(ShinyForge.Services.ThreeDS.N3DSButton.B, 100, 50);
        lock (states) got = states.ToList();
        Check(got.Any(x => BitConverter.ToUInt32(x.State, 0) == 0xFFD) && link.Reconnects == 2, "a press on a dropped connection is sent after reconnecting");
        input.Dispose();
        link.ReconnectFor = TimeSpan.Zero;
        Cut();
        Thread.Sleep(100);
        try { link.Status(); Check(false, "with reconnects off a dropped link reports it"); }
        catch (IOException ex) { Check(ex.Message.Contains("Lost the connection"), "with reconnects off, a dropped link says so clearly: " + ex.Message); }
        link.ReconnectFor = TimeSpan.FromSeconds(10);
        link.Status();

        // safety: the computer disappears while a button is held -> the 3DS lets go
        link.SetState(neutral.Select((b, i) => i == 0 ? (byte)0xFE : b).ToArray());
    }
    Thread.Sleep(200);
    lock (states) Check(states[^1].State.SequenceEqual(neutral), "a held button is released when the computer disconnects");

    // ---- a whole Ultra Moon hunt through the Link: presses make encounters appear in memory, the bot reads them without the debugger
    var roc = Path.Combine(devFiles, @"RoCs-PC-master\RoCs-PC-master");
    SaveUtil.TryGetSaveFile($@"{roc}\25 - Gen VII - USUM Collection\Save Data\20180228134254 - Ultra Moon\00001b51\main", out var umSave);
    var pool = SaveService.Boxes(umSave!).Select(b => b.Pk).Where(p => !p.IsShiny).Take(5).Cast<PK7>().ToList();
    var rng = new Random(9);
    foreach (var p in pool) { do { p.PID = (uint)rng.Next(); } while (p.IsShiny); p.EncryptionConstant = (uint)rng.Next(); p.RefreshChecksum(); }
    var shinyMon = (PK7)pool[3].Clone(); shinyMon.SetShiny(); shinyMon.RefreshChecksum();
    var encounters = new List<PK7> { pool[0], pool[1], pool[2], shinyMon };
    byte[] Enc(PKM pk) { var b = new byte[232]; pk.WriteEncryptedDataStored(b); return b; }
    // like the real game: one big heap region holds both wild slots and the trainer block
    const uint heap = 0x30000000;
    void Poke(uint a, byte[] d) => d.CopyTo(mem[heap], (int)(a - heap));
    lock (mem)
    {
        mem.Clear();
        mem[heap] = new byte[0x4000000];   // up to 0x34000000: the USUM live party sits at 0x33F7FA44
        var trainer = new byte[4]; BitConverter.GetBytes((ushort)12345).CopyTo(trainer, 0); BitConverter.GetBytes((ushort)54321).CopyTo(trainer, 2);
        Poke(0x33012818, trainer);
        Poke(0x33012850, System.Text.Encoding.Unicode.GetBytes("Dom\0\0\0\0\0\0\0\0\0\0"));
    }

    // ---- Pokémon inspector on the 3DS: learns where Ultra Moon keeps the other 3DS's offer, then reports each new pick
    {
        var own = (PK7)pool[0].Clone();
        own.TID16 = 12345; own.SID16 = 54321; own.OriginalTrainerName = "Dom"; own.RefreshChecksum();
        byte[] Plain(PKM pk) { var d = new byte[232]; pk.WriteDecryptedDataStored(d); return d; }
        lock (mem) { Poke(0x330D9838, Enc(own)); Poke(0x31000000, Enc(pool[1])); }   // the bot's box + something already in memory
        var offerA = (PK7)pool[4].Clone(); offerA.EncryptionConstant = 0x11112222; offerA.RefreshChecksum();
        var offerB = (PK7)pool[2].Clone(); offerB.EncryptionConstant = 0x33334444; offerB.RefreshChecksum();
        const uint offerEnc = 0x32A870C8, offerDec = 0x30123450;
        var inspector = new PokemonInspector { ThreeDSHost = "127.0.0.1", Relearn = true };
        var seen = new List<PKM>();
        var statuses = new List<string>();
        var ilog = new List<string>();
        inspector.Inspected += s => { lock (seen) seen.Add(s.Pokemon); };
        inspector.Status += s => { lock (statuses) statuses.Add(s); };
        inspector.Log += s => { lock (ilog) ilog.Add(s); Console.WriteLine("   inspector: " + s); };
        using var icts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var run = inspector.RunAsync(GameVersion.UM, false, "", 0, icts.Token);
        bool Wait(Func<bool> ok, int s) { var until = DateTime.UtcNow.AddSeconds(s); while (DateTime.UtcNow < until) { if (ok()) return true; Thread.Sleep(100); } return false; }
        var step2 = Wait(() => { lock (statuses) return statuses.Any(x => x.Contains("step 2")); }, 120);
        lock (mem) { Poke(offerEnc, Enc(offerA)); Poke(offerDec, Plain(offerA)); }   // the other 3DS picks: encrypted + decrypted copy
        var gotA = Wait(() => { lock (seen) return seen.Count >= 1; }, 120);
        Check(step2 && gotA && seen[0].EncryptionConstant == offerA.EncryptionConstant,
              $"3DS inspector learns the offer: {(gotA ? ReceivedPokemon.NameOf(seen[0]) : "nothing")} (the bot's own and older Pokémon ignored)");
        var learned = ShinyForge.Services.ThreeDS.TradeOffer3DS.Learned("3ds_umoon");
        Check(learned.Contains(offerEnc) && learned.Contains(offerDec) && !learned.Contains(0x330D9838u), $"learned spots remembered: {string.Join(", ", learned.Select(a => a.ToString("X8")))}");
        lock (mem) { Poke(offerEnc, Enc(offerB)); Poke(offerDec, Plain(offerB)); }   // backs out and picks another
        var gotB = Wait(() => { lock (seen) return seen.Count >= 2; }, 10);
        Thread.Sleep(1500);
        Check(gotB && seen[1].EncryptionConstant == offerB.EncryptionConstant && seen.Count == 2, $"the next pick is reported once ({seen.Count} reports)");
        var files = Directory.GetFiles(PokemonInspector.Folder(GameVersion.UM), "*.pk7");
        Check(files.Length >= 2, $"copies saved in the Ultra Moon inspected folder ({files.Length})");
        icts.Cancel();
        try { run.Wait(5000); } catch { }

        // second session: uses the remembered spots, the offer already shown isn't reported again, a new one is
        var again = new PokemonInspector { ThreeDSHost = "127.0.0.1" };
        var seen2 = new List<PKM>();
        again.Inspected += s => { lock (seen2) seen2.Add(s.Pokemon); };
        var alog = new List<string>();
        again.Log += s => { lock (alog) alog.Add(s); };
        using var acts = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var run2 = again.RunAsync(GameVersion.UM, false, "", 0, acts.Token);
        Thread.Sleep(2500);
        var noStale = seen2.Count == 0;
        lock (mem) { Poke(offerEnc, Enc(offerA)); Poke(offerDec, Plain(offerA)); }
        var gotAgain = Wait(() => { lock (seen2) return seen2.Count >= 1; }, 10);
        lock (alog) Check(noStale && gotAgain && alog.Any(l => l.Contains("learned before")), "next time: no scan, stale offer not repeated, new pick reported");
        acts.Cancel();
        try { run2.Wait(5000); } catch { }
        lock (mem) { Poke(offerEnc, new byte[232]); Poke(offerDec, new byte[232]); Poke(0x330D9838, new byte[232]); Poke(0x31000000, new byte[232]); }

        // ---- one 3DS, no trade: the party and boxes of the running game, where PKHeX's save layout puts them next to the trainer block
        const uint tidAt = 0x33012818, boxAt = tidAt + 0x3E00, partyAt = tidAt + 0x200;
        byte[] Party(PKM pk) { var d = new byte[260]; pk.WriteEncryptedDataParty(d); return d; }
        var umGame = ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_umoon");
        ShinyForge.Services.ThreeDS.TradeOffer3DS.Remember("3ds_umoon:boxes", Array.Empty<uint>());
        lock (mem)
        {
            Poke(partyAt, Party(pool[0])); Poke(partyAt + 260, Party(pool[1])); Poke(partyAt + 6 * 260, new byte[] { 2 });
            Poke(boxAt, Enc(pool[2]));                                   // box 1 slot 1
            Poke(boxAt + (uint)(31 * 30 + 29) * 232, Enc(pool[3]));      // box 32 slot 30
            Poke(boxAt + (uint)(1 * 30 + 4) * 232, Enc(pool[4]));        // box 2 slot 5
        }
        var mine = PokemonInspector.ReadOwnAsync(GameVersion.UM, "127.0.0.1", s => Console.WriteLine("   own: " + s)).Result;
        string Where(PKM pk) => mine.FirstOrDefault(s => s.Pokemon.EncryptionConstant == pk.EncryptionConstant)?.Where ?? "missing";
        Check(mine.Count == 5 && Where(pool[0]) == "Party 1" && Where(pool[1]) == "Party 2" && Where(pool[2]) == "Box 1, slot 1"
              && Where(pool[3]) == "Box 32, slot 30" && Where(pool[4]) == "Box 2, slot 5",
              $"one 3DS: party and boxes read from the game ({string.Join(", ", mine.Select(s => s.Where + " " + ReceivedPokemon.NameOf(s.Pokemon)))})");
        // every Pokémon read gets its copy and report at once; reading again only rewrites what changed
        var umDir = PokemonInspector.Folder(GameVersion.UM);
        foreach (var f in Directory.Exists(umDir) ? Directory.GetFiles(umDir, "*", SearchOption.AllDirectories) : Array.Empty<string>()) File.Delete(f);
        var mons = mine.Select(s => s.Pokemon).ToList();
        var firstSave = PokemonInspector.SaveAll(mons, GameVersion.UM, null, null);
        var again0 = PokemonInspector.SaveAll(mons, GameVersion.UM, null, null);
        var changed = mons.Select(m => m.Clone()).ToList();
        changed[0].CurrentLevel = (byte)Math.Min(100, changed[0].CurrentLevel + 1); changed[0].RefreshChecksum();
        var again1 = PokemonInspector.SaveAll(changed, GameVersion.UM, null, null);
        // a cloned pair (same EC and PID, different data) is kept as two files, and a re-read leaves both alone
        var clone = changed[1].Clone(); clone.EncryptionConstant = changed[2].EncryptionConstant; clone.PID = changed[2].PID; clone.RefreshChecksum();
        var withClone = changed.Append(clone).ToList();
        var cloneSave = PokemonInspector.SaveAll(withClone, GameVersion.UM, null, null);
        var cloneAgain = PokemonInspector.SaveAll(withClone, GameVersion.UM, null, null);
        var clonePair = GameFolders.SameIn(umDir, clone).Count;
        Check(cloneSave == 1 && cloneAgain == 0 && clonePair == 2, $"a cloned pair is kept side by side ({cloneSave} written, then {cloneAgain}; {clonePair} files)");
        PokemonInspector.SaveAll(changed, GameVersion.UM, null, null);   // the clone left the game: its copy stays
        var pkFiles = Directory.GetFiles(umDir, "*.pk7");
        var txt = Directory.GetFiles(Path.Combine(umDir, "Reports"), "*.txt");
        Check(firstSave == 5 && again0 == 0 && again1 == 1 && pkFiles.Length == 6 && txt.Length == 6
              && pkFiles.All(f => File.Exists(Path.Combine(umDir, "Reports", Path.GetFileNameWithoutExtension(f) + ".txt"))),
              $"read Pokémon saved with reports at once ({firstSave} new, then {again0} unchanged re-read, {again1} after a level up; {pkFiles.Length} files, {txt.Length} reports)");
        // the Collection Tracker and DexTracker get the inspected Pokémon too: next to the save, each Pokémon once, own OT by the
        // trainer name typed at the start; another name = another player, with a folder of their own
        {
            var umPage = InspectedTracker.GameOf(GameVersion.UM)!;
            var gsUm = AppSettings.Current.For(umPage.Id);
            var savePathWas = gsUm.SaveFilePath;
            var umSavePath = $@"{roc}\25 - Gen VII - USUM Collection\Save Data\20180228134254 - Ultra Moon\00001b51\main";
            try
            {
                gsUm.InspectTrainerFolders.Clear(); gsUm.InspectTrainer = "";
                // a settings file from a test build (trainer names as a list) still loads - nothing else is lost
                var oldSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
                    "{\"ThreeDSIP\":\"1.2.3.4\",\"Games\":{\"um\":{\"InspectTrainers\":[\"Dom\"],\"InspectTrainer\":\"Dom\"}}}");
                Check(oldSettings?.ThreeDSIP == "1.2.3.4" && oldSettings.Games["um"].InspectTrainer == "Dom",
                      "settings with the old trainer list still load (the list is ignored)");
                foreach (var f in Directory.GetFiles(umDir, "*", SearchOption.AllDirectories)) File.Delete(f);
                var ot = umSave!.OT;
                InspectedTracker.UseTrainer(umPage, ot);
                var fromSave = Collection.FromSave(umSave, umSavePath);
                var inSave = (PK7)SaveService.Boxes(umSave).First().Pk;                 // already in the save: counted once
                var mineNew = (PK7)pool[4].Clone(); mineNew.EncryptionConstant = 0x5A5A0001; mineNew.OriginalTrainerName = ot; mineNew.TID16 = 7; mineNew.RefreshChecksum();
                var theirs = (PK7)pool[3].Clone(); theirs.EncryptionConstant = 0x5A5A0002; theirs.OriginalTrainerName = "Other"; theirs.TID16 = 1; theirs.RefreshChecksum();
                PokemonInspector.SaveAll(new PKM[] { inSave, mineNew, theirs }, GameVersion.UM, ot, null);
                int PkIn(string d) => Directory.Exists(d) ? Directory.GetFiles(d, "*.pk7").Length : 0;
                Check(InspectedTracker.FolderFor(GameVersion.UM, ot) == umDir && PkIn(umDir) == 2 && PkIn(Path.Combine(umDir, "Other")) == 1,
                      "the first trainer name typed keeps its own Pokémon in Inspected Pokémon itself, another OT's in a folder named after it");
                gsUm.SaveFilePath = umSavePath;
                var both = InspectedTracker.Build(umPage, null)!;
                var ins = both.Mons.Where(m => m.Where == "Inspected Pokémon").ToList();
                Check(both.Total == fromSave.Total + 2 && ins.Count == 2 && ins.Single(m => m.Pk.EncryptionConstant == 0x5A5A0001).OwnOT
                      && !ins.Single(m => m.Pk.EncryptionConstant == 0x5A5A0002).OwnOT,
                      $"tracker collection = save ({fromSave.Total}) + 2 inspected (one already in the save skipped); OT = Y only when it's the name typed");
                // no save: the inspected Pokémon alone (sub folders included)
                gsUm.SaveFilePath = Path.Combine(work, "no such save");
                var gameFolderWas = gsUm.GameFolder; gsUm.GameFolder = Path.Combine(work, "empty game folder");
                Directory.CreateDirectory(gsUm.GameFolder);
                var alone = InspectedTracker.TrackerSave(umPage) == null ? InspectedTracker.Build(umPage, null) : null;
                Check(alone != null && alone.Total == 3 && alone.Mons.Count(m => m.OwnOT) == 2,
                      $"no save: the 3 inspected Pokémon alone, 2 with the typed trainer name ({alone?.Total}, own OT {alone?.Mons.Count(m => m.OwnOT)})");

                // sorting: event (shiny or not) -> Event; own shiny -> Shiny; another OT's shiny -> Shiny\<OT>; another OT's -> <OT>
                PK7 Mon(int i, uint ec, string trainerName, bool shiny)
                {
                    var m = (PK7)pool[i % pool.Count].Clone(); m.EncryptionConstant = ec; m.OriginalTrainerName = trainerName; m.FatefulEncounter = false;
                    if (shiny) m.SetShiny(); else if (m.IsShiny) m.PID ^= 0x10000000;
                    m.RefreshChecksum(); return m;
                }
                var wc = EncounterEvent.MGDB_G7.First(w => w.Species > 0 && !w.IsItem && !w.IsEgg);
                var ev = (PK7)wc.ConvertToPKM(umSave); ev.EncryptionConstant = 0x5A5A0010; ev.RefreshChecksum();
                var evShiny = (PK7)ev.Clone(); evShiny.EncryptionConstant = 0x5A5A0011; evShiny.SetShiny(); evShiny.RefreshChecksum();
                var ownShiny = Mon(5, 0x5A5A0012, ot, true);
                var fred = Mon(6, 0x5A5A0013, "Fred", false);
                var fredShiny = Mon(7, 0x5A5A0014, "Fred", true);
                var odd = Mon(8, 0x5A5A0015, "Shiny", false);   // an OT that's also a folder name
                PokemonInspector.SaveAll(new PKM[] { ev, evShiny, ownShiny, fred, fredShiny, odd }, GameVersion.UM, ot, null);
                Check(InspectedTracker.IsEvent(ev) && InspectedTracker.IsEvent(evShiny) && PkIn(Path.Combine(umDir, "Event")) == 2
                      && PkIn(Path.Combine(umDir, "Shiny")) == 1 && PkIn(Path.Combine(umDir, "Shiny", "Fred")) == 1 && PkIn(Path.Combine(umDir, "Fred")) == 1
                      && PkIn(Path.Combine(umDir, "Shiny (OT)")) == 1 && File.Exists(InspectedTracker.ReportOf(Directory.GetFiles(Path.Combine(umDir, "Shiny", "Fred"), "*.pk7")[0])),
                      $"sorted: {wc.Species} event + shiny event -> Event, own shiny -> Shiny, Fred's -> Fred, Fred's shiny -> Shiny\\Fred, OT 'Shiny' -> 'Shiny (OT)'; reports next to each");
                // a copy saved before the sorting (flat in the folder) moves where it belongs, its report too
                var flat = GameFolders.SavePokemon(Mon(9, 0x5A5A0016, "Fred", true), umDir);
                File.WriteAllText(InspectedTracker.ReportOf(flat), "old report");
                var movedCount = InspectedTracker.Organize(GameVersion.UM, ot);
                Check(movedCount == 1 && !File.Exists(flat) && PkIn(Path.Combine(umDir, "Shiny", "Fred")) == 2
                      && Directory.GetFiles(Path.Combine(umDir, "Shiny", "Fred", "Reports")).Any(f => File.ReadAllText(f) == "old report"),
                      "a copy saved before the sorting is moved into its folder (Shiny\\Fred) with its report");
                var savedAgain = PokemonInspector.SaveAll(new PKM[] { ev, evShiny, ownShiny, fred, fredShiny, odd }, GameVersion.UM, ot, null);
                Check(savedAgain == 0 && InspectedTracker.Organize(GameVersion.UM, ot) == 0, "sorted Pokémon read again: nothing written or moved");
                var all = InspectedTracker.Build(umPage, null);
                Check(all?.Total == 10 && all.Mons.Count(m => m.OwnOT) == 3 + (ev.OriginalTrainerName == ot ? 2 : 0),
                      $"the trackers read every sorted folder ({all?.Total} Pokémon, {all?.Mons.Count(m => m.OwnOT)} with the typed OT)");

                // another name (capitals count) = another player: their own folder, and the trackers read theirs now
                var other = ot.ToLowerInvariant() == ot ? ot.ToUpperInvariant() : ot.ToLowerInvariant();
                InspectedTracker.UseTrainer(umPage, other);
                var otherDir = InspectedTracker.FolderFor(GameVersion.UM, other);
                var hers = (PK7)pool[2].Clone(); hers.EncryptionConstant = 0x5A5A0003; hers.OriginalTrainerName = other; hers.RefreshChecksum();
                PokemonInspector.SaveAll(new PKM[] { hers, theirs }, GameVersion.UM, other, null);
                var second = InspectedTracker.Build(umPage, null);
                Check(otherDir == Path.Combine(umDir, other) && PkIn(otherDir) == 1 && PkIn(Path.Combine(otherDir, "Other")) == 1
                      && second != null && second.Total == 2 && second.Mons.Count(m => m.OwnOT) == 1,
                      $"a new trainer name '{other}' gets the sub folder {Path.GetFileName(otherDir)}; the first one's Pokémon stay apart ({second?.Total} read, own OT {second?.Mons.Count(m => m.OwnOT)})");
                InspectedTracker.UseTrainer(umPage, ot);
                Check(InspectedTracker.Build(umPage, null)?.Total == 10 && gsUm.InspectTrainerFolders.Count == 2 && InspectedTracker.Organize(GameVersion.UM, ot) == 0
                      && PkIn(otherDir) == 1,
                      "the same name typed again reads its own Pokémon again; the other player's folder is left alone");
                // folder names Windows would mix up, an OT folder already there, and the reserved names stay apart
                InspectedTracker.UseTrainer(umPage, other.ToUpperInvariant() == other ? "Xy" + other : other.ToUpperInvariant());
                InspectedTracker.UseTrainer(umPage, "Reports");
                InspectedTracker.UseTrainer(umPage, "Fred");
                var dirs = gsUm.InspectTrainerFolders.Keys.Select(n => InspectedTracker.FolderFor(GameVersion.UM, n)).ToList();
                Check(dirs.Distinct(StringComparer.OrdinalIgnoreCase).Count() == dirs.Count && Path.GetFileName(dirs[3]) == "Reports (trainer)"
                      && Path.GetFileName(dirs[4]) == "Fred (2)",
                      "every trainer gets a folder of their own: " + string.Join(", ", dirs.Select(d => d == umDir ? "(Inspected Pokémon)" : Path.GetFileName(d))));
                gsUm.GameFolder = gameFolderWas;
            }
            finally { gsUm.SaveFilePath = savePathWas; gsUm.InspectTrainerFolders.Clear(); gsUm.InspectTrainer = ""; }
        }
        // boxes somewhere else than the layout says: found near the trainer block, lined up with the slots, remembered
        const uint movedAt = boxAt + 0x1A2C;
        lock (mem)
        {
            Poke(boxAt, new byte[32 * 30 * 232]);
            Poke(movedAt, Enc(pool[2])); Poke(movedAt + 5 * 232, Enc(pool[4]));
        }
        ShinyForge.Services.ThreeDS.TradeOffer3DS.Remember("3ds_umoon:boxes", Array.Empty<uint>());
        var moved = PokemonInspector.ReadOwnAsync(GameVersion.UM, "127.0.0.1", s => Console.WriteLine("   own: " + s)).Result;
        Check(moved.Count(s => !s.InParty) == 2 && moved.Any(s => s.Where == "Box 1, slot 1") && moved.Any(s => s.Where == "Box 1, slot 6")
              && ShinyForge.Services.ThreeDS.TradeOffer3DS.Learned("3ds_umoon:boxes").SequenceEqual(new[] { movedAt }),
              $"boxes found when they aren't where the layout says ({string.Join(", ", moved.Select(s => s.Where))})");
        lock (mem) { Poke(movedAt, new byte[32 * 30 * 232]); Poke(partyAt, new byte[7 * 260]); }
    }
    if (!tests.Contains("sflink")) goto linkDone;   // inspect3ds alone: skip the hunts
    int next = 0, aPresses = 0, resets = 0;
    bool inBattle = false, cutDone = false;
    uint lastHid = 0xFFF;
    onState = s =>
    {
        var hid = BitConverter.ToUInt32(s, 0);
        var pressed = ~hid & lastHid & 0xFFF;
        lastHid = hid;
        lock (mem)
        {
            if ((~hid & 0x30C) == 0x30C && (pressed & 0x30C) != 0) { inBattle = false; resets++; aPresses = 0; }
            else if ((pressed & 1) != 0 && !inBattle && ++aPresses >= 3 && next < encounters.Count)
            {
                Poke(0x3254F4AC, Enc(encounters[next++]));
                inBattle = true;
                if (next == 2 && !cutDone) { cutDone = true; Task.Run(() => { Thread.Sleep(30); Cut(); }); }   // Wi-Fi drops mid-hunt
            }
        }
    };
    var log = Path.Combine(work, "sflink_test_encounters.csv");
    if (File.Exists(log)) File.Delete(log);
    var bot = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions
    {
        Host = "127.0.0.1", Mode = ShinyForge.Services.ThreeDS.Hunt3DSMode.Auto, ResetWaitMs = 500, LogFile = log,
    });
    var shinySeen = false;
    var usedLink = false;
    var huntReconnected = false;
    bot.Log += s => { usedLink |= s.Contains("ShinyForge Link"); huntReconnected |= s.StartsWith("Reconnected"); Console.WriteLine("   3DS: " + s.Replace("\n", "\n        ")); };
    bot.Encounter += (pk, shiny) => shinySeen |= shiny;
    var game = bot.Connect("3ds_umoon");
    Check(usedLink && game.Name == "Pokémon Ultra Moon" && bot.Trainer.Name == "Dom", $"hunter connects through ShinyForge Link (no debugger): {game.Name}, trainer {bot.Trainer.Name}");
    var hunt = Task.Run(() => bot.Run(new CancellationTokenSource(TimeSpan.FromMinutes(3)).Token));
    hunt.Wait(TimeSpan.FromMinutes(3.5));
    bot.Close();
    Check(shinySeen && next == 4, $"hunt through the Link soft-reset through {next} encounters ({resets} resets) and stopped on the shiny");
    Check(cutDone && huntReconnected, "the connection dropped in the middle of the hunt and the hunt reconnected and carried on");
    Check(File.ReadAllLines(log).Length == 5, "the encounter log has every encounter");

    // ---- Partner Cap Pikachu gift hunt: A at the deliveryman puts the gift in the party, a soft reset takes it away again
    // (back to the save); the third gift is shiny. Also: TSV 1009 and a full party are refused before anything is pressed.
    {
        const uint giftParty = 0x33012818 + 0x200;   // the copy next to the trainer data: changes only when the game saves
        const uint liveParty = 0x33F7FA44;            // the party the game plays with (484-byte slots): where a gift lands
        byte[] PartyBytes(PKM pk) { var d = new byte[260]; pk.WriteEncryptedDataParty(d); return d; }
        var gifts = new List<PK7>();
        for (int i = 0; i < 3; i++)
        {
            var g = (PK7)pool[0].Clone();
            g.Species = (ushort)Species.Pikachu; g.Form = 7;
            g.EncryptionConstant = (uint)rng.Next();
            do { g.PID = (uint)rng.Next(); } while (g.IsShiny);
            if (i == 2) g.SetShiny();
            g.RefreshChecksum();
            gifts.Add(g);
        }
        int handed = 0, giftA = 0, giftResets = 0;
        bool holding = false;
        void SavedParty(int count)
        {
            lock (mem)
            {
                for (int i = 0; i < 6; i++)
                {
                    Poke(giftParty + (uint)(i * 260), i < count ? PartyBytes(pool[i % 2]) : new byte[260]);
                    Poke(liveParty + (uint)(i * 484), i < count ? PartyBytes(pool[i % 2]) : new byte[260]);
                }
            }
        }
        SavedParty(2);
        lastHid = 0xFFF;
        onState = s =>
        {
            var hid = BitConverter.ToUInt32(s, 0);
            var pressed = ~hid & lastHid & 0xFFF;
            lastHid = hid;
            lock (mem)
            {
                if ((~hid & 0x30C) == 0x30C && (pressed & 0x30C) != 0) { giftResets++; giftA = 0; holding = false; titleScreen = 3; }
                else if ((pressed & 1) != 0 && titleScreen > 0) titleScreen--;   // A through the title screen: the save loads
                else if ((pressed & 1) != 0 && !holding && ++giftA >= 4 && handed < gifts.Count)
                { Poke(liveParty + 2 * 484, PartyBytes(gifts[handed++])); holding = true; }   // like the real game: not in the saved copy
            }
        };
        var giftLog = Path.Combine(work, "sflink_gift_encounters.csv");
        if (File.Exists(giftLog)) File.Delete(giftLog);
        var giftBot = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions
        {
            Host = "127.0.0.1", Mode = ShinyForge.Services.ThreeDS.Hunt3DSMode.GiftSoftReset, ResetWaitMs = 300, LogFile = giftLog,
            Gift = ShinyForge.Services.ThreeDS.GiftTarget.PartnerCapPikachu, GiftTimeoutMs = 20_000,
        });
        var giftLines = new List<string>();
        PKM? giftStop = null;
        giftBot.Log += l => { lock (giftLines) giftLines.Add(l); Console.WriteLine("   gift: " + l.Replace("\n", "\n         ")); };
        giftBot.Encounter += (pk, stop) => { if (stop) giftStop = pk; };
        giftBot.Connect("3ds_umoon");
        var pre = giftBot.GiftPreCheck(ShinyForge.Services.ThreeDS.GiftTarget.PartnerCapPikachu);
        Check(pre.All(l => !l.Blocking) && pre.Any(l => l.Text.Contains("room for the gift")), "gift hunt pre-check passes on Ultra Moon with 2 in the party");
        var giftRun = Task.Run(() => giftBot.Run(new CancellationTokenSource(TimeSpan.FromMinutes(2)).Token));
        giftRun.Wait(TimeSpan.FromMinutes(2.5));
        Check(giftStop is { IsShiny: true, Species: (ushort)Species.Pikachu, Form: 7 } && handed == 3 && giftResets == 2,
              $"gift hunt took {handed} Partner Cap Pikachu ({giftResets} soft resets) and stopped on the shiny one");
        lock (giftLines) Check(giftLines.Any(l => l.Contains("SAVE THE GAME NOW")), "the stop tells the user to save right away");
        Check(titleRefusals > 0, $"the title screen's refused reads (0xD9001818, {titleRefusals} of them) don't stop the gift hunt");
        titleScreen = 0;
        Check(File.ReadAllLines(giftLog).Length == 4, "every gift try is in the encounter log");

        SavedParty(6);
        var full = giftBot.GiftPreCheck(ShinyForge.Services.ThreeDS.GiftTarget.PartnerCapPikachu);
        Check(full.Any(l => l.Blocking && l.Text.Contains("party is full")), "a full party is refused before the hunt");
        giftBot.Close();

        // TSV 1009: the gift's shiny lock - refused
        var lockedTrainer = new byte[4]; BitConverter.GetBytes((ushort)(1009 << 4)).CopyTo(lockedTrainer, 0);
        lock (mem) Poke(0x33012818, lockedTrainer);
        SavedParty(2);
        var lockedBot = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions { Host = "127.0.0.1" });
        lockedBot.Connect("3ds_umoon");
        var locked = lockedBot.GiftPreCheck(ShinyForge.Services.ThreeDS.GiftTarget.PartnerCapPikachu);
        lockedBot.Close();
        Check(locked.Any(l => l.Blocking && l.Text.Contains("1009")), "TSV 1009 (the gift's shiny lock) is refused");
        var trainerBack = new byte[4]; BitConverter.GetBytes((ushort)12345).CopyTo(trainerBack, 0); BitConverter.GetBytes((ushort)54321).CopyTo(trainerBack, 2);
        lock (mem) { Poke(0x33012818, trainerBack); for (int i = 0; i < 6; i++) { Poke(giftParty + (uint)(i * 260), new byte[260]); Poke(liveParty + (uint)(i * 484), new byte[260]); } }
    }

    // ---- wild hunt with a taught movement and 3DS Capture watching (scripted screens): the walk is the player's own, and
    // running away presses Down only in the battle menu - in the overworld Down opens the map and A then confirms a Fly
    {
        var S = ShinyForge.Services.ThreeDS.ScreenState.Overworld;
        bool runSel = false;
        int padStates = 0, badDown = 0, flees = 0, ups = 0, rights = 0;
        bool stickWasDown = false;
        next = 0;
        lastHid = 0xFFF;
        lock (mem) Poke(0x3254F4AC, new byte[232]);
        onState = st =>
        {
            var hid = BitConverter.ToUInt32(st, 0);
            var pressed = ~hid & lastHid & 0xFFF;
            lastHid = hid;
            var pad = BitConverter.ToUInt32(st, 8);
            lock (mem)
            {
                bool stickDownNow = pad != 0x007FF7FF && ((pad >> 12) & 0xFFF) < 0x600;
                if (stickDownNow && !stickWasDown && S == ShinyForge.Services.ThreeDS.ScreenState.BattleMenu) runSel = true;   // the circle pad moves the cursor
                stickWasDown = stickDownNow;
                if ((pressed & 0x80) != 0)                               // D-pad Down: never wanted any more
                {
                    badDown++;
                    if (S == ShinyForge.Services.ThreeDS.ScreenState.Overworld) S = ShinyForge.Services.ThreeDS.ScreenState.Map;
                }
                if ((pressed & 1) != 0 && S == ShinyForge.Services.ThreeDS.ScreenState.BattleMenu && runSel)
                { flees++; runSel = false; S = ShinyForge.Services.ThreeDS.ScreenState.Overworld; }
                if ((pressed & 2) != 0 && S == ShinyForge.Services.ThreeDS.ScreenState.Map) S = ShinyForge.Services.ThreeDS.ScreenState.Overworld;
                if (pad != 0x007FF7FF && S == ShinyForge.Services.ThreeDS.ScreenState.Overworld && !stickDownNow)
                {
                    if (((pad >> 12) & 0xFFF) > 0x900) ups++;
                    if ((pad & 0xFFF) > 0x900) rights++;
                    if (++padStates % 5 == 0 && next < encounters.Count)
                    { Poke(0x3254F4AC, Enc(encounters[next++])); S = ShinyForge.Services.ThreeDS.ScreenState.BattleMenu; }
                }
            }
        };
        var taught = new ShinyForge.Services.ThreeDS.TaughtMovement { GameId = "3ds_umoon" };
        taught.Steps.Add(new(600, 0, 0, 150));                                          // up
        taught.Steps.Add(new(600, ShinyForge.Services.ThreeDS.N3DSButton.B, 150, 0));   // run right
        var wildLog = Path.Combine(work, "sflink_wild_encounters.csv");
        if (File.Exists(wildLog)) File.Delete(wildLog);
        var wildBot = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions
        {
            Host = "127.0.0.1", Mode = ShinyForge.Services.ThreeDS.Hunt3DSMode.WildWalking, LogFile = wildLog, Movement = taught,
            Screen = () => { lock (mem) return new ShinyForge.Services.ThreeDS.Screen7.Reading(S, runSel, "scripted"); },
        });
        bool walkedTaught = false, watched = false;
        wildBot.Log += x => { walkedTaught |= x.Contains("taught movement"); watched |= x.Contains("3DS Capture"); Console.WriteLine("   3DS: " + x); };
        var wildShiny = false;
        wildBot.Encounter += (pk, shiny) => wildShiny |= shiny;
        wildBot.Connect("3ds_umoon");
        var wild = Task.Run(() => wildBot.Run(new CancellationTokenSource(TimeSpan.FromMinutes(2)).Token));
        wild.Wait(TimeSpan.FromMinutes(2.5));
        wildBot.Close();
        Check(wildShiny && next == 4 && flees == 3, $"wild hunt with the taught movement: {next} encounters, ran from {flees}, stopped on the shiny");
        Check(walkedTaught && watched && ups > 0 && rights > 0, $"the player's own movement was walked (up {ups}, right {rights} states) and the screen was watched");
        Check(badDown == 0, $"running away never pressed Down outside the battle menu ({badDown} time(s)) - no map, no Fly");
    }

    // ---- wild hunt steering by the player's position: the player is a transform (x y z, scale 1 1 1) in the heap that walks
    // with the stick (the camera turned a little), next to an NPC transform that wanders by itself. The hunt must find the
    // player (not the NPC), learn which way the stick walks, keep to the taught path through encounters, and steer back
    // after the player is shoved far off it.
    {
        const uint playerAt = 0x33050254, npcAt = 0x33050734;
        double px = 7050, pz = 11020, sxNow = 0, syNow = 0, walked = 0, worst = 0, worstAfter = 0;
        var S = ShinyForge.Services.ThreeDS.ScreenState.Overworld;
        bool runSel = false, shoved = false, steering = false;
        long shoveAt = 0, steeringAt = 0;
        int flees = 0, badDownPath = 0;
        next = 0;
        lastHid = 0xFFF;
        void PutXf(uint at, double x, double y, double z)
        {
            var b = new byte[24];
            BitConverter.GetBytes((float)x).CopyTo(b, 0); BitConverter.GetBytes((float)y).CopyTo(b, 4); BitConverter.GetBytes((float)z).CopyTo(b, 8);
            BitConverter.GetBytes(1f).CopyTo(b, 12); BitConverter.GetBytes(1f).CopyTo(b, 16); BitConverter.GetBytes(1f).CopyTo(b, 20);
            Poke(at, b);
        }
        lock (mem) { Poke(0x3254F4AC, new byte[232]); PutXf(playerAt, px, -950, pz); PutXf(npcAt, 7400, -950, 11300); }
        double Off(double x, double z) { var cx = Math.Clamp(x, 7000, 10000); return Math.Sqrt((x - cx) * (x - cx) + (z - 11000) * (z - 11000)); }
        onState = st =>
        {
            var hid = BitConverter.ToUInt32(st, 0);
            var pressed = ~hid & lastHid & 0xFFF;
            lastHid = hid;
            var pad = BitConverter.ToUInt32(st, 8);
            lock (mem)
            {
                sxNow = pad == 0x007FF7FF ? 0 : ((int)(pad & 0xFFF) - 0x800) / 1488.0;
                syNow = pad == 0x007FF7FF ? 0 : ((int)((pad >> 12) & 0xFFF) - 0x800) / 1488.0;
                var stickDownNow = pad != 0x007FF7FF && ((pad >> 12) & 0xFFF) < 0x600;
                if (stickDownNow && S == ShinyForge.Services.ThreeDS.ScreenState.BattleMenu) runSel = true;
                if ((pressed & 0x80) != 0) badDownPath++;
                if ((pressed & 1) != 0 && S == ShinyForge.Services.ThreeDS.ScreenState.BattleMenu && runSel)
                { flees++; runSel = false; S = ShinyForge.Services.ThreeDS.ScreenState.Overworld; }
            }
        };
        var physics = new CancellationTokenSource();
        var started = sw.ElapsedMilliseconds;
        var world = Task.Run(() =>
        {
            long t0 = sw.ElapsedMilliseconds;
            while (!physics.IsCancellationRequested)
            {
                Thread.Sleep(20);
                lock (mem)
                {
                    var dt = (sw.ElapsedMilliseconds - t0) / 1000.0; t0 = sw.ElapsedMilliseconds;
                    if (S == ShinyForge.Services.ThreeDS.ScreenState.Overworld)
                    {
                        // camera turned: right walks +x a bit down, up walks -z a bit left; 1800 units / s at full tilt
                        double vx = 1800 * (sxNow * 0.96 - syNow * 0.2), vz = 1800 * (sxNow * 0.28 - syNow * 0.98);
                        px += vx * dt; pz += vz * dt;
                        walked += Math.Sqrt(vx * vx + vz * vz) * dt;
                        if (!steering) walked = 0;
                        if (walked > 9000 && next < encounters.Count)
                        { walked = 0; Poke(0x3254F4AC, Enc(encounters[next++])); S = ShinyForge.Services.ThreeDS.ScreenState.BattleMenu; }
                    }
                    var now = sw.ElapsedMilliseconds;
                    if (!shoved && next == 2 && S == ShinyForge.Services.ThreeDS.ScreenState.Overworld) { shoved = true; shoveAt = now; pz += 4000; }
                    PutXf(playerAt, px, -950, pz);
                    PutXf(npcAt, 7400 + Math.Sin(now / 700.0) * 600, -950, 11300 + Math.Cos(now / 900.0) * 500);   // wanders by itself
                    if (steering && now - steeringAt > 4000)
                    {
                        var off = Off(px, pz);
                        if (!shoved) worst = Math.Max(worst, off);
                        else if (now - shoveAt > 8000) worstAfter = Math.Max(worstAfter, off);
                    }
                }
            }
        });
        // teaching: the user walks the character themselves - the player is found without anything being pressed for them
        {
            var g7 = ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_umoon");
            ShinyForge.Services.ThreeDS.PlayerPosition.Forget(g7);
            var statesBefore = states.Count;
            using var tl = ShinyForge.Services.ThreeDS.ShinyForgeLink.Connect("127.0.0.1");
            var tm = new ShinyForge.Services.ThreeDS.LinkMemory(tl); tm.Attach(0x2B);
            var userDone = new CancellationTokenSource();
            var user = Task.Run(() =>
            {
                // stands still, walks right, stops, walks up, stops... (what the user's thumb does)
                var moves = new[] { (0, 0), (150, 0), (0, 0), (0, 150), (0, 0), (-150, 0), (0, 0), (0, -150) };
                for (int k = 0; !userDone.IsCancellationRequested; k++)
                {
                    var (x, y) = moves[k % moves.Length];
                    lock (mem) { userPadX = (short)x; userPadY = (short)y; sxNow = x / 150.0; syNow = y / 150.0; }
                    Thread.Sleep(1200);
                }
                lock (mem) { userPadX = 0; userPadY = 0; sxNow = 0; syNow = 0; }
            });
            var tclock = System.Diagnostics.Stopwatch.StartNew();
            var watched = ShinyForge.Services.ThreeDS.PlayerPosition.Watch(tm, g7, HidPage, tclock, new CancellationTokenSource(TimeSpan.FromSeconds(90)).Token);
            userDone.Cancel(); user.Wait();
            int pressedForUser; lock (states) pressedForUser = states.Skip(statesBefore).Count(x => !x.State.SequenceEqual(neutral));
            Check(watched?.Address == playerAt && pressedForUser == 0,
                  $"teaching finds the player while the user walks, without pressing anything (found {watched?.Address:X8} in {tclock.Elapsed.TotalSeconds:0.0} s, " +
                  $"{watched?.Trace.Count ?? 0} positions already, {pressedForUser} inputs sent)");
            ShinyForge.Services.ThreeDS.PlayerPosition.Forget(g7);   // the hunt below finds it its own way
            lock (mem) { px = 7050; pz = 11020; }
        }
        var pathMove = new ShinyForge.Services.ThreeDS.TaughtMovement { GameId = "3ds_umoon" };
        pathMove.Steps.Add(new(3000, 0, 150, 0));
        for (int k = 0; k <= 30; k++) pathMove.Path.Add(new(7000 + k * 100, (float)(11000 + Math.Sin(k) * 20)));
        var pathLog = Path.Combine(work, "sflink_path_encounters.csv");
        if (File.Exists(pathLog)) File.Delete(pathLog);
        var pathBot = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions
        {
            Host = "127.0.0.1", Mode = ShinyForge.Services.ThreeDS.Hunt3DSMode.WildWalking, LogFile = pathLog, Movement = pathMove,
            Screen = () => { lock (mem) return new ShinyForge.Services.ThreeDS.Screen7.Reading(S, runSel, "scripted"); },
        });
        var plog = new List<string>();
        pathBot.Log += x => { lock (plog) plog.Add(x); if (x.StartsWith("Steering along")) { steeringAt = sw.ElapsedMilliseconds; steering = true; } Console.WriteLine("   3DS: " + x); };
        var pathShiny = false;
        pathBot.Encounter += (pk, shiny) => pathShiny |= shiny;
        pathBot.Connect("3ds_umoon");
        var ph = Task.Run(() => pathBot.Run(new CancellationTokenSource(TimeSpan.FromMinutes(3)).Token));
        ph.Wait(TimeSpan.FromMinutes(3.5));
        pathBot.Close();
        physics.Cancel(); world.Wait();
        var found = ShinyForge.Services.ThreeDS.PlayerPosition.AddressFor(ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_umoon"));
        Check(found == playerAt, $"the player is found in memory by moving it (found {found:X8}, the wandering NPC is at {npcAt:X8})");
        lock (plog)
        {
            Check(plog.Any(l => l.StartsWith("Steering along your taught path")), "the hunt steers by the player's position");
            Check(pathShiny && next == 4 && flees == 3 && badDownPath == 0, $"steering hunt: {next} encounters, ran from {flees} with the circle pad (D-pad Down {badDownPath} times), stopped on the shiny");
            Check(worst < 900, $"the player stays on the taught path while hunting (furthest {worst:0} units from it)");
            Check(shoved && plog.Any(l => l.StartsWith("Off the taught path")) && plog.Any(l => l.StartsWith("Back on the taught path")) && worstAfter < 900,
                  $"shoved 4000 units off the path, the hunt steered back and stayed (furthest afterwards {worstAfter:0})");
        }
    }
    linkDone:
    linkCts.Cancel();
    linkListener.Stop();
}

if (tests.Contains("3dsvc"))
{
    // ---- Simulated 3DS running Pokémon Crystal from the Virtual Console: the Game Boy RAM sits at an odd address inside a
    // 2 MB region of an unnamed process; Luma's getmemregions lists the regions. The bot must find the RAM, read the trainer,
    // soft reset (A+B+Start+Select) through encounters and stop on the one that is shiny by the Gen 2 DV rule.
    var map = ShinyForge.Services.ThreeDS.GbMap.Crystal;
    const uint regionStart = 0x08000000, wramAt = 0x08123457; // not aligned on purpose
    var region = new byte[0x200000];
    var decoy = new byte[0x40000];
    void PutAt(uint wram, uint gbAddr, params byte[] b) => b.CopyTo(region, (int)(wram - regionStart) + gbAddr - 0xC000);
    void Put(uint gbAddr, params byte[] b) => PutAt(wramAt, gbAddr, b);
    void Party(uint wram)
    {
        PutAt(wram, map.PartyCount, 2, 155, 158, 0xFF);                                          // Cyndaquil, Totodile
        PutAt(wram, map.PartyMons, 155); PutAt(wram, (ushort)(map.PartyMons + 0x1F), 14);       // species + level 14
        PutAt(wram, (ushort)(map.PartyMons + 0x30), 158); PutAt(wram, (ushort)(map.PartyMons + 0x30 + 0x1F), 9);
    }
    // a decoy found on real hardware: a party that checks out but no trainer name behind it (must be skipped)
    Party(0x08010001);
    PutAt(0x08010001, map.PlayerName, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08);
    // the game starts CLOSED: its RAM appears when the bot presses A on the HOME Menu (then the bot goes through the title screen)
    var vcOpen = false; var vcSettled = false;
    void OpenGame()
    {
        Party(wramAt);
        Put(map.PlayerId, 0x30, 0x39);                              // ID 12345
        Put(map.PlayerName, 0x83, 0x8E, 0x8C, 0x50);                // "DOM"
        vcOpen = true;
    }
    decoy[0x100] = 3; decoy[0x101] = 1; decoy[0x102] = 0xFF;    // a broken party-like pattern (count 3, but 0xFF too early)
    // encounters: Suicune (DVs 0x5A 0x3C), Raikou, Entei with DVs Atk 10 Def 10 / Spe 10 Spc 10 = shiny
    var wild = new (byte Species, byte Level, byte Dv0, byte Dv1)[] { (245, 40, 0x5A, 0x3C), (243, 40, 0x7B, 0x21), (244, 40, 0xAA, 0xAA) };
    int nextVc = 0, aVc = 0, resetsVc = 0;
    var udpVc = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 4950));
    var ctsVc = new CancellationTokenSource();
    uint lastHidVc = 0xFFF;
    _ = Task.Run(() =>
    {
        var ep = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
        while (!ctsVc.IsCancellationRequested)
        {
            byte[] p;
            try { p = udpVc.Receive(ref ep); } catch { break; }
            if (p.Length != 20) continue;
            var hid = BitConverter.ToUInt32(p, 0);
            var pressed = ~hid & lastHidVc & 0xFFF;
            lastHidVc = hid;
            lock (region)
            {
                if (!vcOpen) { if ((pressed & 1) != 0) OpenGame(); continue; }                                    // HOME Menu: A opens the game
                if ((~hid & 0x00F) == 0x00F && (pressed & 0x00F) != 0) { Put(map.BattleFlag, 0); resetsVc++; aVc = 0; } // A+B+Start+Select
                else if ((pressed & 1) != 0 && vcSettled && region[(int)(wramAt - regionStart) + map.BattleFlag - 0xC000] == 0 && ++aVc >= 3 && nextVc < wild.Length)
                {
                    var w = wild[nextVc++];
                    Put(map.Enemy, w.Species);
                    Put(map.EnemyDVs, w.Dv0, w.Dv1);
                    Put(map.EnemyLevel, w.Level);
                    Put(map.BattleFlag, 1);
                }
            }
        }
    });
    var listenerVc = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 4000);
    listenerVc.Start();
    var regionText = $"00100000 - 00300000 R-X Code\n0ff00000 - 10000000 RW- Private\n{regionStart:x8} - {regionStart + region.Length:x8} RW- Private\n14000000 - {0x14000000 + decoy.Length:x8} RW- Continuous\n";
    _ = Task.Run(() =>
    {
        using var client = listenerVc.AcceptTcpClient();
        client.NoDelay = true; // otherwise delayed ACKs make the full-memory search take minutes
        var s = client.GetStream();
        void Send(string payload)
        {
            var sum = (payload.Sum(c => (int)c) & 0xFF).ToString("x2");
            var b = System.Text.Encoding.ASCII.GetBytes($"${payload}#{sum}");
            s.Write(b, 0, b.Length);
        }
        while (!ctsVc.IsCancellationRequested)
        {
            int c;
            try { c = s.ReadByte(); } catch { break; }
            if (c < 0) break;
            if (c == 0x03) { Send("T02"); continue; }
            if (c != '$') continue;
            var sb = new System.Text.StringBuilder();
            while ((c = s.ReadByte()) != '#') sb.Append((char)c);
            s.ReadByte(); s.ReadByte(); s.WriteByte((byte)'+');
            var cmd = sb.ToString();
            if (cmd.StartsWith("qSupported")) Send("PacketSize=400;multiprocess+");
            else if (cmd == "!") Send("OK");
            else if (cmd.StartsWith("qXfer:osdata:read:processes"))
                Send("l<?xml version=\"1.0\"?><osdata type=\"processes\">" +
                     "<item><column name=\"pid\">0x10</column><column name=\"command\">pm</column></item>" +
                     "<item><column name=\"pid\">0x20</column><column name=\"command\">menu</column></item>" +
                     "<item><column name=\"pid\">0x2c</column><column name=\"command\">QBRA</column></item></osdata>");
            else if (cmd.StartsWith("qRcmd,")) Send(Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(regionText)).ToLowerInvariant());
            else if (cmd.StartsWith("vAttach")) { lock (region) if (vcOpen && !vcSettled) { vcSettled = true; aVc = 0; } Send("T05"); } // title-screen A presses don't count
            else if (cmd.StartsWith("vCont")) { }
            else if (cmd.StartsWith("D")) Send("OK");
            else if (cmd.StartsWith("m"))
            {
                var parts = cmd[1..].Split(',');
                uint addr = Convert.ToUInt32(parts[0], 16); int len = Convert.ToInt32(parts[1], 16);
                var outb = new byte[len];
                lock (region)
                    for (int i = 0; i < len; i++)
                    {
                        long a = addr + i;
                        if (a >= regionStart && a < regionStart + region.Length) outb[i] = region[a - regionStart];
                        else if (a >= 0x14000000 && a < 0x14000000 + decoy.Length) outb[i] = decoy[a - 0x14000000];
                    }
                Send(Convert.ToHexString(outb).ToLowerInvariant());
            }
            else Send("");
        }
    });

    Check(ShinyForge.Services.ThreeDS.VirtualConsoleGb.Make(1, 0x83, 70, 0xAA, 0xAA) is { Species: 150, IsShiny: true },
        "Gen 1: internal species 0x83 = Mewtwo, DVs 10/10/10/10 = shiny");
    Check(ShinyForge.Services.ThreeDS.VirtualConsoleGb.Make(2, 249, 40, 0x9A, 0xAA) is { IsShiny: false } &&
          ShinyForge.Services.ThreeDS.VirtualConsoleGb.Make(2, 249, 40, 0xFA, 0xAA) is { IsShiny: true },
        "Gen 2 DV rule: Attack 9 not shiny, Attack 15 shiny (Def/Spe/Spc 10)");
    // the transfer rule agrees with PKHeX for every Pokémon in real Gen 1 / Gen 2 saves (copies are only read)
    var bakDir = Path.Combine(oldPkhex, "bak");
    int checkedMons = 0, disagree = 0;
    // PKHeX's backups, and the Game Boy games' saves in the dev games folder (read only)
    var gbGamesRoot = Path.Combine(devFiles, "ShinyForge Games");
    var gbFiles = (Directory.Exists(bakDir) ? Directory.GetFiles(bakDir) : Array.Empty<string>())
        .Concat(new[] { "Red", "Blue", "Yellow", "Gold", "Silver", "Crystal" }
            .Select(g => Path.Combine(gbGamesRoot, "Pokemon " + g, "Save files", $"Pokemon {g}.sav")).Where(File.Exists));
    foreach (var f in gbFiles)
        if (SaveUtil.TryGetSaveFile(File.ReadAllBytes(f), out var gbSav, f) && gbSav is { Generation: <= 2 })
            foreach (var pk in gbSav.BoxData.Concat(gbSav.PartyData).Where(p => p.Species != 0))
            {
                checkedMons++;
                if (ShinyForge.Services.TransferShiny.IsShinyDV(pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA) != pk.IsShiny) disagree++;
            }
    Check(checkedMons > 0 && disagree == 0, $"transfer shiny rule = PKHeX's for {checkedMons} Pokémon in real Gen 1/2 saves");
    var pk3 = new PK3 { Species = 25, TID16 = 0, SID16 = 0 };
    pk3.PID = 0x00090000; // shiny value 9
    var pk3b = new PK3 { Species = 25 }; pk3b.PID = 0x00030000; // shiny value 3
    Check(ShinyForge.Services.TransferShiny.Line(pk3)!.Contains("Shiny value 9") && ShinyForge.Services.TransferShiny.Line(pk3b)!.StartsWith("★ Shiny in every later game") &&
          ShinyForge.Services.TransferShiny.Line(VirtualConsoleShiny())!.Contains("shiny when moved to Pokémon Bank"),
        "transfer lines: Gen 3 value 9 (stays normal), value 3 (shiny everywhere), Gen 1 DVs 10/10/10/10 (shiny in Bank)");
    static PKM VirtualConsoleShiny() => ShinyForge.Services.ThreeDS.VirtualConsoleGb.Make(1, 0x83, 70, 0xAA, 0xAA)!;
    var logVc = Path.Combine(work, "3ds_vc_encounters.csv");
    if (File.Exists(logVc)) File.Delete(logVc);
    var botVc = new ShinyForge.Services.ThreeDS.Bot3DS(new ShinyForge.Services.ThreeDS.Bot3DSOptions
    {
        Host = "127.0.0.1", Mode = ShinyForge.Services.ThreeDS.Hunt3DSMode.StaticSoftReset, ResetWaitMs = 500, OpenGameWaitMs = 500, LogFile = logVc,
    });
    var shinyVc = false;
    botVc.Log += m => Console.WriteLine("   3DS: " + m.Replace("\n", "\n        "));
    botVc.Encounter += (pk, stop) => shinyVc |= stop && pk.IsShiny;
    var gameVc = botVc.Connect("gbc_crystal");
    Check(gameVc.ShinyForgeId == "gbc_crystal" && botVc.Trainer is { Name: "DOM", TID: 12345 },
        $"Virtual Console: {gameVc.Name} opened from the HOME Menu, found by its Game Boy RAM (decoy without a name skipped); trainer {botVc.Trainer.Name} {botVc.Trainer.TID}");
    Check(ShinyForge.Services.ThreeDS.VirtualConsoleGb.Candidates(new[] { new ShinyForge.Services.ThreeDS.GdbProcess(43, "trl", ""),
            new ShinyForge.Services.ThreeDS.GdbProcess(45, "ro", "") }).Select(p => p.Name).SequenceEqual(new[] { "trl" }),
        "the on-demand system module 'ro' (newer than the game) is never taken for the game");
    var runVc = Task.Run(() => botVc.Run(new CancellationTokenSource(TimeSpan.FromMinutes(2)).Token));
    runVc.Wait(TimeSpan.FromMinutes(2.5));
    botVc.Close();
    ctsVc.Cancel(); udpVc.Dispose(); listenerVc.Stop();
    var rowsVc = File.Exists(logVc) ? File.ReadAllLines(logVc) : Array.Empty<string>();
    Check(shinyVc && nextVc == 3 && resetsVc >= 2, $"soft resets through {nextVc} encounters ({resetsVc} resets), stopped on the shiny Entei");
    Check(rowsVc.Length == 4 && rowsVc[3].Contains("Entei") && rowsVc[3].Contains("True"),
        $"encounter log: {string.Join(" | ", rowsVc.Skip(1).Select(r => string.Join(",", r.Split(',').Skip(3).Take(2))))}");
}

if (tests.Contains("sheets"))
{
    // Every game must auto-recognize its tracker (Gen 7 / Let's Go included since build 4).
    var root = AppSettings.Current.SpreadsheetRoot;
    foreach (var g in GameCatalog.All)
    {
        var wb = SpreadsheetService.FindWorkbook(g, root);
        var expectMissing = string.IsNullOrWhiteSpace(g.Spreadsheet);
        var nameOk = wb == null || Collection.Normalize(Path.GetFileName(wb)).Contains(Collection.Normalize(g.Spreadsheet));
        Check((wb != null || expectMissing) && nameOk, $"{g.Id,-16} '{g.Spreadsheet}' -> {(wb == null ? "(none)" : wb.Replace(root, "<root>"))}");
    }
    // Bundled fallback: a fake bundled tree is found when the user's folder doesn't exist.
    var fake = Path.Combine(work, "fake_bundle");
    var gr = GameCatalog.Get("gb_red");
    var bundledFolder = Path.Combine(fake, "Gen 1", "(1) Red");
    Directory.CreateDirectory(bundledFolder);
    File.WriteAllText(Path.Combine(bundledFolder, "Red Pokedex Tracker.xlsm"), "x");
    Check(SpreadsheetService.FindWorkbook(gr, Path.Combine(work, "does-not-exist")) is var none && (none == null || none.Contains("Spreadsheets")),
        $"no user folder -> bundled or none ({none ?? "none"})");
    Check(SpreadsheetService.FindWorkbook(gr, fake)?.EndsWith("Red Pokedex Tracker.xlsm") == true, "tracker found in an alternative root");
    Console.WriteLine("   bundled root: " + SpreadsheetService.BundledRoot);
}

if (tests.Contains("update"))
{
    Console.WriteLine($"   this build: {ShinyForge.Core.AppInfo.Display}, repo {ShinyForge.Core.AppInfo.Repo}");
    Check(ShinyForge.Core.AppInfo.ParseTag("v1.0.12") == new Version(1, 0, 12), "tag v1.0.12 parsed");
    Check(ShinyForge.Core.AppInfo.ParseTag("1.2.3-beta") == new Version(1, 2, 3), "tag 1.2.3-beta parsed");
    Check(ShinyForge.Core.AppInfo.ParseTag("latest") == null, "non-version tag ignored");
    var json = System.Text.Json.Nodes.JsonNode.Parse("""
        {"tag_name":"v9.0.500","name":"ShinyForge 9.0 (build 500)","body":"## What's new\n- **Faster** hunts\n- fixed a bug","html_url":"https://github.com/x/ShinyForge/releases/tag/v9.0.500",
         "published_at":"2026-11-13T12:00:00Z","assets":[
           {"name":"ShinyForge-Setup.exe","browser_download_url":"https://example/setup.exe","size":1500000000},
           {"name":"ShinyForge-Portable.zip","browser_download_url":"https://example/portable.zip","size":157000000}]}
        """)!.AsObject();
    var rel = AppUpdateService.Parse(json)!;
    Check(rel.VersionText == "9.0.500" && rel.IsNewer && rel.ZipUrl!.EndsWith("portable.zip") && rel.ZipSize == 157000000,
        $"release parsed: {rel.VersionText}, newer={rel.IsNewer}, program zip found");
    // 1.X.Z: a big update (X) is newer than any patch of the one before
    Check(ShinyForge.Core.AppInfo.ParseTag("v1.1.0") > ShinyForge.Core.AppInfo.ParseTag("v1.0.99"), "1.1.0 is newer than 1.0.99");
    var old = AppUpdateService.Parse(System.Text.Json.Nodes.JsonNode.Parse("""{"tag_name":"v0.9.1","assets":[]}""")!.AsObject())!;
    Check(!old.IsNewer, "an older release is not offered");
    var plain = AppUpdateService.PlainNotes("## What's new\n- **Faster** hunts\nauto - catch");
    Check(plain.Contains("WHAT'S NEW") && plain.Contains("•  Faster hunts") && plain.Contains("auto - catch"), "release notes shown as plain text");
    Check(Browser.Split("\"C:\\Program Files\\Mozilla Firefox\\firefox.exe\" -osint -url \"%1\"") is { Exe: var fx, Args: "-osint -url \"%1\"" } && fx.EndsWith("firefox.exe"),
        "browser command line split");
    Check(Browser.Split("C:\\x\\chrome.exe --single-argument %1") is { Exe: "C:\\x\\chrome.exe" }, "unquoted browser command split");
    var cmd = Browser.DefaultBrowserCommand();
    Console.WriteLine($"   default browser: {cmd}");
    Check(cmd != null && !cmd.Contains("iexplore", StringComparison.OrdinalIgnoreCase), "default web browser found (not the .html file handler)");

    // Portable self-update, for real: an old copy gets the new program files, the user's folders stay as they were.
    var upd = Path.Combine(work, "update_test");
    if (Directory.Exists(upd)) Directory.Delete(upd, true);
    var appDir = Path.Combine(upd, "ShinyForge Portable");
    Directory.CreateDirectory(Path.Combine(appDir, "Data"));
    Directory.CreateDirectory(Path.Combine(appDir, "Backup Tools"));
    File.WriteAllText(Path.Combine(appDir, "ShinyForge.exe"), "OLD");
    File.WriteAllText(Path.Combine(appDir, "portable.flag"), "mine");
    File.WriteAllText(Path.Combine(appDir, "Data", "settings.json"), "my settings");
    File.WriteAllText(Path.Combine(appDir, "Backup Tools", "tool.txt"), "my tool");
    var newDir = Path.Combine(upd, "new", "ShinyForge Portable");
    Directory.CreateDirectory(Path.Combine(newDir, "Data"));
    Directory.CreateDirectory(Path.Combine(newDir, "PythonBot"));
    File.WriteAllText(Path.Combine(newDir, "ShinyForge.exe"), "NEW");
    File.WriteAllText(Path.Combine(newDir, "PythonBot", "start_hunt.bat"), "new bot");
    File.WriteAllText(Path.Combine(newDir, "portable.flag"), "from zip");
    File.WriteAllText(Path.Combine(newDir, "Data", "settings.json"), "SHOULD NOT OVERWRITE");
    var zip = Path.Combine(upd, "ShinyForge-Portable.zip");
    System.IO.Compression.ZipFile.CreateFromDirectory(Path.GetDirectoryName(newDir)!, zip);
    using (var gone = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true })!) gone.WaitForExit();
    var deadPid = 999_999; // no such process: the script must not wait
    var script = AppUpdateService.PreparePortableUpdate(zip, Path.Combine(upd, "work"), appDir, deadPid, restart: false);
    using (var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false })!)
        Check(run.WaitForExit(60_000) && run.ExitCode == 0, $"update script ran (exit {(run.HasExited ? run.ExitCode : -1)})");
    Check(File.ReadAllText(Path.Combine(appDir, "ShinyForge.exe")) == "NEW", "program files replaced");
    Check(File.Exists(Path.Combine(appDir, "PythonBot", "start_hunt.bat")), "new files added");
    Check(File.ReadAllText(Path.Combine(appDir, "Data", "settings.json")) == "my settings", "Data folder kept");
    Check(File.ReadAllText(Path.Combine(appDir, "portable.flag")) == "mine" && File.Exists(Path.Combine(appDir, "Backup Tools", "tool.txt")), "portable.flag and Backup Tools kept");
}

if (tests.Contains("pokeldn"))
{
    // Serial framing: CRC-32/ISO-HDLC check value, COBS round trips, and byte-for-byte equality with pokeldn's own Python code.
    Check(PokeldnService.Crc32("123456789"u8) == 0xCBF43926, "CRC-32 check value");
    var rnd = new Random(7);
    var okRound = true;
    foreach (var len in new[] { 0, 1, 253, 254, 255, 600 })
    {
        var data = new byte[len];
        rnd.NextBytes(data);
        if (len > 10) { data[3] = 0; data[len - 1] = 0; }
        okRound &= PokeldnService.CobsDecode(PokeldnService.CobsEncode(data))!.SequenceEqual(data);
        okRound &= !PokeldnService.CobsEncode(data).Contains((byte)0);
    }
    Check(okRound, "COBS encode/decode round trip (0-600 bytes, zeros, 254-byte runs)");
    var info = new byte[14].Concat(System.Text.Encoding.ASCII.GetBytes("pokeldn-radio esp32s3 version=1.11.0")).ToArray();
    info[0] = 1;
    var big = Enumerable.Range(0, 600).Select(i => (byte)(i % 7 == 0 ? 0 : i)).ToArray();
    var root = Path.Combine(Environment.CurrentDirectory, "..", "..", "external", "pokeldn");
    var repo = new[] { root, Path.Combine(devFiles, @"Updated app\ShinyForge\Source\external\pokeldn") }.Select(Path.GetFullPath).FirstOrDefault(Directory.Exists);
    var py = DependencyService.FindPython();
    if (repo != null && py != null)
    {
        var script = Path.Combine(work, "pokeldn_frames.py");
        File.WriteAllText(script, $$"""
            import sys; sys.path.insert(0, r'{{repo}}')
            from pokeldn.ldn import esp32
            print(esp32.encode_frame(1).hex())
            print(esp32.encode_frame(0x81, bytes.fromhex('{{Convert.ToHexString(info)}}')).hex())
            print(esp32.encode_frame(0x08, bytes.fromhex('{{Convert.ToHexString(big)}}')).hex())
            """);
        var psi = new System.Diagnostics.ProcessStartInfo(py, $"-I \"{script}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var lines = p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        p.WaitForExit();
        Check(lines.Length == 3, $"pokeldn's Python framing ran ({lines.Length} frames)");
        if (lines.Length == 3)
        {
            Check(Convert.ToHexString(PokeldnService.Frame(0x01, Array.Empty<byte>())).Equals(lines[0], StringComparison.OrdinalIgnoreCase), $"HELLO frame identical to pokeldn's ({lines[0]})");
            Check(Convert.ToHexString(PokeldnService.Frame(0x08, big)).Equals(lines[2], StringComparison.OrdinalIgnoreCase), "600-byte frame with zeros identical to pokeldn's");
            var fromPy = Convert.FromHexString(lines[1]);
            Check(PokeldnService.TryDecode(fromPy[..^1], out var type, out var payload) && type == 0x81 && payload.SequenceEqual(info), "INFO frame built by pokeldn decoded");
            var text = System.Text.Encoding.UTF8.GetString(payload, 14, payload.Length - 14);
            var fi = new FirmwareInfo(true, PokeldnService.ParseVersion(text), text, null);
            Check(fi.Version == "1.11.0" && fi.Target == "esp32s3", $"firmware version {fi.Version} and chip {fi.Target} read from INFO");
        }
    }
    else Console.WriteLine("   (pokeldn source or Python not found - Python comparison skipped)");
    var bad = PokeldnService.Frame(0x01, Array.Empty<byte>());
    bad[2] ^= 0x40;
    Check(!PokeldnService.TryDecode(bad[..^1], out _, out _), "a corrupted frame is rejected (CRC)");

    // Checksums file and firmware image version
    var sums = PokeldnService.ParseSums("8ddc0e01c6a66bd5f111d74793c5869207ea2aa7e923ac3735c9e38b7f3c49c1  pokeldn-windows-x64.zip\nc581a4e8f42f34e38e61a9636df56352c7db48ac274297a9c9aa4dfae0cc8769  pokeldn-radio-s3.bin\n");
    Check(sums.Count == 2 && sums["pokeldn-radio-s3.bin"].StartsWith("c581a4e8"), "SHA256SUMS parsed");
    if (PokeldnService.FindFirmware() is { } fw)
        Check(PokeldnService.FirmwareVersionOf(fw) is { Length: > 0 } v && Version.TryParse(v, out _), $"firmware image version: {PokeldnService.FirmwareVersionOf(fw)} ({fw})");
    var fakeImg = Path.Combine(work, "fake.bin");
    var img = new byte[0x10100];
    BitConverter.GetBytes(0xABCD5432u).CopyTo(img, 0x10020);
    System.Text.Encoding.ASCII.GetBytes("1.11.0").CopyTo(img, 0x10030);
    File.WriteAllBytes(fakeImg, img);
    Check(PokeldnService.FirmwareVersionOf(fakeImg) == "1.11.0", "app descriptor version read from a merged image");

    // prod.keys: names checked, values never needed; pokeldn's settings.json gets only the path (other fields kept)
    var keys = Path.Combine(work, "prod.keys");
    File.WriteAllText(keys, "aes_kek_generation_source = 00\naes_key_generation_source = 00\nmaster_key_00 = 00\n");
    Check(PokeldnService.MissingKeys(keys).SequenceEqual(new[] { "master_key_12" }), "missing key names found");
    var pdata = Path.Combine(work, "pokeldn_data");
    Directory.CreateDirectory(pdata);
    File.WriteAllText(Path.Combine(pdata, "settings.json"), """{"ot": "Ash", "keys": "old"}""");
    PokeldnService.SetKeysPath(keys, pdata);
    var js = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(pdata, "settings.json")))!;
    Check(js["keys"]!.ToString() == keys && js["ot"]!.ToString() == "Ash", "prod.keys path written into pokeldn's settings.json, other settings kept");
    var keptKeys = AppSettings.Current.ProdKeysPath;
    AppSettings.Current.ProdKeysPath = keys;
    Check(PokeldnService.FindKeys() == keys, "the prod.keys chosen in Settings → Folders is the one the trade bot hands pokeldn");
    AppSettings.Current.ProdKeysPath = Path.Combine(work, "gone.keys");
    Check(PokeldnService.FindKeys() == null, "a chosen prod.keys that no longer exists isn't used");
    AppSettings.Current.ProdKeysPath = keptKeys;

    var boards = PokeldnService.FindBoards();
    Console.WriteLine($"   ESP32 boards plugged in: {(boards.Count == 0 ? "none" : string.Join(", ", boards.Select(b => $"{b.Kind} {b.Port}")))}");
    foreach (var b in boards.Where(b => b.NativeUsb))
        Console.WriteLine($"   {b.Port}: {PokeldnService.QueryFirmware(b.Port)}");
}

if (tests.Contains("pokeldnlive"))
{
    // The real install path (downloads ~140 MB from GitHub, verifies checksums), then starts pokeldn once. Cleaned up afterwards.
    var hadApp = Directory.Exists(PokeldnService.AppDir);
    Console.WriteLine("   " + await PokeldnService.InstallAppAndFirmware(_ => { }));
    Console.WriteLine("   " + await PokeldnService.InstallEsptool(_ => { }));
    var app = PokeldnService.FindApp();
    Check(app != null && app.StartsWith(PokeldnService.AppDir) && PokeldnService.InstalledAppTag(app) is { Length: > 0 }, $"pokeldn installed: {PokeldnService.InstalledAppTag(app)} {app}");
    var fw = Path.Combine(PokeldnService.FirmwareDir, PokeldnService.FirmwareAsset);
    Check(PokeldnService.FirmwareVersionOf(fw) is { } fv && Version.TryParse(fv, out _), $"S3 firmware downloaded and checksum-verified: version {PokeldnService.FirmwareVersionOf(fw)}");
    var esptool = PokeldnService.FindEsptool();
    Check(esptool != null && esptool.StartsWith(PokeldnService.EsptoolDir), $"esptool installed: {esptool}");
    if (esptool != null)
    {
        using var v = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(esptool, "version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var outp = v.StandardOutput.ReadToEnd();
        v.WaitForExit(30000);
        Check(outp.Contains("esptool", StringComparison.OrdinalIgnoreCase), "esptool runs: " + outp.Split('\n').FirstOrDefault()?.Trim());
    }
    if (app != null)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app)! })!;
        Thread.Sleep(15000);
        p.Refresh();
        var alive = !p.HasExited;
        var windowed = System.Diagnostics.Process.GetProcessesByName("pokeldn").Any(x => x.MainWindowHandle != IntPtr.Zero);
        Check(alive || windowed, $"pokeldn starts (running: {alive}, window: {windowed})");
        foreach (var x in System.Diagnostics.Process.GetProcessesByName("pokeldn")) try { x.Kill(true); } catch { }
        Thread.Sleep(2000);
    }
    if (!hadApp)
        foreach (var d in new[] { PokeldnService.AppDir, PokeldnService.FirmwareDir, PokeldnService.EsptoolDir })
            try { Directory.Delete(d, true); } catch (Exception e) { Console.WriteLine($"   (couldn't remove {d}: {e.Message})"); }
}

if (tests.Contains("checkpoint"))
{
    // A fake SD card with Checkpoint backups for several games (and look-alikes that must not match).
    var sd = Path.Combine(work, "fake_sd");
    if (Directory.Exists(sd)) Directory.Delete(sd, true);
    // Copies of real saves (blank saves made by PKHeX aren't recognised for every game); the originals are only read.
    var desk = devFiles;
    var roc = Path.Combine(desk, @"RoCs-PC-master\RoCs-PC-master");
    var usSave = Path.Combine(roc, @"25 - Gen VII - USUM Collection\Save Data\20180228134249 - Ultra Sun\00001b50\main");
    var xSave = Path.Combine(roc, @"19 - Gen VI - XY Collection\Save Data\20180219163039 - X\0000055d\main");
    var shSave = Path.Combine(oldPkhex, @"shield\20210420-120931 Dom\main");
    void Put(string folder, string source, DateTime when)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "main");
        File.Copy(source, file, true);
        File.SetLastWriteTime(file, when);
    }
    var t0 = new DateTime(2026, 11, 1, 12, 0, 0);
    Put(Path.Combine(sd, @"3ds\Checkpoint\saves\0x01B50 Pokémon Ultra Sun\20261101-120000"), usSave, t0);
    Put(Path.Combine(sd, @"3ds\Checkpoint\saves\0x01B50 Pokémon Ultra Sun\20261110-090000"), usSave, t0.AddDays(9));
    Put(Path.Combine(sd, @"3ds\Checkpoint\saves\0x01B51 Pokémon Ultra Moon\20261105-120000"), usSave, t0.AddDays(4)); // other title ID: ignored
    Put(Path.Combine(sd, @"3ds\Checkpoint\saves\0x0055D Pokémon X\backup"), xSave, t0);
    Put(Path.Combine(sd, @"switch\Checkpoint\saves\01008DB008C2C000 Pokémon Shield\20261102-101010"), shSave, t0.AddDays(1));
    Put(Path.Combine(sd, @"switch\Checkpoint\saves\0100ABF008968000 Pokémon Sword\20261102-101010"), shSave, t0.AddDays(1)); // a Shield save in Sword's folder
    Directory.CreateDirectory(Path.Combine(sd, @"switch\Checkpoint\saves\01008DB008C2C000 Pokémon Shield\empty backup"));

    var old = AppSettings.Current.CheckpointFolder;
    AppSettings.Current.CheckpointFolder = sd; // not saved: test only
    try
    {
        Check(CheckpointService.SplitFolder("0x01B51 Pokémon Ultra Moon") == ("01B51", "Pokémon Ultra Moon"), "3DS folder name split");
        Check(CheckpointService.SplitFolder("0100ABF008968000 Pokémon Sword") == ("0100ABF008968000", "Pokémon Sword"), "Switch folder name split");
        Check(CheckpointService.SplitFolder("IRBO Pokémon Black") == ("IRBO", "Pokémon Black"), "DS cartridge folder name split");
        var g = (string id) => GameCatalog.All.First(x => x.Id == id);
        Check(CheckpointService.Matches(g("3ds_umoon"), "0x01B51 Pokémon Ultra Moon") && !CheckpointService.Matches(g("3ds_moon"), "0x01B51 Pokémon Ultra Moon"),
            "Ultra Moon matched by ID, Moon not");
        Check(CheckpointService.Matches(g("nds_black"), "IRBO Pokémon Black") && !CheckpointService.Matches(g("nds_black2"), "IRBO Pokémon Black"), "DS game matched by name");
        Check(CheckpointService.Matches(g("sw_za"), "0100F43008C44000 Pokémon Legends: Z-A"), "Legends: Z-A matched (by title ID)");
        Check(CheckpointService.Matches(g("sw_frlg_lg"), "010034D02340E000 Pokemon LeafGreen") && !CheckpointService.Matches(g("sw_frlg_fr"), "010034D02340E000 Pokemon LeafGreen"),
            "Switch LeafGreen matched by ID, FireRed not");
        Check(CheckpointService.Matches(g("sw_lgp"), "010003F003A34000 Pokémon: Let's Go, Pikachu!"), "Let's Go Pikachu matched");

        var roots3 = CheckpointService.FindRoots(false);
        var rootsS = CheckpointService.FindRoots(true);
        Check(roots3.Any(r => r.StartsWith(sd)) && rootsS.Any(r => r.StartsWith(sd)), "Checkpoint roots found from the chosen folder");
        var um = CheckpointService.FindBackups(g("3ds_usun"), roots3.Where(r => r.StartsWith(sd)));
        Check(um.Count == 2 && um[0].BackupName == "20261110-090000", $"Ultra Sun: {um.Count} backups, newest first ({um.FirstOrDefault()?.BackupName}); Ultra Moon's folder ignored");
        var sh = CheckpointService.FindBackups(g("sw_shield"), rootsS.Where(r => r.StartsWith(sd)));
        Check(sh.Count == 1 && sh[0].Save.Save.Version == GameVersion.SH, $"Shield: {sh.Count} backup (empty backup folder and Sword's folder ignored)");
        Check(CheckpointService.FindBackups(g("sw_sword"), rootsS.Where(r => r.StartsWith(sd))).Count == 0, "a Shield save in Sword's folder isn't taken as Sword");
        Check(CheckpointService.FindBackups(g("3ds_x"), roots3.Where(r => r.StartsWith(sd))).Count == 1, "X backup found");
        var savesRoot = Path.Combine(work, "saves_copy");
        if (Directory.Exists(savesRoot)) Directory.Delete(savesRoot, true);
        var copied = CheckpointService.CopyToPc(um[1], g("3ds_usun"), savesRoot);
        Check(File.Exists(copied.Path) && copied.Path.StartsWith(savesRoot) && File.GetLastWriteTime(copied.Path) == t0, $"backup copied to the PC with its time kept: {Path.GetRelativePath(work, copied.Path)}");
        Check(SaveService.FindSaves(CheckpointService.GameFolder(g("3ds_usun"), savesRoot), g("3ds_usun")).Count == 1, "the copy is found by the normal save search");
        Check(Directory.GetLastWriteTime(um[0].Folder) <= DateTime.Now && File.Exists(um[1].Save.Path), "the SD card copy was only read");
    }
    finally { AppSettings.Current.CheckpointFolder = old; }

    // ---- The exact folder/file names Checkpoint writes (from its source: 3ds/source/paths.cpp + titleprobe.cpp,
    // switch/source/titleprobe.cpp + BackupList.cpp), filled with copies of real saves - one SD card with both systems.
    {
        var real = Path.Combine(work, "checkpoint_sd");
        if (Directory.Exists(real)) Directory.Delete(real, true);
        var pk = oldPkhex;
        // the older sample saves are only in the portable copy's PKHeX
        var baks = new[] { pk, Path.Combine(devFiles, "Updated app", "ShinyForge", "ShinyForge Portable", "Backup Tools", "PKHeX (26.10.18)") }
            .Select(d => Path.Combine(d, "bak")).Where(Directory.Exists).ToList();
        string Bak(string start) => baks.SelectMany(d => Directory.EnumerateFiles(d)).First(f => Path.GetFileName(f).StartsWith(start));
        void CopyDir(string from, string to)
        {
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var t = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(t)!);
                File.Copy(f, t, true);
            }
        }
        void PutAs(string folder, string source, string fileName)
        {
            Directory.CreateDirectory(folder);
            File.Copy(source, Path.Combine(folder, fileName), true);
        }
        var c3 = Path.Combine(real, @"3ds\Checkpoint\saves");
        var cs = Path.Combine(real, @"switch\Checkpoint\saves");
        // 3DS: "0x%05X " + English short title (Unicode kept, . , ! \ / : ? * " < > | -> space, trailing spaces cut)
        var bdsp = SaveUtil.TryGetSaveFile(Path.Combine(pk, "SaveData.bin"), out var bdspSav) ? bdspSav!.Version : GameVersion.Invalid;
        var cases = new (string Game, string Folder, string Source, string? FileName)[]
        {
            ("3ds_umoon", Path.Combine(c3, @"0x01B51 Pokémon Ultra Moon\20261112-221200"), Path.Combine(pk, "main"), "main"),
            ("3ds_usun", Path.Combine(c3, @"0x01B50 Pokémon Ultra Sun\20180228-134249"), usSave, "main"),
            ("3ds_x", Path.Combine(c3, @"0x0055D Pokémon X\20241119-133800"), xSave, "main"),
            // 3DS Virtual Console (GB/GBC): sav.dat; names as on the 3DS HOME menu
            ("gb_red", Path.Combine(c3, @"0x01710 Pokémon Red Version\20261101-120000"), Bak("Pokemon Red.sav"), "sav.dat"),
            ("gb_yellow", Path.Combine(c3, @"0x01712 Pokémon Yellow Version  Special Pikachu Edition\20261101-120000"), Bak("Pokemon Yellow.sav"), "sav.dat"),
            ("gbc_crystal", Path.Combine(c3, @"0x0172F Pokémon Crystal Version\20261101-120000"), Bak("sav.dat [DOM (C)"), "sav.dat"),
            ("gbc_gold", Path.Combine(c3, @"0x0172D Pokémon Gold Version\20261101-120000"), Bak("sav.dat [DOM (GS)"), "sav.dat"),
            // DS cartridge in a 3DS: "<game code> <12-char ROM header title>/<backup>/<ROM title>.sav"
            ("nds_black", Path.Combine(c3, @"IRBO POKEMON B\20261101-120000"), Path.Combine(pk, "Pokemon Black.sav"), "POKEMON B.sav"),
            ("nds_heartgold", Path.Combine(c3, @"IPKE POKEMON HG\20261101-120000"), Path.Combine(pk, "Pokemon HeartGold.sav"), "POKEMON HG.sav"),
            // Switch: "0x%016llX " + name, but the ID again when the name isn't ASCII (every "Pokémon" title); backup = "<date> <user>"
            ("sw_shield", Path.Combine(cs, @"0x01008DB008C2C000 0x01008DB008C2C000\20210420-120931 Dom"), Path.Combine(pk, @"shield\20210420-120931 Dom"), null),
            ("sw_pla", Path.Combine(cs, @"0x01001F5010DFA000 0x01001F5010DFA000\20220123-152959 Dom"), Path.Combine(pk, @"arceus\20220123-152959 Dom"), null),
            ("sw_violet", Path.Combine(cs, @"0x01008F6008C5E000 0x01008F6008C5E000\20261101-120000 Dom"), Path.Combine(pk, @"violet\OG Playthrough"), null),
            ("sw_za", Path.Combine(cs, @"0x0100F43008C44000 0x0100F43008C44000\20261101-120000 Dom"), Path.Combine(pk, @"legends za\main"), "main"),
            (bdsp == GameVersion.SP ? "sw_sp" : "sw_bd", Path.Combine(cs, (bdsp == GameVersion.SP ? "0x010018E011D92000 0x010018E011D92000" : "0x0100000011D90000 0x0100000011D90000") + @"\20261101-120000 Dom"),
                Path.Combine(pk, "SaveData.bin"), "SaveData.bin"),
            ("sw_frlg_lg", Path.Combine(cs, @"0x010034D02340E000 0x010034D02340E000\20261101-120000 Dom"), Path.Combine(pk, "LeafGreen_e.sav"), "LeafGreen_e.sav"),
        };
        foreach (var c in cases)
            if (c.FileName == null) CopyDir(c.Source, c.Folder); else PutAs(c.Folder, c.Source, c.FileName);

        var g = (string id) => GameCatalog.All.First(x => x.Id == id);
        foreach (var c in cases)
        {
            var game = g(c.Game);
            var root = game.IsSwitch ? cs : c3;
            var found = CheckpointService.FindBackups(game, new[] { root });
            var s = found.FirstOrDefault()?.Save.Save;
            Check(found.Count == 1 && s != null, $"{(game.IsSwitch ? "Switch" : "3DS")} {game.Title}: " +
                (s == null ? $"NOT found ({Path.GetFileName(Path.GetDirectoryName(c.Folder))})"
                           : $"found + read: {s.Version}, OT {s.OT}, TID {s.DisplayTID}, {s.BoxCount} boxes  [{Path.GetRelativePath(real, found[0].Save.Path)}]"));
            // no other game on that system claims this folder
            var title = Path.GetFileName(Path.GetDirectoryName(c.Folder))!;
            var others = GameCatalog.All.Where(x => x.IsSwitch == game.IsSwitch && x.Id != game.Id && CheckpointService.Matches(x, title)).Select(x => x.Id).ToList();
            Check(others.Count == 0, $"   folder \"{title}\" belongs to {game.Id} only" + (others.Count > 0 ? ": also " + string.Join(", ", others) : ""));
        }
        Check(!CheckpointService.Matches(g("gb_red"), "0x01234 Red Steel") && !CheckpointService.Matches(g("nds_black"), "IREO POKEMON B2")
              && CheckpointService.Matches(g("nds_black2"), "IREO POKEMON B2") && CheckpointService.Matches(g("nds_white"), "IRAD POKEMON W"),
            "look-alikes rejected (Red Steel, Black 2 for Black); other regions' DS carts accepted");

        // ---- The same SD card read over WiFi, from a mock console that answers exactly like ftpd (Checkpoint's FTP server).
        using (var ftpd = new MockFtpd(real))
        {
            var mirror = Path.Combine(work, "console_mirror");
            if (Directory.Exists(mirror)) Directory.Delete(mirror, true);
            Check(ConsoleSdService.FindPort("127.0.0.1", new[] { 50001, ftpd.Port }) == ftpd.Port, $"console FTP server found on port {ftpd.Port}");
            foreach (var id in new[] { "sw_shield", "sw_za", "sw_pla", "3ds_umoon", "nds_black", "gbc_crystal" })
            {
                var game = g(id);
                var local = Path.Combine(mirror, game.IsSwitch ? "Switch" : "3DS");
                var m = ConsoleSdService.Mirror(game, "127.0.0.1", ftpd.Port, null, local);
                var found = CheckpointService.FindBackups(game, new[] { m.Root });
                var s = found.FirstOrDefault()?.Save.Save;
                Check(m.TitleFolders == 1 && found.Count == 1 && s != null,
                    $"over WiFi: {game.Title}: {m.Downloaded} file(s) downloaded" + (s == null ? " - NOT read" : $", read {s.Version} OT {s.OT} TID {s.DisplayTID}"));
            }
            var sw = Path.Combine(mirror, "Switch");
            var shTitle = Path.Combine(real, @"switch\Checkpoint\saves\0x01008DB008C2C000 0x01008DB008C2C000");
            var again = ConsoleSdService.Mirror(g("sw_shield"), "127.0.0.1", ftpd.Port, null, sw);
            Check(again.Downloaded == 0 && again.Files > 0, $"unchanged backups aren't downloaded again ({again.Files} files checked)");
            var src = Path.Combine(shTitle, "20210420-120931 Dom");
            var second = Path.Combine(shTitle, "20261115-100000 Dom");
            Directory.CreateDirectory(second);
            File.Copy(Path.Combine(src, "main"), Path.Combine(second, "main"));
            File.SetLastWriteTime(Path.Combine(second, "main"), DateTime.Now);
            ConsoleSdService.Mirror(g("sw_shield"), "127.0.0.1", ftpd.Port, null, sw);
            var two = CheckpointService.FindBackups(g("sw_shield"), new[] { sw });
            Check(two.Count == 2 && two[0].BackupName == "20261115-100000 Dom", $"a new backup on the console shows up first ({two.FirstOrDefault()?.BackupName})");
            Directory.Delete(second, true);
            ConsoleSdService.Mirror(g("sw_shield"), "127.0.0.1", ftpd.Port, null, sw);
            Check(CheckpointService.FindBackups(g("sw_shield"), new[] { sw }).Count == 1, "a backup deleted on the console disappears from the mirror");
            var copied = CheckpointService.CopyToPc(CheckpointService.FindBackups(g("sw_za"), new[] { sw })[0], g("sw_za"), Path.Combine(work, "saves_copy"));
            Check(File.Exists(copied.Path) && copied.Save.Version == GameVersion.ZA, "a backup read over WiFi is copied to the PC like one from a card");
            var writes = ftpd.Commands.Where(c => c is not ("USER" or "PASS" or "OPTS" or "TYPE" or "PASV" or "MLSD" or "LIST" or "RETR" or "QUIT")).Distinct().ToList();
            Check(writes.Count == 0, "only read commands were sent to the console" + (writes.Count > 0 ? ": " + string.Join(", ", writes) : $" ({string.Join(" ", ftpd.Commands.Distinct())})"));
            Check(ConsoleSdService.FindPort("127.0.0.1", new[] { 50001 }) == null, "no FTP server -> nothing found (the user is told how to turn it on)");
        }
        Directory.Delete(real, true);
    }

    // every Switch game ShinyForge can open on the Switch has its HOME-menu icon (all languages)
    var noIcon = GameCatalog.ForSwitch.SelectMany(SwitchGameLauncher.TitleIds).Where(t => !File.Exists(Path.Combine(AppPaths.AssetsDir, "SwitchIcons", t + ".jpg"))).ToList();
    Check(noIcon.Count == 0, "Switch game icons for every title ID" + (noIcon.Count > 0 ? ": missing " + string.Join(", ", noIcon) : ""));

    // Gen 7 trackers are recognised
    foreach (var id in new[] { "3ds_sun", "3ds_moon", "3ds_usun", "3ds_umoon", "sw_lgp", "sw_lge" })
    {
        var wb = SpreadsheetService.FindWorkbook(GameCatalog.All.First(x => x.Id == id));
        Check(wb != null, $"{id}: tracker {(wb == null ? "NOT found" : Path.GetFileName(wb))}");
    }
}

if (tests.Contains("crashreports"))
{
    // REAL HARDWARE, read only: Atmosphère's crash / fatal / error reports from the Switch's SD card (FTP app started if needed).
    // SWITCH_IP overrides the saved IP.
    var ip = Environment.GetEnvironmentVariable("SWITCH_IP") is { Length: > 0 } e ? e : AppSettings.Current.SwitchIP;
    var port = ConsoleSdService.FindPort(ip);
    if (port == null && ConsoleFtpLauncher.RunningGame(ip, 6000) == null)
        port = ConsoleFtpLauncher.StartFtpApp(ip, 6000, m => Console.WriteLine("   " + m));
    Check(port != null, $"FTP server on the Switch {ip}: port {port}");
    if (port != null)
    {
        using var ftp = ConsoleFtp.Connect(ip, port.Value);
        var outDir = Path.Combine(work, "crash_reports");
        Directory.CreateDirectory(outDir);
        foreach (var folder in new[] { "/atmosphere/crash_reports", "/atmosphere/fatal_reports", "/atmosphere/erpt_reports", "/atmosphere/fatal_errors" })
        {
            List<FtpEntry> list;
            try { list = ftp.List(folder); } catch (Exception ex) { Console.WriteLine($"   {folder}: {ex.Message}"); continue; }
            Console.WriteLine($"   {folder}: {list.Count} entries");
            foreach (var f in list.OrderByDescending(x => x.Name).Take(12))
            {
                Console.WriteLine($"      {f.Name}");
                try { ftp.Download(folder + "/" + f.Name, Path.Combine(outDir, folder.Split('/').Last() + "__" + f.Name)); } catch (Exception ex) { Console.WriteLine("         " + ex.Message); }
            }
        }
    }
}

if (tests.Contains("lairkeep"))
{
    // Max Lair results: only the legendary stops the bot; other shinies are kept and the bot goes on
    PK8 Mon(ushort species, bool shiny) { var pk = new PK8 { Species = species, PID = 0x12345678, TID16 = 1, SID16 = 2 }; if (shiny) pk.SetShiny(); else pk.SetUnshiny(); return pk; }
    var frosmoth = Mon((ushort)Species.Frosmoth, true); var zygarde = Mon((ushort)Species.Zygarde, true);
    var plain = Mon((ushort)Species.Hitmonlee, false); var plainLeg = Mon((ushort)Species.Zygarde, false);
    var pick = ShinyForge.EncounterBot.EncounterBotLair.Pick(new (PK8?, bool)[] { (plain, false), (frosmoth, true), (plain, false), (plainLeg, false) }, true, false);
    Check(pick == (2, false, true), $"Max Lair: a shiny Frosmoth (matches \"any shiny\") is kept and the bot goes on {pick}");
    pick = ShinyForge.EncounterBot.EncounterBotLair.Pick(new (PK8?, bool)[] { (plain, false), (frosmoth, true), (plain, false), (zygarde, true) }, true, false);
    Check(pick == (4, true, false), $"Max Lair: a shiny Zygarde wins over a shiny Frosmoth and stops the bot {pick}");
    pick = ShinyForge.EncounterBot.EncounterBotLair.Pick(new (PK8?, bool)[] { (frosmoth, true), (plain, false), (plain, false), (plainLeg, false) }, false, false);
    Check(pick == (0, false, false), $"Max Lair: with Keep shinies off, a shiny Frosmoth isn't taken and doesn't stop the bot {pick}");
    pick = ShinyForge.EncounterBot.EncounterBotLair.Pick(new (PK8?, bool)[] { (frosmoth, true), (plain, false), (plain, false), (plainLeg, false) }, true, true);
    Check(pick == (1, true, false), $"Max Lair: stop conditions naming Frosmoth stop the bot on it {pick}");
    pick = ShinyForge.EncounterBot.EncounterBotLair.Pick(new (PK8?, bool)[] { (plain, false), (plain, false), (plain, false), (null, false) }, true, false);
    Check(pick == (0, false, false), $"Max Lair: no shiny, nothing taken {pick}");

    // Discord: a clip over 10 MB is made smaller (end kept) and uploaded as a file
    var src = Environment.GetEnvironmentVariable("CLIP") ?? "";
    if (File.Exists(src))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (small, note) = ShinyForge.Services.NotifyService.DiscordVideo(src);
        Console.WriteLine($"   {new FileInfo(src).Length / 1e6:0.0} MB -> {(small != null ? new FileInfo(small).Length / 1e6 : 0):0.0} MB in {sw.Elapsed.TotalSeconds:0.0} s {note.Trim()}");
        Check(small != null && new FileInfo(small).Length <= ShinyForge.Services.NotifyService.DiscordFileLimit, "a 30 MB clip is made small enough for Discord");
        if (small != null && small != src) { File.Copy(small, Path.Combine(work, "discord-clip.mp4"), true); File.Delete(small); }
        // a fake Discord webhook receives it
        var http = new System.Net.HttpListener(); http.Prefixes.Add("http://127.0.0.1:8799/hook/"); http.Start();
        long got = 0; string body = "";
        var server = Task.Run(async () =>
        {
            var ctx = await http.GetContextAsync();
            using var ms = new MemoryStream(); await ctx.Request.InputStream.CopyToAsync(ms); got = ms.Length;
            body = System.Text.Encoding.UTF8.GetString(ms.ToArray(), 0, (int)Math.Min(ms.Length, 2000));
            ctx.Response.StatusCode = 200; ctx.Response.Close();
        });
        var s = AppSettings.Current; var (hook, topic) = (s.DiscordWebhookUrl, s.NtfyTopic);
        s.DiscordWebhookUrl = "http://127.0.0.1:8799/hook/"; s.NtfyTopic = "";
        var result = ShinyForge.Services.NotifyService.SendAsync("🎬 Clip: shiny Tsareena", "test clip", videoPath: src).Result;
        s.DiscordWebhookUrl = hook; s.NtfyTopic = topic;
        server.Wait(10000); http.Stop();
        Check(result.Contains("Discord: sent") && got > 1_000_000 && got <= ShinyForge.Services.NotifyService.DiscordFileLimit + 100_000 && body.Contains("filename=") && body.Contains("payload_json"),
              $"the clip is uploaded to the Discord webhook as a file ({got / 1e6:0.0} MB, {result})");
        Check(Directory.GetFiles(Path.GetTempPath(), "ShinyForge-discord-*.mp4").Length == 0, "the smaller copy is deleted after uploading");
    }
}

if (tests.Contains("lairtally"))
{
    // Max Lair: one adventure = one encounter of the hunt; other modes: each Pokémon; taken over from the log
    var log = new[]
    {
        "2026-12-16 09:00:00  Encounter bot: Starting Max Lair (Zygarde) for Pokémon Sword.",
        "2026-12-16 09:00:05  Encounter bot: Talking to lair lady...",
        "2026-12-16 09:00:19  Encounter bot: Select Solo...",
        "2026-12-16 09:04:00  Encounter bot: Encounter: 1 | Hitmonlee (M)",
        "2026-12-16 09:04:00  Encounter bot: Encounter: 2 | Zygarde",
        "2026-12-16 09:05:00  Encounter bot: Select Solo...",
        "2026-12-16 10:00:00  Encounter bot: Starting Encounter bot: Regigigas for Pokémon Shield.",
        "2026-12-16 10:00:30  Encounter bot: Encounter: 1 | Regigigas",
        "2026-12-16 10:01:30  Encounter bot: Encounter: 2 | Regigigas",
        "2026-12-16 10:02:30  Something else: Select Solo...",
    };
    var got = ShinyForge.Services.BotEncounterTally.ImportLog(log);
    Check(got.SequenceEqual(new[] { "2026-12-16 09:00:19,sw_sword", "2026-12-16 09:05:00,sw_sword", "2026-12-16 10:00:30,sw_shield", "2026-12-16 10:01:30,sw_shield" }),
          "the log's Max Lair adventures and other encounters are taken over per game: " + string.Join(" ; ", got));
    var real = Environment.GetEnvironmentVariable("REALLOG") ?? "";
    if (File.Exists(real))
    {
        var rows = ShinyForge.Services.BotEncounterTally.ImportLog(File.ReadLines(real));
        foreach (var g in rows.GroupBy(r => r[..10] + " " + r[20..])) Console.WriteLine($"   {g.Key}: {g.Count()}");
    }
}

if (tests.Contains("ldnswap"))
{
    // REAL HARDWARE, writes to the SD card: backs up the Switch's ldn_mitm and puts the build named by LDN_BUILD in its place
    // (a folder of Assets/Switch/ldn_mitm, e.g. 1.12.3-sbnet; LDN_BACKUP = backup folder). Takes effect after a restart.
    var ip = Environment.GetEnvironmentVariable("SWITCH_IP") is { Length: > 0 } e ? e : AppSettings.Current.SwitchIP;
    var src = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "ShinyForge", "Assets", "Switch", "ldn_mitm",
                           Environment.GetEnvironmentVariable("LDN_BUILD") ?? "1.12.3-sbnet");
    var backup = Environment.GetEnvironmentVariable("LDN_BACKUP") ?? Path.Combine(work, "ldn_backup");
    Check(File.Exists(Path.Combine(src, "exefs.nsp")), "the new build is there: " + Path.GetFullPath(src));
    var port = ConsoleSdService.FindPort(ip);
    if (port == null && ConsoleFtpLauncher.RunningGame(ip, 6000) == null)
        port = ConsoleFtpLauncher.StartFtpApp(ip, 6000, m => Console.WriteLine("   " + m));
    Check(port != null, $"FTP server on the Switch {ip}: port {port}");
    if (port != null && File.Exists(Path.Combine(src, "exefs.nsp")))
    {
        using var ftp = ConsoleFtp.Connect(ip, port.Value);
        var map = new (string local, string remote)[]
        {
            ("exefs.nsp", "/atmosphere/contents/4200000000000010/exefs.nsp"),
            ("toolbox.json", "/atmosphere/contents/4200000000000010/toolbox.json"),
            ("ldnmitm_config.ovl", "/switch/.overlays/ldnmitm_config.ovl"),
            ("ldnmitm_config.nro", "/switch/ldnmitm_config/ldnmitm_config.nro"),
        };
        Directory.CreateDirectory(backup);
        var backedUp = true;
        foreach (var (local, remote) in map)
            try { ftp.Download(remote, Path.Combine(backup, local)); Console.WriteLine($"   backed up {remote} ({new FileInfo(Path.Combine(backup, local)).Length} bytes)"); }
            catch (Exception ex) { Console.WriteLine($"   {remote}: {ex.Message}"); if (local == "exefs.nsp") backedUp = false; }
        Check(backedUp, "the current ldn_mitm is backed up to " + backup);
        if (backedUp)
        {
            foreach (var (local, remote) in map)
            {
                ftp.Upload(Path.Combine(src, local), remote);
                var dir = remote[..remote.LastIndexOf('/')];
                var size = ftp.List(dir).FirstOrDefault(x => x.Name == remote[(dir.Length + 1)..])?.Size;
                Check(size == new FileInfo(Path.Combine(src, local)).Length, $"{remote} written ({size} bytes)");
            }
            Check(ftp.List("/atmosphere/contents/4200000000000010/flags").Any(x => x.Name == "boot2.flag"), "boot2.flag is there (starts at boot)");
        }
    }
}

if (tests.Contains("switchftp"))
{
    // REAL HARDWARE: opens the Homebrew Menu on the Switch (game must be closed), starts the FTP app, reads every Pokémon backup.
    ConsoleFtpLauncher.ScreenshotDir = Path.Combine(work, "hbmenu_scan");
    if (Directory.Exists(ConsoleFtpLauncher.ScreenshotDir)) Directory.Delete(ConsoleFtpLauncher.ScreenshotDir, true);
    var s = AppSettings.Current;
    Console.WriteLine($"   Switch {s.SwitchIP}, sys-botbase port {s.SwitchPort}");
    var port = ConsoleSdService.FindPort(s.SwitchIP);
    if (port == null)
    {
        var game = ConsoleFtpLauncher.RunningGame(s.SwitchIP, s.SwitchPort);
        Check(game == null, game == null ? "no game open on the Switch" : $"a game is open ({game}) - close it first");
        if (game == null)
            try { port = ConsoleFtpLauncher.StartFtpApp(s.SwitchIP, s.SwitchPort, m => Console.WriteLine("   " + m)); }
            catch (Exception e) { Check(false, "starting the FTP app: " + e.Message); }
    }
    Check(port != null, $"FTP server on the Switch: port {port}");
    if (port != null)
    {
        using (var ftp = ConsoleFtp.Connect(s.SwitchIP, port.Value))
        {
            var titles = ftp.List(ConsoleSdService.RemoteSaves(true));
            Console.WriteLine($"   {titles.Count} Checkpoint title folders on the SD card:");
            foreach (var t in titles) Console.WriteLine($"      {t.Name}");
        }
        var mirror = Path.Combine(work, "switch_sd");
        foreach (var game in GameCatalog.ForSwitch)
        {
            var m = ConsoleSdService.Mirror(game, s.SwitchIP, port.Value, null, mirror);
            if (m.TitleFolders == 0) continue;
            if (m.Files == 0) { Console.WriteLine($"   {game.Title}: Checkpoint folder exists, no backups yet"); continue; }
            var found = CheckpointService.FindBackups(game, new[] { m.Root });
            var sv = found.FirstOrDefault()?.Save.Save;
            Check(found.Count > 0, $"{game.Title}: {m.Files} file(s), {found.Count} readable backup(s)" +
                (sv == null ? " - files: " + string.Join(", ", Directory.EnumerateFiles(m.Root, "*", SearchOption.AllDirectories)
                                   .Where(f => CheckpointService.Matches(game, Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f))!)))
                                   .Select(f => $"{Path.GetFileName(f)} ({new FileInfo(f).Length} B)"))
                            : $"; newest: {sv.Version}, OT {sv.OT}, TID {sv.DisplayTID}, {sv.PlayedHours}h"));
        }
    }
}

if (tests.Contains("homemenu"))
{
    // Offline: SelfTest <work> homemenu <folder with Switch HOME screenshots> - frame, icon, user-count and All Software checks
    // on saved screenshots (row*.jpg = HOME row, all_*.jpg = All Software, as_open.jpg = "Who is using the software?").
    var dir = args.Skip(1).First(a => a != "homemenu" && Directory.Exists(a));
    RgbImage Load(string f) => Images.Decode(File.ReadAllBytes(Path.Combine(dir, f)))!;
    List<double[]> Icons(string id) => SwitchGameLauncher.IconPrints(SwitchGameLauncher.TitleIds(GameCatalog.Get(id)));
    bool IconAt(RgbImage img, int x, int y, int w, string id)
    {
        var p = ConsoleFtpLauncher.Fingerprint(img, (x + 10, y + 10, w - 20, w - 20));
        return Icons(id).Min(i => ConsoleFtpLauncher.Difference(p, i)) <= 22;
    }
    var row10 = Load("row10.jpg");
    Check(SwitchGameLauncher.SelectedBox(row10) is { X: >= 900 and <= 915, W: > 260 }, $"HOME row: the selected tile's frame ({SwitchGameLauncher.SelectedBox(row10)})");
    Check(SwitchGameLauncher.SelectedBox(Load("wrap_left.jpg")) is { X: < 160 }, "HOME row: the cursor on the first game is recognised");
    Check(SwitchGameLauncher.SelectedBox(Load("as_sel2.jpg")) == null, "HOME row: \"All Software\" (no tile frame) is recognised");
    Check(IconAt(row10, 647, 194, 256, "sw_frlg_lg") && !IconAt(row10, 647, 194, 256, "sw_frlg_fr") && IconAt(row10, 377, 194, 256, "sw_frlg_fr"),
        "HOME row: LeafGreen and FireRed told apart by their icons");
    var all0 = Load("all_0.jpg");
    Check(SwitchGameLauncher.SelectedBox(all0) is { W: > 170 and < 200 }, "All Software: the selected icon's frame");
    Check(IconAt(all0, 829, 351, 174, "sw_frlg_lg") && !IconAt(all0, 645, 351, 174, "sw_frlg_lg") && !IconAt(all0, 93, 167, 174, "sw_frlg_lg"),
        "All Software: LeafGreen found among the other games");
    Check(SwitchGameLauncher.SelectedBox(Load("all_d5.jpg")) is { Y: > 300 and < 360 }, "All Software: frame found under the name tooltip");
    var picker = Load("as_open.jpg");
    Check(ConsoleFtpLauncher.IsUserPicker(picker) && SwitchGameLauncher.CountUsers(picker) == 3, $"user picker: {SwitchGameLauncher.CountUsers(picker)} users");
}

if (tests.Contains("switchfind"))
{
    // REAL HARDWARE, starts nothing: SelfTest <work> switchfind <game id> - HOME menu, cursor on the first game, then the game is
    // looked for along the HOME row and in All Software; the cursor is left on it (no A), then back to HOME.
    var s = AppSettings.Current;
    var game = GameCatalog.Get(args.Skip(1).First(a => a != "switchfind" && GameCatalog.All.Any(g => g.Id == a)));
    using var bot = new SysBotSession(s.SwitchIP, s.SwitchPort);
    Check(bot.TitleId() == null, "nothing is running on the Switch (nothing will be started)");
    bot.Tap("HOME", 1500);
    // the starting point is the first game wherever the cursor was: on a user icon (top), the round buttons (bottom), All Software
    foreach (var (name, button, times) in new[] { ("a user icon", "DUP", 2), ("the bottom buttons", "DDOWN", 2), ("the end of the row", "DRIGHT", 15) })
    {
        for (var i = 0; i < times; i++) bot.Tap(button, 250);
        SwitchGameLauncher.Box? b = null;
        try { b = SwitchGameLauncher.StartAtFirstGame(bot).Box; } catch (IOException e) { Console.WriteLine("   " + e.Message); }
        if (bot.Screenshot() is { } at) File.WriteAllBytes(Path.Combine(work, $"start_from_{button}.jpg"), at);
        Check(b is { X: < 160, W: > 220 }, $"from {name}: cursor on the first game, nothing left of it ({b}, start_from_{button}.jpg)");
    }
    var (img, box) = SwitchGameLauncher.StartAtFirstGame(bot);
    Check(box.X < 160, $"cursor on the first game of the HOME menu ({box})");
    var icons = SwitchGameLauncher.IconPrints(SwitchGameLauncher.TitleIds(game));
    var onRow = SwitchGameLauncher.FindOnHomeRow(bot, icons, ref img, ref box, CancellationToken.None);
    var where = onRow ? "on the HOME row" : SwitchGameLauncher.FindInAllSoftware(bot, icons, m => Console.WriteLine("   " + m), CancellationToken.None) ? "in All Software" : null;
    if (bot.Screenshot() is { } shot) File.WriteAllBytes(Path.Combine(work, $"found_{game.Id}.jpg"), shot);
    Check(where != null, $"Pokémon {game.Title} found {where ?? "nowhere"} (screenshot found_{game.Id}.jpg)");
    if (!onRow) bot.Tap("B", 1000);
    bot.Tap("HOME", 1000);
    Check(bot.TitleId() == null, "still nothing running");
}

if (tests.Contains("updatesall"))
{
    // Every tool: a newer version is found, shown in the tool's OWN row, kept after the window's re-check, with the right
    // kind of update. Tools whose path can be pointed elsewhere get a fake OLDER copy (in memory only - nothing is saved);
    // the others are checked as they are on this PC.
    var s = AppSettings.Current;
    var real = await DependencyService.CheckUpdates();
    await DependencyService.ReadVersions();
    foreach (var d in DependencyService.All) Console.WriteLine($"   {d.Name,-20} {d.Version ?? "-",-18} {d.State}");
    foreach (var u in real) Console.WriteLine($"   found: {u.Item}: {u.Message}");
    var extras = new[] { "sys-botbase (Switch)", "PKHeX library", "Game artwork" };
    Check(real.All(u => DependencyService.All.Any(d => d.Name == u.Item) || extras.Contains(u.Item)),
        "every update belongs to a tool row (or is one of: sys-botbase on the Switch, PKHeX library, artwork)");
    Check(real.All(u => DependencyService.All.FirstOrDefault(d => d.Name == u.Item) is not { } d || d.State == DepState.UpdateAvailable),
        "every tool with an update shows 'Update available'");

    // fake older copies: a program whose version is 1.0.0.0 (SysBot.exe says that) / older folder names
    var oldExe = Path.Combine(work, "old-tool", "Tool.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(oldExe)!);
    File.Copy(s.SysBotPath, oldExe, true); // SysBot.exe's own version is 1.0.0.0
    var oldPa = Path.Combine(work, "PA-SerialPrograms-Windows-x64-0.60.0-20250101", "SerialPrograms-Windows.cmd");
    Directory.CreateDirectory(Path.GetDirectoryName(oldPa)!); File.WriteAllText(oldPa, "rem test");
    var oldBot = Path.Combine(work, "Sys-EncounterBot.NET-2.6.0", "SysBot.Pokemon.WinForms", "bin", "Release", "SysBot.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(oldBot)!); File.WriteAllText(oldBot, "test");
    var keep = (s.PKHeXPath, s.StreamlabsPath, s.PokemonAutomationPath, s.SysBotPath);
    try
    {
        s.PKHeXPath = oldExe; s.StreamlabsPath = oldExe; s.PokemonAutomationPath = oldPa; s.SysBotPath = oldBot;
        foreach (var d in DependencyService.All) d.Version = null; // read again from the fake copies
        var found = await DependencyService.CheckUpdates();
        foreach (var (name, apply) in new[] { ("PKHeX", true), ("Streamlabs Desktop", true), ("Pokémon Automation", true), ("SysBot.exe", false) })
        {
            var dep = DependencyService.All.First(d => d.Name == name);
            var u = DependencyService.UpdateFor(dep);
            Check(u != null && dep.State == DepState.UpdateAvailable, $"{name} (fake older copy): 'Update available' in its own row - {u?.Message}");
            DependencyService.Refresh(dep);
            Check(dep.State == DepState.UpdateAvailable, $"{name}: still 'Update available' after the window re-checks it");
            Check((u?.Apply != null) == apply, $"{name}: {(apply ? "has an Update button" : "report only (built from source)")}");
        }
    }
    finally
    {
        (s.PKHeXPath, s.StreamlabsPath, s.PokemonAutomationPath, s.SysBotPath) = keep;
        DependencyService.ForgetSysBotCheck();
        foreach (var d in DependencyService.All) d.Version = null;
        var back = await DependencyService.CheckUpdates();
        Check(back.Select(u => u.Item).OrderBy(x => x).SequenceEqual(real.Select(u => u.Item).OrderBy(x => x)), "real tools restored: the same updates as before");
    }
}

if (tests.Contains("toolupdate"))
{
    // REAL download: every tool with a newer release is marked in its own row, stays marked after a re-check, and the
    // update really installs it: SelfTest <work> toolupdate <tool name>
    var name = args.Skip(1).FirstOrDefault(a => a != "toolupdate") ?? "pokeldn";
    var found = await DependencyService.CheckUpdates();
    foreach (var u in found) Console.WriteLine($"   update: {u.Item}: {u.Message}");
    var dep = DependencyService.All.First(d => d.Name == name);
    var upd = DependencyService.UpdateFor(dep);
    Check(upd != null && dep.State == DepState.UpdateAvailable, $"{name}: shown as 'Update available' ({upd?.Message})");
    DependencyService.Refresh(dep);
    Check(dep.State == DepState.UpdateAvailable, $"{name}: still 'Update available' after the window re-checks it");
    if (upd != null)
    {
        var msg = await DependencyService.ApplyUpdate(upd, m => Console.WriteLine("   " + m));
        Console.WriteLine("   " + msg);
        Check(dep.State == DepState.Ok && DependencyService.UpdateFor(dep) == null, $"{name}: up to date after updating (now {dep.Version})");
        var again = await DependencyService.CheckUpdates();
        Check(again.All(u => u.Item != name), $"{name}: a fresh check finds nothing newer");
    }
}

if (tests.Contains("stoptargets"))
{
    // Offline: which Pokémon each hunt game offers, and the impossible picks refused with the user's message.
    foreach (var id in new[] { "sw_frlg_lg", "sw_sword", "sw_bd", "sw_lgp", "3ds_x", "3ds_usun", "3ds_or", "gb_red", "gbc_crystal" })
    {
        if (GameCatalog.All.FirstOrDefault(g => g.Id == id) is not { } g) { Console.WriteLine($"   ({id} not in the catalog)"); continue; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var list = StopTargets.Available(g);
        Console.WriteLine($"   {g.Title,-22} {list.Count,4} Pokémon, {list.Count(o => !o.ShinyPossible),3} shiny-locked  ({sw.Elapsed.TotalSeconds:F1} s)  " +
                          string.Join(", ", list.Where(o => !o.ShinyPossible).Select(o => o.Name)));
    }
    var lg = GameCatalog.Get("sw_frlg_lg");
    var sword = GameCatalog.Get("sw_sword");
    string? P(Game g, ushort sp, string gender = "any", string shiny = "any", int form = -1) =>
        StopTargets.Problem(g, new StopTarget { Species = sp, Gender = gender, Shiny = shiny, Form = form });
    Check(P(lg, 113, "female") == null && P(lg, 113, "male") is { } male && male.Contains("does not exist"), "LeafGreen: female Chansey ok, male Chansey refused with the warning");
    Check(P(lg, 81, "female") != null && P(lg, 81) == null, "genderless Magnemite: 'female' refused, 'any' ok");
    Check(P(lg, 386, shiny: "shiny") == null, "LeafGreen: shiny Deoxys possible");
    Check(P(lg, 25, shiny: "square") != null, "LeafGreen has no square shinies");
    Check(StopTargets.Available(lg).First(o => o.Species == 201).Forms.Count(f => f.Length > 0) == 28, "LeafGreen: Unown has 28 forms");
    Check(P(sword, 888, shiny: "shiny") != null && P(sword, 888) == null, "Sword: Zacian is shiny-locked");
    Check(P(sword, 52, form: 2) == null && P(sword, 52, form: 3) != null, "Sword: Galarian Meowth ok, a Meowth form that doesn't exist refused");
    Check(P(lg, 52, form: 2) != null && P(lg, 52) == null, "LeafGreen: no Galarian Meowth (Gen 3), Meowth itself ok");
    Check(P(lg, 133) == null && P(lg, 810) != null, "LeafGreen: Eevee yes, Grookey (Gen 8) no");
    // what the bots get (in memory only - settings aren't saved): SysBot's stop conditions and the Python hunter's targets
    var keepSword = AppSettings.Current.For("sw_sword").StopTargets;
    var keepLg = AppSettings.Current.For("sw_frlg_lg").StopTargets;
    try
    {
        AppSettings.Current.For("sw_sword").StopTargets = new() { new StopTarget { Species = 133, Gender = "female", Shiny = "square" } };
        var cfg = Path.Combine(work, "sysbot-config.json");
        File.WriteAllText(cfg, "{\"StopConditions\": {\"TargetNatures\": \"Jolly\"}, \"Bots\": []}");
        HuntService.PrepareSysBotConfig(cfg, "192.0.2.1", 6000, 1, sword);
        var stop = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cfg))!["StopConditions"]!;
        Check((int)stop["StopOnSpecies"]! == 133 && (int)stop["TargetGender"]! == 2 && (int)stop["ShinyTarget"]! == 4 && stop["StopOnForm"] == null
              && (string)stop["TargetNatures"]! == "Jolly", $"SysBot gets the first target (square-shiny female Eevee), other settings kept: {stop.ToJsonString()}");
        AppSettings.Current.For("sw_sword").StopTargets = new();
        HuntService.PrepareSysBotConfig(cfg, "192.0.2.1", 6000, 1, sword);
        stop = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cfg))!["StopConditions"]!;
        Check((int)stop["StopOnSpecies"]! == 0 && (int)stop["ShinyTarget"]! == 2, "no targets: SysBot stops on any shiny");

        AppSettings.Current.For("sw_frlg_lg").StopTargets = new() { new StopTarget { Species = 386, Shiny = "shiny" }, new StopTarget { Species = 201, Form = 3 } };
        var bot = Path.Combine(work, "pybot"); Directory.CreateDirectory(bot);
        HuntService.WriteBotOverrides(bot, lg);
        var py = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(bot, "shinyforge.json")))!["stop_rules"]!["targets"]!.AsArray();
        Check(py.Count == 2 && (int)py[0]!["species_index"]! == 410 && (string)py[0]!["shiny"]! == "shiny" && (int)py[1]!["species_index"]! == 201 && (int)py[1]!["form"]! == 3,
            $"Python hunter gets the targets with Gen 3 internal numbers (Deoxys = 410): {py.ToJsonString()}");
    }
    finally { AppSettings.Current.For("sw_sword").StopTargets = keepSword; AppSettings.Current.For("sw_frlg_lg").StopTargets = keepLg; }

    if (tests.Contains("debug"))
        foreach (var (g, sp, form) in new[] { (sword, (ushort)888, (byte)0), (sword, (ushort)52, (byte)1), (sword, (ushort)52, (byte)2), (lg, (ushort)201, (byte)5) })
        {
            var pk = PKHeX.Core.EntityBlank.GetBlank(g.Versions[0].Context, PKHeX.Core.LanguageID.English);
            pk.Species = sp; pk.Form = form;
            var encs = PKHeX.Core.EncounterMovesetGenerator.GenerateEncounters(pk, ReadOnlyMemory<ushort>.Empty, g.Versions).Take(12).ToList();
            Console.WriteLine($"   {g.Title} #{sp} form {form}: {encs.Count} encounters: " + string.Join("; ", encs.Select(e => $"{e.GetType().Name} shiny={e.Shiny} form={e.Form}")));
            var o = StopTargets.Available(g).FirstOrDefault(x => x.Species == sp);
            Console.WriteLine($"      option: forms=[{string.Join(", ", o?.Forms ?? Array.Empty<string>())}] shinyPossible={o?.ShinyPossible}");
        }
}

if (tests.Contains("pk9hits"))
{
    // Decodes a memory-search hit list (one JSON per line: chain, addr, enc = encrypted PK9 hex) with PKHeX.
    var file = Environment.GetEnvironmentVariable("PK9HITS") ?? Path.Combine(work, "hits.txt");
    foreach (var line in File.ReadLines(file))
    {
        var j = System.Text.Json.JsonDocument.Parse(line).RootElement;
        var raw = Convert.FromHexString(j.GetProperty("enc").GetString()!);
        if (raw.Length < 0x158) raw = raw.Concat(new byte[0x158 - raw.Length]).ToArray();
        var pk = new PK9(raw);
        var chain = string.Join(",", j.GetProperty("chain").EnumerateArray().Select(x => "0x" + x.GetInt64().ToString("X")));
        Console.WriteLine($"{EncounterReader.Headline(pk)}  OT '{pk.OriginalTrainerName}' TID {pk.DisplayTID} EC {pk.EncryptionConstant:X8} valid {pk.ChecksumValid}  @{j.GetProperty("addr").GetInt64():X}  [{chain}]");
    }
}

if (tests.Contains("enclive"))
{
    // REAL HARDWARE, read only: SelfTest <work> enclive [game id] - reads the wild Pokémon of the game running on the Switch
    // (the game id only picks the page; the reader follows the running title).
    var gameId = tests.FirstOrDefault(t => t.StartsWith("sw_")) ?? "sw_sword";
    var st = AppSettings.Current;
    Console.WriteLine($"Switch {st.SwitchIP}:{st.SwitchPort}");
    using var reader = EncounterReader.Open(GameCatalog.Get(gameId), st.SwitchIP, st.SwitchPort, st.ThreeDSIP, Console.WriteLine);
    Console.WriteLine("Source: " + reader.Source);
    var snap = reader.Read();
    foreach (var s in snap.Slots)
    {
        Console.WriteLine($"   [{s.Where}] {EncounterReader.Headline(s.Pokemon, s.Partial)}");
        foreach (var (l, v) in EncounterReader.Details(s.Pokemon, s.Partial)) Console.WriteLine($"        {l}: {v}");
    }
    foreach (var n in snap.Notes) Console.WriteLine("   note: " + n);
    Check(true, $"live read: {snap.Slots.Count} Pokémon");
}

if (tests.Contains("encbot"))
{
    // Sys-EncounterBot built in: its settings (taken over from SysBot.exe's config.json, saved and read back), the BDSP tables,
    // and Max Lair against a fake Shield: the lair path is edited to the chosen legendary (Heatran) and 1HKO is switched on.
    var json = new System.Text.Json.JsonSerializerOptions
    {
        WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };
    var sysbotCfg = Environment.GetEnvironmentVariable("SYSBOT_CONFIG") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Sys-EncounterBot-2.7.1", "config.json");
    if (File.Exists(sysbotCfg))
    {
        var hub = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(sysbotCfg))!["Hub"]!;
        var imported = System.Text.Json.JsonSerializer.Deserialize<ShinyForge.EncounterBot.PokeBotHubConfig>(hub, json)!;
        Console.WriteLine($"   SysBot config: lair path {imported.SWSH_Encounter.MaxLairSettings.EditLairPath}, mode {imported.SWSH_Encounter.EncounteringType}, stop on {imported.StopConditions.StopOnSpecies}");
        Check(imported.SWSH_Encounter.MaxLairSettings.EditLairPath == (ShinyForge.EncounterBot.LairSpecies)hub["SWSH_Encounter"]!["MaxLairSettings"]!["EditLairPath"]!.GetValue<int>(),
            "SysBot.exe's settings are taken over (lair path, numbers as enums)");
    }
    var all = new ShinyForge.EncounterBot.PokeBotHubConfig();
    all.SWSH_Encounter.EncounteringType = ShinyForge.EncounterBot.EncounterMode.MaxLair;
    all.SWSH_Encounter.MaxLairSettings.EditLairPath = ShinyForge.EncounterBot.LairSpecies.Heatran;
    all.StopConditions.StopOnForm = 0;
    var text = System.Text.Json.JsonSerializer.Serialize(all, json);
    var back = System.Text.Json.JsonSerializer.Deserialize<ShinyForge.EncounterBot.PokeBotHubConfig>(text, json)!;
    Check(System.Text.Json.JsonSerializer.Serialize(back, json) == text && text.Contains("\"Heatran\""), "encounter bot settings save and read back unchanged");
    foreach (var res in new[] { "FieldEncountTable_d", "FieldEncountTable_p" })
    {
        var raw = res.EndsWith("_d") ? ShinyForge.EncounterBot.Resources.FieldEncountTable_d : ShinyForge.EncounterBot.Resources.FieldEncountTable_p;
        var table = System.Text.Json.JsonSerializer.Deserialize<ShinyForge.EncounterBot.EncounterTable>(raw,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString });
        Check(table?.table?.Count > 100, $"BDSP {res} reads ({table?.table?.Count} zones)");
    }
    Check(ShinyForge.EncounterBot.Resources.text_bdsp_00000_en.Length > 1000, "BDSP place names read");
    var bd = GameCatalog.All.First(g => g.Bot == BotKind.SysBotBDSP);
    var lg = GameCatalog.All.First(g => g.Bot == BotKind.SysBotLGPE);
    var sh = GameCatalog.All.First(g => g.Id == "sw_shield");
    Check(EncounterBotService.RoutinesFor(sh).Count == 6 && EncounterBotService.RoutinesFor(lg).Count == 2 && EncounterBotService.RoutinesFor(bd).Count == 2,
        "every Sys-EncounterBot bot is offered for its games");

    // ---- fake Shield over a fake sys-botbase
    var heap = new Dictionary<ulong, byte>();
    var main = new Dictionary<ulong, byte>();
    var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
    void Put(Dictionary<ulong, byte> m, ulong at, byte[] d) { lock (m) for (int i = 0; i < d.Length; i++) m[at + (ulong)i] = d[i]; }
    byte[] Get(Dictionary<ulong, byte> m, ulong at, int n) { var r = new byte[n]; lock (m) for (int i = 0; i < n; i++) r[i] = m.TryGetValue(at + (ulong)i, out var b) ? b : (byte)0; return r; }
    var sav = new SAV8SWSH();
    sav.OT = "Tester"; sav.Language = (int)LanguageID.English; sav.TID16 = 12345; sav.SID16 = 54321; sav.Version = GameVersion.SH;
    Put(heap, ShinyForge.EncounterBot.PokeDataOffsets.TrainerDataOffset, sav.MyStatus.Data.ToArray());
    Put(heap, ShinyForge.EncounterBot.PokeDataOffsets.TextSpeedOffset, new byte[] { 2 });                       // text speed fast
    Put(heap, ShinyForge.EncounterBot.PokeDataOffsets.LairSpeciesSelector, BitConverter.GetBytes((ushort)145)); // the path starts at Zapdos
    Put(main, ShinyForge.EncounterBot.PokeDataOffsets.demageOutputOffset, BitConverter.GetBytes(0x7900E808u));  // normal damage code
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    var clients = new System.Collections.Concurrent.ConcurrentBag<System.Net.Sockets.TcpClient>();
    _ = Task.Run(() =>
    {
        while (true)
        {
            System.Net.Sockets.TcpClient c;
            try { c = listener.AcceptTcpClient(); } catch { return; }
            clients.Add(c);
            _ = Task.Run(() =>
            {
                using var _c = c;
                using var st = c.GetStream();
                using var r = new StreamReader(st);
                void W(string s) { var b = System.Text.Encoding.ASCII.GetBytes(s + "\n"); st.Write(b, 0, b.Length); }
                string? line;
                try
                {
                    while ((line = r.ReadLine()) != null)
                    {
                        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length == 0) continue;
                        log.Enqueue(line);
                        ulong Hex(string s) => Convert.ToUInt64(s[2..], 16);
                        switch (p[0])
                        {
                            case "getTitleID": W("01008DB008C2C000"); break;
                            case "getVersion": W("2.5"); break;
                            case "peek": W(Convert.ToHexString(Get(heap, Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekMain": W(Convert.ToHexString(Get(main, Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekAbsolute": W(Convert.ToHexString(new byte[int.Parse(p[2])])); break;
                            case "poke": Put(heap, Hex(p[1]), Convert.FromHexString(p[2][2..])); break;
                            case "pokeMain": Put(main, Hex(p[1]), Convert.FromHexString(p[2][2..])); break;
                            case "pointerAll": W("0000000000000000"); break;
                        }
                    }
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            });
        }
    });
    AppSettings.Current.SwitchConnection = "WiFi";
    var c = EncounterBotService.Config;
    var saved = System.Text.Json.JsonSerializer.Serialize(c, json); // the real settings are put back afterwards
    c.SWSH_Encounter.EncounteringType = ShinyForge.EncounterBot.EncounterMode.MaxLair;
    c.SWSH_Encounter.MaxLairSettings.EditLairPath = ShinyForge.EncounterBot.LairSpecies.Heatran;
    c.SWSH_Encounter.MaxLairSettings.InstantKill = true;
    c.ScreenDetection = ShinyForge.EncounterBot.ScreenDetectionMode.ConsoleLanguageSpecific;
    c.ConsoleLanguage = ShinyForge.EncounterBot.ConsoleLanguageParameter.English;
    var gs = AppSettings.Current.For(sh.Id);
    var targetsBefore = gs.StopTargets.ToList();
    gs.StopTargets.Clear();
    var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
    EncounterBotService.Logged += l => { lines.Enqueue(l); Console.WriteLine("   bot: " + l.Replace("\n", " | ")); };
    EncounterBotService.Start(sh, ShinyForge.EncounterBot.PokeRoutineType.SWSH_EncounterBot, "127.0.0.1", port);
    bool Wait(Func<bool> f, int ms) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(100); } return f(); }
    Check(Wait(() => BitConverter.ToUInt16(Get(heap, ShinyForge.EncounterBot.PokeDataOffsets.LairSpeciesSelector, 2)) == 485, 15000),
        "Max Lair: the lair path is edited to Heatran (485)");
    Check(Wait(() => lines.Any(l => l.Contains("Heatran ready to be hunted")), 2000), "Max Lair: the bot says Heatran is ready");
    Check(Wait(() => BitConverter.ToUInt32(Get(main, ShinyForge.EncounterBot.PokeDataOffsets.demageOutputOffset, 4)) == 0x7900E81Fu, 15000),
        "Max Lair: 1HKO switched on after Solo Adventure is picked");
    Check(log.Any(l => l == "click DDOWN") && log.Any(l => l == "click A"), "Max Lair: picks Solo Adventure (DDOWN, A)");
    // the adventure ends (rewards list) and the bot goes back to the overworld: 1HKO must be switched back off
    Put(main, ShinyForge.EncounterBot.PokeDataOffsets.LairRewards, new byte[] { 1 });
    Put(heap, ShinyForge.EncounterBot.PokeDataOffsets.OverworldOffset, new byte[] { 1 });
    Check(Wait(() => BitConverter.ToUInt32(Get(main, ShinyForge.EncounterBot.PokeDataOffsets.demageOutputOffset, 4)) == 0x7900E808u, 20000),
        "Max Lair: 1HKO switched back off after the adventure");
    // sys-botbase-cpp ignores every press after a failed controller attach (as it did on real hardware): a bot that keeps
    // pressing without getting anywhere has its controller detached, so the next press attaches a fresh one
    // (the fake Switch stops opening the lair menu, so the bot keeps pressing A at the lair lady without logging anything)
    EncounterBotService.StallTime = TimeSpan.FromSeconds(6);
    Put(main, ShinyForge.EncounterBot.PokeDataOffsets.LairWait, new byte[] { 1 });
    var detachesBefore = log.Count(l => l == "detachController");
    Check(Wait(() => lines.Any(l => l.Contains("attaching the Switch's virtual controller again")), 40000)
          && Wait(() => log.Count(l => l == "detachController") > detachesBefore, 3000),
        "a bot pressing for a while without progress gets its virtual controller attached again");
    Put(main, ShinyForge.EncounterBot.PokeDataOffsets.LairWait, new byte[] { 0 });
    EncounterBotService.StallTime = TimeSpan.FromMinutes(3);
    // the Switch resets the connection (as it did on real hardware after an adventure): the bot reconnects and goes on
    foreach (var cl in clients) { try { cl.Client.LingerState = new(true, 0); cl.Close(); } catch { } } // RST
    Check(Wait(() => lines.Any(l => l == "Reconnected - starting the bot again."), 20000) && EncounterBotService.IsRunning,
        "a connection reset by the Switch is reconnected and the bot keeps running");
    Check(Wait(() => lines.Count(l => l.Contains("Heatran ready to be hunted")) >= 2, 15000), "after reconnecting the bot sets the Heatran path again");
    EncounterBotService.Stop(wait: true);
    Check(!EncounterBotService.IsRunning && lines.Any(l => l == "Bot stopped."), "the bot stops when asked");
    Check(log.Any(l => l == "detachController"), "the bot lets go of the controller when it stops");
    // the game freezes (a system module crashed on the Switch): re-attaching doesn't help, so the bot stops and says why
    {
        Exception? stoppedWith = null;
        var stoppedSeen = false;
        Action<Game, Exception?> onStop = (_, e) => { stoppedWith = e; stoppedSeen = true; };
        EncounterBotService.Stopped += onStop;
        var reattachesBefore = lines.Count(l => l.Contains("attaching the Switch's virtual controller again"));
        EncounterBotService.StallTime = TimeSpan.FromSeconds(4);
        Put(main, ShinyForge.EncounterBot.PokeDataOffsets.LairWait, new byte[] { 1 });
        EncounterBotService.Start(sh, ShinyForge.EncounterBot.PokeRoutineType.SWSH_EncounterBot, "127.0.0.1", port);
        Check(Wait(() => stoppedSeen, 60000) && !EncounterBotService.IsRunning,
              "a game that stays frozen after the controller was attached again stops the bot");
        Check(stoppedWith is TimeoutException t && t.Message.Contains("frozen") && lines.Any(l => l.Contains("seems to have frozen")),
              $"... and the bot says the game seems frozen ({stoppedWith?.Message[..Math.Min(80, stoppedWith?.Message.Length ?? 0)]})");
        Check(lines.Count(l => l.Contains("attaching the Switch's virtual controller again")) - reattachesBefore == EncounterBotService.FrozenAfterReattaches,
              "... only after attaching the controller again first");
        EncounterBotService.Stopped -= onStop;
        Put(main, ShinyForge.EncounterBot.PokeDataOffsets.LairWait, new byte[] { 0 });
        EncounterBotService.StallTime = TimeSpan.FromMinutes(3);
    }
    // put the real settings back
    var restored = System.Text.Json.JsonSerializer.Deserialize<ShinyForge.EncounterBot.PokeBotHubConfig>(saved, json)!;
    c.SWSH_Encounter = restored.SWSH_Encounter; c.ScreenDetection = restored.ScreenDetection; c.ConsoleLanguage = restored.ConsoleLanguage;
    c.StopConditions = restored.StopConditions;
    EncounterBotService.Save();
    gs.StopTargets.AddRange(targetsBefore);
    listener.Stop();
}

if (tests.Contains("logtidy"))
{
    // A connection attempt that times out fails later, once its client is closed: with ConnectAsync().Wait() that failure went
    // unobserved and was logged as a "Background error" every few minutes. ConnectWithin observes it. 192.0.2.1 (TEST-NET-1)
    // never answers, so both attempts time out.
    var unobserved = 0;
    EventHandler<UnobservedTaskExceptionEventArgs> count = (_, e) => { if (e.Exception.InnerException is System.Net.Sockets.SocketException or ObjectDisposedException) unobserved++; };
    TaskScheduler.UnobservedTaskException += count;
    void Settle() { for (int i = 0; i < 3; i++) { Thread.Sleep(700); GC.Collect(); GC.WaitForPendingFinalizers(); } }
    void Old() { using var c = new System.Net.Sockets.TcpClient(); try { c.ConnectAsync("192.0.2.1", 6000).Wait(300); } catch { } }
    void New() { using var c = new System.Net.Sockets.TcpClient(); try { c.ConnectWithin("192.0.2.1", 6000, 300); } catch { } }
    Old(); Settle();
    var control = unobserved;
    unobserved = 0;
    New(); Settle();
    TaskScheduler.UnobservedTaskException -= count;
    Console.WriteLine($"   (the old way left {control} unobserved failure(s) - 0 means this network rejects 192.0.2.1 at once)");
    Check(unobserved == 0, $"a given-up connection leaves no unobserved failure ({unobserved})");

    // The log is trimmed at start once it passes 10 MB, keeping its last 2 MB from a whole line on
    var logPath = AppPaths.LogFile;
    var keepLog = logPath + ".selftest";
    if (File.Exists(logPath)) File.Copy(logPath, keepLog, true);
    try
    {
        using (var w = new StreamWriter(logPath, false))
            for (int i = 0; i < 160_000; i++) w.WriteLine($"2026-12-09 12:00:00  line {i:D6} " + new string('x', 60));
        var bigSize = new FileInfo(logPath).Length;
        ErrorDoctor.TrimLogAtStart();
        var lines = File.ReadAllLines(logPath);
        Check(bigSize > 10_000_000 && new FileInfo(logPath).Length <= 2_000_000 && lines[0].StartsWith("2026-12-09") && lines[^1].Contains("line 159999"),
              $"a {bigSize / 1e6:0.0} MB log is trimmed to {new FileInfo(logPath).Length / 1e6:0.0} MB, starting on a whole line and ending with the newest");
        ErrorDoctor.TrimLogAtStart();
        Check(File.ReadAllLines(logPath).Length == lines.Length, "a log under 10 MB is left alone");
    }
    finally { if (File.Exists(keepLog)) File.Move(keepLog, logPath, true); else File.Delete(logPath); }
}

if (tests.Contains("ldnmitm"))
{
    // ldn_mitm installer against a mock Switch SD card on ftpd's port (50000, loopback): Atmosphère read from package3's
    // header, the right build picked, old files backed up, the sys-module + boot2 flag written, its on/off overlay and app, and
    // an overlay loader + menu when the SD card has none (downloaded from GitHub: the pinned release URLs are tested too). No
    // real Switch is touched.
    var hdr = Convert.FromHexString("504B333120000000000000000070" + "0A0007000000" + "CCCCCCCCCCCCCCCCCCCCCCCC" + "4653533000008000" + "CCCCCCCC40000000" + "0F00000000000517" + "00020C0103373F4E");
    Check(hdr.Length == 0x40 && LdnMitmInstaller.AtmosphereVersion(hdr) == "1.12.2", $"Atmosphère 1.12.2's package3 header reads as {LdnMitmInstaller.AtmosphereVersion(hdr)}");
    Check(LdnMitmInstaller.AtmosphereVersion(new byte[0x40]) == null, "a file that isn't package3 gives no version");
    Check(LdnMitmInstaller.SourceFor("1.12.2") == "ShinyForge build" && LdnMitmInstaller.SourceFor("1.11.1") == "official v1.25.1"
          && LdnMitmInstaller.SourceFor("1.12.1") == null && LdnMitmInstaller.SourceFor("1.13.0") == null,
          "build per Atmosphère: 1.12.2 = ShinyForge's, 1.11.1 = official v1.25.1, 1.12.1 / 1.13.0 = none (refused)");
    Check(LdnMitmInstaller.Needed(GameCatalog.All.First(x => x.Id == "sw_shield")) && LdnMitmInstaller.Needed(GameCatalog.All.First(x => x.Id == "sw_bd"))
          && !LdnMitmInstaller.Needed(GameCatalog.All.First(x => x.Id == "sw_lgp")), "needed for Shield and BDSP, not Let's Go");

    var sd = Path.Combine(work, "ldn_sd");
    if (Directory.Exists(sd)) Directory.Delete(sd, true);
    void Package3(byte[] h) { Directory.CreateDirectory(Path.Combine(sd, "atmosphere")); File.WriteAllBytes(Path.Combine(sd, "atmosphere", "package3"), h.Concat(new byte[4096]).ToArray()); }
    var module = Path.Combine(sd, "atmosphere", "contents", "4200000000000010");
    Directory.CreateDirectory(module);
    File.WriteAllText(Path.Combine(module, "exefs.nsp"), "old ldn_mitm");
    Package3(hdr);
    var before = AppSettings.Current.LdnMitmFor;
    using (var ftpd = new MockFtpd(sd, 50000))
    {
        var st = LdnMitmInstaller.Check("127.0.0.1", 6000);
        Check(st.Atmosphere == "1.12.2" && st.Installed && st.Source == "ShinyForge build", $"check over FTP: Atmosphère {st.Atmosphere}, installed {st.Installed}, {st.Source}");
        var done = LdnMitmInstaller.Install("127.0.0.1", 6000, m => Console.WriteLine("   " + m)).GetAwaiter().GetResult();
        var buildDir = Path.Combine(AppPaths.AssetsDir, "Switch", "ldn_mitm", "1.12.2");
        bool Same(string sdFile, string asset) => File.Exists(Path.Combine(sd, sdFile)) && File.ReadAllBytes(Path.Combine(sd, sdFile)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(buildDir, asset)));
        Check(done.Atmosphere == "1.12.2" && Same("atmosphere/contents/4200000000000010/exefs.nsp", "exefs.nsp"),
              $"ShinyForge's 1.12.2 build is on the SD card ({new FileInfo(Path.Combine(buildDir, "exefs.nsp")).Length} bytes)");
        Check(Same("switch/.overlays/ldnmitm_config.ovl", "ldnmitm_config.ovl") && Same("switch/ldnmitm_config/ldnmitm_config.nro", "ldnmitm_config.nro"),
              "its on/off switch is there: the ldnmitm_config overlay and Homebrew Menu app from the same build");
        string Sd(string f) => Path.Combine(sd, f);
        Check(done.AddedMenu && File.Exists(Sd("switch/.overlays/ovlmenu.ovl")) && File.Exists(Sd("atmosphere/contents/420000000007E51A/exefs.nsp"))
              && File.Exists(Sd("atmosphere/contents/420000000007E51A/flags/boot2.flag")) && File.Exists(Sd("config/ultrahand/lang/en.json")),
              "no overlay menu on the SD card: nx-ovlloader (starts at boot) and Ultrahand's menu with its language files are added");
        Check(!Directory.Exists(Sd("atmosphere/exefs_patches")) && !Directory.Exists(Sd("config/ultrahand/payloads")),
              "Ultrahand's system audio patches and updater payload are left out");
        Check(File.Exists(Path.Combine(module, "toolbox.json")) && File.Exists(Path.Combine(module, "flags", "boot2.flag")), "toolbox.json and flags/boot2.flag written (starts at boot)");
        var backup = Directory.GetDirectories(Path.Combine(AppPaths.DataDir, "Backups"), "ldn_mitm *").OrderDescending().First();
        Check(File.ReadAllText(Path.Combine(backup, "exefs.nsp")) == "old ldn_mitm", $"the old ldn_mitm was backed up ({backup})");
        Directory.Delete(backup, true);
        Check(AppSettings.Current.LdnMitmFor == "1.12.2", "the settings remember it was installed for 1.12.2");
        File.WriteAllText(Sd("switch/.overlays/ovlmenu.ovl"), "the user's own menu");
        var again = LdnMitmInstaller.Install("127.0.0.1", 6000).GetAwaiter().GetResult();
        Check(!again.AddedMenu && File.ReadAllText(Sd("switch/.overlays/ovlmenu.ovl")) == "the user's own menu", "an overlay menu that's there already is kept");
        File.Delete(Sd("atmosphere/contents/420000000007E51A/exefs.nsp")); // a menu without its loader
        var third = LdnMitmInstaller.Install("127.0.0.1", 6000).GetAwaiter().GetResult();
        var menuBackup = Directory.GetDirectories(Path.Combine(AppPaths.DataDir, "Backups"), "ldn_mitm *").OrderDescending().First();
        Check(third.AddedMenu && File.ReadAllText(Path.Combine(menuBackup, "overlay menu", "switch", ".overlays", "ovlmenu.ovl")) == "the user's own menu",
              "a menu without its loader is replaced, and backed up first");
        foreach (var d in Directory.GetDirectories(Path.Combine(AppPaths.DataDir, "Backups"), "ldn_mitm *")) Directory.Delete(d, true);

        Package3(Convert.FromHexString("504B3331" + new string('0', 0x34 * 2) + "00010C01" + "00000000")); // Atmosphère 1.12.1
        var files = Directory.GetFiles(sd, "*", SearchOption.AllDirectories).Length;
        try { LdnMitmInstaller.Install("127.0.0.1", 6000).GetAwaiter().GetResult(); Check(false, "Atmosphère 1.12.1 was refused"); }
        catch (NotSupportedException e) { Check(Directory.GetFiles(sd, "*", SearchOption.AllDirectories).Length == files, "Atmosphère 1.12.1 refused, nothing written: " + e.Message[..60] + "..."); }
    }
    AppSettings.Current.LdnMitmFor = before;
    AppSettings.Current.Save();
    Directory.Delete(sd, true);
}

if (tests.Contains("encviewer"))
{
    // Offline: a fake sys-botbase serves real encrypted Pokémon at each game's addresses; the encounter viewer's readers must
    // find them (Antique Sinistea in Sword, Artisan Poltchageist in Scarlet's map list, ...).
    var heap = new List<(ulong At, byte[] Data)>();
    var abs = new List<(ulong At, byte[] Data)>();
    var main = new List<(ulong At, byte[] Data)>();
    var mainPtr = new Dictionary<ulong, ulong>();
    var absPtr = new Dictionary<ulong, ulong>();
    ulong fresh = 0x9000000000;
    // a pointer chain as real memory: main+c[0] -> node, node+c[i] -> next node, the last node + c[^1] = target
    void Ptr(long[] c, ulong target)
    {
        if (c.Length == 2) { mainPtr[(ulong)c[0]] = target - (ulong)c[1]; return; }
        if (!mainPtr.TryGetValue((ulong)c[0], out var cur)) { cur = fresh; fresh += 0x100000; mainPtr[(ulong)c[0]] = cur; }
        for (int i = 1; i < c.Length - 1; i++)
        {
            var slot = cur + (ulong)c[i];
            if (i == c.Length - 2) { absPtr[slot] = target - (ulong)c[^1]; break; }
            if (!absPtr.TryGetValue(slot, out var nxt)) { nxt = fresh; fresh += 0x100000; absPtr[slot] = nxt; }
            cur = nxt;
        }
    }
    var title = "";
    byte[] Mem(List<(ulong At, byte[] Data)> space, ulong a, int n)
    {
        var r = new byte[n];
        foreach (var (at, d) in space)
            for (int i = 0; i < n; i++)
                if (a + (ulong)i >= at && a + (ulong)i < at + (ulong)d.Length) r[i] = d[a + (ulong)i - at];
        return r;
    }
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    var clients = new System.Collections.Concurrent.ConcurrentBag<System.Net.Sockets.TcpClient>();
    _ = Task.Run(() =>
    {
        while (true)
        {
            System.Net.Sockets.TcpClient c;
            try { c = listener.AcceptTcpClient(); } catch { return; }
            clients.Add(c);
            _ = Task.Run(() =>
            {
                using var _c = c;
                using var st = c.GetStream();
                using var r = new StreamReader(st);
                void W(string s) { var b = System.Text.Encoding.ASCII.GetBytes(s + "\n"); st.Write(b, 0, b.Length); }
                string? line;
                try
                {
                    while ((line = r.ReadLine()) != null)
                    {
                        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (p.Length == 0) continue;
                        ulong Hex(string s) => Convert.ToUInt64(s[2..], 16);
                        switch (p[0])
                        {
                            case "getTitleID": W(title); break;
                            case "getVersion": W("2.5"); break;
                            case "isProgramRunning": W("01"); break;
                            case "peek": W(Convert.ToHexString(Mem(heap, Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekAbsolute": W(Convert.ToHexString(p[2] == "8" && absPtr.TryGetValue(Hex(p[1]), out var pa) ? BitConverter.GetBytes(pa) : Mem(abs, Hex(p[1]), int.Parse(p[2])))); break;
                            case "peekMain": W(Convert.ToHexString(p[2] == "8" && mainPtr.TryGetValue(Hex(p[1]), out var pm) ? BitConverter.GetBytes(pm) : Mem(main, Hex(p[1]), int.Parse(p[2])))); break;
                            case "pointerAll": break; // like sys-botbase-cpp on a broken chain: no answer at all
                        }
                    }
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            });
        }
    });
    AppSettings.Current.SwitchConnection = "WiFi";
    var rnd = new Random(7);
    T Make<T>(T pk, ushort species, byte form, bool shiny) where T : PKM
    {
        pk.Species = species; pk.Form = form; pk.CurrentLevel = 20; pk.EncryptionConstant = (uint)rnd.Next(); pk.PID = (uint)rnd.Next();
        pk.TID16 = 12345; pk.SID16 = 54321; pk.Nature = PKHeX.Core.Nature.Timid; pk.IV_HP = 31; pk.IV_SPE = 31; pk.IV_ATK = 3;
        pk.Move1 = 1; pk.Language = 2; pk.Gender = 1;
        if (pk is IScaledSize3 s3) s3.Scale = 255;
        if (shiny) pk.SetShiny();
        pk.RefreshChecksum();
        return pk;
    }
    EncounterSnapshot ReadFor(string gameId)
    {
        using var reader = EncounterReader.Open(GameCatalog.Get(gameId), "127.0.0.1", port, "");
        var snap = reader.Read();
        foreach (var s in snap.Slots)
        {
            Console.WriteLine($"   [{s.Where}] {EncounterReader.Headline(s.Pokemon, s.Partial)}");
            foreach (var (l, v) in EncounterReader.Details(s.Pokemon, s.Partial)) Console.WriteLine($"        {l}: {v}");
        }
        foreach (var n in snap.Notes) Console.WriteLine("   note: " + n);
        return snap;
    }
    static byte[] EncParty(PKM pk) { var b = new byte[pk.SIZE_PARTY]; pk.WriteEncryptedDataParty(b); return b; }
    static byte[] EncStored(PKM pk) { var b = new byte[pk.SIZE_STORED]; pk.WriteEncryptedDataStored(b); return b; }
    void Reset() { heap.Clear(); abs.Clear(); main.Clear(); mainPtr.Clear(); absPtr.Clear(); }

    // Sword: shiny Antique Sinistea in the wild battle slot + one Antique Sinistea walking on the map
    Reset(); title = "0100ABF008968000";
    var sin = Make(new PK8(), 854, 1, true);
    heap.Add((0x8FEA3648, EncParty(sin)));
    var ow = new byte[192];
    BitConverter.GetBytes((ushort)854).CopyTo(ow, 0); BitConverter.GetBytes((ushort)1).CopyTo(ow, 2); BitConverter.GetBytes((ushort)1).CopyTo(ow, 6);
    ow[8] = 10; ow[12] = 1; ow[22] = 255; ow[0x39] = 255; BitConverter.GetBytes((ushort)506).CopyTo(ow, 0x30);
    heap.Add((0x4505B640, ow));
    var sw = ReadFor("sw_sword");
    Check(sw.Slots.Count == 2 && sw.Slots[0].Pokemon is { Species: 854, Form: 1, IsShiny: true } && EncounterReader.IsRareForm(sw.Slots[0].Pokemon),
          "Sword: shiny Antique Sinistea in the wild battle");
    Check(sw.Slots.Count == 2 && sw.Slots[1] is { Partial: true, Pokemon: { Species: 854, Form: 1, IsShiny: true } }, "Sword: Antique Sinistea walking on the map");
    Check(EncounterReader.FormName(sin).Contains("Antique"), $"form name says Antique ({EncounterReader.FormName(sin)})");

    // Scarlet: Artisan + Counterfeit Poltchageist in the encrypted Overworld block
    Reset(); title = "0100A3D008C5C000";
    const uint owKey = 0x173304D8;
    var payload = new byte[20 * 0x1D4];
    var art = Make(new PK9(), 1012, 1, false);
    var cnt = Make(new PK9(), 1012, 0, false);
    EncStored(art).CopyTo(payload, 0);
    EncStored(cnt).CopyTo(payload, 3 * 0x1D4);
    var block = new byte[5 + payload.Length];
    block[0] = 4; BitConverter.GetBytes((uint)payload.Length).CopyTo(block, 1); payload.CopyTo(block, 5);
    var xr = new SCXorShift32(owKey);
    for (int i = 0; i < block.Length; i++) block[i] ^= xr.Next();
    const ulong baseAddr = 0x8000001000, table = 0x8000002000, blockAt = 0x8000010000;
    Ptr(new long[] { 74666200, 216, 0, 0, 48, 0 }, baseAddr);
    var range = new byte[16]; BitConverter.GetBytes(table).CopyTo(range, 0); BitConverter.GetBytes(table + 5 * 48).CopyTo(range, 8);
    abs.Add((baseAddr + 8, range));
    var keys = new uint[] { 0x01000000, 0x10000000, owKey, 0x20000000, 0x30000000 };
    var tbl = new byte[5 * 48];
    for (int i = 0; i < 5; i++) { BitConverter.GetBytes(keys[i]).CopyTo(tbl, i * 48); BitConverter.GetBytes(keys[i] == owKey ? blockAt : 0x9999UL).CopyTo(tbl, i * 48 + 8); }
    abs.Add((table, tbl));
    abs.Add((blockAt, block));
    // a wild Pokémon left in a battle array (on 4.0.0 often an earlier battle's) is not shown: only the map list is read
    var svBattle = Make(new PK9(), 1013, 1, true);
    var battleArr = new byte[0x150 * 7 + 0x158];
    EncParty(svBattle).CopyTo(battleArr, 0x150);
    Ptr(new long[] { 0x4734DE8, 0x1B0, 0x160, 0 }, 0x8000030000); abs.Add((0x8000030000, battleArr));
    var sv = ReadFor("sw_scarlet");
    Check(sv.Slots.Count == 2 && sv.Slots.All(s => s.Where.StartsWith("On the map")) && sv.Slots.Count(s => EncounterReader.IsRareForm(s.Pokemon)) == 1 && sv.Slots.All(s => s.Pokemon.Species == 1012),
          "Scarlet: map list holds one Artisan and one Counterfeit Poltchageist (no battle Pokémon read)");
    Check(EncounterReader.FormName(art).Contains("Artisan"), $"form name says Artisan ({EncounterReader.FormName(art)})");
    // Tandemaus / Dunsparce: encryption constant divisible by 100 = the rare Family of Three / Three-Segment evolution
    var maus3 = new PK9 { Species = (ushort)Species.Tandemaus, EncryptionConstant = 1_234_500, PID = 1 };
    var maus4 = new PK9 { Species = (ushort)Species.Tandemaus, EncryptionConstant = 1_234_501, PID = 1 };
    var duns3 = new PK9 { Species = (ushort)Species.Dunsparce, EncryptionConstant = 700, PID = 1 };
    Check(EncounterReader.IsRareForm(maus3) && !EncounterReader.IsRareForm(maus4) && EncounterReader.IsRareForm(duns3)
          && EncounterReader.RareForm(maus3)!.Contains("FAMILY OF THREE") && EncounterReader.RareForm(duns3)!.Contains("THREE-SEGMENT"),
          $"Tandemaus / Dunsparce rare evolution by encryption constant ({EncounterReader.RareForm(maus3)} | {EncounterReader.RareForm(maus4)})");
    var hold = Enumerable.Range(0, 2).Select(f => new PK9 { Species = (ushort)Species.Maushold, Form = (byte)f }).ToList();
    var dudu = Enumerable.Range(0, 2).Select(f => new PK9 { Species = (ushort)Species.Dudunsparce, Form = (byte)f }).ToList();
    Check(hold.Count(EncounterReader.IsRareForm) == 1 && dudu.Count(EncounterReader.IsRareForm) == 1,
          $"Maushold / Dudunsparce: exactly one rare form each ({string.Join(", ", hold.Concat(dudu).Select(p => EncounterReader.FormName(p) + "=" + EncounterReader.IsRareForm(p)))})");

    // Shining Pearl: pointer chain to the battle PB8
    Reset(); title = "010018E011D92000";
    Ptr(new long[] { 82251720, 32, 152, 0, 32 }, 0x8000005000);
    abs.Add((0x8000005000, EncParty(Make(new PB8(), 403, 0, true))));
    var sp = ReadFor("sw_sp");
    Check(sp.Slots.Count == 1 && sp.Slots[0].Pokemon is { Species: 403, IsShiny: true }, "Shining Pearl: shiny Shinx in battle");

    // Legends: Arceus: battle chain + 2 nearby (one is the battle one again)
    Reset(); title = "01001F5010DFA000";
    var a1 = Make(new PA8(), 399, 0, false); a1.IsAlpha = true; a1.RefreshChecksum();
    var a2 = Make(new PA8(), 396, 0, true);
    Ptr(new long[] { 69889792, 208, 184, 768, 112, 96, 152, 16, 0 }, 0x8000007000); abs.Add((0x8000007000, EncStored(a1)));
    Ptr(new long[] { 69889792, 152, 144, 16, 88, 0 }, 0x8000007000);
    Ptr(new long[] { 69889792, 152, 240, 16, 88, 0 }, 0x8000008000); abs.Add((0x8000008000, EncStored(a2)));
    var la = ReadFor("sw_pla");
    Check(la.Slots.Count == 2 && la.Slots[0].Pokemon is IAlpha { IsAlpha: true } && la.Slots[1].Pokemon.IsShiny, "Legends: Arceus: alpha Bidoof in battle + shiny Starly nearby (no duplicate)");

    // Let's Go Eevee: battle slot in main + last map spawn
    Reset(); title = "0100187003A36000";
    main.Add((0x163EDC0, EncParty(Make(new PB7(), 25, 0, false))));
    heap.Add((0x419BB180, BitConverter.GetBytes((ushort)133))); heap.Add((0x419BB184, BitConverter.GetBytes((ushort)2)));
    var lg = ReadFor("sw_lge");
    Check(lg.Slots.Count == 1 && lg.Slots[0].Pokemon.Species == 25 && lg.Notes.Any(n => n.Contains("Eevee") && n.Contains("SHINY")), "Let's Go: Pikachu in battle + shiny Eevee spawn");

    // LeafGreen (Switch)
    Reset(); title = "010034D02340E000";
    heap.Add((0x120C028, EncParty(Make(new PK3(), 386, 0, true))));
    var frlg = ReadFor("sw_frlg_lg");
    Check(frlg.Slots.Count == 1 && frlg.Slots[0].Pokemon is { Species: 386, IsShiny: true }, "LeafGreen: shiny Deoxys in battle");

    // nothing in battle: a clear note, no crash
    Reset(); title = "0100ABF008968000";
    var empty = ReadFor("sw_shield");
    Check(empty.Slots.Count == 0 && empty.Notes.Count > 0, "Shield with nothing in memory: a note, no Pokémon");
    Check(EncounterReader.Unsupported(GameCatalog.Get("sw_za")) != null && EncounterReader.Unsupported(GameCatalog.Get("nds_platinum")) != null &&
          EncounterReader.Unsupported(GameCatalog.Get("sw_scarlet")) == null, "unsupported games say why (Z-A, DS cartridges)");
    listener.Stop();
}

if (tests.Contains("sysbotproto"))
{
    // Offline: a fake sys-botbase on localhost answers like 2.x (error lines + blank line) and 3.x ("0"); the session must
    // stay in step and never wait for a blank line that doesn't come.
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    var server = Task.Run(() =>
    {
        using var c = listener.AcceptTcpClient();
        using var st = c.GetStream();
        using var r = new StreamReader(st);
        void W(string s) { var b = System.Text.Encoding.ASCII.GetBytes(s); st.Write(b, 0, b.Length); }
        var peeks = 0;
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            if (line.StartsWith("peek")) W(++peeks switch
            {
                1 => "svcDebugActiveProcess: 264705\n\n",       // 2.x failure
                2 => "0\n",                                     // 3.x failure
                _ => "0A0B0C0D\n",
            });
            else if (line == "getTitleID") W("pmdmntGetApplicationProcessId: 527\nsvcDebugActiveProcess: 264705\npmdmntGetApplicationProcessId: 527\n\n");
            else if (line == "getVersion") { } // a sys-botbase too old to know it: no answer at all
        }
    });
    var sw = System.Diagnostics.Stopwatch.StartNew();
    AppSettings.Current.SwitchConnection = "WiFi";
    using (var bot = new SysBotSession(new WifiLink("127.0.0.1", port), controller: false))
    {
        Check(bot.Peek(0x100, 4) == null, "2.x failed read → null");
        Check(bot.Peek(0x100, 4) == null, "3.x failed read (\"0\") → null");
        Check(bot.Peek(0x100, 4) is { } ok && ok[0] == 0x0A && ok[3] == 0x0D, "next read is in step (0A0B0C0D)");
        Check(bot.TitleId() == null, "2.x \"nothing running\" (3 error lines + blank) → null");
        Check(bot.Version(1500) == null, "getVersion with no answer gives up instead of hanging");
    }
    Check(sw.Elapsed.TotalSeconds < 8, $"no 15 s waits ({sw.Elapsed.TotalSeconds:F1} s)");
    listener.Stop();
}

if (tests.Contains("sbbrestore"))
{
    // REAL HARDWARE, writes the SD card: SelfTest <work> sbbrestore - the FTP app must run; puts the newest backed-up
    // sys-botbase back (and saves sys-botbase-cpp's log.txt next to it).
    var s = AppSettings.Current;
    var backup = SysBotBaseInstaller.LatestBackup();
    Check(backup != null, $"a backup to restore ({backup})");
    if (backup != null)
    {
        SysBotBaseInstaller.Restore(s.SwitchIP, backup, m => Console.WriteLine("   " + m));
        using var ftp = ConsoleFtp.Connect(s.SwitchIP, ConsoleSdService.FindPort(s.SwitchIP)!.Value);
        var size = ftp.Size("/atmosphere/contents/430000000000000B/exefs.nsp");
        Check(size == new FileInfo(Path.Combine(backup, "exefs.nsp")).Length, $"the old exefs.nsp is back ({size} bytes)");
        Console.WriteLine($"   log: {(File.Exists(Path.Combine(backup, "sys-botbase-cpp log.txt")) ? Path.Combine(backup, "sys-botbase-cpp log.txt") : "none")}");
    }
}

if (tests.Contains("sbblog"))
{
    // REAL HARDWARE: SelfTest <work> sbblog - starts the FTP app if needed (an open game is CLOSED first, unsaved) and copies
    // sys-botbase-cpp's log.txt and config.cfg into <work>\sbblog for reading.
    var s = AppSettings.Current;
    var port = ConsoleSdService.FindPort(s.SwitchIP);
    if (port == null && ConsoleFtpLauncher.RunningGame(s.SwitchIP, s.SwitchPort) is { } open)
    {
        SwitchGameLauncher.CloseGame(s.SwitchIP, s.SwitchPort, SwitchGameLauncher.OtherGame.Close, m => Console.WriteLine("   " + m));
        Check(ConsoleFtpLauncher.RunningGame(s.SwitchIP, s.SwitchPort) == null, $"the open game ({open}) was closed");
    }
    port ??= ConsoleFtpLauncher.StartFtpApp(s.SwitchIP, s.SwitchPort, m => Console.WriteLine("   " + m));
    using var ftp = ConsoleFtp.Connect(s.SwitchIP, port.Value);
    foreach (var name in new[] { "log.txt", "config.cfg" })
    {
        var local = Path.Combine(work, "sbblog", name);
        try { ftp.Download("/atmosphere/contents/430000000000000B/" + name, local); Check(true, $"{name}: {new FileInfo(local).Length} bytes → {local}"); }
        catch (Exception e) { Check(false, $"{name}: {e.Message}"); }
    }
}

if (tests.Contains("sbbinstall"))
{
    // REAL HARDWARE, writes the SD card: SelfTest <work> sbbinstall - installs sys-botbase-cpp (WiFi mode) over the FTP app,
    // backing up the old files, and copies Atmosphère's crash / fatal reports into <work>\crash for reading.
    var s = AppSettings.Current;
    Console.WriteLine($"   before: sys-botbase {SysBotBaseInstaller.InstalledVersion(s.SwitchIP, s.SwitchPort) ?? "?"}");
    var backup = SysBotBaseInstaller.Install(s.SwitchIP, s.SwitchPort, "wifi", m => Console.WriteLine("   " + m)).GetAwaiter().GetResult();
    Check(File.Exists(Path.Combine(backup, "exefs.nsp")), $"old sys-botbase backed up ({backup})");
    var port = ConsoleSdService.FindPort(s.SwitchIP);
    if (port != null)
    {
        using var ftp = ConsoleFtp.Connect(s.SwitchIP, port.Value);
        var nsp = ftp.Size("/atmosphere/contents/430000000000000B/exefs.nsp");
        Check(nsp == new FileInfo(Directory.GetFiles(Path.Combine(AppPaths.ToolsDir, "sys-botbase-cpp"), "exefs.nsp", SearchOption.AllDirectories)[0]).Length,
            $"new exefs.nsp on the SD card ({nsp} bytes)");
        foreach (var dir in new[] { "/atmosphere/crash_reports", "/atmosphere/fatal_errors", "/atmosphere/erpt_reports" })
        {
            List<FtpEntry> list;
            try { list = ftp.List(dir); } catch (FtpException) { continue; }
            foreach (var e in list.Where(e => !e.IsDir).OrderByDescending(e => e.ModifiedUtc ?? DateTime.MinValue).ThenByDescending(e => e.Name).Take(6))
            {
                ftp.Download($"{dir}/{e.Name}", Path.Combine(work, "crash", dir.Trim('/').Replace('/', '_'), e.Name));
                Console.WriteLine($"   {dir}/{e.Name}  {e.Size} bytes  {e.ModifiedUtc}");
            }
        }
    }
}

if (tests.Contains("switchopen"))
{
    // REAL HARDWARE: SelfTest <work> switchopen <game id> - opens the game the way ShinyForge does (FRLG: save loaded).
    var s = AppSettings.Current;
    var game = GameCatalog.Get(args.Skip(1).First(a => a != "switchopen" && GameCatalog.All.Any(g => g.Id == a)));
    var t = SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, game, m => Console.WriteLine("   " + m));
    Check(SwitchGameLauncher.TitleIds(game).Contains(t), $"{game.Title} open ({t})");
}

if (tests.Contains("sbbshot"))
{
    // SelfTest <work> sbbshot <host> <port> [count]: the Switch's screen the way ShinyForge takes it (sys-botbase 2.x: its own
    // screenshot; sys-botbase-cpp: the capture card). Each must decode, and sys-botbase must still answer normally afterwards
    // (a screenshot asked from sys-botbase-cpp in a game would freeze it). Read-only: no buttons.
    var host = args[2];
    var port = int.Parse(args[3]);
    var count = args.Length > 4 ? int.Parse(args[4]) : 5;
    string? before;
    using (var bot = new SysBotSession(host, port, controller: false)) before = bot.Version();
    Console.WriteLine($"   sys-botbase {before ?? "(no version)"} at {host}:{port}");
    for (var i = 1; i <= count; i++)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var bot = new SysBotSession(host, port, controller: false);
        var jpg = bot.Screenshot();
        var img = jpg == null ? null : Images.Decode(jpg);
        if (jpg != null) File.WriteAllBytes(Path.Combine(work, $"sbbshot_{i}.jpg"), jpg);
        Check(img != null, $"screenshot {i}: {jpg?.Length ?? 0} bytes, {(img == null ? "not a picture" : $"{img.Width}x{img.Height}")}, {sw.ElapsedMilliseconds} ms");
        var title = bot.TitleId();
        var after = bot.Version();
        Check(after == before, $"screenshot {i}: still answers normally afterwards (version {after ?? "none"}, title {title ?? "HOME menu"})");
    }
}

if (tests.Contains("switchswap"))
{
    // REAL HARDWARE, closes and starts games: SelfTest <work> switchswap <game A> <game B> - what Record Gameplay does before
    // recording B while A runs: A is opened, then closed and B started; then B is suspended (HOME) and brought back on screen.
    var s = AppSettings.Current;
    var pick = args.Skip(1).Where(a => GameCatalog.All.Any(g => g.Id == a)).Select(GameCatalog.Get).ToList();
    var (a, b) = (pick[0], pick[1]);
    RgbImage Screen(SysBotSession bot, string name)
    {
        var jpg = bot.Screenshot() ?? throw new IOException("no screenshot");
        File.WriteAllBytes(Path.Combine(work, name + ".jpg"), jpg);
        return Images.DecodeScreen(jpg)!;
    }
    string? Try(Func<string> f) { try { return f(); } catch (Exception e) { Console.WriteLine("   " + e.Message); return null; } }
    void Say(string m) => Console.WriteLine("   " + m);

    var ta = Try(() => SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, a, Say));
    Check(ta != null && SwitchGameLauncher.TitleIds(a).Contains(ta), $"{a.Title} open ({ta})");
    using (var bot = new SysBotSession(s.SwitchIP, s.SwitchPort))
        Check(!SwitchGameLauncher.IsHomeMenu(Screen(bot, "swap_a")), $"{a.Title} on screen, not the HOME menu (swap_a.jpg)");
    Check(Try(() => SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, b, Say)) == null, $"without closeOtherGame, {a.Title} is left alone");
    var save = tests.Contains("save") ? SwitchGameLauncher.OtherGame.SaveAndClose : SwitchGameLauncher.OtherGame.Close;
    var tb = Try(() => SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, b, Say, default, save));
    Check(tb != null && SwitchGameLauncher.TitleIds(b).Contains(tb), $"{a.Title} {(save == SwitchGameLauncher.OtherGame.SaveAndClose ? "saved and " : "")}closed, {b.Title} started ({tb})");
    using (var bot = new SysBotSession(s.SwitchIP, s.SwitchPort))
    {
        Thread.Sleep(3000);
        Check(!SwitchGameLauncher.IsHomeMenu(Screen(bot, "swap_b")), $"{b.Title} on screen (swap_b.jpg)");
        bot.Tap("HOME", 2000);
        Check(SwitchGameLauncher.IsHomeMenu(Screen(bot, "swap_home")), "HOME menu recognised (swap_home.jpg)");
    }
    var again = Try(() => SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, b, Say));
    using (var bot = new SysBotSession(s.SwitchIP, s.SwitchPort))
        Check(again == tb && !SwitchGameLauncher.IsHomeMenu(Screen(bot, "swap_front")), $"suspended {b.Title} brought back on screen (swap_front.jpg)");
}

if (tests.Contains("switchgame"))
{
    // REAL HARDWARE: FTP app → read the LeafGreen backups → close the FTP app → open LeafGreen → save loaded → (hunt: the Python
    // hunter logs an encounter, then it's stopped). The game must be closed (or the FTP app already running) at the start.
    var s = AppSettings.Current;
    var lg = GameCatalog.Get("sw_frlg_lg");
    var port = ConsoleSdService.FindPort(s.SwitchIP);
    if (port == null)
        try { port = ConsoleFtpLauncher.StartFtpApp(s.SwitchIP, s.SwitchPort, m => Console.WriteLine("   " + m)); }
        catch (Exception e) { Console.WriteLine("   " + e.Message); }
    Check(port != null, $"FTP app running on the Switch (port {port})");
    if (port != null)
    {
        var m = ConsoleSdService.Mirror(lg, s.SwitchIP, port.Value, null, Path.Combine(work, "switch_sd"));
        Check(CheckpointService.FindBackups(lg, new[] { m.Root }).Count > 0, $"LeafGreen backups read over FTP ({m.Files} files)");
    }
    string? title = null;
    try { title = SwitchGameLauncher.OpenGame(s.SwitchIP, s.SwitchPort, lg, m => Console.WriteLine("   " + m)); }
    catch (Exception e) { Console.WriteLine("   " + e.Message); }
    Check(title != null && SwitchGameLauncher.TitleIds(lg).Contains(title), $"LeafGreen opened from the Homebrew Menu / FTP app ({title})");
    Check(ConsoleSdService.FindPort(s.SwitchIP) == null, "the FTP app is closed");
    if (title != null)
    {
        using var live = new LiveFrlg(s.SwitchIP, s.SwitchPort);
        var r = live.Read();
        Check(r != null, $"the save is loaded (trainer {r?.Trainer}, {r?.Party.Count} in the party)");
    }
    if (tests.Contains("hunt") && title != null)
    {
        var csv = Path.Combine(HuntService.BotDir!, "encounters.csv");
        int Lines() => File.Exists(csv) ? File.ReadAllLines(csv).Length : 0;
        var before = Lines();
        HuntService.Start(lg, "python");
        var until = DateTime.Now.AddSeconds(150);
        while (DateTime.Now < until && Lines() <= before) Thread.Sleep(2000);
        var after = Lines();
        Check(after > before, $"the hunter started from there and logged an encounter ({after - before} new)" +
              (after > before ? ": " + File.ReadAllLines(csv).Last().Split(',').Skip(3).FirstOrDefault() : ""));
        HuntService.StopPythonHunt();
    }
}

if (tests.Contains("updatelive"))
{
    var rel = await AppUpdateService.CheckAsync();
    Console.WriteLine($"   GitHub latest: {rel?.Tag} ({rel?.VersionText}), program zip {rel?.ZipSize / 1048576} MB, page {rel?.PageUrl}");
    Check(rel != null && rel.ZipUrl != null, "latest release found on GitHub with the program download");
    Check(rel != null && rel.IsNewer == (rel.Version > ShinyForge.Core.AppInfo.Comparable), $"this copy ({ShinyForge.Core.AppInfo.Display}) compares correctly");
}

if (tests.Contains("health"))
{
    // built-in checks
    HealthMonitor.RegisterBuiltIns();
    HealthMonitor.RunNow();
    Check(HealthMonitor.Items.All(i => i.State != HealthState.Error), $"built-in checks: {HealthMonitor.Items.Count} problem(s) {string.Join("; ", HealthMonitor.Items.Select(i => i.Message))}");

    // a check that throws must not break the monitor
    HealthMonitor.Register("broken", () => throw new InvalidOperationException("boom"));
    HealthItem? raised = null;
    HealthMonitor.Problem += i => raised ??= i;
    HealthMonitor.RunNow();
    Check(raised?.State == HealthState.Error && raised.Message.Contains("boom"), "a crashing check is reported, not fatal");
    HealthMonitor.Unregister("broken");
    HealthMonitor.RunNow();
    Check(HealthMonitor.Items.All(i => !i.Message.Contains("boom")), "unregistered check's problems are cleared");

    // ---- self-diagnosis, minor (non-gameplay) problems, GitHub error reports
    {
        HealthItem H(string f, HealthState st, string m, string? det = null) => new(f, st, m, DateTime.Now, det);
        Check(H("Python hunter", HealthState.Warning, "x").AffectsGameplay && H("3DS hunt (X)", HealthState.Warning, "x").AffectsGameplay
              && H("Program", HealthState.Error, "x").AffectsGameplay && H("Keep awake", HealthState.Error, "x").AffectsGameplay,
            "hunting / crashes / sleep problems count as gameplay problems");
        Check(!H("Overlay / remote", HealthState.Error, "x").AffectsGameplay && !H("Shiny clips (X)", HealthState.Warning, "x").AffectsGameplay
              && !H("Recording (X)", HealthState.Error, "x").AffectsGameplay && !H("Program", HealthState.Warning, "x").AffectsGameplay
              && !H("Backups", HealthState.Warning, "x").AffectsGameplay && !H("Disk space", HealthState.Warning, "x").AffectsGameplay,
            "overlay / clips / recordings / backups / background hiccups are minor");

        HealthItem? announced = null;
        Action<HealthItem> grab = i => announced ??= i;
        HealthMonitor.Problem += grab;
        var issuesBefore = File.Exists(ErrorDoctor.IssuesLog) ? new FileInfo(ErrorDoctor.IssuesLog).Length : 0;
        HealthMonitor.Report("Overlay / remote", HealthState.Error, "doctor-test: port 8765 in use");
        Check(announced == null, "a minor problem is not announced (no banner / sound / phone alert)");
        Check(HealthMonitor.MinorItems.Any(i => i.Message.Contains("doctor-test")) && !HealthMonitor.Items.Any(i => i.Message.Contains("doctor-test")),
            "a minor problem is listed only under minor issues");
        Check(File.Exists(ErrorDoctor.IssuesLog) && new FileInfo(ErrorDoctor.IssuesLog).Length > issuesBefore
              && ErrorDoctor.QuietLogLines(5).Any(l => l.Contains("doctor-test")), "a minor problem is written to issues.log");
        HealthMonitor.Report("Python hunter", HealthState.Warning, "doctor-test: Bot: the game did not reset");
        Check(announced?.Message.Contains("doctor-test") == true, "a gameplay problem is announced");
        HealthMonitor.Problem -= grab;
        HealthMonitor.Clear("Overlay / remote");
        HealthMonitor.Clear("Python hunter");

        // every known problem gets a cause and steps; the ones ShinyForge can fix offer a fix
        var known = new[]
        {
            H("Disk space", HealthState.Error, "Only 0.5 GB free on C:\\"), H("Program files", HealthState.Error, "Pokédex data is missing"),
            H("Settings / data folder", HealthState.Error, "Can't write"), H("Keep awake", HealthState.Error, "The PC went to sleep"),
            H("Python hunter", HealthState.Error, "Can't reach the Switch at 1.2.3.4"), H("Python hunter", HealthState.Warning, "The Python hunter has stopped."),
            H("Python hunter", HealthState.Error, "The same Deoxys (PID 1) was logged 3 times"), H("Python hunter", HealthState.Warning, "No new encounter for 9 minutes"),
            H("3DS hunt (X)", HealthState.Error, "Lost the connection to the 3DS"), H("Recording (X)", HealthState.Error, "ffmpeg exited"),
            H("Collection tracker (X)", HealthState.Warning, "Last sync failed"), H("Shiny clips (X)", HealthState.Warning, "clip"),
            H("Overlay / remote", HealthState.Error, "port"), H("Backups", HealthState.Warning, "backup"), H("Program", HealthState.Error, "Unexpected error: boom"),
        };
        Check(known.All(k => ErrorDoctor.Diagnose(k) is { Cause.Length: > 10, Steps.Count: > 0 }), $"all {known.Length} known problems are diagnosed with steps");
        var withFix = new[] { 0, 1, 2, 4, 5, 6, 7, 8, 12, 14 };
        Check(withFix.All(n => ErrorDoctor.Diagnose(known[n]).Fix != null) && ErrorDoctor.Diagnose(known[3]).Fix == null,
            "fixable problems offer an automatic fix");
        var repaired = await ErrorDoctor.Diagnose(known[2]).Fix!();
        Check(repaired.Contains("can be written"), "data-folder repair fix runs: " + repaired);

        // the GitHub report: no personal details, fits in a link
        var home = OsInfo.Home;
        var secret = $"Crash in {Path.Combine(home, "Documents", "save.sav")} by {Environment.UserName} on {Environment.MachineName} " +
                     "from 192.168.0.16, mail someone@example.com, mac 01:23:45:67:89:ab";
        var clean = ErrorDoctor.Sanitize(secret);
        Check(!clean.Contains(home, StringComparison.OrdinalIgnoreCase) && !clean.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)
              && !clean.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && !clean.Contains("192.168.0.16")
              && !clean.Contains("someone@example.com") && !clean.Contains("01:23:45") && clean.Contains("<ip>") && clean.Contains("~"),
            "report text is sanitized: " + clean);
        var crash = H("Program", HealthState.Error, "Unexpected error: " + secret, string.Concat(Enumerable.Repeat("   at ShinyForge.Something.Method() in " + home + "\\x.cs:line 1\n", 400)));
        var url = ErrorDoctor.ReportUrl(crash, ErrorDoctor.Diagnose(crash), "You already have the latest version.", "I pressed Start hunt");
        var decoded = Uri.UnescapeDataString(url);
        Check(url.StartsWith($"https://github.com/{AppInfo.Repo}/issues/new?title=") && url.Length <= 8000, $"report link fits GitHub's limit ({url.Length} chars)");
        Check(decoded.Contains(ErrorDoctor.ReportTitlePrefix) && decoded.Contains("ShinyForge's diagnosis") && decoded.Contains(AppInfo.Display)
              && decoded.Contains("I pressed Start hunt") && decoded.Contains("latest version"), "report has the title tag, diagnosis, version, user note and fix result");
        Check(!decoded.Contains(home, StringComparison.OrdinalIgnoreCase) && !decoded.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)
              && !decoded.Contains("192.168.0.16"), "report link has no personal details");
        var (reportTitle, reportBody) = ErrorDoctor.PrepareReport(crash, ErrorDoctor.Diagnose(crash), null);
        Check(reportTitle.StartsWith(ErrorDoctor.ReportTitlePrefix) && ErrorDoctor.Sanitize(reportBody) == reportBody, "the report shown before sending has no personal details");
        Check(Uri.UnescapeDataString(ErrorDoctor.ReportUrl("title", "my own words")).EndsWith("&body=my own words"), "the browser gets the text the user approved");
        Check(ErrorDoctor.ReportUrl("title", new string('\n', 20000)).Length <= 7500, "a long report still fits in GitHub's link");
        var (ideaTitle, ideaBody) = ErrorDoctor.PrepareSuggestion("  A timer for eggs\r\nFor Brilliant Diamond & Pearl\r\n");
        Check(ideaTitle == "[Feature suggestion] A timer for eggs" && ideaBody == $"A timer for eggs\r\nFor Brilliant Diamond & Pearl\n\n_Sent from ShinyForge {AppInfo.Display}_",
            "a feature suggestion has its first line as title, the typed text and the version, nothing else");
        Check(ErrorDoctor.ReportPrompt(crash, ErrorDoctor.Diagnose(crash), null).Contains("Nothing is sent until you press"), "the user confirms before anything opens");
    }

    // same-Pokemon detection in the Python bot's log
    var csvPath = Path.Combine(work, "encounters_test.csv");
    var since = DateTime.Now.AddMinutes(-1);
    string Row(int n, string pid) => $"{n},{DateTime.Now:yyyy-MM-dd HH:mm:ss},normal,Deoxys,30,71,71,97,42,95,38,95,5,7,26,1,11,1,51,0,0,0,0,0,0,Bashful,0,Dragon 54,False,57940,{pid},";
    File.WriteAllLines(csvPath, new[] { "header", Row(1, "11111111"), Row(2, "22222222"), Row(3, "33333333") });
    Check(HuntService.FindRepeat(csvPath, since) == null, "different Pokémon -> no repeat");
    File.WriteAllLines(csvPath, new[] { "header", Row(1, "11111111"), Row(2, "50CA8977"), Row(3, "50CA8977"), Row(4, "50CA8977") });
    Check(HuntService.FindRepeat(csvPath, since)?.Pid == "50CA8977", "same Pokémon 3x in a row -> detected");
    Check(HuntService.FindRepeat(csvPath, DateTime.Now.AddMinutes(5)) == null, "old rows (before the hunt started) are ignored");
    var real = Path.Combine(devFiles, @"Switch 1 Pokemon Bot\encounters.csv");
    if (File.Exists(real))
        Console.WriteLine($"   real log since 09:52: {HuntService.FindRepeat(real, new DateTime(2026, 11, 13, 9, 52, 0))?.Pid ?? "no 3-in-a-row at the end"}");

    // Switch IP is written into the Python bot's config.yaml
    var cfgDir = Path.Combine(work, "botcfg");
    Directory.CreateDirectory(cfgDir);
    File.Copy(Path.Combine(devFiles, @"Switch 1 Pokemon Bot\config.yaml"), Path.Combine(cfgDir, "config.yaml"), true);
    HuntService.SyncBotConfig(cfgDir, "192.168.1.77", 6000);
    var cfgText = File.ReadAllText(Path.Combine(cfgDir, "config.yaml"));
    Check(cfgText.Contains("host: 192.168.1.77") && cfgText.Contains("# <-- CHANGE") && cfgText.Contains("port: 6000"), "Switch IP synced into config.yaml (comments kept)");

    // reachability
    Check(HealthMonitor.CanReach(AppSettings.Current.SwitchIP, 6000), $"Switch answers at {AppSettings.Current.SwitchIP}:6000");
    Check(!HealthMonitor.CanReach("192.168.0.250", 6000, 1500), "a wrong IP is detected as unreachable");

    // recording: ffmpeg dies -> the health check restarts it
    InitUi();
    var win = new Form { Text = "ShinyForgeHealthTest", Size = new Size(320, 240), StartPosition = FormStartPosition.Manual, Location = new Point(50, 50), BackColor = Color.SteelBlue };
    win.Show(); Application.DoEvents();
    var recDir = Path.Combine(work, "health_rec");
    if (Directory.Exists(recDir)) Directory.Delete(recDir, true);
    var rec = new RecordingService();
    rec.Start(RecordingService.WindowPrefix + "ShinyForgeHealthTest", RecordingService.NoAudio, recDir, 1, 60);
    for (int i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(100); }
    Check(rec.CheckHealth() == null, "healthy recording -> nothing to report");
    // kill only this test's own FFmpeg - never the user's running recordings or shiny-clip buffer
    var ownFfmpeg = (System.Diagnostics.Process?)typeof(RecordingService).GetField("_ffmpeg", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(rec);
    Check(ownFfmpeg is { HasExited: false }, "test recording has its own FFmpeg process");
    try { ownFfmpeg?.Kill(); } catch { }
    Thread.Sleep(1000);
    var res = rec.CheckHealth();
    for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(100); }
    Check(res is { Error: true } && res.Value.Message.Contains("restarted") && rec.IsRecording, $"crashed recording restarted automatically: {res?.Message}");
    rec.Stop();
    Check(rec.CheckHealth() == null, "stopped by the user -> not restarted");
    win.Close();
}

if (tests.Contains("dextracker"))
{
    // DexTracker: the local server (page + bridge script, savefile API and its guards) and marking a real save's Pokémon.
    // Works on ShinyForge's data folder - the savefile there is backed up first and put back at the end.
    var saveFile = DexTrackerService.SavePath;
    var keep = File.Exists(saveFile) ? File.ReadAllBytes(saveFile) : null;
    try
    {
        if (File.Exists(saveFile)) File.Delete(saveFile);
        DexTrackerService.EnsureRunning();
        var port = DexTrackerService.Port;
        async Task<(int Code, string Body)> Http(string method, string path, string? body = null, string host = "", bool sf = true, string? rev = null, string? origin = null)
        {
            using var c = new System.Net.Sockets.TcpClient("127.0.0.1", port);
            var s = c.GetStream();
            var bytes = body == null ? Array.Empty<byte>() : System.Text.Encoding.UTF8.GetBytes(body);
            var head = $"{method} {path} HTTP/1.1\r\nHost: {(host.Length > 0 ? host : $"127.0.0.1:{port}")}\r\n" + (sf ? "X-ShinyForge: 1\r\n" : "") +
                       (rev != null ? $"X-Base-Rev: {rev}\r\n" : "") + (origin != null ? $"Origin: {origin}\r\n" : "") +
                       $"Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
            await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes(head));
            await s.WriteAsync(bytes);
            var text = await new StreamReader(s).ReadToEndAsync();
            var code = int.Parse(text.Split(' ')[1]);
            return (code, text[(text.IndexOf("\r\n\r\n") + 4)..]);
        }
        var page = await Http("GET", "/", sf: false);
        Check(page.Code == 200 && page.Body.Contains("shinyforge-dextracker.js") && !page.Body.Contains("registerSW") && page.Body.Contains("/assets/index-"),
              "page served with ShinyForge's script, without the offline service worker");
        var js = System.Text.RegularExpressions.Regex.Match(page.Body, "src=\"(/assets/index-[^\"]+\\.js)\"").Groups[1].Value;
        Check((await Http("GET", js, sf: false)).Code == 200, "DexTracker's code is served: " + js);
        Check((await Http("GET", "/data/reference_data.json", sf: false)).Body.Contains("\"species\""), "reference data served");
        Check((await Http("GET", "/../../settings.json", sf: false)).Code == 404, "no files outside DexTracker's folder");
        Check((await Http("GET", "/", host: "evil.example:" + port, sf: false)).Code == 403, "other host names refused (DNS rebinding)");
        Check((await Http("GET", "/shinyforge/savefile", sf: false)).Code == 403, "savefile API needs ShinyForge's header");
        Check((await Http("GET", "/shinyforge/savefile", origin: "https://evil.example")).Code == 403, "savefile API refuses other web sites");
        var first = System.Text.Json.Nodes.JsonNode.Parse((await Http("GET", "/shinyforge/savefile")).Body)!;
        Check(first["data"] == null && first["rev"]!.GetValue<string>() == "0", "no savefile yet: empty, revision 0");
        var put = await Http("PUT", "/shinyforge/savefile", DexTrackerService.Empty().ToJsonString(), rev: "0");
        var rev1 = System.Text.Json.Nodes.JsonNode.Parse(put.Body)!["rev"]!.GetValue<string>();
        Check(put.Code == 200 && File.Exists(saveFile) && rev1 != "0", "page saves the savefile to disk (revision " + rev1 + ")");
        Check((await Http("PUT", "/shinyforge/savefile", DexTrackerService.Empty().ToJsonString(), rev: "0")).Code == 409, "an outdated page can't overwrite a newer savefile (409)");
        Check((await Http("PUT", "/shinyforge/savefile", "not json", rev: rev1)).Code != 200 && DexTrackerService.Revision() == rev1, "junk is refused, the file stays");

        var frSave = Path.Combine(devFiles, @"RoCs-PC-master\RoCs-PC-master\06 - Gen III - FRLG Collection\Save Data\Pokemon Fire Red.sav");
        if (File.Exists(frSave) && SaveUtil.TryGetSaveFile(frSave, out var frs) && frs != null)
        {
            var col = Collection.FromSave(frs, frSave);
            var game = GameCatalog.Get("sw_frlg_fr");
            var r = DexTrackerService.MarkCollection(col, game, s => Console.WriteLine("   " + s));
            var saved = DexTrackerService.Load()!;
            var frlg = saved["per_game_ownership"]!["FRLG Dex"]!.AsArray();
            Check(r.Species > 0 && r.NewTrainers > 0 && frlg.Count > 0 && saved["ot_registry"]!.AsArray().Any(o => o!["game"]!.GetValue<string>() == "FireRed"),
                  $"FireRed save marked: {r.Species} species, {r.Shiny} shiny, {r.Forms} forms, {r.GameDex} in the FRLG Dex, {r.NewTrainers} trainer(s)");
            Check(frlg.All(x => x!["regional_no"] != null && x["ot_id"] != null), "FRLG Dex rows have a regional number and an OT");
            Check(DexTrackerService.Revision() != rev1, "the page notices the change (revision moved)");
            var again = DexTrackerService.MarkCollection(col, game);
            Check(again.Species + again.Shiny + again.Forms + again.GameDex + again.NewTrainers == 0, "a second sync changes nothing");
            Check(File.Exists(saveFile + ".bak") && Directory.GetFiles(DexTrackerService.BackupDir).Length > 0, "backups kept (.bak + daily copy)");
        }
        else Console.WriteLine("   (FireRed test save not found - mark test skipped)");
        var swSave = Path.Combine(oldPkhex, @"shield\20210420-120931 Dom\main");
        if (File.Exists(swSave) && SaveUtil.TryGetSaveFile(swSave, out var sws) && sws != null)
        {
            var r = DexTrackerService.MarkCollection(Collection.FromSave(sws, swSave), GameCatalog.Get("sw_shield"), s => Console.WriteLine("   " + s));
            Check(r.Species + r.Forms + r.GameDex > 0, $"Shield save marked: {r.Species} species, {r.Forms} forms, {r.GameDex} in SwSh dexes");
        }
        Console.WriteLine("   DexTracker: " + DexTrackerService.Url + " (version " + DexTrackerService.Version + ")");
    }
    finally
    {
        if (keep != null) File.WriteAllBytes(saveFile, keep);
        else if (File.Exists(saveFile) && !tests.Contains("keepdex")) File.Delete(saveFile);
    }
}

if (tests.Contains("dexgames"))
{
    // Which DexTracker Pokédex each game opens on, and that a game only adds its OWN save (another game's save is skipped).
    var refDexes = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(DexTrackerService.AppDir, "data", "reference_data.json")))!["dexes"]!
        .AsArray().Select(d => d!["id"]!.GetValue<string>()).ToHashSet();
    foreach (var g in GameCatalog.All)
    {
        var dex = DexTrackerService.DexFor(g);
        Console.WriteLine($"   {g.Title,-22} -> {dex ?? "National Dex"}   (game dexes: {string.Join(", ", DexTrackerService.GameDexes(g))})");
        Check(DexTrackerService.GameDexes(g).All(refDexes.Contains), $"{g.Title}: every Pokédex it fills exists in DexTracker");
    }
    Check(DexTrackerService.DexFor(GameCatalog.Get("sw_frlg_lg")) == "FRLG Dex" && DexTrackerService.DexFor(GameCatalog.Get("gba_leafgreen")) == "FRLG Dex" &&
          DexTrackerService.DexFor(GameCatalog.Get("sw_shield")) == "SwSh Dex" && DexTrackerService.DexFor(GameCatalog.Get("sw_lgp")) == "LGPE Dex" &&
          DexTrackerService.DexFor(GameCatalog.Get("sw_scarlet")) == "SV Dex" && DexTrackerService.DexFor(GameCatalog.Get("3ds_x")) == null,
          "LeafGreen -> FRLG Dex, Shield -> SwSh Dex, Let's Go -> LGPE Dex, Scarlet -> SV Dex, X -> National Dex");
    var saveFile = DexTrackerService.SavePath;
    var keep = File.Exists(saveFile) ? File.ReadAllBytes(saveFile) : null;
    try
    {
        if (File.Exists(saveFile)) File.Delete(saveFile);
        var frSave = Path.Combine(devFiles, @"RoCs-PC-master\RoCs-PC-master\06 - Gen III - FRLG Collection\Save Data\Pokemon Fire Red.sav");
        if (SaveUtil.TryGetSaveFile(frSave, out var frs) && frs != null)
        {
            var log = new List<string>();
            DexTrackerService.AddGameSave(new FoundSave(frSave, frs), GameCatalog.Get("sw_frlg_lg"), log.Add);
            Check(!File.Exists(saveFile) && log.Any(l => l.Contains("not LeafGreen")), "a FireRed save on the LeafGreen page is NOT added: " + log.Last());
            log.Clear();
            DexTrackerService.AddGameSave(new FoundSave(frSave, frs), GameCatalog.Get("sw_frlg_fr"), log.Add);
            Check(File.Exists(saveFile) && DexTrackerService.Load()!["per_game_ownership"]!["FRLG Dex"]!.AsArray().Count > 0, "the FireRed page adds its FireRed save to the FRLG Dex");
        }
        var none = new List<string>();
        DexTrackerService.AddGameSave(null, GameCatalog.Get("sw_shield"), none.Add);
        Check(none.Single().Contains("no Shield save"), "no save: DexTracker opens without adding anything (" + none.Single() + ")");
    }
    finally
    {
        if (keep != null) File.WriteAllBytes(saveFile, keep); else if (File.Exists(saveFile)) File.Delete(saveFile);
    }
}

if (tests.Contains("dexserve"))
{
    // Keeps the DexTracker server up for a browser test (ShinyForge's own data folder): mark.flag in the work folder marks the
    // Shield test save (ShinyForge's side changing the savefile while the page is open); stop.flag ends it.
    DexTrackerService.EnsureRunning();
    Console.WriteLine("   serving " + DexTrackerService.Url + " - savefile " + DexTrackerService.SavePath);
    var until = DateTime.Now.AddMinutes(30);
    while (DateTime.Now < until && !File.Exists(Path.Combine(work, "stop.flag")))
    {
        if (File.Exists(Path.Combine(work, "mark.flag")))
        {
            File.Delete(Path.Combine(work, "mark.flag"));
            var swSave = Path.Combine(oldPkhex, @"shield\20210420-120931 Dom\main");
            if (SaveUtil.TryGetSaveFile(swSave, out var sws) && sws != null)
                DexTrackerService.MarkCollection(Collection.FromSave(sws, swSave), GameCatalog.Get("sw_shield"), s => Console.WriteLine("   " + s));
        }
        Thread.Sleep(500);
    }
}

if (tests.Contains("huntsseen"))
{
    // the Hunts page sees every hunt: ShinyForge's own bots (3DS hunt, SOS chain), Pokémon Automation, and the SOS chain's log
    var um = GameCatalog.Get("3ds_umoon");
    Check(!HuntProfiles.IsHunting(um) && HuntProfiles.HuntedBy(um) == null, "Hunts: nothing hunts Ultra Moon before a bot starts");
    HuntProfiles.SetHunting(um.Id, true, "the SOS chain bot");
    Check(HuntProfiles.IsHunting(um) && HuntProfiles.HuntedBy(um) == "the SOS chain bot", $"Hunts: the SOS chain is seen hunting ({HuntProfiles.HuntedBy(um)})");
    HuntProfiles.SetHunting(um.Id, false);
    Check(!HuntProfiles.IsHunting(um), "Hunts: when the SOS chain stops, the game is no longer hunted");
    HuntProfiles.Set3DSHunting(um.Id, true);
    Check(HuntProfiles.HuntedBy(um) == "the 3DS hunting bot", "Hunts: the 3DS hunting bot is named too");
    HuntProfiles.Set3DSHunting(um.Id, false);

    var dir = Path.Combine(work, "huntsseen");
    Directory.CreateDirectory(dir);
    var log = Path.Combine(dir, "SerialPrograms.log");
    File.WriteAllText(log, "I2026-12-14 11:03:29.055 - [Program]: Starting program...\nI2026-12-14 11:03:29.055 - [Program]: Program State: RUNNING\n" +
                           "I2026-12-14 11:03:29.055 - [Program]: <b>Starting Program: PokemonBDSP:EggHatcher</b>\nI2026-12-14 11:04:00 - [Program]: hatching\n");
    var prog = PokemonAutomation.ProgramRunning(log);
    Check(prog == "PokemonBDSP:EggHatcher", $"Hunts: Pokémon Automation's running program read from its log ({prog})");
    var bdspGame = prog == null ? null : PokemonAutomation.GameFor(prog);
    Check(bdspGame?.Id is "sw_bd" or "sw_sp", $"Hunts: ... and its game ({bdspGame?.Title})");
    Check(PokemonAutomation.GameFor("PokemonSV:ShinyHuntAreaZeroPlatform")?.Id is "sw_scarlet" or "sw_violet" && PokemonAutomation.GameFor("PokemonLZA:ShinyHunt")?.Id == "sw_za"
          && PokemonAutomation.GameFor("PokemonHome:BoxSorter") == null, "Hunts: other programs map to their games (HOME programs aren't hunts)");
    File.AppendAllText(log, "I2026-12-14 11:30:03 - [Program]: Program finished normally!\nI2026-12-14 11:30:03 - [Program]: Program State: STOPPED\n");
    Check(PokemonAutomation.ProgramRunning(log) == null, "Hunts: a stopped Pokémon Automation program isn't a hunt");
    var keepPa = HuntProfiles.PaHunting;
    HuntProfiles.PaHunting = () => GameCatalog.Get("sw_za");
    Check(HuntProfiles.IsHunting(GameCatalog.Get("sw_za")) && HuntProfiles.HuntedBy(GameCatalog.Get("sw_za")) == "Pokémon Automation" && !HuntProfiles.IsHunting(um),
          "Hunts: a game Pokémon Automation hunts is seen hunting");
    HuntProfiles.PaHunting = keepPa;

    // the SOS chain's own log is read with the 3DS bot's log for that game
    var a = Path.Combine(dir, "enc.csv"); var b = Path.Combine(dir, "sos.csv");
    File.WriteAllText(a, "time,game,encounter,species,level,shiny,pid\n2026-12-03 14:26:04,Pokémon Ultra Moon,1,Cubone,19,False,AA\n2026-12-14 19:00:00,Pokémon Ultra Moon,2,Cubone,19,False,BB\n");
    File.WriteAllText(b, "time,game,chain,species,level,nature,ability,iv_hp,iv_atk,iv_def,iv_spa,iv_spd,iv_spe,shiny,pid\n" +
                         "2026-12-14 12:54:28,Pokémon Ultra Moon,1,Rattata,3,Lonely,Gluttony,11,3,11,12,23,20,False,C1\n2026-12-14 16:39:07,Pokémon Ultra Moon,65,Rattata,3,Naive,Hustle,31,31,31,31,10,14,True,C2\n");
    var rows = HuntStats.Rows(new HuntStats.Source("Ultra Moon", a, 7, "Pokémon Ultra Moon", b), out _);
    Check(rows.Count == 4 && rows.Count(r => r.Shiny) == 1 && rows.Select(r => r.Time).SequenceEqual(rows.Select(r => r.Time).OrderBy(t => t)),
          $"Hunts: the SOS chain's encounters count with the game's other encounters, in time order ({rows.Count} rows, {rows.Count(r => r.Shiny)} shiny)");
    var st = HuntStats.Compute(new HuntStats.Source("Ultra Moon", a, 7, "Pokémon Ultra Moon", b), false);
    Check(st.Total == 4 && st.ShiniesFound == 1 && st.Phase == 1, $"Hunts: statistics read both logs ({st.Total} encounters, phase {st.Phase})");
    foreach (var src in HuntStats.Sources()) Console.WriteLine($"   log on this PC: {src.Name} - {HuntStats.Rows(src, out _).Count:N0} encounters{(src.ExtraCsv != null ? " (with the SOS chain log)" : "")}");
    Console.WriteLine($"   Ultra Moon's log: {HuntStats.SourceFor(um)?.Name ?? "none"}; Pokémon Automation hunting now: {PokemonAutomation.RunningGame()?.Title ?? "nothing"}");
}

if (tests.Contains("huntsfound"))
{
    // a bot's shiny ends the hunt by itself: Pokémon Automation (its log), the SOS chain; Settings finds the clip folders
    var dir = Path.Combine(work, "huntsfound");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    Directory.CreateDirectory(dir);
    var paLog = "I2026-12-14 11:03:29.055 - [Program]: <b>Starting Program: PokemonBDSP:EggHatcher</b>\r\n" +
                "I2026-12-14 11:03:29.467 - [Program]: EventNotification(Status Update): Sending notification.\r\n" +
                "I2026-12-14 11:20:00.100 - [Program]: EventNotification(Non-Shiny Encounter): Notifications disabled for this event type.\r\n";
    Check(PokemonAutomation.ShinyIn(paLog) == null, "PA: status updates and non-shiny events aren't a shiny");
    var hatch = PokemonAutomation.ShinyIn(paLog + "I2026-12-14 11:41:07.812 - [Program]: EventNotification(Shiny Hatch): Notifications not enabled.\r\n");
    Check(hatch is { What: "Shiny Hatch", Program: "PokemonBDSP:EggHatcher" } && hatch.Value.At == new DateTime(2026, 12, 14, 11, 41, 7),
          $"PA: a shiny event in its log is found, with its time and program ({hatch?.What} {hatch?.At:HH:mm:ss} {hatch?.Program})");
    var two = PokemonAutomation.ShinyIn(paLog + "I2026-12-14 12:00:00.000 - [Program]: <b>Starting Program: PokemonSV:ShinyHuntAreaZeroPlatform</b>\n" +
                                         "I2026-12-14 12:05:00.000 - [Program]: EventNotification(Shiny Found): Sending notification.\n");
    Check(two?.Program == "PokemonSV:ShinyHuntAreaZeroPlatform", "PA: the shiny belongs to the program started before it");

    var keepClips = ShinyClipService.SavedFolders(Path.Combine(dir, "games"), Path.Combine(dir, "old"));
    Check(keepClips.Count == 0, "Shiny clips: no clips, no folders");
    var umClips = Path.Combine(GameFolders.For(GameCatalog.Get("3ds_umoon"), Path.Combine(dir, "games")), GameFolders.ShinyClips);
    Directory.CreateDirectory(umClips); File.WriteAllText(Path.Combine(umClips, "Shiny_Rattata_20261214_233101.mp4"), "x");
    Directory.CreateDirectory(Path.Combine(dir, "old")); File.WriteAllText(Path.Combine(dir, "old", "Shiny_Deoxys.mp4"), "x");
    var clipDirs = ShinyClipService.SavedFolders(Path.Combine(dir, "games"), Path.Combine(dir, "old"));
    Check(clipDirs.Count == 2 && clipDirs[0].Name.Contains("Ultra Moon") && clipDirs[0].Count == 1 && clipDirs[1].Folder.EndsWith("old"),
          $"Shiny clips: Settings finds each game's clip folder and the old one ({string.Join(", ", clipDirs.Select(c => c.Name + " " + c.Count))})");

    if (!AppPaths.IsPortable) Console.WriteLine("   (hunt-finishing checks skipped: they need a portable copy, so ShinyForge's own hunts are never touched)");
    else
    {
        foreach (var p in HuntProfiles.All) HuntProfiles.Delete(p.Id);
        var bd = GameCatalog.Get("sw_bd");
        var h = HuntProfiles.Create("Shiny eggs", bd, "", activate: true);
        var keepShiny = HuntProfiles.PaShiny;
        HuntProfiles.PaShiny = () => (DateTime.Now.AddMinutes(-30), bd, "Shiny Hatch");
        Check(HuntProfiles.CheckPaShiny() == null && HuntProfiles.Get(h.Id)!.State == HuntState.Active, "PA: a shiny from before the hunt began doesn't finish it");
        var at = DateTime.Now;
        HuntProfiles.PaShiny = () => (at, bd, "Shiny Hatch");
        var fin = HuntProfiles.CheckPaShiny();
        Check(fin?.State == HuntState.Finished && fin.FoundSpecies == "Shiny", $"PA: its shiny finishes the game's hunt ({fin?.State}, {fin?.FoundSpecies})");
        var again = HuntProfiles.Create("Shiny eggs 2", bd, "", activate: true);
        Check(HuntProfiles.CheckPaShiny() == null && HuntProfiles.Get(again.Id)!.State == HuntState.Active, "PA: the same shiny never finishes the next hunt");
        HuntProfiles.PaShiny = keepShiny;

        var um = GameCatalog.Get("3ds_umoon");
        var sos = HuntProfiles.Create("Rattata hunt (Ultra Moon)", um, "Rattata", activate: true);
        Check(HuntProfiles.OnFound(HuntProfiles.BotGroup(um), "Rattata", false) == null, "SOS: a non-shiny stop doesn't finish the hunt");
        var sosDone = HuntProfiles.OnFound(HuntProfiles.BotGroup(um), "Rattata", true);
        Check(sosDone?.Id == sos.Id && sosDone.State == HuntState.Finished && sosDone.FoundSpecies == "Rattata", "SOS: the chain's shiny finishes the Ultra Moon hunt");
        foreach (var p in HuntProfiles.All) HuntProfiles.Delete(p.Id);
    }
}

if (tests.Contains("optimize"))
{
    // 3.3.0: lower processor use - the clip buffer's cheaper picture, the graphics card encoder (asked once, remembered), the CPU warning
    var s = AppSettings.Current;
    var keep = (s.GpuEncoding, s.OptimizeAllowed, s.OptimizeAskedVersion, s.OptimizeChecksDone, s.GpuEncoderFound, s.WarnHighCpu);
    var keepFrames = s.ConsoleFramesFolder;
    if (Directory.Exists(@"D:\ShinyForge Files\Console Frames")) s.ConsoleFramesFolder = @"D:\ShinyForge Files\Console Frames";
    var card = RecordingService.DevicePrefix + "Game Capture 4K60 Pro MK.2";
    var spec = new RecordingService.CaptureSpec(card, RecordingService.NoAudio, Platform.Switch);
    var buf = RecordingService.BuildCapture(spec, bigBuffers: false).Args;
    var rec = RecordingService.BuildCapture(spec, bigBuffers: true).Args;
    Check(!buf.Contains("-loop 1") && buf.Contains("eof_action=repeat") && buf.Contains("fps=30,") && buf.Contains("bilinear"),
          "clip buffer: the console frame is read once, 30 pictures a second, bilinear scaling");
    Check(!rec.Contains("-loop 1") && rec.Contains("lanczos") && !rec.Contains("fps=30,"), "full recording: frame read once, keeps 60 pictures a second and lanczos");

    // nothing is tested before the user says yes; then once, remembered
    s.OptimizeAllowed = false; s.OptimizeAskedVersion = ""; s.OptimizeChecksDone = 0; s.GpuEncoderFound = ""; s.GpuEncoding = true;
    VideoEncoder.Reload();
    Check(PcOptimizer.ShouldAsk && VideoEncoder.Hardware == null && s.GpuEncoderFound == "", "optimize: asked first, and nothing is tested before a yes");
    PcOptimizer.Answer(false);
    Check(!PcOptimizer.ShouldAsk && VideoEncoder.Args(23).Contains("libx264"), "optimize: after a no, the processor (x264) encodes and this version doesn't ask again");
    s.OptimizeAskedVersion = "0.0.1";
    Check(PcOptimizer.ShouldAsk, "optimize: ... a new version asks again after a no");
    PcOptimizer.Answer(true);
    var found = PcOptimizer.Run();
    Console.WriteLine("   check found: " + string.Join(" / ", found));
    Check(!PcOptimizer.ShouldAsk && s.OptimizeChecksDone == PcOptimizer.ChecksVersion && s.GpuEncoderFound != "",
          $"optimize: the check ran once and its result is remembered ({s.GpuEncoderFound})");
    s.OptimizeAskedVersion = "0.0.1";
    Check(!PcOptimizer.ShouldAsk, "optimize: a new version with no new check doesn't ask again");
    var calls = 0;
    var keepCand = VideoEncoder.Candidates;
    VideoEncoder.Candidates = () => { calls++; return keepCand(); };
    VideoEncoder.Reload();
    _ = VideoEncoder.Hardware;
    Check(VideoEncoder.Hardware == (s.GpuEncoderFound == "none" ? null : s.GpuEncoderFound) && calls <= 1,
          $"optimize: the next start uses the remembered encoder without a new test ({VideoEncoder.Describe()})");
    VideoEncoder.Candidates = keepCand;
    if (VideoEncoder.Hardware != null)
    {
        Check(VideoEncoder.IsEncoderError("[h264_nvenc @ 0x1] OpenEncodeSessionEx failed: out of memory"), "optimize: an NVENC failure line is recognised");
        var was = VideoEncoder.Hardware;
        VideoEncoder.Broken("test");
        Check(VideoEncoder.Hardware == null && VideoEncoder.Args(23).Contains("libx264"), "optimize: a failing graphics card encoder falls back to x264");
        VideoEncoder.Reload();
        Check(VideoEncoder.Hardware == was, "optimize: ... and the remembered one is used again after a restart");
    }

    // a real clip-buffer picture from the capture card: encoded by the card, the console frame on every picture, low processor use
    var ff = RecordingService.FindFfmpeg();
    if (ff != null && RecordingService.ListDevices().Video.Any(d => d.Contains("4K60")))
    {
        var outFile = Path.Combine(work, "optimize-buffer.mp4");
        var ffArgs = $"-hide_banner -loglevel error -y {buf} {VideoEncoder.Args(23)} -g 60 -t 12 \"{outFile}\"";
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, ffArgs) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
        var errTask = p.StandardError.ReadToEndAsync();
        Thread.Sleep(4000);
        p.Refresh(); var t0 = p.TotalProcessorTime.TotalMilliseconds; var w0 = DateTime.Now;
        Thread.Sleep(6000);
        p.Refresh(); var cpu = (p.TotalProcessorTime.TotalMilliseconds - t0) / (DateTime.Now - w0).TotalMilliseconds * 100 / Environment.ProcessorCount;
        p.WaitForExit(30000);
        Check(p.ExitCode == 0 && File.Exists(outFile), $"clip buffer from the capture card encodes ({errTask.Result.Trim()})");
        Check(cpu < 15, $"clip buffer uses {cpu:0.0}% of the whole processor (was about 49%)");
        foreach (var at in new[] { 1, 10 })
        {
            var png = Path.Combine(work, $"optimize-frame-{at}s.png");
            using var x = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ff, $"-hide_banner -loglevel error -y -ss {at} -i \"{outFile}\" -frames:v 1 \"{png}\"") { UseShellExecute = false, CreateNoWindow = true })!;
            x.WaitForExit(20000);
            Console.WriteLine($"   picture at {at}s: {png}");
        }
    }
    else Console.WriteLine("   (capture card test skipped: no Game Capture 4K60 card)");

    // the busy-processor warning
    var level = 0.0;
    CpuMonitor.Sampler = () => (level, 40);
    CpuMonitor.Clear();
    level = 50; for (int i = 0; i < 12; i++) CpuMonitor.Sample();
    Check(!CpuMonitor.Check().Any(), "CPU: no warning at 50%");
    level = 80; for (int i = 0; i < 12; i++) CpuMonitor.Sample();
    var rising = CpuMonitor.Check().ToList();
    Check(rising.Count == 1 && rising[0].Feature == CpuMonitor.FeatureRising && rising[0].AffectsGameplay && rising[0].Message.Contains("ShinyForge and its video encoders use 40%"),
          $"CPU: 'getting busy' warning at 80% ({rising.FirstOrDefault()?.Message})");
    level = 95; for (int i = 0; i < 12; i++) CpuMonitor.Sample();
    Check(CpuMonitor.Check().Single().Feature == CpuMonitor.FeatureHigh, "CPU: 'very busy' warning at 95%");
    s.WarnHighCpu = false;
    Check(!CpuMonitor.Check().Any(), "CPU: no warning when it's turned off in Settings");
    CpuMonitor.Sampler = null; CpuMonitor.Clear();

    (s.GpuEncoding, s.OptimizeAllowed, s.OptimizeAskedVersion, s.OptimizeChecksDone, s.GpuEncoderFound, s.WarnHighCpu) = keep;
    s.ConsoleFramesFolder = keepFrames;
    VideoEncoder.Reload();
}

if (tests.Contains("multitask"))
{
    // 3.3.0: several hunts at once - Pokémon Automation's runs followed from its log, the Running now list, the phone remote
    var paDir = Path.Combine(work, "pa-log");
    Directory.CreateDirectory(paDir);
    var paLog = Path.Combine(paDir, "SerialPrograms.log");
    // real 0.71.6 lines: the date first (no level letter)
    File.WriteAllText(paLog,
        "2026-12-16 10:00:00.100000 - [Program]: Received Program Start Request\n" +
        "2026-12-16 10:00:00.200000 - [Program]: <b>Starting Program: PokemonBDSP:ShinyHuntOverworld</b>\n" +
        "2026-12-16 10:01:00.000000 - [Program]: Current Stats: Encounters: 12 - Shinies: 0 - Errors: 1\n" +
        "2026-12-16 10:02:00.000000 - [Program]: Current Stats: Encounters: 1,240 - Shinies: 0 - Errors: 1\n" +
        "2026-12-16 10:03:00.000000 - [Program]: Program State: STOPPED\n" +
        "2026-12-16 10:05:00.000000 - [Program]: <b>Starting Program: PokemonBDSP:EggHatcher</b>\n" +
        "2026-12-16 10:06:00.000000 - [Program]: Current Stats: Batches: 3\n");
    var keepLogs = PaRuns.LogFiles;
    PaRuns.LogFiles = () => new[] { paLog };
    PaRuns.Reset();
    var runs = PaRuns.All();
    Check(runs.Count == 2 && runs[0].Ended != null && runs[0].Count == 1240 && runs[0].Name == "Shiny Hunt Overworld",
          $"PA: a finished run and its encounters from the log ({string.Join(" | ", runs.Select(r => $"{r.Name} {r.Count} {(r.Ended == null ? "running" : "ended")}"))})");
    Check(runs[1].Ended == null && runs[1].Count == 3 && runs[1].StatsText == "Batches 3" && runs[1].Game?.Id is "sw_bd" or "sw_sp",
          $"PA: the running one, its numbers and its game ({runs[1].StatsText}, {runs[1].Game?.Title})");
    Check(runs[0].StatsText == "Encounters 1,240, Errors 1", $"PA: numbers that are 0 are left out ({runs[0].StatsText})");
    // the log grows: only the new part is read
    Thread.Sleep(3100);
    File.AppendAllText(paLog, "2026-12-16 10:07:00.000000 - [Program]: Current Stats: Batches: 4\n2026-12-16 10:07:30.000000 - [Program]: EventNotification(Shiny Hatch): Sending notification.\n");
    Check(PaRuns.Running().SingleOrDefault()?.Count == 4, "PA: the log is followed as it grows");
    var shiny = PokemonAutomation.ShinyIn(File.ReadAllText(paLog));
    Check(shiny is { What: "Shiny Hatch", Program: "PokemonBDSP:EggHatcher" }, $"PA: a shiny line in a real (date-first) log is seen ({shiny?.What})");
    var bd = GameCatalog.Get("sw_bd");
    var counted = PaRuns.CountFor(bd, t => t >= new DateTime(2026, 12, 16, 9, 0, 0));
    var bdId = runs[1].Game!.Id;
    Check(PaRuns.CountFor(runs[1].Game!, t => t >= new DateTime(2026, 12, 16, 9, 0, 0)) == 1244, $"PA: a hunt counts its runs' tries ({PaRuns.CountFor(runs[1].Game!, _ => true)})");
    Check(PaRuns.CountFor(runs[1].Game!, t => t >= new DateTime(2026, 12, 16, 10, 4, 0)) == 4, "PA: ... only the runs in the hunt's time");
    // PA's log: in its current folder (the release folder, or Binaries64 next to the exe) - the newer one is live
    {
        var rel = Path.Combine(Path.GetTempPath(), "sf-pa-logdir");
        var bin = Path.Combine(rel, "Binaries64");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(rel, "SerialPrograms.log"), "release");
        Check(PaRuns.LogFor(Path.Combine(bin, "SerialPrograms.exe")) == Path.Combine(rel, "SerialPrograms.log"),
              "PA: the log in the release folder is found (PA started from there)");
        Thread.Sleep(50);
        File.WriteAllText(Path.Combine(bin, "SerialPrograms.log"), "bin");
        Check(PaRuns.LogFor(Path.Combine(bin, "SerialPrograms.exe")) == Path.Combine(bin, "SerialPrograms.log"),
              "PA: ... and the newer one next to the exe when PA was started from Binaries64");
        Directory.Delete(rel, true);
    }
    // hunt logs are cached: read again when they grow, and a caller changing its list doesn't change the cache
    {
        var csv = Path.Combine(work, "cache-test.csv");
        File.WriteAllText(csv, "time,species,shiny,pid\n2026-12-17 10:00:00,Geodude,False,1\n2026-12-17 10:00:05,Geodude,False,2\n");
        var firstRead = HuntStats.ReadRows(csv, null, out _);
        firstRead.Clear();
        var again = HuntStats.ReadRows(csv, null, out _);
        File.AppendAllText(csv, "2026-12-17 10:00:10,Geodude,True,3\n");
        var grown = HuntStats.ReadRows(csv, null, out _);
        Check(again.Count == 2 && grown.Count == 3 && grown[^1].Shiny, $"hunt log cache: kept apart from callers ({again.Count}) and read again when it grows ({grown.Count})");
        File.Delete(csv);
    }
    // a run for hours: its "Starting Program" line is far back, out of the piece of the log read for the shiny / the running program
    {
        var longLog = Path.Combine(Path.GetTempPath(), "sf-pa-long.log");
        var sb = new System.Text.StringBuilder("I2026-12-17 09:46:05.339336 - [Program]: <b>Starting Program: PokemonBDSP:ShinyEggLoop</b>\n");
        for (var i = 0; i < 20000; i++) sb.Append("I2026-12-17 09:47:00.000000 - [Console 0]: issue_left_joystick(): (-1.000,1.000), delay = 40ms, hold = 40ms\n");
        sb.Append("I2026-12-17 20:00:00.000000 - [Program]: EventNotification(Shiny Hatch): Sending notification.\n");
        // (no "Program State" line near the end either: it's written once, when the run starts)
        File.WriteAllText(longLog, sb.ToString());
        var keepLogs2 = PaRuns.LogFiles;
        PaRuns.LogFiles = () => new[] { longLog };
        PaRuns.Reset();
        var tail = File.ReadAllText(longLog)[^(512 * 1024)..];
        var hatch = PokemonAutomation.ShinyIn(tail, PokemonAutomation.ProgramAt);
        Check(hatch is { What: "Shiny Hatch", Program: "PokemonBDSP:ShinyEggLoop" },
              $"PA: a shiny hours into a run is still seen, its program from the run tracker ({hatch?.Program})");
        Check(PokemonAutomation.ProgramRunning(longLog) == "PokemonBDSP:ShinyEggLoop", "PA: ... and the program is still known to be running");
        File.AppendAllText(longLog, "I2026-12-17 20:05:00.000000 - [Program]: Program State: STOPPED\n");
        Thread.Sleep(3100);
        Check(PokemonAutomation.ProgramRunning(longLog) == null, "PA: ... and seen stopped when it stops");
        // PA starts a new log at ~50 MB and renames the full one: the run goes on in the new file
        PaRuns.Reset();
        File.WriteAllText(longLog, "I2026-12-17 09:46:05.339336 - [Program]: <b>Starting Program: PokemonBDSP:ShinyEggLoop</b>\nI2026-12-17 09:46:05.4 - [Program]: Program State: RUNNING\n" +
                                   new string('x', 2000) + "\n");
        Check(PaRuns.Running().FirstOrDefault()?.Program == "PokemonBDSP:ShinyEggLoop", "PA rollover: the run is followed");
        var rolled = Path.Combine(Path.GetDirectoryName(longLog)!, "sf-pa-long-20261217-112439060477.log");
        File.Move(longLog, rolled, true);
        File.AppendAllText(rolled, "I2026-12-17 11:24:38.000000 - [Program]: Round 1 - fetching eggs.\n");
        File.WriteAllText(longLog, "I2026-12-17 11:24:39.059885 - [Console 0]: issue_left_joystick(): (0.000,-1.000), delay = 40ms\n");
        Thread.Sleep(3100);
        Check(PaRuns.Running().FirstOrDefault()?.Program == "PokemonBDSP:ShinyEggLoop" && PokemonAutomation.ProgramRunning(longLog) == "PokemonBDSP:ShinyEggLoop",
              "PA rollover: a new log file (the old one renamed) doesn't end the run");
        // ShinyForge started after the rollover: the run's start is in the renamed log
        PaRuns.Reset();
        Thread.Sleep(10);
        Check(PaRuns.Running().FirstOrDefault()?.Program == "PokemonBDSP:ShinyEggLoop", "PA rollover: started after it, the run is found in the renamed log");
        File.Delete(rolled);
        File.WriteAllText(longLog, "I2026-12-17 12:00:00.000000 - [Global]: PA started\n");
        Thread.Sleep(3100);
        Check(PaRuns.Running().Count == 0, "PA rollover: ... but PA started again (no renamed log) does");
        PaRuns.LogFiles = keepLogs2;
        PaRuns.Reset();
        File.Delete(longLog);
    }
    // the Shiny Egg Loop names what it hatches
    Thread.Sleep(3100);
    File.AppendAllText(paLog,
        "I2026-12-16 10:20:00.000000 - [Program]: <b>Starting Program: PokemonBDSP:ShinyEggLoop</b>\n" +
        "I2026-12-16 10:20:00.100000 - [Program]: Current Stats: Rounds: 1 - Fetch Attempts: 9 - Eggs Fetched: 7 - Eggs Hatched: 2 - Released: 0 - Shinies: 0\n" +
        "I2026-12-16 10:21:00.000000 - [Program]: Hatched species: Gible (gible)\n");
    var eggLoop = PaRuns.Running().SingleOrDefault();
    Check(eggLoop is { Species: "Gible", Count: 2 } && eggLoop.StatsText.StartsWith("Gible: "),
          $"PA: the Shiny Egg Loop's hatched species and egg count are read ({eggLoop?.Species}, {eggLoop?.Count}, {eggLoop?.StatsText})");
    // a new log (PA restarted): read from the start again
    File.WriteAllText(paLog, "2026-12-16 11:00:00.000000 - [Program]: <b>Starting Program: PokemonSV:ShinyHuntAreaZeroPlatform</b>\n");
    Thread.Sleep(3100);
    Check(PaRuns.All().Count == 1 && PaRuns.All()[0].Game?.Id is "sw_scarlet" or "sw_violet", "PA: a restarted PA's new log replaces the old runs");
    PaRuns.LogFiles = keepLogs;
    PaRuns.Reset();
    _ = counted; _ = bdId;

    // the phone remote: a hunt that ends lets go only of its own remote actions
    Func<string, string> first = _ => "first", second = _ => "second";
    WebServer.RemoteAction = first;
    WebServer.RemoteAction = second;    // a second hunt took the remote
    WebServer.ReleaseRemote(first);     // the first one ends
    Check(WebServer.RemoteAction == second, "phone remote: one hunt ending doesn't take the remote from another");
    WebServer.ReleaseRemote(second);
    Check(WebServer.RemoteAction == null, "phone remote: ... and the last one's end clears it");

    // the Running now list: each part names its game (Open game) and can be stopped
    var owner = new object();
    bool stopped = false;
    RunningParts.Register(owner, () => "The 3DS shiny hunt (Pokémon Ultra Moon) - 5 encounters", () => stopped = true, GameCatalog.Get("3ds_umoon"));
    var part = RunningParts.Find().FirstOrDefault(p => p.Name.StartsWith("The 3DS shiny hunt"));
    Check(part?.Game?.Id == "3ds_umoon", "Running now: a part knows its game");
    part?.Stop();
    Check(stopped, "Running now: its Stop button stops it");
    RunningParts.Unregister(owner);
}

if (tests.Contains("huntprofiles"))
{
    // Hunt profiles + timer on a copy: ShinyForge's hunt_profiles.json is backed up first and put back at the end.
    var file = HuntProfiles.FilePath;
    var keep = File.Exists(file) ? File.ReadAllBytes(file) : null;
    try
    {
        foreach (var p in HuntProfiles.All) HuntProfiles.Delete(p.Id);
        var lg = GameCatalog.Get("sw_frlg_lg");
        var fr = GameCatalog.Get("sw_frlg_fr");
        var a = HuntProfiles.Create("Deoxys", lg, "Deoxys", activate: true);
        Check(a.State == HuntState.Active && a.Started != null && a.Segments.Count == 1, "new hunt is active and started");
        var b = HuntProfiles.Create("Mewtwo", fr, "Mewtwo", activate: true);
        Check(HuntProfiles.Get(a.Id)!.State == HuntState.Paused && HuntProfiles.ActiveFor(lg)!.Id == b.Id,
              "making a FireRed hunt active pauses the LeafGreen one (same Python hunter)");
        var c = HuntProfiles.Create("Shiny Pikachu", GameCatalog.Get("3ds_x"), "", activate: true);
        Check(HuntProfiles.Get(b.Id)!.State == HuntState.Active, "a hunt on another console doesn't pause it");
        {
            // Sword (encounter bot on one Switch) and Brilliant Diamond (Pokémon Automation on another) run side by side
            var sword = HuntProfiles.Create("Shiny hunt (Sword)", GameCatalog.Get("sw_sword"), "", activate: true);
            var bdHunt = HuntProfiles.Create("Shiny hunt (Brilliant Diamond)", GameCatalog.Get("sw_bd"), "", activate: true);
            Check(HuntProfiles.Get(sword.Id)!.State == HuntState.Active && HuntProfiles.Get(bdHunt.Id)!.State == HuntState.Active,
                  "a Brilliant Diamond hunt doesn't pause a Sword hunt (different games, side by side)");
            var shield = HuntProfiles.Create("Shiny hunt (Shield)", GameCatalog.Get("sw_shield"), "", activate: true);
            Check(HuntProfiles.Get(sword.Id)!.State == HuntState.Paused, "... but a Shield hunt pauses the Sword one (one game pair)");
            HuntProfiles.Activate(sword.Id);
            var found = HuntProfiles.OnFound(HuntProfiles.BotGroup(GameCatalog.Get("sw_sword")), "Tsareena", true);
            Check(found?.Id == sword.Id && HuntProfiles.Get(bdHunt.Id)!.State == HuntState.Active,
                  $"a Sword shiny finishes the Sword hunt, not the Brilliant Diamond one ({found?.Name})");
            var keepSpecies = HuntProfiles.PaSpecies;
            HuntProfiles.PaSpecies = () => new[] { (GameCatalog.Get("sw_bd"), DateTime.Now, "Bulbasaur") };
            var sword2 = HuntProfiles.Create("Shiny hunt (Sword)", GameCatalog.Get("sw_sword"), "", activate: true);
            HuntProfiles.CheckPaSpecies();
            Check(HuntProfiles.Get(bdHunt.Id)!.Target == "Bulbasaur" && HuntProfiles.Get(sword2.Id)!.Target == "",
                  "PA's Brilliant Diamond species names the Brilliant Diamond hunt, not the Sword one");
            HuntProfiles.PaSpecies = keepSpecies;
            foreach (var x in new[] { sword, bdHunt, shield, sword2 }) HuntProfiles.Delete(x.Id);
        }
        {
            var keepSpecies = HuntProfiles.PaSpecies;
            var sp = GameCatalog.Get("sw_sp");
            var eggs = HuntProfiles.Create("Shiny hunt (Shining Pearl)", sp, "", activate: true);
            HuntProfiles.PaSpecies = () => new[] { (GameCatalog.Get("sw_bd"), DateTime.Now, "Gible") };
            HuntProfiles.CheckPaSpecies();
            var named = HuntProfiles.Get(eggs.Id)!;
            Check(named.Target == "Gible" && named.Name.StartsWith("Gible hunt"),
                  $"PA: the species the Shiny Egg Loop names becomes the hunt's target ({named.Target}, {named.Name})");
            HuntProfiles.PaSpecies = () => new[] { (GameCatalog.Get("sw_bd"), DateTime.Now, "Riolu") };
            HuntProfiles.CheckPaSpecies();
            Check(HuntProfiles.Get(eggs.Id)!.Target == "Gible", "PA: ... a target already set isn't changed");
            HuntProfiles.PaSpecies = keepSpecies;
            HuntProfiles.Delete(eggs.Id);
        }
        HuntProfiles.Tick(_ => true);
        Thread.Sleep(1500);
        HuntProfiles.Tick(g => g.Id == fr.Id);
        Check(HuntProfiles.Get(b.Id)!.Seconds is > 1 and < 5 && HuntProfiles.Get(c.Id)!.Seconds == 0,
              $"timer counts only while the hunt's bot hunts ({HuntProfiles.Get(b.Id)!.Seconds:0.0} s)");
        HuntProfiles.SetTimer(c.Id, true);
        Thread.Sleep(1200);
        HuntProfiles.Tick(_ => false);
        Check(HuntProfiles.Get(c.Id)!.Seconds > 1, "a timer started by hand counts without a bot");
        HuntProfiles.Activate(a.Id);
        Thread.Sleep(1100);
        HuntProfiles.Tick(_ => true);
        Check(HuntProfiles.Get(b.Id)!.Seconds < 5 && HuntProfiles.Get(a.Id)!.Seconds > 0.5, "after switching back, only the active hunt's timer moves");
        Check(HuntProfiles.OnFound("python", "Pidgey", true) == null && HuntProfiles.Get(a.Id)!.State == HuntState.Active, "a shiny that isn't the target doesn't finish the hunt");
        var done = HuntProfiles.OnFound("python", "Deoxys", true);
        Check(done?.State == HuntState.Finished && done.Finished != null && done.FoundSpecies == "Deoxys",
              $"shiny Deoxys finishes the hunt: {HuntProfiles.Format(done!.Time)} hunting, {HuntProfiles.Format(done.Calendar!.Value)} start to finish");
        HuntProfiles.Activate(a.Id);
        Check(HuntProfiles.Get(a.Id)!.State == HuntState.Active && HuntProfiles.Get(a.Id)!.Finished == null, "a finished hunt can be reopened");
        HuntProfiles.Edit(c.Id, p => p.ManualEncounters += 3);
        Check(HuntProfiles.Encounters(HuntProfiles.Get(c.Id)!, out _) == 3, "encounters counted by hand");
        var csv = HuntStats.SourceFor(lg);
        Console.WriteLine("   Python hunter log: " + (csv?.CsvPath ?? "none"));
        if (csv != null)
        {
            var rows = HuntStats.ReadRows(csv.CsvPath, null, out _);
            if (rows.Count > 10)
            {
                var from = rows[^10].Time;
                HuntProfiles.Edit(a.Id, p => { p.Segments.Clear(); p.Segments.Add(new HuntSegment { From = from, To = rows[^1].Time }); });
                var n = HuntProfiles.Encounters(HuntProfiles.Get(a.Id)!, out _);
                var stats = HuntStats.Compute(csv, false, include: HuntProfiles.Get(a.Id)!.Covers);
                Check(n >= 10 && stats.Total == n, $"the hunt's encounters are the log rows in its active spans ({n}), statistics agree ({stats.Total})");
            }
        }
        // ---- the hunt is found by itself when a bot hunts: from the real Python hunter log (only read)
        var realBot = Path.Combine(devFiles, "Switch 1 Pokemon Bot");
        // (a log whose last row is a shiny has no hunt going on to pick up - the Deoxys was found on 2026-11-30)
        bool huntInLog = File.Exists(Path.Combine(realBot, "encounters.csv"))
                         && HuntStats.ReadRows(Path.Combine(realBot, "encounters.csv"), null, out _) is { Count: > 0 } logRows && !logRows[^1].Shiny;
        if (huntInLog)
        {
            var oldFolder = AppSettings.Current.PythonBotFolder;
            AppSettings.Current.PythonBotFolder = realBot; // in memory only
            try
            {
                foreach (var p in HuntProfiles.All) HuntProfiles.Delete(p.Id);
                var auto = HuntProfiles.AutoStart(lg)!;
                var n = HuntProfiles.Encounters(auto, out _);
                var rows = HuntStats.ReadRows(Path.Combine(realBot, "encounters.csv"), null, out _);
                var phase = rows.Skip(rows.FindLastIndex(r => r.Shiny) + 1).ToList();
                Console.WriteLine($"   auto hunt: \"{auto.Name}\" target {auto.Target}, started {auto.Started:yyyy-MM-dd HH:mm}, {n:N0} encounters, {HuntProfiles.Format(auto.Time)} hunting");
                Check(auto.State == HuntState.Active && auto.Target.Length > 0 && n == phase.Count && auto.Started == phase.First().Time && auto.Seconds > 0,
                      $"a running hunt with no profile gets one from the log: target {auto.Target}, {n:N0} encounters since the last shiny, start date and hunting time filled in");
                Check(HuntProfiles.AutoStart(lg) == null, "with an active hunt nothing new is made");
                HuntProfiles.Pause(auto.Id);
                var again = HuntProfiles.AutoStart(lg);
                Check(again?.Id == auto.Id && again.State == HuntState.Active && HuntProfiles.All.Count == 1,
                      "starting the same Pokémon's hunt again continues the paused hunt instead of making a new one");
                // the bot now hunts the other game of the pair: the hunt follows it (live 2026-12-12: Sword hunting showed "(Shield)")
                var other = HuntProfiles.AutoStart(fr);
                Check(other != null && other.GameId == fr.Id && other.Name.Contains(fr.Title) && HuntProfiles.ActiveFor(lg)?.Id == other.Id
                      && HuntProfiles.Get(auto.Id)!.State == HuntState.Paused,
                      "when the shared bot hunts the other game, that game's hunt takes over and the first one is paused");
                var back = HuntProfiles.AutoStart(lg);
                Check(back?.Id == auto.Id && HuntProfiles.Get(other!.Id)!.State == HuntState.Paused && HuntProfiles.All.Count == 2,
                      "switching back continues the first game's paused hunt, not the other game's");
                var t0 = HuntProfiles.Get(auto.Id)!.Seconds;
                HuntProfiles.Tick(_ => true, () => new[] { lg });
                Thread.Sleep(1200);
                HuntProfiles.Tick(_ => true, () => new[] { lg });
                Check(HuntProfiles.Get(auto.Id)!.Seconds > t0, "its timer keeps counting while the hunter runs");
            }
            finally { AppSettings.Current.PythonBotFolder = oldFolder; }
        }
        else Console.WriteLine("   (real Python hunter log not found, or it ends on a shiny - auto-hunt test skipped)");
        // the SOS chain's hunt started before its first helper: no log to tell the target, so it was "Shiny hunt (Sun)" for good
        // (live 2026-12-15) - the chain's own target names it
        {
            var sun = GameCatalog.Get("3ds_sun");
            foreach (var p in HuntProfiles.All.Where(x => x.GameId == sun.Id).ToList()) HuntProfiles.Delete(p.Id);
            var early = HuntProfiles.AutoStart(sun)!;
            var before = early.Name;
            HuntProfiles.SetHunting(sun.Id, true, "the SOS chain bot", "Geodude");
            var named = HuntProfiles.Get(early.Id)!;
            HuntProfiles.SetHunting(sun.Id, false);
            Check(named.Target == "Geodude" && named.Name == "Geodude hunt (" + sun.Title + ")",
                  $"an SOS hunt started before any encounter gets the chain's target: \"{before}\" -> \"{named.Name}\"");
            HuntProfiles.Delete(early.Id);
        }
        // 2026-12-29: a new, empty hunt in the second between the catch and the bot's end
        {
            var sword = GameCatalog.Get("sw_sword");
            foreach (var p in HuntProfiles.All.Where(x => x.GameId == sword.Id).ToList()) HuntProfiles.Delete(p.Id);
            int Hunts() => HuntProfiles.All.Count(x => x.GameId == sword.Id);
            EncounterBotService.RunningGame = sword;
            HuntProfiles.Tick();
            Check(Hunts() == 1 && HuntProfiles.ActiveFor(sword) != null, "a running encounter bot gets a hunt by itself");
            EncounterBotService.FoundIt();
            HuntProfiles.OnFound(HuntProfiles.BotGroup(sword), "Sinistea", true);
            HuntProfiles.Tick();
            Check(Hunts() == 1 && HuntProfiles.ActiveFor(sword) == null, $"after its last find no empty hunt starts while it stops ({Hunts()} hunt)");
            EncounterBotService.RunningGame = null;
            EncounterBotService.RunningGame = sword;
            HuntProfiles.Tick();
            Check(Hunts() == 2 && HuntProfiles.ActiveFor(sword) != null, "the next start gets a new hunt");
            EncounterBotService.RunningGame = null;
            foreach (var p in HuntProfiles.All.Where(x => x.GameId == sword.Id).ToList()) HuntProfiles.Delete(p.Id);
        }
        Check(HuntProfiles.Format(TimeSpan.FromSeconds(3725)) == "1h 02m 05s" && HuntProfiles.Format(TimeSpan.FromHours(50)) == "2d 2h 00m", "time format");
        HuntProfiles.Flush();
        var reread = System.Text.Json.JsonSerializer.Deserialize<List<HuntProfile>>(File.ReadAllText(file))!;
        Check(reread.Count >= 1, "saved to hunt_profiles.json");
    }
    finally
    {
        if (keep != null) File.WriteAllBytes(file, keep);
        else if (File.Exists(file)) File.Delete(file);
    }
}

if (tests.Contains("inputredirection"))
{
    // The 3DS controller packets (Luma3DS InputRedirection, the layout TPPFLUSH used): sent to a local port - no 3DS needed.
    using var listener = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, ShinyForge.Services.ThreeDS.InputRedirection.Port));
    using var ir = new ShinyForge.Services.ThreeDS.InputRedirection("127.0.0.1");
    string Hex() => Convert.ToHexString(ir.CurrentPacket()).ToLowerInvariant();
    Check(Hex() == "ff0f000000000002fff77f008100808000000000", "neutral packet = Luma's \"give control back\" packet");
    ir.Hold("A"); ir.Hold("ZL"); ir.Hold("HOME");
    Check(Hex().StartsWith("fe0f0000") && Hex()[24..32] == "81028080" && Hex()[32..] == "01000000", $"A + ZL + HOME held ({Hex()})");
    ir.Release("A"); ir.Release("ZL"); ir.Release("HOME");
    // POWER: a short press (bit 2) opens the 3DS's power screen; PowerOff sends "held long" (bit 4), lets go of the rest, then neutral
    ir.Hold("POWER");
    Check(Hex()[32..] == "02000000", $"POWER pressed ({Hex()[32..]})");
    ir.Release("POWER");
    Check(Hex()[32..] == "00000000", "POWER let go");
    ir.Hold("B"); ir.Hold("POWER");
    while (listener.Available > 0) { System.Net.IPEndPoint? any = null; listener.Receive(ref any); }
    ir.PowerOff();
    var power = new List<string>();
    while (listener.Available > 0) { System.Net.IPEndPoint? any = null; power.Add(Convert.ToHexString(listener.Receive(ref any)).ToLowerInvariant()); }
    var longAt = power.FindIndex(x => x[32..] == "04000000");
    Check(longAt > 0 && power[longAt].StartsWith("ff0f0000") && power[^1] == "ff0f000000000002fff77f008100808000000000" && power.Skip(longAt).SkipWhile(x => x[32..] == "04000000").All(x => x == power[^1]),
        $"PowerOff: lets go, POWER held long once, then neutral ({power.Count(x => x[32..] == "04000000")} of {power.Count} packets)");
    // a PC controller on top: its buttons add to the held ones, its moved stick wins, a resting one changes nothing
    var neutral = Hex();
    Check(ir.SetGamepad(ShinyForge.Services.ThreeDS.N3DSButton.B, false, true, false, 0, 0, 0, 0) && Hex().StartsWith("fd0f0000") && Hex()[26..28] == "04",
        $"PC controller: B + ZR held ({Hex()})");
    Check(!ir.SetGamepad(ShinyForge.Services.ThreeDS.N3DSButton.B, false, true, false, 0.001, 0, 0, 0), "PC controller: stick noise isn't sent again");
    ir.Hold("X");
    Check(Hex().StartsWith("fd0b0000"), $"PC controller and keyboard both count (B from the pad + X from the keyboard: {Hex()})");
    ir.Release("X");
    ir.SetGamepad(ShinyForge.Services.ThreeDS.N3DSButton.None, false, false, false, 1, 0, 0, 0);
    var padRight = Hex();
    ir.SetGamepad(ShinyForge.Services.ThreeDS.N3DSButton.None, false, false, false, 0, 0, 0, 0);
    ir.SetCirclePad(1, 0);
    Check(padRight[16..24] == Hex()[16..24], "PC controller: the left stick is the circle pad (same value as the window's circle pad)");
    ir.SetCirclePad(0, 0);
    Check(Hex() == neutral, "PC controller: everything back to neutral when it rests");
    Check(ShinyForge.Services.Input.XInputPad.Stick(3000) == 0 && ShinyForge.Services.Input.XInputPad.Stick(32767) == 1 && ShinyForge.Services.Input.XInputPad.Stick(-32768) == -1,
        "PC controller: dead zone in the middle, full tilt = 1");
    Console.WriteLine("   PC controller now: " + (ShinyForge.Services.Input.XInputPad.First() is { } fp ? $"#{fp.User + 1} {fp.State}" : "none connected"));
    ir.SetCirclePad(1, 0);
    Check(Hex()[16..24] == "d00d8000", $"circle pad right = 0x800 + 0x5D0 ({Hex()[16..24]})");
    ir.SetCirclePad(0, 0);
    System.Net.IPEndPoint? from = null;
    var got = listener.Receive(ref from);
    Check(got.Length == 20, "packets arrive (20 bytes)");
    ir.Touch(160, 120, 0.05);
    Check(Hex() == "ff0f000000000002fff77f008100808000000000", "after a touch everything is neutral again");
}

if (tests.Contains("features"))
{
    var s = AppSettings.Current;
    var keep = (s.DiscordWebhookUrl, s.NtfyTopic, s.NtfyServer, s.OverlayEnabled, s.RemoteEnabled, s.WebPort, s.AutoBackups);

    // ---- notifications against a fake Discord + ntfy server on localhost
    var got = new List<string>();
    var fake = new System.Net.HttpListener();
    fake.Prefixes.Add("http://127.0.0.1:8798/");
    fake.Start();
    _ = Task.Run(async () =>
    {
        while (fake.IsListening)
        {
            try
            {
                var ctx = await fake.GetContextAsync();
                using var rd = new StreamReader(ctx.Request.InputStream);
                lock (got) got.Add($"{ctx.Request.Url!.AbsolutePath} title={ctx.Request.Headers["Title"]} body={rd.ReadToEnd()}");
                ctx.Response.StatusCode = 200; ctx.Response.Close();
            }
            catch { break; }
        }
    });
    s.DiscordWebhookUrl = "http://127.0.0.1:8798/discord"; s.NtfyServer = "http://127.0.0.1:8798"; s.NtfyTopic = "test-topic";
    var res = await NotifyService.SendAsync("Test shiny", "Deoxys appeared", important: true);
    Thread.Sleep(500);
    Check(res.Contains("Discord: sent") && res.Contains("ntfy: sent") && got.Any(g => g.StartsWith("/discord") && g.Contains("Deoxys")) && got.Any(g => g.StartsWith("/test-topic") && g.Contains("Test shiny")),
        $"notifications sent to Discord + ntfy ({res})");
    // the Python bot's notifier
    var py = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("python",
        "-c \"import sys; sys.path.insert(0, r'" + Path.Combine(devFiles, @"Switch 1 Pokemon Bot") + "'); " +
        "from shinybot.extras import notify; notify({'notify': {'discord_webhook': 'http://127.0.0.1:8798/pydiscord', 'ntfy_topic': 'pytopic', 'ntfy_server': 'http://127.0.0.1:8798'}}, 'Py shiny', 'from python', important=True)\"")
        { UseShellExecute = false, RedirectStandardOutput = true })!;
    Console.WriteLine("   python: " + py.StandardOutput.ReadToEnd().Trim());
    py.WaitForExit();
    Thread.Sleep(300);
    Check(got.Any(g => g.StartsWith("/pydiscord")) && got.Any(g => g.StartsWith("/pytopic") && g.Contains("Py shiny")), "the Python bot sends notifications too");
    fake.Stop();

    // ---- backups
    s.AutoBackups = true;
    var bdir = Path.Combine(work, "backup_test"); Directory.CreateDirectory(bdir);
    var savePath = Path.Combine(bdir, "test.sav");
    File.WriteAllText(savePath, "version 1");
    var b1 = BackupService.Backup(savePath, false);
    var b2 = BackupService.Backup(savePath, false);
    Thread.Sleep(1100);
    File.WriteAllText(savePath, "version 2 - changed");
    var b3 = BackupService.Backup(savePath, false);
    Check(b1 != null && b2 == null && b3 != null, "backup made, skipped when unchanged, made again after a change");
    var entry = BackupService.List().First(e => e.Copy == b1);


    BackupService.Restore(entry);
    Check(File.ReadAllText(savePath) == "version 1", "restore puts the old version back");
    Check(BackupService.List().Where(e => e.Original == Path.GetFullPath(savePath)).Any(e => File.ReadAllText(e.Copy) == "version 2 - changed"),
        "the version that was replaced is still in the backups (restore can be undone)");

    // ---- hunt statistics from the real log
    var src = HuntStats.Sources().FirstOrDefault(x => x.Name.Contains("Python"));
    if (src != null)
    {
        var st = HuntStats.Compute(src, false);
        Console.WriteLine($"   stats: total {st.Total}, phase {st.Phase}, odds 1/{1 / st.Odds:0}, chance {st.ChanceByNow:P1}, {st.PerHour:0}/h, 50% at {st.To50}, best IV {st.BestIv?.IvTotal}, milestone '{st.Milestone}'");
        Check(st.Total > 100 && Math.Abs(1 / st.Odds - 8192) < 1 && st.To50 == 5678 && st.Species.Count > 0, "hunt statistics computed from encounters.csv");
        Check(Math.Abs(HuntStats.BaseOdds(8, true) - (1 - Math.Pow(1 - 1 / 4096.0, 3))) < 1e-12, "Shiny Charm odds (3 rolls, Gen 8)");
    }

    // ---- web server: overlay + phone remote
    s.OverlayEnabled = true; s.RemoteEnabled = true; s.WebPort = 8799;
    WebServer.Apply();
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    var overlay = await http.GetStringAsync("http://127.0.0.1:8799/overlay");
    var stats = await http.GetStringAsync("http://127.0.0.1:8799/api/stats");
    var badPin = await http.GetAsync("http://127.0.0.1:8799/remote?pin=000");
    var remote = await http.GetStringAsync($"http://127.0.0.1:8799/remote?pin={WebServer.Pin}");
    Check(overlay.Contains("api/stats") && stats.Contains("counter") && badPin.StatusCode == System.Net.HttpStatusCode.Forbidden && remote.Contains("Start"),
        $"overlay page, stats JSON, remote with PIN (wrong PIN refused) - {stats[..Math.Min(140, stats.Length)]}...");
    var lan = WebServer.LanAddresses().FirstOrDefault();
    if (lan != null)
    {
        var fromLan = await http.GetAsync($"http://{lan}:8799/api/stats");
        Check(fromLan.StatusCode == System.Net.HttpStatusCode.Forbidden, "stats from the network need the PIN");
    }
    var shot = await http.GetAsync($"http://127.0.0.1:8799/api/screen?pin={WebServer.Pin}");
    var bytes = await shot.Content.ReadAsByteArrayAsync();
    Check(shot.IsSuccessStatusCode && bytes.Length > 1000 && bytes[0] == 0xFF && bytes[1] == 0xD8, $"live Switch screenshot through the remote ({bytes.Length / 1024} KB JPEG)");
    var act = await http.GetStringAsync($"http://127.0.0.1:8799/api/action?pin={WebServer.Pin}&do=pause");
    var pausedFlag = HuntService.BotDir != null && File.Exists(Path.Combine(HuntService.BotDir, "pause.flag"));
    await http.GetStringAsync($"http://127.0.0.1:8799/api/action?pin={WebServer.Pin}&do=resume");
    Check(pausedFlag && !HuntService.IsPaused, $"remote pause/resume ({act})");
    await Task.Delay(5500);
    Check(File.Exists(Path.Combine(WebServer.OverlayDir, "counter.txt")), "overlay text files written (" + string.Join(", ", Directory.GetFiles(WebServer.OverlayDir).Select(Path.GetFileName)) + ")");
    WebServer.Stop();

    // ---- hunt options -> bot settings (shinyforge.json) -> Python merges them
    var botCopy = Path.Combine(work, "botcopy"); Directory.CreateDirectory(botCopy);
    var h = s.Hunt;
    var keepHunt = System.Text.Json.JsonSerializer.Serialize(h);
    h.StopNatures = new() { "Jolly", "Adamant" }; h.MinIvs = new() { ["Spe"] = 31 }; h.AutoCatch = "non_legendary"; h.RngEnabled = false;
    HuntService.WriteBotOverrides(botCopy);
    var json = File.ReadAllText(Path.Combine(botCopy, "shinyforge.json"));
    Check(json.Contains("\"mode\": null") && json.Contains("Jolly") && json.Contains("\"Spe\": 31") && json.Contains("non_legendary"), "RNG stays OFF unless chosen; options written for the bot");
    h.RngEnabled = true;
    HuntService.WriteBotOverrides(botCopy);
    Check(File.ReadAllText(Path.Combine(botCopy, "shinyforge.json")).Contains("\"mode\": \"rng\""), "RNG mode only when the user turned it on");
    var pyRules = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("python", "-c \"import sys; sys.path.insert(0, r'" +
        Path.Combine(devFiles, @"Switch 1 Pokemon Bot") + "'); " +
        "from types import SimpleNamespace as N; from shinybot.extras import check_rules; " +
        "p=N(species_name='Deoxys', nature='Jolly', iv_total=100, ivs={'Spe': 31}); q=N(species_name='Deoxys', nature='Bold', iv_total=50, ivs={'Spe': 3}); " +
        "r={'natures':['Jolly'],'min_ivs':{'Spe':31}}; print(check_rules(p,r)); print(check_rules(q,r)); print(check_rules(p, dict(r, require_all=True, min_iv_total=150)))\"")
        { UseShellExecute = false, RedirectStandardOutput = true })!;
    var rulesOut = pyRules.StandardOutput.ReadToEnd().Trim().Split('\n').Select(x => x.Trim()).ToArray();
    Check(rulesOut.Length == 3 && rulesOut[0].StartsWith("matches") && rulesOut[1] == "None" && rulesOut[2] == "None", "stop rules: match / no match / all-required (" + string.Join(" | ", rulesOut) + ")");
    s.Hunt = System.Text.Json.JsonSerializer.Deserialize<HuntOptions>(keepHunt)!;

    // ---- shiny clip buffer
    InitUi();
    var win = new Form { Text = "ShinyForgeClipTest", Size = new Size(320, 240), StartPosition = FormStartPosition.Manual, Location = new Point(60, 60), BackColor = Color.SeaGreen };
    win.Show(); Application.DoEvents();
    var clipOut = Path.Combine(work, "clips"); if (Directory.Exists(clipOut)) Directory.Delete(clipOut, true);
    var clips = new ShinyClipService();
    s.ShinyClipSeconds = 30;
    clips.Start(RecordingService.WindowPrefix + "ShinyForgeClipTest", RecordingService.NoAudio, "selftest", clipOut);
    for (int i = 0; i < 250; i++) { Application.DoEvents(); Thread.Sleep(100); }
    var saveTask = clips.SaveClipAsync("Deoxys");
    while (!saveTask.IsCompleted) { Application.DoEvents(); Thread.Sleep(100); }
    var clip = saveTask.Result;
    clips.Stop(); win.Close();
    Check(clip != null && new FileInfo(clip).Length > 10_000, $"shiny clip saved from the rolling buffer: {(clip == null ? "none" : Path.GetFileName(clip) + $" ({new FileInfo(clip).Length / 1024} KB)")}");
    if (clip != null)
    {
        var probe = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Path.GetDirectoryName(RecordingService.FindFfmpeg()!)!, "ffprobe.exe"),
            $"-v error -show_entries format=duration -of csv=p=0 \"{clip}\"") { UseShellExecute = false, RedirectStandardOutput = true });
        var dur = probe?.StandardOutput.ReadToEnd().Trim();
        Console.WriteLine($"   clip duration: {dur} s");
        Check(double.TryParse(dur, System.Globalization.CultureInfo.InvariantCulture, out var d) && d > 15, "clip is a playable video of the last seconds");
    }

    // ---- keep awake
    PowerGuard.BusyReason = () => "a test";
    PowerGuard.Start();
    Thread.Sleep(6500);
    Check(PowerGuard.HeldFor == "a test", "keep-awake engaged while busy");

    (s.DiscordWebhookUrl, s.NtfyTopic, s.NtfyServer, s.OverlayEnabled, s.RemoteEnabled, s.WebPort, s.AutoBackups) = keep;
}

if (tests.Contains("installall"))
{
    // "Install all missing" in Tools & Updates installs every tool the window shows as "Not installed" - also pokeldn before
    // the wireless-trades setup - while the startup banner still only offers what ShinyForge needs now.
    var s = AppSettings.Current;
    var setup = s.PokeldnSetupDone;
    s.PokeldnSetupDone = false; // in memory only
    var shown = DependencyService.MissingTools(true, everything: true).Select(d => d.Name).ToList();
    var needed = DependencyService.MissingTools(true, everything: false).Select(d => d.Name).ToList();
    Console.WriteLine($"   not installed (window): {string.Join(", ", shown)}   needed now: {string.Join(", ", needed)}");
    var rows = DependencyService.All.Where(d => d.ForSwitch && d.State == DepState.Missing).Select(d => d.Name).ToList();
    Check(shown.SequenceEqual(rows), "Install all covers every \"Not installed\" row");
    Check(!needed.Contains("pokeldn"), "startup banner doesn't push pokeldn before its setup");
    if (shown.Contains("pokeldn"))
    {
        var msg = await DependencyService.InstallAllMissing(true, everything: true, p => Console.WriteLine("   " + p));
        Console.WriteLine("   " + msg.Replace(Environment.NewLine, Environment.NewLine + "   "));
        var pk = DependencyService.All.First(d => d.Name == "pokeldn");
        DependencyService.Refresh(pk);
        Check(pk.State != DepState.Missing, $"pokeldn installed ({pk.Path})");
    }
    s.PokeldnSetupDone = setup;
}

if (tests.Contains("sbbbackup"))
{
    // Read-only: which sys-botbase backup "Restore previous" uses, and which backups are sys-botbase-cpp itself (a reinstall
    // used to back up cpp, and Restore then put cpp back instead of the original).
    var root = Path.Combine(AppPaths.DataDir, "Backups");
    foreach (var d in Directory.Exists(root) ? Directory.GetDirectories(root) : Array.Empty<string>())
    {
        var nsp = Path.Combine(d, "exefs.nsp");
        if (File.Exists(nsp)) Console.WriteLine($"   {Path.GetFileName(d),-55} cpp build: {SysBotBaseInstaller.IsCppBuild(nsp)}  ({new FileInfo(nsp).Length:N0} bytes)");
    }
    var latest = SysBotBaseInstaller.LatestBackup();
    Console.WriteLine("   Restore would use: " + (latest ?? "(none)"));
    Check(latest != null && !SysBotBaseInstaller.IsCppBuild(Path.Combine(latest, "exefs.nsp")), "Restore uses a backup that isn't sys-botbase-cpp");
}

if (tests.Contains("audit"))
{
    // Every installed tool on THIS computer was really compared with its newest version (or says how it's updated) -
    // nothing passes silently. Run it outside Claude's redirected AppData (explorer.exe <cmd>) to audit the user's real setup.
    var found = await DependencyService.CheckUpdates();
    await DependencyService.ReadVersions();
    foreach (var d in DependencyService.All)
    {
        var r = DependencyService.CheckedFor(d);
        Console.WriteLine($"   {d.Name,-20} {(d.Path == null ? "not installed" : d.Version ?? "?"),-18} latest={r?.Latest ?? "-",-14} {d.State,-16} " +
                          (r?.Problem != null ? "PROBLEM: " + r.Problem : r?.Info ?? ""));
        if (d.Path != null)
            Check(r != null && r.Problem == null && (r.Latest != null || r.Info != null), $"{d.Name}: compared with its newest version (or how it updates is shown)");
    }
    foreach (var u in found) Console.WriteLine($"   UPDATE {u.Item}: {u.Message}{(u.Apply == null ? "   [needs the user]" : "")}");
    Console.WriteLine("   summary: " + DependencyService.CheckSummary(found.Count));
}

if (tests.Contains("supportfiles"))
{
    // The parts the tools need besides their program (packages, runtimes, drivers, missing files). On this computer: what's
    // missing (run via explorer.exe to see the user's real settings), then the repair rules on stand-in folders.
    var found = await SupportFiles.Find();
    foreach (var p in found) Console.WriteLine($"   MISSING {p.Item}: {p.Message} (quiet repair: {p.Quiet && p.Fix != null})");
    Console.WriteLine($"   {found.Count} missing part(s) on this computer");
    Check(SupportFiles.VcRuntimeInstalled(), "the Visual C++ runtime is seen as installed here");
    Check(TextRecognition.Languages().Count > 0, "Windows text recognition has a language here");

    var bundled = Path.Combine(work, "sf-bundled-bot");
    var userBot = Path.Combine(work, "sf-user-bot");
    if (Directory.Exists(bundled)) Directory.Delete(bundled, true);
    if (Directory.Exists(userBot)) Directory.Delete(userBot, true);
    foreach (var rel in new[] { "config.yaml", "requirements.txt", @"shinybot\__init__.py", @"shinybot\hunt.py", @"shinybot\__pycache__\hunt.cpython-313.pyc", @"assets\a.png" })
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(bundled, rel))!);
        File.WriteAllText(Path.Combine(bundled, rel), "bundled " + rel);
    }
    Directory.CreateDirectory(Path.Combine(userBot, "shinybot"));
    File.WriteAllText(Path.Combine(userBot, "config.yaml"), "host: the user's own");
    File.WriteAllText(Path.Combine(userBot, "shinybot", "__init__.py"), "user");
    var miss = SupportFiles.MissingBotFiles(bundled, userBot).OrderBy(x => x).ToList();
    Check(miss.SequenceEqual(new[] { @"assets\a.png", "requirements.txt", @"shinybot\hunt.py" }), "missing hunter files found, caches skipped: " + string.Join(", ", miss));
    Check(SupportFiles.CopyMissingBotFiles(bundled, userBot) == 3 && SupportFiles.MissingBotFiles(bundled, userBot).Count == 0, "the 3 missing files were copied in");
    Check(File.ReadAllText(Path.Combine(userBot, "config.yaml")) == "host: the user's own", "the user's config.yaml was kept (never overwritten)");
    Check(SupportFiles.MissingBotFiles(bundled, bundled).Count == 0, "the bundled hunter itself is never compared with itself");

    // the banner tells missing parts apart from updates
    var prop = typeof(DependencyService).GetProperty(nameof(DependencyService.Updates))!;
    var keep = DependencyService.Updates;
    prop.GetSetMethod(true)!.Invoke(null, new object[] { new List<DependencyService.UpdateInfo>
    {
        new("pokeldn", "Installed v1, latest is v2.", null),
        new("Visual C++ runtime", "Pokémon Automation needs it.", null),
    } });
    try
    {
        var text = UpdateWatcher.BannerText() ?? "";
        Console.WriteLine("   banner: " + text);
        Check(text.Contains("1 update(s) available (pokeldn)") && text.Contains("1 missing part(s) the tools need (Visual C++ runtime)"), "the banner lists updates and missing parts separately");
        var rows = await DependencyService.CheckSupportFiles(announce: false);
        Check(DependencyService.Updates.Any(u => u.Item == "pokeldn") && DependencyService.Updates.Count(u => SupportFiles.IsSupportItem(u.Item)) == rows.Count,
            "a support-files re-check replaces only the missing-part rows (the pokeldn update stays)");
    }
    finally { prop.GetSetMethod(true)!.Invoke(null, new object[] { keep }); }
}

if (tests.Contains("boxnames"))
{
    // HOME sorter: "Name boxes by contents" and "Reset box names" - the names they give (no board needed)
    static ShinyForge.Services.HomeSorter.HomeMon M(string s, int dex, bool shiny = false, bool unread = false) => new() { Species = s, Dex = dex, Shiny = shiny, Unread = unread };
    string N(int box, params ShinyForge.Services.HomeSorter.HomeMon?[] mons) => ShinyForge.Services.HomeSorter.HomeSorterRunner.ContentName(box, mons.Concat(Enumerable.Repeat<ShinyForge.Services.HomeSorter.HomeMon?>(null, 30 - mons.Length)));
    var cases = new (string Got, string Want, string What)[]
    {
        (N(9), "HOME 10", "an empty box 10"),
        (N(0, M("Pikachu", 25), M("Pikachu", 25)), "Pikachu", "one species"),
        (N(0, M("Pikachu", 25, true), M("Pikachu", 25, true)), "Shiny Pikachu", "one species, all shiny"),
        (N(0, M("Pikachu", 25, true), M("Pikachu", 25)), "Pikachu", "one species, not all shiny"),
        (N(0, M("Bulbasaur", 1), M("Mew", 151), M("Pikachu", 25)), "1-151", "several species: the dex range"),
        (N(0, M("Bulbasaur", 1, true), M("Charmander", 4, true)), "Shiny 1-4", "several shiny species"),
        (N(0, M("Crabominable", 740, true)), "Crabominable", "Shiny + a long name doesn't fit 16: the name alone"),
        (N(0, M("Flabébé", 669)), "Flabebe", "accents are left out (the Switch keyboard can't type them)"),
        (N(0, M("Nidoran♀", 29)), "Nidoran F", "♀ becomes F"),
        (N(0, M("(unread)", 0, unread: true)), "", "a box whose Pokémon couldn't be read keeps its name"),
        (ShinyForge.Services.HomeSorter.HomeSorterRunner.EmptyName(199), "HOME 200", "reset name of box 200"),
    };
    foreach (var (got, want, what) in cases) Check(got == want, $"box name, {what}: \"{got}\"" + (got == want ? "" : $" (wanted \"{want}\")"));
}

if (tests.Contains("updateall"))
{
    // "Install all updates" (offline, with stand-in updates - nothing is downloaded): every installable update runs in turn,
    // one that fails doesn't stop the others, ones that need the user are listed, done ones leave the list.
    var ran = new List<string>();
    var fakes = new List<DependencyService.UpdateInfo>
    {
        new("Tool A", "Installed 1.0, latest is 2.0.", async p => { p("A step"); await Task.Delay(10); ran.Add("A"); return "Tool A updated to 2.0."; }),
        new("Tool B", "Installed 1.0, latest is 3.0.", _ => throw new IOException("download failed")),
        new("Tool C", "Installed 4.0, latest is 5.0.", async _ => { await Task.Delay(10); ran.Add("C"); return "Tool C updated to 5.0."; }),
        new("Tool D", "Built from source: rebuild it yourself.", null),
    };
    var prop = typeof(DependencyService).GetProperty(nameof(DependencyService.Updates))!;
    var keep = DependencyService.Updates;
    prop.GetSetMethod(true)!.Invoke(null, new object[] { fakes });
    try
    {
        Check(DependencyService.InstallableUpdates.Select(u => u.Item).SequenceEqual(new[] { "Tool A", "Tool B", "Tool C" }), "installable updates: A, B, C (D needs the user)");
        var steps = new List<string>();
        var summary = await DependencyService.InstallAllUpdates(steps.Add);
        Console.WriteLine("   progress: " + string.Join(" | ", steps));
        Console.WriteLine("   " + summary.Replace(Environment.NewLine + Environment.NewLine, "\n   "));
        Check(ran.SequenceEqual(new[] { "A", "C" }), "A and C ran, in order - B's failure didn't stop C");
        Check(summary.Contains("✓ Tool A updated") && summary.Contains("✗ Tool B: download failed") && summary.Contains("✓ Tool C updated") && summary.Contains("• Tool D needs you"),
            "the summary says what happened to each update");
        Check(steps.Contains("(1/3) Updating Tool A...") && steps.Contains("(1/3) A step") && steps.Contains("(3/3) Updating Tool C..."), "progress shows which update of how many");
        Check(DependencyService.Updates.Select(u => u.Item).OrderBy(x => x).SequenceEqual(new[] { "Tool B", "Tool D" }), "done updates leave the list; the failed and the manual one stay");
    }
    finally { prop.GetSetMethod(true)!.Invoke(null, new object[] { keep }); }
}

if (tests.Contains("recheck"))
{
    // A release made while ShinyForge stays open (pokeldn shipped 3 versions overnight; the window opened the evening
    // before kept saying "up to date"). Drives UpdateWatcher with a fake pokeldn copy whose version marker is moved
    // (in the work folder only - the real pokeldn and settings aren't touched or saved).
    var s = AppSettings.Current;
    var keep = (s.PokeldnPath, s.PokeldnSetupDone, s.CheckUpdatesOnStart, s.SkippedAppVersion);
    // SelfTest calls itself 1.0.0: the start-up check would offer the newest ShinyForge in a window - skip that version
    s.SkippedAppVersion = (await AppUpdateService.CheckAsync())?.Tag ?? "";
    var latest = await PokeldnService.LatestTagAsync();
    var fakeExe = Path.Combine(work, "pokeldn-open-overnight", "pokeldn.exe");
    Directory.CreateDirectory(Path.GetDirectoryName(fakeExe)!);
    File.WriteAllText(fakeExe, "test");
    var marker = Path.Combine(Path.GetDirectoryName(fakeExe)!, "shinyforge-version.txt");
    void Age(TimeSpan by) => typeof(DependencyService).GetProperty(nameof(DependencyService.LastChecked))!.GetSetMethod(true)!
        .Invoke(null, new object[] { DateTime.Now - by });
    try
    {
        // like the real PC: pokeldn installed with "Install all missing", the wireless-trades setup never done
        s.PokeldnPath = fakeExe; s.PokeldnSetupDone = false; s.CheckUpdatesOnStart = true;
        File.WriteAllText(marker, latest); // evening: the newest pokeldn is installed
        var startText = await UpdateWatcher.CheckAtStart();
        Check(DependencyService.UpdateFor(DependencyService.All.First(d => d.Name == "pokeldn")) == null,
            $"start-up: pokeldn {latest} is current - no update (banner: '{startText}')");
        var announced = new List<string>();
        Action<string> heard = t => { lock (announced) announced.Add(t); };
        UpdateWatcher.Announced += heard;
        try
        {
            // overnight: pokeldn publishes a newer version (= the installed one is now older than GitHub's)
            File.WriteAllText(marker, "v0.1.0");
            Check(!await UpdateWatcher.Recheck() && announced.Count == 0, "a check less than an hour old isn't repeated (no GitHub call every 5 minutes)");
            Age(TimeSpan.FromMinutes(61));
            Check(await UpdateWatcher.Recheck() && announced.Count == 1 && announced[0].Contains("pokeldn"),
                $"an hour later the re-check finds the new pokeldn and announces it ({(announced.Count > 0 ? announced[0] : "nothing")})");
            var pk = DependencyService.All.First(d => d.Name == "pokeldn");
            Check(pk.State == DepState.UpdateAvailable && DependencyService.UpdateFor(pk)?.Message.Contains(latest) == true,
                $"pokeldn's row: 'Update available' ({DependencyService.UpdateFor(pk)?.Message})");
            Age(TimeSpan.FromMinutes(61));
            await UpdateWatcher.Recheck();
            Check(announced.Count == 1, "the same update isn't announced again every hour after the banner was closed");
            // two checks at once (hourly + the button) give one consistent answer
            var both = await Task.WhenAll(DependencyService.CheckUpdates(), DependencyService.CheckUpdates());
            Check(both[0].Any(u => u.Item == "pokeldn") && both[1].Any(u => u.Item == "pokeldn") && DependencyService.UpdateFor(pk) != null,
                "two checks at the same time: both find pokeldn, the row keeps it");
        }
        finally { UpdateWatcher.Announced -= heard; }
    }
    finally
    {
        (s.PokeldnPath, s.PokeldnSetupDone, s.CheckUpdatesOnStart, s.SkippedAppVersion) = keep;
        foreach (var d in DependencyService.All) d.Version = null;
        await DependencyService.CheckUpdates();
    }

    // The newest release of every GitHub tool, read without GitHub's API (60 questions an hour - running out made every
    // check fail quietly and "No updates found" appear)
    foreach (var repo in new[] { PokeldnService.Repo, PokeldnService.EsptoolRepo, DependencyService.SysBotRepo, "kwsch/PKHeX",
                                 "PokemonAutomation/ComputerControl", SysBotBaseInstaller.Repo, AppInfo.Repo })
    {
        string? tag = null;
        try { tag = await WebClients.LatestGitHubTag(repo); } catch (Exception e) { Console.WriteLine("   " + e.Message); }
        Check(DependencyService.ParseVersion(tag) != null, $"{repo}: newest release {tag}");
    }
    // ShinyForge itself (SelfTest says it's 1.0.0, so the newest release is "newer"): offered even when the API is out of
    // questions, with a download link that really exists
    var app = await AppUpdateService.CheckAsync();
    Check(app is { IsNewer: true, ZipUrl: not null }, $"ShinyForge {app?.Tag} offered with its download ({app?.ZipUrl})");
    if (app?.ZipUrl != null)
    {
        using var http = new HttpClient();
        using var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, app.ZipUrl));
        Check(head.IsSuccessStatusCode, $"the ShinyForge download link works ({(int)head.StatusCode})");
    }
    // offline: the window says which tools couldn't be checked instead of "No updates found"
    Check(DependencyService.CheckFailures.Count == 0, "the last check reached every tool: " + string.Join(", ", DependencyService.CheckFailures));
    var failProp = typeof(DependencyService).GetProperty(nameof(DependencyService.CheckFailures))!;
    failProp.GetSetMethod(true)!.Invoke(null, new object[] { new List<string> { "pokeldn", "esptool" } });
    var said = DependencyService.CheckSummary(0);
    Console.WriteLine("   offline: " + said);
    Check(said.Contains("couldn't check pokeldn, esptool"), "a check that couldn't reach GitHub says so (not just 'No updates found')");
    failProp.GetSetMethod(true)!.Invoke(null, new object[] { new List<string>() });
}

if (tests.Contains("closeparts"))
{
    // 1) what's running is only LISTED here (never stopped: the user's own hunt may be running)
    var parts = RunningParts.Find();
    Console.WriteLine("   running now: " + (parts.Count == 0 ? "nothing" : string.Join(" | ", parts.Select(p => p.Name))));
    Check(HuntService.IsPythonHuntRunning() == parts.Any(p => p.Name.Contains("Python")), "a running Python hunter is listed");
    var owner = new object();
    var stopped = false;
    RunningParts.Register(owner, () => stopped ? null : "Fake part", () => stopped = true);
    var fake = RunningParts.Find().Where(p => p.Name == "Fake part").ToList();
    Check(fake.Count == 1, "a registered part is listed while it runs");
    var q = RunningParts.Question(fake);
    Console.WriteLine("   question:\n" + string.Join("\n", q.Split('\n').Select(l => "      " + l)));
    Check(q.Contains("Part of ShinyForge is still running") && q.Contains("Is that OK?"), "the question says part of ShinyForge is running and asks");
    RunningParts.StopAll(fake);
    Check(stopped && !RunningParts.Find().Any(p => p.Name == "Fake part"), "stopping it stops it (and it's no longer listed)");
    RunningParts.Unregister(owner);

    // 2) titles for each kind of recording: never the Pokemon's name, never over YouTube's 100 characters
    var game = GameCatalog.All.First(g => g.Id == "sw_frlg_fr");
    Check(YouTubeTitles.GameName(game) == "Pokémon FireRed", "game name: " + YouTubeTitles.GameName(game));
    var now = DateTime.Now;
    var cases = new (string Name, YouTubeTitles.Facts F)[]
    {
        ("one legendary shiny", new("Pokémon FireRed", TimeSpan.FromMinutes(102), 1284, new() { (now, "Deoxys", true) }, true)),
        ("two shinies", new("Pokémon FireRed", TimeSpan.FromHours(3), 2210, new() { (now, "Pidgey", true), (now, "Rattata", true) }, true)),
        ("stop target", new("Pokémon FireRed", TimeSpan.FromMinutes(40), 300, new() { (now, "Mewtwo", false) }, true)),
        ("no shiny yet", new("Pokémon FireRed", TimeSpan.FromHours(2), 950, new(), true)),
        ("just gameplay", new("Pokémon Legends: Arceus", TimeSpan.FromMinutes(25), 0, new(), false)),
    };
    foreach (var (name, f) in cases)
    {
        var t = YouTubeTitles.Suggest(f, new Random(1));
        Console.WriteLine($"   {name}: " + string.Join("  /  ", t));
        Check(t.Count >= 3 && t.All(x => x.Length <= YouTubeTitles.MaxLength), $"{name}: {t.Count} titles, all within 100 characters");
        Check(!t.Any(x => f.Finds.Any(m => x.Contains(m.Species, StringComparison.OrdinalIgnoreCase))), $"{name}: no title gives the Pokémon away");
    }

    // 3) a real recording (a small test window, 2 x 3-second segments) stops and leaves its title file next to the videos
    var dir = Path.Combine(work, "yttitle");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "Recording_0004.mp4"), "an older recording");
    var t0 = new Thread(() =>
    {
        InitUi();
        using var win = new Form { Text = "SF title test window", StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), Size = new Size(320, 240), BackColor = Color.SeaGreen, TopMost = true };
        win.Shown += async (_, _) =>
        {
            var rec = new RecordingService { Name = game.Title };
            string? written = null;
            rec.Finished += (s, end) => written = YouTubeTitles.Write(game, s, end);
            rec.Start(RecordingService.WindowPrefix + "SF title test window", RecordingService.NoAudio, dir, 1, 3);
            await Task.Delay(2500);
            rec.AddMoment("Deoxys", true);
            await Task.Delay(4500);
            Check(RecordingService.Running().Contains(rec), "the recording is listed as running");
            Check(RunningParts.Find().Any(p => p.Name == "A gameplay recording (FireRed (Switch))"), "it's in the close question as \"A gameplay recording (FireRed (Switch))\"");
            rec.Stop();
            Check(!RecordingService.Running().Contains(rec), "stopped: no longer running");
            Check(written != null && File.Exists(written), "title file written: " + Path.GetFileName(written ?? "(none)"));
            if (written != null)
            {
                var text = File.ReadAllText(written);
                Console.WriteLine(string.Join("\n", text.Split('\n').Select(l => "      | " + l.TrimEnd('\r'))));
                Check(Path.GetFileName(written).StartsWith("Recording_0005") && text.Contains("TITLE:"), "named after this recording's first video (Recording_0005), not the older one");
                var title = text.Split('\n')[4].Trim();
                Check(!title.Contains("Deoxys"), "the title doesn't name the shiny");
                Check(text.Contains("Shiny Deoxys at") && text.Contains("Recording_0005.mp4 at 0:02"), "the facts say what was found and where in the videos");
            }
            var count = Directory.GetFiles(dir, "*YouTube title.txt").Length;
            rec.Stop();
            Check(Directory.GetFiles(dir, "*YouTube title.txt").Length == count, "a second Stop writes no second file");
            win.Close();
        };
        Application.Run(win);
    });
    t0.SetApartmentState(ApartmentState.STA);
    t0.Start();
    t0.Join();
}

if (tests.Contains("framesdl"))
{
    // console frames from the GitHub release into an empty folder; a second run downloads nothing; existing files are kept
    var dir = Path.Combine(work, "framesdl");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    var said = await FramesDownloadService.EnsureAsync(s => Console.WriteLine("   " + s), dir);
    Check(said != null, "download reported: " + said);
    var desk = ConsoleFrames.DefaultFolder;
    foreach (var f in ConsoleFrames.All.Select(f => f.File).Append("screen_positions.json"))
    {
        var got = Path.Combine(dir, f);
        var orig = Path.Combine(desk, f);
        Check(File.Exists(got) && (!File.Exists(orig) || new FileInfo(got).Length == new FileInfo(orig).Length), $"{f} downloaded ({(File.Exists(got) ? new FileInfo(got).Length : 0)} bytes)");
    }
    Check(await FramesDownloadService.EnsureAsync(_ => { }, dir) == null, "second run: nothing to download");
    File.Delete(Path.Combine(dir, "gameboy_frame.png"));
    File.WriteAllText(Path.Combine(dir, "3DS_frame.png"), "mine");
    await FramesDownloadService.EnsureAsync(_ => { }, dir);
    Check(File.Exists(Path.Combine(dir, "gameboy_frame.png")), "a missing picture is downloaded again");
    Check(File.ReadAllText(Path.Combine(dir, "3DS_frame.png")) == "mine", "a picture the user already has is never replaced");
}

if (tests.Contains("sheetreset"))
{
    // on a COPY of a real tracker: mark a few Pokemon, then "start over" clears them; a second reset finds nothing
    var src = Environment.GetEnvironmentVariable("SHEET") ?? Path.Combine(devFiles,
        "Bot Spreadsheets", "Gen 1", "(1) Red", "Red Pokedex Tracker.xlsm");
    var copy = Path.Combine(work, "reset_" + Path.GetFileName(src));
    File.Copy(src, copy, true);
    var owned = new Collection();
    foreach (var n in new[] { "Bulbasaur", "Charmander", "Squirtle", "Pikachu" })
        owned.BySpecies[Collection.Normalize(n)] = new Collection.Entry { Name = n, Owned = true, OwnOT = true, Shiny = true };
    var t = new Thread(() =>
    {
        try
        {
            var up = SpreadsheetService.Update(copy, owned, _ => { });
            Console.WriteLine($"   marked: {up.MarkedInBox} in box, {up.MarkedOT} OT, {up.MarkedShiny} shiny");
            var cleared = SpreadsheetService.Reset(copy, s => Console.WriteLine("   " + s));
            Check(cleared >= up.MarkedInBox + up.MarkedOT + up.MarkedShiny && cleared > 0, $"reset cleared {cleared} mark(s)");
            Check(SpreadsheetService.Reset(copy, _ => { }) == 0, "after the reset no Y marks are left");
            var again = SpreadsheetService.Update(copy, owned, _ => { });
            Check(again.MarkedInBox == up.MarkedInBox, "the cleared cells are N again (a sync marks them again)");
        }
        catch (Exception e) { Check(false, "sheet reset: " + e.Message); }
    });
    t.SetApartmentState(ApartmentState.STA);
    t.Start();
    t.Join();
    File.Delete(copy);
}

if (tests.Contains("slverify"))
{
    // read-only: does every console scene in the running Streamlabs fit its frame?
    Check(StreamlabsService.IsOpen, "Streamlabs Desktop is open");
    if (StreamlabsService.IsOpen)
    {
        using var sl = StreamlabsService.Connect();
        foreach (var r in sl.VerifyConsoleScenes())
        {
            Console.WriteLine("   " + r.Message);
            Check(r.Fits != false, "fits: " + r.Scene);
        }
    }
}

// HOME sorter: screen reading on real HOME screenshots (Pokémon Automation's error reports in its folder), planner on made-up boxes
if (tests.Contains("homevision"))
{
    // screens around the boxes (HS_SCREENS = "file|expected;..." : menu = HOME's Main Menu, other = anything else)
    foreach (var part in (Environment.GetEnvironmentVariable("HS_SCREENS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
        var bits = part.Split('|');
        var img = Images.Decode(File.ReadAllBytes(bits[0]))!;
        var menu = ShinyForge.Services.HomeSorter.HomeVision.IsHomeMainMenu(img);
        Check(menu == (bits[1] == "menu"), $"{Path.GetFileName(bits[0])}: HOME Main Menu = {menu}, box view = {ShinyForge.Services.HomeSorter.HomeVision.IsBoxView(img)}");
        // optional 3rd / 4th part: "monmenu" / "name" = a Pokémon's menu is open / the cursor is on the box name
        var monMenu = ShinyForge.Services.HomeSorter.HomeVision.IsMonMenu(img);
        var onName = ShinyForge.Services.HomeSorter.HomeVision.CursorOnBoxName(img);
        Check(monMenu == bits.Contains("monmenu") && onName == bits.Contains("name"),
            $"{Path.GetFileName(bits[0])}: Pokémon menu = {monMenu}, cursor on box name = {onName}, box name = '{ShinyForge.Services.HomeSorter.HomeVision.ReadBoxName(img)}'");
    }
    var pa = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64");
    ShinyForge.Services.HomeSorter.HomeVision.References.Folder = Path.Combine(pa, "Resources");
    Check(ShinyForge.Services.HomeSorter.HomeVision.References.Available, "Pokémon Automation's ball pictures load");
    var liveShots = Path.Combine(ShinyForge.Services.HomeSorter.HomeSorterRunner.OutputDir, "shots");
    foreach (var shot in Directory.GetFiles(Path.Combine(pa, "ErrorReportsSent"), "Screenshot.png", SearchOption.AllDirectories).Order()
                 .Concat(Directory.Exists(liveShots) ? Directory.GetFiles(liveShots, "*.jpg").Order() : Array.Empty<string>()))
    {
        var img = Images.Decode(File.ReadAllBytes(shot))!;
        var name = shot.EndsWith(".jpg") ? Path.GetFileNameWithoutExtension(shot) : Path.GetFileName(Path.GetDirectoryName(shot));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var mon = ShinyForge.Services.HomeSorter.HomeVision.ReadSummary(img, "en", "en");
        var counter = ShinyForge.Services.HomeSorter.HomeVision.ReadBoxCounter(img);
        var cursor = ShinyForge.Services.HomeSorter.HomeVision.FindCursor(img);
        var occ = ShinyForge.Services.HomeSorter.HomeVision.OccupiedSlots(img);
        Console.WriteLine($"{name} ({sw.ElapsedMilliseconds} ms): go={mon?.FromGo} summary={mon?.ToString() ?? "-"} | ball={mon?.Ball} origin={mon?.OriginMark} lang={mon?.Language} nature={mon?.Nature} ability={mon?.Ability}");
        Console.WriteLine($"   box counter={counter} cursor={cursor} bar='{ShinyForge.Services.HomeSorter.HomeVision.BarSpecies(img)}' barMarks={string.Join(",", ShinyForge.Services.HomeSorter.HomeVision.BarMarks(img))} occupied={occ.Count(o => o)}");
    }
}

// HOME sorter on the real console: HS_STEP=check (no buttons) | dry (read box HS_BOX, Box Sorter dry run) |
// swap (swap HS_BOX slot 1 <-> slot 2, then back). Needs Pokémon Automation closed (it holds the board's COM port).
if (tests.Contains("homelive"))
{
    var pa = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64");
    ShinyForge.Services.HomeSorter.HomeVision.References.Folder = Path.Combine(pa, "Resources");
    AppSettings.Current.PokemonAutomationPath = Path.Combine(pa, "SerialPrograms-Windows.cmd");
    var step = Environment.GetEnvironmentVariable("HS_STEP") ?? "check";
    // never the real HOME Sorter folder: a test dry run once replaced a real run's saved progress
    ShinyForge.Services.HomeSorter.HomeSorterRunner.OutputDirOverride = Path.Combine(work, "HOME Sorter (test)");
    var box = int.Parse(Environment.GetEnvironmentVariable("HS_BOX") ?? "1");
    var o = new ShinyForge.Services.HomeSorter.HomeSorterOptions
    {
        Mode = ShinyForge.Services.HomeSorter.SortMode.BoxSorter, SortStartBox = box, BoxCount = 1, DryRun = true,
        ComPort = Environment.GetEnvironmentVariable("HS_PORT") ?? "COM7", VideoDelayMs = 400, GameDelayMs = 600, OutputFile = "selftest_box",
    };
    Console.WriteLine("ffmpeg: " + RecordingService.FindFfmpeg() + " | cards: " + string.Join(", ", Equipment.VideoSources()));
    if (step == "ocr")
    {
        var img = Images.Decode(File.ReadAllBytes(Path.Combine(work, "home_live.jpg")))!;
        foreach (var b in new[] { new ShinyForge.Services.HomeSorter.HomeVision.Box(0.085, 0.715, 0.065, 0.05), new ShinyForge.Services.HomeSorter.HomeVision.Box(0.09, 0.715, 0.06, 0.045) })
            Console.WriteLine(string.Join(" | ", TextRecognition.ReadAll(ShinyForge.Services.HomeSorter.HomeVision.Crop(img, b), "en").Select(t => "'" + t + "'")));
        Console.WriteLine("counter: " + ShinyForge.Services.HomeSorter.HomeVision.ReadBoxCounter(img));
        Console.WriteLine("glyphs: " + string.Join(" ", ShinyForge.Services.HomeSorter.HomeVision.DebugGlyphs(img)));
    }
    if (step == "canon")
    {
        foreach (var (t, k) in new[] { ("H a Sty", 0), ("t Swim", 1), ("static", 1), ("• Fire Punch", 2), ("3ust", 2), ("Quirky", 0), ("Rock Head", 1), ("Trick-or-Treat", 2), ("Mud-Slap", 2) })
            Console.WriteLine($"canon '{t}' -> '{ShinyForge.Services.HomeSorter.HomeVision.GameText.Canon(t, (ShinyForge.Services.HomeSorter.HomeVision.GameText.Kind)k, "en")}'");
    }
    if (step == "statseed")
    {
        // HS_SEED = "image|13,7,6,5,6,6;image|..."
        foreach (var part in Environment.GetEnvironmentVariable("HS_SEED")!.Split(';'))
        {
            var bits = part.Split('|');
            ShinyForge.Services.HomeSorter.HomeVision.LearnStats(Images.Decode(File.ReadAllBytes(bits[0]))!, bits[1].Split(',').Select(int.Parse).ToArray());
        }
        File.WriteAllText(Path.Combine(work, "stat_seed.json"), ShinyForge.Services.HomeSorter.HomeVision.StatDigits.Dump());
        // levels: HS_LEVELS = "image|22;image|5"
        foreach (var part in (Environment.GetEnvironmentVariable("HS_LEVELS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split('|');
            var crop = ShinyForge.Services.HomeSorter.HomeVision.Crop(Images.Decode(File.ReadAllBytes(bits[0]))!, new(0.506141, 0.090805, 0.100194, 0.057471));
            var g = ShinyForge.Services.HomeSorter.HomeVision.LevelGlyphs(crop);
            Console.WriteLine($"level {bits[1]}: {g.Count} digit glyph(s); all: " + string.Join(" ", ShinyForge.Services.HomeSorter.HomeVision.DigitBook.Cols(crop).Select(x => $"[{x.X0}-{x.X1} y{x.Y0}-{x.Y1}]")) + $" crop {crop.Width}x{crop.Height}");
            ShinyForge.Services.HomeSorter.HomeVision.LevelDigitShapes.Learn(crop, bits[1], g);
        }
        File.WriteAllText(Path.Combine(work, "level_seed.json"), ShinyForge.Services.HomeSorter.HomeVision.LevelDigitShapes.Dump());
        Console.WriteLine("seed written");
    }
    if (step == "dexocr")
    {
        var img = Images.Decode(File.ReadAllBytes(Environment.GetEnvironmentVariable("HS_IMG")!))!;
        Console.WriteLine("dex readings: " + string.Join(" | ", TextRecognition.ReadAll(ShinyForge.Services.HomeSorter.HomeVision.Crop(img, new ShinyForge.Services.HomeSorter.HomeVision.Box(0.42, 0.24, 0.08, 0.05)), "en").Select(t => "'" + t + "'")));
        Console.WriteLine("ReadDex = " + ShinyForge.Services.HomeSorter.HomeVision.ReadDex(img) + " cursor = " + ShinyForge.Services.HomeSorter.HomeVision.FindCursor(img) + " counter = " + ShinyForge.Services.HomeSorter.HomeVision.ReadBoxCounter(img));
        var mon = ShinyForge.Services.HomeSorter.HomeVision.ReadSummary(img, "en", "en");
        Console.WriteLine("summary = " + mon); Console.WriteLine("details = " + mon?.Details); { var lc = ShinyForge.Services.HomeSorter.HomeVision.Crop(img, new(0.506141, 0.090805, 0.100194, 0.057471)); Console.WriteLine("level by shapes = " + ShinyForge.Services.HomeSorter.HomeVision.LevelDigitShapes.Read(lc, ShinyForge.Services.HomeSorter.HomeVision.LevelGlyphs(lc))); }
    }
    if (step == "icon")
    {
        // HS_IMG = a box-view picture, HS_SLOT = row,col (0-based), HS_DEX, HS_SHINY=1, HS_GENDER
        var img = Images.Decode(File.ReadAllBytes(Environment.GetEnvironmentVariable("HS_IMG")!))!;
        var rc = Environment.GetEnvironmentVariable("HS_SLOT")!.Split(',').Select(int.Parse).ToArray();
        var icon = ShinyForge.Services.HomeSorter.HomeVision.SlotIcon(img, rc[0], rc[1]);
        var rank = ShinyForge.Services.HomeSorter.HomeVision.References.FormRanking(icon, int.Parse(Environment.GetEnvironmentVariable("HS_DEX")!),
            Environment.GetEnvironmentVariable("HS_SHINY") == "1", Environment.GetEnvironmentVariable("HS_GENDER") ?? "");
        Console.WriteLine("ranking: " + string.Join(", ", rank.Take(6).Select(r => $"{r.Slug} {r.Score:F1}")));
        Console.WriteLine("counter: " + ShinyForge.Services.HomeSorter.HomeVision.ReadBoxCounter(img) + " glyphs " + string.Join(" ", ShinyForge.Services.HomeSorter.HomeVision.DebugGlyphs(img)));
    }
    if (step == "awake")
    {
        // which input wakes a dimmed console without doing anything in HOME?
        using var pad = ShinyForge.Services.HomeSorter.PaBotBase2.Connect(o.ComPort, Console.WriteLine);
        var device = ShinyForge.Services.CaptureCard.HomeDevice()!;
        using var cam = ShinyForge.Services.CaptureCard.Open(device);
        double Bright(RgbImage f) { long t = 0; for (var i = 0; i < f.Pixels.Length; i += 3 * 97) t += f.Pixels[i] + f.Pixels[i + 1] + f.Pixels[i + 2]; return t / (3.0 * (f.Pixels.Length / (3 * 97))); }
        string State(RgbImage f) => $"counter={ShinyForge.Services.HomeSorter.HomeVision.ReadBoxCounter(f)} cursor={ShinyForge.Services.HomeSorter.HomeVision.FindCursor(f)} bar='{ShinyForge.Services.HomeSorter.HomeVision.BarSpecies(f)}'";
        var f0 = cam.Grab(400, 15000)!;
        Console.WriteLine($"start: brightness {Bright(f0):F0} {State(f0)}");
        foreach (var (name, act) in new (string, Action)[]
        {
            ("right stick nudge", () => pad.Hold(ShinyForge.Services.HomeSorter.PaBotBase2.Button.None, 60, 0x800 + 0x380, 0x800)),
            ("L3 (left stick click)", () => pad.Hold(ShinyForge.Services.HomeSorter.PaBotBase2.Button.LStick, 60)),
            ("R3 (right stick click)", () => pad.Hold(ShinyForge.Services.HomeSorter.PaBotBase2.Button.RStick, 60)),
        })
        {
            var before = cam.Grab(400)!;
            act();
            Thread.Sleep(1500);
            var after = cam.Grab(400)!;
            File.WriteAllBytes(Path.Combine(work, $"awake-{name.Split(' ')[0]}.jpg"), cam.LastJpeg()!);
            Console.WriteLine($"{name}: brightness {Bright(before):F0} -> {Bright(after):F0} | before {State(before)} | after {State(after)}");
        }
    }
    if (step == "check")
    {
        using (var pad = ShinyForge.Services.HomeSorter.PaBotBase2.Connect(o.ComPort, Console.WriteLine))
        {
            Check(pad.DeviceName.Length > 0, $"board: {pad.DeviceName}, firmware {pad.FirmwareVersion}, protocol {pad.ProtocolVersion}, mode 0x{pad.ControllerMode:x}, " +
                  $"controllers {string.Join(",", pad.Controllers.Select(c => "0x" + c.ToString("x")))}, console connected: {pad.ConsoleConnected()}");
        }
        var device = ShinyForge.Services.CaptureCard.HomeDevice()!;
        using var cam = ShinyForge.Services.CaptureCard.Open(device);
        var f = cam.Grab(3000);
        Check(f != null, $"capture card {device}: {f?.Width}x{f?.Height}");
        if (cam.LastJpeg() is { } jpg) File.WriteAllBytes(Path.Combine(work, "home_live.jpg"), jpg);
        if (f != null)
            Console.WriteLine($"counter={ShinyForge.Services.HomeSorter.HomeVision.ReadBoxCounter(f)} cursor={ShinyForge.Services.HomeSorter.HomeVision.FindCursor(f)} " +
                              $"bar='{ShinyForge.Services.HomeSorter.HomeVision.BarSpecies(f)}' marks={string.Join(",", ShinyForge.Services.HomeSorter.HomeVision.BarMarks(f))} " +
                              $"occupied={ShinyForge.Services.HomeSorter.HomeVision.OccupiedSlots(f).Count(x => x)} summary={ShinyForge.Services.HomeSorter.HomeVision.ReadSummary(f, "en", "en")}");
    }
    else
    {
        if (step == "swap") { o.DryRun = false; }
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        var runner = new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, Console.WriteLine, cts.Token);
        if (step == "resume")
        {
            // a dry run, then the same dry run continued: the box it read must come from memory
            var lines1 = new List<string>();
            new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, l => { lines1.Add(l); Console.WriteLine("1: " + l); }, cts.Token).RunAsync().GetAwaiter().GetResult();
            var lines2 = new List<string>();
            new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, l => { lines2.Add(l); Console.WriteLine("2: " + l); }, cts.Token, resume: true).RunAsync().GetAwaiter().GetResult();
            Check(lines1.Any(l => l.StartsWith($"Reading box {box}")) && lines2.Any(l => l.StartsWith("Continuing the run")) && !lines2.Any(l => l.StartsWith($"Reading box {box}")),
                  "resume: the second run used the remembered box instead of reading it again");
        }
        if (step == "resume")
        {
            // a dry run, then the same dry run continued: the box it read must come from memory
            var lines1 = new List<string>();
            new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, l => { lines1.Add(l); Console.WriteLine("1: " + l); }, cts.Token).RunAsync().GetAwaiter().GetResult();
            var lines2 = new List<string>();
            new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, l => { lines2.Add(l); Console.WriteLine("2: " + l); }, cts.Token, resume: true).RunAsync().GetAwaiter().GetResult();
            Check(lines1.Any(l => l.StartsWith($"Reading box {box}")) && lines2.Any(l => l.StartsWith("Continuing the run")) && !lines2.Any(l => l.StartsWith($"Reading box {box}")),
                  "resume: the second run used the remembered box instead of reading it again");
        }
        if (step == "wrap")
        {
            var after = new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, Console.WriteLine, cts.Token).ProbeWrap().GetAwaiter().GetResult();
            Console.WriteLine($"L on box 1 -> box {after}");
        }
        if (step == "search")
        {
            // dex in (empty) box 1, rejects in (empty) box 103: Obstagoon and Zarude must be found by searching the other boxes
            var tplFile = Path.Combine(work, "search_template.json");
            File.WriteAllText(tplFile, """
            [ {"species_slug":"obstagoon","form_slug":"none","natID":862,"primaryType":"dark","secondaryType":"normal","slug":"obstagoon","has_gender_difference":false},
              {"species_slug":"zarude","form_slug":"none","natID":893,"primaryType":"dark","secondaryType":"grass","slug":"zarude","has_gender_difference":false} ]
            """);
            var so = new ShinyForge.Services.HomeSorter.HomeSorterOptions
            {
                Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStyle = "custom", CustomDexFile = tplFile, LivingDexStartBox = 1,
                RejectBoxStart = 103, RejectBoxEnd = 103, DryRun = true, SearchAllBoxes = true, ComPort = o.ComPort, VideoDelayMs = 400, GameDelayMs = 600, OutputFile = "selftest_search",
            };
            var sp = new ShinyForge.Services.HomeSorter.HomeSorterRunner(so, Console.WriteLine, cts.Token).RunAsync().GetAwaiter().GetResult();
            Check(sp != null && sp.Unfilled == 0, $"live search: {sp?.Unfilled} missing after searching; {sp?.Steps.Count} swaps planned: {string.Join("; ", sp?.Steps.Select(x => $"{ShinyForge.Services.HomeSorter.Slot.FromIndex(x.From)} -> {ShinyForge.Services.HomeSorter.Slot.FromIndex(x.To)} {x.What}") ?? Array.Empty<string>())}");
        }
        if (step == "rename")
        {
            var renamed = new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, Console.WriteLine, cts.Token).RenameEmptyBoxes(box - 1, (int.TryParse(Environment.GetEnvironmentVariable("HS_BOX_END"), out var endBox) ? endBox : box) - 1).GetAwaiter().GetResult();
            Check(renamed >= 0, $"rename: {renamed} box(es) renamed");
        }
        if (step == "explore")
        {
            foreach (var f in Directory.GetFiles(work, "explore-*.jpg")) File.Delete(f);
            new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, Console.WriteLine, cts.Token)
                .Explore(box - 1, (Environment.GetEnvironmentVariable("HS_KEYS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries), work).GetAwaiter().GetResult();
        }
        if (step == "find")
        {
            var found = new ShinyForge.Services.HomeSorter.HomeSorterRunner(o, Console.WriteLine, cts.Token).FindBoxWithPokemon(box - 1, 60).GetAwaiter().GetResult();
            Check(found >= 0, $"first box with Pokémon from box {box}: {found + 1}");
            if (found >= 0) File.WriteAllText(Path.Combine(work, "home_box.txt"), (found + 1).ToString());
        }
        var plan = step == "dry" ? runner.RunAsync().GetAwaiter().GetResult() : null;
        if (step == "dry") Check(plan != null, $"dry run: {plan?.Pokemon} Pokémon, {plan?.Empty} empty, {plan?.Steps.Count} swaps planned (files in {ShinyForge.Services.HomeSorter.HomeSorterRunner.OutputDir})");
        if (step == "swap") Check(runner.SwapTest(box - 1).GetAwaiter().GetResult(), "swap test: slot 1 <-> slot 2 and back, both checked on screen");
    }
}

// which Pokémon each game can have (PKHeX's data) - for the HOME sorter's origin mark dex
if (tests.Contains("pkxprobe"))
{
    var asm = typeof(PersonalTable).Assembly;
    foreach (var t in asm.GetExportedTypes().Where(t => t.Name.Contains("GO")).Take(30)) Console.WriteLine(t.FullName);
    int Count(IPersonalTable t, int max) { var n = 0; for (ushort sp = 1; sp <= max && sp <= t.MaxSpeciesID; sp++) if (t.IsPresentInGame(sp, 0)) n++; return n; }
    Console.WriteLine($"SWSH {Count(PersonalTable.SWSH, 1025)} GG {Count(PersonalTable.GG, 1025)} BDSP {Count(PersonalTable.BDSP, 1025)} LA {Count(PersonalTable.LA, 1025)} SV {Count(PersonalTable.SV, 1025)}");
    foreach (var t in asm.GetTypes().Where(t => t.Name.StartsWith("Encounters") || t.Name.Contains("Area8g") || t.Name.Contains("Area7g")))
        foreach (var f in t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Where(f => f.Name.Contains("GO") || f.Name.Contains("Go")))
            Console.WriteLine($"{t.FullName}.{f.Name} : {f.FieldType.Name} public={f.IsPublic && t.IsPublic}");
    foreach (var pr in typeof(PersonalTable).GetFields().Where(f => f.IsStatic)) Console.Write(pr.Name + " ");
    Console.WriteLine();
}

// Every page and window of the app (Avalonia), drawn to pictures by the app itself (--screenshot): all must render
if (tests.Contains("ui"))
{
    var exe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "ShinyForge", "bin", "Debug", "net10.0-windows10.0.19041.0", "ShinyForge.exe"));
    var shots = Path.Combine(work, "screens");
    if (Directory.Exists(shots)) Directory.Delete(shots, true);
    Check(File.Exists(exe), "the app is built: " + exe);
    if (File.Exists(exe))
    {
        using var app = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { ArgumentList = { "--screenshot", shots }, UseShellExecute = false })!;
        var done = app.WaitForExit(300_000);
        var log = Path.Combine(shots, "screens.log");
        var lines = File.Exists(log) ? File.ReadAllLines(log) : Array.Empty<string>();
        foreach (var l in lines) Console.WriteLine("   " + l);
        Check(done && lines.Contains("ALL SCREENS RENDERED"), $"every page and window rendered ({lines.Count(l => l.StartsWith("rendered"))} pictures in {shots})");
        var overlaps = lines.Where(l => l.StartsWith("OVERLAP")).ToList();
        Check(done && overlaps.Count == 0, $"no text or button overlaps, spills out of its box or is cut off - at the normal and the smallest window size " +
            $"({lines.Where(l => l.Contains("checked for overlap")).Sum(l => int.TryParse(l.Trim().Split(' ')[0], out var n) ? n : 0)} texts / controls checked)" +
            (overlaps.Count > 0 ? ": " + string.Join("; ", overlaps.Take(5)) : ""));
    }
}

if (tests.Contains("homeplan"))
{
    {
        // box rename: the keyboard's blinking text cursor is read as an extra "1" / "i" (live 2026-12-01: "i HOME 511")
        bool KS(string t, int? n, string name) => ShinyForge.Services.HomeSorter.HomeVision.KeyboardShows(t, n, name);
        Check(KS("HOME 51", 7, "HOME 51") && KS("HOME 511", 7, "HOME 51") && KS("i HOME 521", 7, "HOME 52") && KS("HOME 58|", 7, "HOME 58")
              && KS("HOME 49", null, "HOME 49"), "box rename: the text cursor read as 1 / i / | is forgiven when the N/16 count is right");
        Check(!KS("HOME 511", 8, "HOME 51") && !KS("HOME 511", null, "HOME 51") && !KS("HOME 5", 6, "HOME 51") && !KS("HOME 52", 7, "HOME 51")
              && !KS("i HOME 5", 7, "HOME 51"), "box rename: a real extra / missing / wrong character is still refused");
        // live 2026-12-08: "HOME Ill" for "HOME 11" (thin 1s read as I / l, plus the text cursor)
        bool NM(string seen, string name) => ShinyForge.Services.HomeSorter.HomeVision.NameMatches(seen, name);
        Check(NM("HOME 101", "HOME 101") && NM("HOME IOl", "HOME 101") && NM("HOME 1 11", "HOME 111") && !NM("HOME", "HOME 101")
              && !NM("HOME 101", "HOME 10") && !NM("HOME 10", "HOME 101") && !NM("HOME 102", "HOME 101") && !NM("NatDex 1-30", "HOME 1"),
            "box name: look-alike 1s / 0s and spaces forgiven, nothing extra or missing");
        Check(KS("HOME 1 51", 7, "HOME 15") && KS("HOME 1 5", 7, "HOME 15") && !KS("HOME 1 52", 7, "HOME 15"),
            "box rename: a space OCR puts between digits is ignored (live: \"HOME 1 51\" for \"HOME 15\")");
        Check(KS("HOME Ill", 7, "HOME 11") && KS("HOME 1l", 7, "HOME 11") && KS("HOME I0", 7, "HOME 10") && KS("HOME 1O", 7, "HOME 10"),
            "box rename: thin 1s read as I / l and 0 read as O are forgiven where the name has that digit");
        Check(!KS("HOME Ill", 8, "HOME 11") && !KS("HOME Il", 7, "HOME 12") && !KS("HOMI 11", 7, "HOME 11"),
            "box rename: look-alikes are only forgiven on the name's own 1s / 0s, with the right N/16 count");
    }
    var rnd = new Random(7);
    ShinyForge.Services.HomeSorter.HomeMon Mon(int dex, string sp, bool shiny = false, string g = "male", string t1 = "normal", string t2 = "") =>
        new() { Dex = dex, Species = sp, Shiny = shiny, Gender = g, PrimaryType = t1, SecondaryType = t2, Level = rnd.Next(1, 100) };
    // apply the swaps to a copy and return the result
    Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?> Apply(Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?> start, ShinyForge.Services.HomeSorter.SortPlan plan)
    {
        var cur = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>(start);
        foreach (var st in plan.Steps) (cur[st.From], cur[st.To]) = (cur.GetValueOrDefault(st.To), cur.GetValueOrDefault(st.From));
        return cur;
    }

    // ---- Box Sorter: 2 boxes, 40 Pokémon in random order, 20 empty, one red-circle Pokémon that must stay put
    var o = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.BoxSorter, SortStartBox = 1, BoxCount = 2 };
    o.MarkRules[0] = ShinyForge.Services.HomeSorter.MarkRule.Red;
    var slots = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>();
    var order = Enumerable.Range(0, 60).OrderBy(_ => rnd.Next()).ToList();
    for (var i = 0; i < 60; i++) slots[order[i]] = i < 40 ? Mon(1 + i % 25, "Mon" + (1 + i % 25)) : null;
    var marked = slots.First(kv => kv.Value != null).Key;
    slots[marked]!.Marks[0] = ShinyForge.Services.HomeSorter.MarkColor.Red;
    var markedMon = slots[marked];
    var plan = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanBoxSort(slots, o, 0);
    var end = Apply(slots, plan);
    var seq = end.OrderBy(kv => kv.Key).Where(kv => kv.Key != marked).Select(kv => kv.Value).ToList();
    var dexes = seq.TakeWhile(m => m != null).Select(m => m!.Dex).ToList();
    Check(ReferenceEquals(end[marked], markedMon), "box sort: the red-circle Pokémon didn't move");
    Check(dexes.Count == 39 && dexes.SequenceEqual(dexes.Order()) && seq.Skip(39).All(m => m == null), $"box sort: 39 Pokémon sorted by dex, empties last ({plan.Steps.Count} swaps)");
    Check(plan.Steps.All(st => st.From != marked && st.To != marked), "box sort: no swap touches the marked slot");
    Check(end.Values.Count(v => v != null) == 40, "box sort: no Pokémon lost or duplicated");
    var plan2 = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanBoxSort(end, o, 0);
    Check(plan2.Steps.Count == 0, "box sort: sorting sorted boxes again needs no swaps");
    // ties stay put: two equal Pokémon already in their group's slots are not swapped with each other
    var tie = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?> { [0] = Mon(5, "A"), [1] = Mon(5, "B"), [2] = Mon(1, "C") };
    for (var i = 3; i < 30; i++) tie[i] = null;
    var tplan = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanBoxSort(tie, new() { Mode = ShinyForge.Services.HomeSorter.SortMode.BoxSorter, BoxCount = 1 }, 0);
    Check(tplan.Steps.Count == 1, $"box sort: equal Pokémon only move as far as needed ({tplan.Steps.Count} swap, the 5 already in a 5-slot stays)");
    // shiny only: shinies first in dex order, the rest after them in the order they were (never between shinies)
    {
        var so = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.BoxSorter, SortStartBox = 1, BoxCount = 1, ShinyOnly = true };
        var mix = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>();
        var dexOrder = new[] { 9, 3, 7, 1, 5, 2, 8, 4, 6, 10 };
        for (var i = 0; i < 30; i++) mix[i] = i < 10 ? Mon(dexOrder[i], "M" + dexOrder[i], shiny: i % 2 == 0) : null;
        var before = mix.OrderBy(kv => kv.Key).Select(kv => kv.Value).Where(m => m is { Shiny: false }).ToList();
        var splan = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanBoxSort(mix, so, 0);
        var sEnd = Apply(mix, splan).OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
        var shinyPart = sEnd.Take(5).ToList();
        Check(shinyPart.All(m => m is { Shiny: true }) && shinyPart.Select(m => m!.Dex).SequenceEqual(new[] { 5, 6, 7, 8, 9 }),
            "box sort, shiny only: the 5 shinies come first in dex order (" + string.Join(",", shinyPart.Select(m => m?.Dex)) + ")");
        Check(sEnd.Skip(5).Take(5).SequenceEqual(before) && sEnd.Skip(10).All(m => m == null), "box sort, shiny only: the others follow in the order they were, then the empties");
        Check(splan.Notes.Any(n => n.StartsWith("Shiny only")), "box sort, shiny only: the plan says so (" + string.Join(" ", splan.Notes) + ")");
    }

    // ---- Living dex: template of 5 entries in box 1, reject boxes 3-3
    var template = new List<ShinyForge.Services.HomeSorter.DexEntry>
    {
        new("bulbasaur", "none", 1, "grass", "poison", "bulbasaur", false),
        new("rattata", "none", 19, "normal", "", "rattata", false),
        new("rattata", "alola", 19, "dark", "normal", "rattata-alola", false),
        new("empty", "", 0, "", "", "", false),
        new("pikachu", "none", 25, "electric", "", "pikachu-female", true),
    };
    var lo = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStartBox = 1, RejectBoxStart = 3, RejectBoxEnd = 3 };
    lo.MarkRules[4] = ShinyForge.Services.HomeSorter.MarkRule.Any; lo.Marked = ShinyForge.Services.HomeSorter.MarkedBehaviour.MoveAside;
    var ld = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>();
    ld[0] = Mon(25, "Pikachu", g: "male", t1: "electric");                    // wrong gender for the slot -> reject
    ld[1] = Mon(19, "Rattata", t1: "dark", t2: "normal");                    // Alolan -> slot 3
    ld[2] = Mon(1, "Bulbasaur", t1: "grass", t2: "poison");                  // -> slot 1
    ld[3] = Mon(150, "Mewtwo", t1: "psychic");                               // not in the template -> reject
    ld[60] = Mon(19, "Rattata", t1: "normal");                               // from reject -> slot 2
    ld[61] = Mon(25, "Pikachu", g: "female", t1: "electric");               // star-marked: may not be used
    ld[61]!.Marks[4] = ShinyForge.Services.HomeSorter.MarkColor.Blue;
    ld[62] = Mon(25, "Pikachu", g: "female", t1: "electric");               // -> slot 5
    var lplan = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(ld, template, lo, 0);
    var lend = Apply(lplan.Target.Keys.ToDictionary(k => k, k => ld.GetValueOrDefault(k)), lplan);
    Check(lend[0]?.Species == "Bulbasaur" && lend[1]?.PrimaryType == "normal" && lend[2]?.PrimaryType == "dark" && lend[3] == null
          && ReferenceEquals(lend[4], ld[62]), $"living dex: slots filled right ({lplan.Steps.Count} swaps): {string.Join(", ", Enumerable.Range(0, 5).Select(i => lend[i]?.Species ?? "-"))}");
    Check(ReferenceEquals(lend[61], ld[61]), "living dex: the star-marked Pikachu wasn't used");
    var rejects = Enumerable.Range(60, 30).Select(i => lend[i]).OfType<ShinyForge.Services.HomeSorter.HomeMon>().ToList();
    Check(rejects.Any(m => m.Species == "Mewtwo") && rejects.Any(m => m.Species == "Pikachu" && m.Gender == "male") && Enumerable.Range(5, 25).All(i => lend[i] == null),
          "living dex: leftovers went to the reject box");
    Check(lend.Values.Count(v => v != null) == 7, "living dex: no Pokémon lost or duplicated");
    foreach (var st in lplan.Steps) Console.WriteLine($"   {ShinyForge.Services.HomeSorter.Slot.FromIndex(st.From)} <-> {ShinyForge.Services.HomeSorter.Slot.FromIndex(st.To)}: {st.What}");

    // ---- regular dex first, shiny dex in the next box; leftovers to the nearest reject box (the boxes wrap); GO excluded
    {
        var tpl = new List<ShinyForge.Services.HomeSorter.DexEntry>
        {
            new("bulbasaur", "none", 1, "grass", "poison", "bulbasaur", false),
            new("ivysaur", "none", 2, "grass", "poison", "ivysaur", false),
        };
        var so = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex,
            LivingDexStartBox = 1, RejectBoxStart = 250, RejectBoxEnd = 300, ShinyDex = true, ShinyAfterRegular = true, ExcludeGo = true };
        var layout = ShinyForge.Services.HomeSorter.DexTemplates.Layout(tpl, so);
        Check(layout.Count == 32 && layout[30].Slug == "bulbasaur" && layout[30].Shiny == true && layout[0].Shiny == false,
              $"shiny after regular: layout {layout.Count} slots, shiny dex starts in box {ShinyForge.Services.HomeSorter.DexTemplates.ShinyStartBox(tpl, so)}");
        var sl = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>();
        sl[0] = Mon(2, "Ivysaur", shiny: true, t1: "grass", t2: "poison");     // shiny Ivysaur in the regular part -> shiny part
        sl[1] = Mon(1, "Bulbasaur", t1: "grass", t2: "poison");               // regular Bulbasaur -> slot 0
        sl[5] = Mon(150, "Mewtwo", t1: "psychic");                            // leftover -> nearest reject: box 300 (1 L press from box 1)
        var near = 299 * 30 + 29;                                             // box 300, last slot: the copy nearest to box 1
        var far = 249 * 30;                                                   // box 250
        sl[far] = Mon(2, "Ivysaur", t1: "grass", t2: "poison");
        sl[near] = Mon(2, "Ivysaur", t1: "grass", t2: "poison");
        sl[far + 1] = Mon(1, "Bulbasaur", shiny: true, t1: "grass", t2: "poison");
        sl[far + 2] = Mon(1, "Bulbasaur", shiny: true, t1: "grass", t2: "poison");
        sl[far + 2]!.FromGo = true;                                           // a GO shiny: must not be used
        foreach (var lv in sl.Values) if (lv != null) lv.Level = 50;          // equal quality: distance decides
        var sp = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(sl, layout, so, 0);
        var se = Apply(sp.Target.Keys.ToDictionary(k => k, k => sl.GetValueOrDefault(k)), sp);
        Check(se[0]?.Species == "Bulbasaur" && se[0]!.Shiny == false && se[1]?.Species == "Ivysaur" && se[1]!.Shiny == false,
              "shiny after regular: the regular dex gets non-shinies");
        Check(se[30]?.Species == "Bulbasaur" && se[30]!.Shiny && !se[30]!.FromGo && se[31]?.Species == "Ivysaur" && se[31]!.Shiny,
              "shiny after regular: the shiny dex starts in the next box, GO shiny left out");
        Check(ReferenceEquals(se[1], sl[near]), "least resistance: the Ivysaur copy in box 300 (next to box 1, boxes wrap) was used, not the one in box 250");
        Check(Enumerable.Range(299 * 30, 30).Any(i => se.GetValueOrDefault(i)?.Species == "Mewtwo"), "least resistance: the leftover Mewtwo went to box 300, the nearest reject box");
        Check(ShinyForge.Services.HomeSorter.HomeSortPlanner.Distance(0, 299 * 30) == 2, "distance: box 1 -> box 300 is one L press (counted double)");
        foreach (var st in sp.Steps) Console.WriteLine($"   {ShinyForge.Services.HomeSorter.Slot.FromIndex(st.From)} <-> {ShinyForge.Services.HomeSorter.Slot.FromIndex(st.To)}: {st.What}");
    }

    // ---- no detours: a Pokémon that belongs in the dex never stops in a reject box on the way
    // counts Pokémon put in a reject slot that isn't their final slot
    int Detours(Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?> start, ShinyForge.Services.HomeSorter.SortPlan plan, HashSet<int> reject)
        {
            var cur = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>(start);
            var final = plan.Target.Where(kv => kv.Value != null).ToDictionary(kv => (object)kv.Value!, kv => kv.Key, ReferenceEqualityComparer.Instance);
            var bad = 0;
            foreach (var st in plan.Steps)
            {
                (cur[st.From], cur[st.To]) = (cur.GetValueOrDefault(st.To), cur.GetValueOrDefault(st.From));
                foreach (var pos in new[] { st.From, st.To })
                    if (cur[pos] is { } m && reject.Contains(pos) && final.TryGetValue(m, out var f) && f != pos) bad++;
            }
            return bad;
        }
        var tpl2 = new List<ShinyForge.Services.HomeSorter.DexEntry>
        {
            new("bulbasaur", "none", 1, "grass", "poison", "bulbasaur", false),
            new("ivysaur", "none", 2, "grass", "poison", "ivysaur", false),
        };
        var o2 = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStartBox = 1, RejectBoxStart = 3, RejectBoxEnd = 3 };
        var d = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>
        {
            [0] = Mon(2, "Ivysaur", t1: "grass", t2: "poison"),    // in the dex boxes, belongs in slot 2
            [60] = Mon(1, "Bulbasaur", t1: "grass", t2: "poison"), // in a reject box, belongs in slot 1
        };
        var dp = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(d, tpl2, o2, 0);
        var reject = Enumerable.Range(60, 30).ToHashSet();
        var de = Apply(dp.Target.Keys.ToDictionary(k => k, k => d.GetValueOrDefault(k)), dp);
        Check(de[0]?.Species == "Bulbasaur" && de[1]?.Species == "Ivysaur" && Detours(dp.Target.Keys.ToDictionary(k => k, k => d.GetValueOrDefault(k)), dp, reject) == 0 && dp.Steps.Count == 2,
              $"no detour: Ivysaur goes straight to its dex slot, never via the reject box ({dp.Steps.Count} swaps: {string.Join("; ", dp.Steps.Select(x => x.What))})");

        // a big shuffled case: 3 dex boxes, 2 reject boxes, duplicates and Pokémon that don't fit
        var big = Enumerable.Range(1, 85).Select(n => new ShinyForge.Services.HomeSorter.DexEntry("p" + n, "none", n, "normal", "", "p" + n, false)).ToList();
        var o3 = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStartBox = 1, RejectBoxStart = 5, RejectBoxEnd = 6 };
        var all = Enumerable.Range(0, 90).Concat(Enumerable.Range(120, 60)).OrderBy(_ => rnd.Next()).ToList();
        var bd = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>();
        var k2 = 0;
        foreach (var n in Enumerable.Range(1, 85).Concat(Enumerable.Range(1, 20)).Concat(Enumerable.Range(200, 10))) bd[all[k2++]] = Mon(n, "p" + n, t1: "normal");
        var bp = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(bd, big, o3, 0);
        var bstart = bp.Target.Keys.ToDictionary(k => k, k => bd.GetValueOrDefault(k));
        var bend = Apply(bstart, bp);
        var detours = Detours(bstart, bp, Enumerable.Range(120, 60).ToHashSet());
        Check(Enumerable.Range(0, 85).All(i => bend[i]?.Dex == i + 1) && detours == 0,
              $"no detour (115 shuffled Pokémon): dex complete, {bp.Steps.Count} swaps, {detours} stop(s) in a reject box");

    // ---- Pokémon found in other boxes go straight to the dex; everything else there stays put
    {
        var tpl4 = new List<ShinyForge.Services.HomeSorter.DexEntry>
        {
            new("bulbasaur", "none", 1, "grass", "poison", "bulbasaur", false),
            new("ivysaur", "none", 2, "grass", "poison", "ivysaur", false),
            new("venusaur", "none", 3, "grass", "poison", "venusaur", false),
        };
        var o4 = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStartBox = 1, RejectBoxStart = 3, RejectBoxEnd = 3 };
        var s4 = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>
        {
            [0] = Mon(1, "Bulbasaur", t1: "grass", t2: "poison"),
            [1] = Mon(150, "Mewtwo", t1: "psychic"),                  // doesn't belong: to the reject box
            [9 * 30 + 4] = Mon(2, "Ivysaur", t1: "grass", t2: "poison"),    // box 10
            [9 * 30 + 5] = Mon(25, "Pikachu", t1: "electric"),             // box 10, not wanted: stays
            [199 * 30] = Mon(3, "Venusaur", t1: "grass", t2: "poison"),     // box 200
        };
        var first = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(s4, tpl4, o4, 0);
        Check(first.Unfilled == 2 && first.MissingEntries.SequenceEqual(new[] { 1, 2 }), $"search: without the other boxes 2 slots are missing ({string.Join(",", first.MissingEntries)})");
        var outsidePos = new[] { 9 * 30 + 4, 9 * 30 + 5, 199 * 30 };
        var p4 = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(s4, tpl4, o4, 0, outsidePos);
        var st4 = p4.Target.Keys.ToDictionary(k => k, k => s4.GetValueOrDefault(k));
        var e4 = Apply(st4, p4);
        Check(p4.Unfilled == 0 && e4[0]?.Species == "Bulbasaur" && e4[1]?.Species == "Ivysaur" && e4[2]?.Species == "Venusaur",
              $"search: Ivysaur (box 10) and Venusaur (box 200) fill the dex ({p4.Steps.Count} swaps: {string.Join("; ", p4.Steps.Select(x => x.What))})");
        Check(e4[9 * 30 + 5]?.Species == "Pikachu" && p4.Steps.All(x => x.From != 9 * 30 + 5 && x.To != 9 * 30 + 5), "search: the Pikachu in box 10 isn't touched");
        Check(Enumerable.Range(60, 30).Any(i => e4.GetValueOrDefault(i)?.Species == "Mewtwo") && Detours(st4, p4, Enumerable.Range(60, 30).Concat(outsidePos).ToHashSet()) == 0,
              "search: Mewtwo goes to the reject box, nothing is parked in a searched box");
    }

    // ---- origin mark dex: only Pokémon that can have the mark get a slot; others go to the reject boxes
    {
        var dexDir2 = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64", "Resources", "PokemonHome", "DexTemplates");
        var bySpecies = ShinyForge.Services.HomeSorter.DexTemplates.Load(Path.Combine(dexDir2, "living_dex_by_species.json"));
        foreach (var (mark, expect) in new[] { ("gameboy", 251), ("lgpe", 153), ("bdsp", 493), ("la", 226), ("galar", 664), ("go", -1) })
        {
            var oo = new ShinyForge.Services.HomeSorter.HomeSorterOptions { OriginMarkFilter = mark };
            var lay = ShinyForge.Services.HomeSorter.DexTemplates.Layout(bySpecies, oo);
            var species = lay.Select(e => e.NatId).Distinct().Count();
            Check(expect < 0 ? species is > 700 and < 1025 : species == expect, $"origin {mark}: {species} species, {lay.Count} slots = {(lay.Count + 29) / 30} boxes (GO list from PKHeX: {ShinyForge.Services.HomeSorter.OriginMarks.GoListKnown})");
        }
        var to = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStartBox = 1, RejectBoxStart = 3, RejectBoxEnd = 3, OriginMarkFilter = "galar" };
        var tplG = new List<ShinyForge.Services.HomeSorter.DexEntry> { new("zigzagoon", "none", 263, "normal", "", "zigzagoon", false) };
        var sg = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>
        {
            [0] = Mon(263, "Zigzagoon", t1: "normal"),   // origin GO: wrong mark -> reject box
            [5] = Mon(263, "Zigzagoon", t1: "normal"),   // origin Galar -> slot 1
        };
        sg[0]!.OriginMark = "go"; sg[5]!.OriginMark = "galar";
        var gp = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(sg, ShinyForge.Services.HomeSorter.DexTemplates.Layout(tplG, to), to, 0);
        var ge = Apply(gp.Target.Keys.ToDictionary(k => k, k => sg.GetValueOrDefault(k)), gp);
        Check(ge[0]?.OriginMark == "galar" && Enumerable.Range(60, 30).Any(i => ge.GetValueOrDefault(i)?.OriginMark == "go"),
              "origin galar: the Galar Zigzagoon takes the slot, the GO one goes to the reject box");
        var bigO = new ShinyForge.Services.HomeSorter.HomeSorterOptions { LivingDexStartBox = 2, RejectBoxStart = 10, RejectBoxEnd = 300, OriginMarkFilter = "galar" };
        var gl = ShinyForge.Services.HomeSorter.DexTemplates.Layout(bySpecies, bigO);
        var gpr = ShinyForge.Services.HomeSorter.DexTemplates.BoxProblems(gl.Count, bigO);
        Check(gpr.Count == 1 && gpr[0].Contains("Reject Box Range Start to"), "origin galar: range check -> " + string.Join(" | ", gpr));
    }

    // ---- forms: a slot for a particular form only takes a Pokémon whose icon clearly is that form
    {
        ShinyForge.Services.HomeSorter.DexEntry E(string species, string form, int nat, string slug) => new(species, form, nat, "psychic", "", slug, false);
        ShinyForge.Services.HomeSorter.HomeMon F(int nat, string form, bool sure, bool shiny = false) => new() { Dex = nat, Form = form, FormSure = sure, Shiny = shiny };
        bool Fit(ShinyForge.Services.HomeSorter.DexEntry e, ShinyForge.Services.HomeSorter.HomeMon m) => ShinyForge.Services.HomeSorter.HomeSortPlanner.FormFits(e, m);
        Check(Fit(E("unown", "i", 201, "unown-i"), F(201, "unown-i", true)) && !Fit(E("unown", "p", 201, "unown-p"), F(201, "unown-i", true)), "forms: Unown I fits the I slot, not the P slot");
        Check(!Fit(E("unown", "i", 201, "unown-i"), F(201, "unown-i", false)), "forms: an unsure form doesn't fill a form slot");
        Check(Fit(E("minior", "red-core", 774, "minior-red-core"), F(774, "minior-core", true, shiny: true))
              && !Fit(E("minior", "meteor", 774, "minior-meteor"), F(774, "minior-core", true, shiny: true)), "forms: shiny Minior core fits any core slot, not Meteor");
        Check(Fit(E("alcremie", "ruby-swirl-strawberry", 869, "alcremie-ruby-swirl-strawberry"), F(869, "alcremie-ruby-swirl-strawberry", true))
              && !Fit(E("alcremie", "vanilla-cream-strawberry", 869, "alcremie-vanilla-cream-strawberry"), F(869, "alcremie-ruby-swirl-strawberry", true)),
              "forms: Ruby Swirl Strawberry Alcremie only fits its own slot");
        Check(Fit(E("alcremie", "ruby-cream-berry", 869, "alcremie-ruby-cream-berry"), F(869, "alcremie-berry", true, shiny: true))
              && !Fit(E("alcremie", "ruby-cream-star", 869, "alcremie-ruby-cream-star"), F(869, "alcremie-berry", true, shiny: true)), "forms: a shiny Alcremie only has to match its sweet");
        Check(Fit(E("rattata", "alolan", 19, "rattata-alolan"), F(19, "rattata", false)) && Fit(E("pikachu", "none", 25, "pikachu-female"), F(25, "pikachu-male", true)),
              "forms: regional forms go by types, gender differences by the ♂/♀ icon");
    }

    // ---- box 1 is kept free: its Pokémon may fill the dex, nothing new goes in
    {
        var tplB = new List<ShinyForge.Services.HomeSorter.DexEntry>
        {
            new("bulbasaur", "none", 1, "grass", "poison", "bulbasaur", false),
            new("ivysaur", "none", 2, "grass", "poison", "ivysaur", false),
        };
        var ob = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = ShinyForge.Services.HomeSorter.SortMode.LivingDex, LivingDexStartBox = 2, RejectBoxStart = 4, RejectBoxEnd = 4 };
        var sb = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>
        {
            [3] = Mon(2, "Ivysaur", t1: "grass", t2: "poison"),     // a gift in box 1: fills the Ivysaur slot
            [4] = Mon(150, "Mewtwo", t1: "psychic"),                // a transfer in box 1 that the dex doesn't need: stays
            [30] = Mon(25, "Pikachu", t1: "electric"),              // in the dex boxes, not in the template: to the reject box
            [31] = Mon(1, "Bulbasaur", t1: "grass", t2: "poison"),  // -> slot 1 of box 2
        };
        for (var i = 0; i < 30; i++) sb.TryAdd(i, null);
        var b1p = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(sb, tplB, ob, 0, new[] { 3, 4 });
        var b1e = Apply(b1p.Target.Keys.ToDictionary(k => k, k => sb.GetValueOrDefault(k)), b1p);
        Check(b1e[30]?.Species == "Bulbasaur" && b1e[31]?.Species == "Ivysaur" && b1e.GetValueOrDefault(4)?.Species == "Mewtwo",
              $"box 1: the gifted Ivysaur fills the dex, the Mewtwo stays in box 1 ({b1p.Steps.Count} swaps)");
        Check(Enumerable.Range(0, 30).All(i => b1e.GetValueOrDefault(i) == null || ReferenceEquals(b1e[i], sb.GetValueOrDefault(i))),
              "box 1: nothing new is put into box 1");
        var bad = new ShinyForge.Services.HomeSorter.HomeSorterOptions { LivingDexStartBox = 1, RejectBoxStart = 1, RejectBoxEnd = 300 };
        var pr1 = ShinyForge.Services.HomeSorter.DexTemplates.BoxProblems(60, bad);
        Check(pr1.Any(x => x.Contains("Living Dex Starting Box to 2")) && pr1.Any(x => x.Contains("Reject Box Range Start to 2")), "box 1: ranges with box 1 are refused -> " + string.Join(" | ", pr1));
        var bs = new ShinyForge.Services.HomeSorter.HomeSorterOptions { SortStartBox = 1, BoxCount = 3 };
        Check(ShinyForge.Services.HomeSorter.DexTemplates.SortRangeProblems(bs).Any(x => x.Contains("First Box to Sort to 2")), "box 1: the Box Sorter can't start at box 1");
    }

    // ---- box range check: what to change the settings to
    {
        var r = new ShinyForge.Services.HomeSorter.HomeSorterOptions { LivingDexStartBox = 2, RejectBoxStart = 103, RejectBoxEnd = 300, ShinyDex = true };
        var pr = ShinyForge.Services.HomeSorter.DexTemplates.BoxProblems(3060, r); // AJP Living Form x2 = 102 boxes
        Check(pr.Count == 1 && pr[0].Contains("Reject Box Range Start to 104"), "range check: overlap -> " + string.Join(" | ", pr));
        r.RejectBoxStart = 104;
        Check(ShinyForge.Services.HomeSorter.DexTemplates.BoxProblems(3060, r).Count == 0, "range check: start 2, rejects 104-300 fits");
        r.LivingDexStartBox = 250;
        pr = ShinyForge.Services.HomeSorter.DexTemplates.BoxProblems(3060, r);
        Check(pr.Count == 1 && pr[0].Contains("Starting Box to 199"), "range check: past box 300 -> " + string.Join(" | ", pr));
        r.LivingDexStartBox = 2; r.RejectBoxStart = 300; r.RejectBoxEnd = 104;
        pr = ShinyForge.Services.HomeSorter.DexTemplates.BoxProblems(3060, r);
        Check(pr.Any(x => x.Contains("Start 104, End 300")), "range check: reversed reject range -> " + string.Join(" | ", pr));
    }

    // ---- the real PA templates load
    var dexDir = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64", "Resources", "PokemonHome", "DexTemplates");
    foreach (var f in Directory.GetFiles(dexDir, "*.json"))
    {
        var t = ShinyForge.Services.HomeSorter.DexTemplates.Load(f);
        Check(t.Count > 0, $"template {Path.GetFileName(f)}: {t.Count} entries");
    }
    // ---- smarter sorting: already sorted, missing names, icon prints, game saves, the from-memory check
    {
        // a living dex that is already sorted (with two open spots): no swaps, the open spots are reported
        var tpl = new List<ShinyForge.Services.HomeSorter.DexEntry>
        {
            new("bulbasaur", "", 1, "grass", "poison", "bulbasaur", false), new("ivysaur", "", 2, "grass", "poison", "ivysaur", false),
            new("venusaur", "", 3, "grass", "poison", "venusaur", false), new("rattata", "alola", 19, "dark", "normal", "rattata-alola", false),
            new("pikachu", "", 25, "electric", "", "pikachu-female", true),
        };
        var so = new ShinyForge.Services.HomeSorter.HomeSorterOptions { LivingDexStartBox = 2, RejectBoxStart = 3, RejectBoxEnd = 3 };
        var ss = new Dictionary<int, ShinyForge.Services.HomeSorter.HomeMon?>();
        for (var i = 0; i < 90; i++) ss[i] = null;
        ss[30] = Mon(1, "Bulbasaur", t1: "grass", t2: "poison"); ss[31] = Mon(2, "Ivysaur", t1: "grass", t2: "poison"); ss[32] = Mon(3, "Venusaur", t1: "grass", t2: "poison");
        var sp = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(ss, tpl, so, 30, new List<int>());
        Check(sp.Steps.Count == 0 && sp.Unfilled == 2 && sp.MissingEntries.SequenceEqual(new[] { 3, 4 }), $"already sorted: 0 swaps, 2 open spots ({sp.Steps.Count} swaps, {sp.Unfilled} open)");
        // a Pokémon for an open spot in another box: the plan moves only it
        ss[150] = Mon(19, "Rattata", t1: "dark", t2: "normal");
        var sp2 = ShinyForge.Services.HomeSorter.HomeSortPlanner.PlanLivingDex(ss, tpl, so, 30, new List<int> { 150 });
        Check(sp2.Steps.Count == 1 && sp2.Unfilled == 1 && sp2.Steps[0].From == 150 && sp2.Steps[0].To == 33, $"found in another box: one move fills the spot ({sp2.Steps.Count} swaps)");
        Check(ShinyForge.Services.HomeSorter.HomeMissing.Name(tpl[3], so) == "Rattata (Alola)" && ShinyForge.Services.HomeSorter.HomeMissing.Name(tpl[4], so) == "Pikachu ♀"
              && ShinyForge.Services.HomeSorter.HomeMissing.Name(tpl[0] with { Shiny = true }, so) == "Shiny Bulbasaur",
              $"missing names: {ShinyForge.Services.HomeSorter.HomeMissing.Name(tpl[3], so)} / {ShinyForge.Services.HomeSorter.HomeMissing.Name(tpl[4], so)}");
        Check(ShinyForge.Services.HomeSorter.HomeMissing.SpotOf(3, so) == "box 2 row 1 col 4", "missing: where the spot is");

        // icon prints: the same icon with capture noise matches; a different Pokémon, or the same one shiny, doesn't
        var res = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64", "Resources", "Pokemon");
        var sheet = Images.DecodeRgba(File.ReadAllBytes(Path.Combine(res, "AllHomeSprites.png")))!;
        using var mapDoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(res, "AllHomeSprites.json")));
        var spw = mapDoc.RootElement.GetProperty("spriteWidth").GetInt32();
        var sph = mapDoc.RootElement.GetProperty("spriteHeight").GetInt32();
        var locs = mapDoc.RootElement.GetProperty("spriteLocations").EnumerateObject().ToDictionary(p => p.Name, p => (Top: p.Value.GetProperty("top").GetInt32(), Left: p.Value.GetProperty("left").GetInt32()));
        var noise = new Random(3);
        // a 1920x1080 box view with one sprite in slot 0, drawn at HOME's size (~1.6x) over the pale slot background
        ShinyForge.Services.RgbImage Box(string slug, int jitter)
        {
            var px = new byte[1920 * 1080 * 3];
            for (var i = 0; i < px.Length; i += 3) { px[i] = 232; px[i + 1] = 250; px[i + 2] = 240; }
            var (top, left) = locs[slug];
            int cx = (int)(0.0734 * 1920), cy = (int)(0.2315 * 1080), size = (int)(spw * 1.6);
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var sx = x * spw / size; var sy = y * sph / size;
                    var so4 = ((top + sy) * sheet.Width + left + sx) * 4;
                    var a = sheet.Pixels[so4 + 3] / 255.0;
                    var o3 = ((cy - size / 2 + y) * 1920 + cx - size / 2 + x) * 3;
                    for (var c = 0; c < 3; c++) px[o3 + c] = (byte)(sheet.Pixels[so4 + c] * a + px[o3 + c] * (1 - a));
                }
            if (jitter > 0) for (var i = 0; i < px.Length; i++) px[i] = (byte)Math.Clamp(px[i] + noise.Next(-jitter, jitter + 1), 0, 255);
            return new ShinyForge.Services.RgbImage(1920, 1080, px);
        }
        var pairs = locs.Keys.Where(k => k.EndsWith("-shiny") && locs.ContainsKey(k[..^6])).Select(k => (Plain: k[..^6], Shiny: k)).ToList();
        var sample = pairs.Where((_, i) => i % 6 == 0).ToList(); // every 6th shiny/regular pair
        int same = 0, shinyTold = 0, otherTold = 0;
        var notTold = new List<string>();
        for (var i = 0; i < sample.Count; i++)
        {
            var (plain, shiny) = sample[i];
            var a = ShinyForge.Services.HomeSorter.HomeVision.IconPrint(Box(plain, 0), 0);
            var noisy = Box(plain, 10); noisy = noisy with { Pixels = noisy.Pixels.Select(v => (byte)Math.Min(255, v + 4)).ToArray() }; // capture noise + a little brighter
            if (ShinyForge.Services.HomeSorter.HomeVision.IconsMatch(a, ShinyForge.Services.HomeSorter.HomeVision.IconPrint(noisy, 0))) same++;
            if (!ShinyForge.Services.HomeSorter.HomeVision.IconsMatch(a, ShinyForge.Services.HomeSorter.HomeVision.IconPrint(Box(shiny, 0), 0))) shinyTold++; else notTold.Add(plain);
            var other = sample[(i + 1) % sample.Count].Plain;
            if (!ShinyForge.Services.HomeSorter.HomeVision.IconsMatch(a, ShinyForge.Services.HomeSorter.HomeVision.IconPrint(Box(other, 0), 0))) otherTold++;
        }
        Console.WriteLine($"   icon prints: {sample.Count} species; shiny looks like regular for: {string.Join(", ", notTold.Take(15))}");
        Check(same == sample.Count, $"icon prints: the same icon with capture noise always matches ({same}/{sample.Count})");
        Check(otherTold == sample.Count, $"icon prints: another Pokémon never matches ({otherTold}/{sample.Count})");
        Check(shinyTold == sample.Count, $"icon prints: the shiny is told from the regular one ({shinyTold}/{sample.Count})");
        var empty = ShinyForge.Services.HomeSorter.HomeVision.IconPrint(Box(sample[0].Plain, 0), 1); // slot 1 is empty in that picture
        Check(!ShinyForge.Services.HomeSorter.HomeVision.IconsMatch(empty, ShinyForge.Services.HomeSorter.HomeVision.IconPrint(Box(sample[0].Plain, 0), 0)), "icon prints: an empty slot doesn't match a Pokémon");

        // game saves: a Pokémon in a real save is found for its spot (any shiny-ness / form it really has)
        var saveDir = Path.Combine(devFiles, "RoCs-PC-master");
        var saves = Directory.Exists(saveDir) ? ShinyForge.Services.SaveService.FindSaves(saveDir, null).Take(40).ToList() : new();
        var withMon = saves.Select(s => (s, pk: ShinyForge.Services.SaveService.Boxes(s.Save).Select(b => b.Pk).FirstOrDefault(p => p.Form == 0)))
            .FirstOrDefault(x => x.pk != null);
        if (withMon.pk is { } spk)
        {
            var slug = PKHeX.Core.SpeciesName.GetSpeciesName(spk.Species, 2).ToLowerInvariant();
            var entry = new ShinyForge.Services.HomeSorter.DexEntry(slug, "", spk.Species, "", "", slug, false) { Shiny = spk.IsShiny };
            var hits = ShinyForge.Services.HomeSorter.HomeMissing.SearchSaves(new List<(int, ShinyForge.Services.HomeSorter.DexEntry)> { (0, entry) },
                new ShinyForge.Services.HomeSorter.HomeSorterOptions(), new() { ("Test game", withMon.s.Save, withMon.s.Path) });
            Check(hits[0].Count > 0, $"game saves: {slug} is found in {Path.GetFileName(withMon.s.Path)} -> {hits[0].FirstOrDefault()?.What}, {hits[0].FirstOrDefault()?.Where}");
            var wrongShiny = entry with { Shiny = !spk.IsShiny };
            var none = ShinyForge.Services.HomeSorter.HomeMissing.SearchSaves(new List<(int, ShinyForge.Services.HomeSorter.DexEntry)> { (0, wrongShiny) },
                new ShinyForge.Services.HomeSorter.HomeSorterOptions(), new() { ("Test game", withMon.s.Save, withMon.s.Path) });
            Check(none[0].All(h => h.What.Contains('★') != spk.IsShiny), "game saves: the shiny-ness must fit the spot");
        }
        else Console.WriteLine("   (no test saves with Pokémon found - game save search not checked)");

        // the from-memory check on a copy of the real remembered boxes (if there are any)
        var realMemory = Path.Combine(OsInfo.DocumentsDir, "ShinyForge", "HOME Sorter", "remembered_boxes.json");
        if (File.Exists(realMemory))
        {
            var before = ShinyForge.Services.HomeSorter.HomeSorterRunner.OutputDirOverride;
            ShinyForge.Services.HomeSorter.HomeSorterRunner.OutputDirOverride = Path.Combine(work, "HOME Sorter (memory test)");
            File.Copy(realMemory, ShinyForge.Services.HomeSorter.HomeSorterRunner.CatalogFile, true);
            ShinyForge.Services.HomeSorter.HomeVision.References.Folder = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64", "Resources");
            AppSettings.Current.PokemonAutomationPath = Path.Combine(devFiles, "PA-SerialPrograms-Windows-x64-0.71.6-20261029", "SerialPrograms-0.71.6-Windows-x64", "SerialPrograms-Windows.cmd");
            foreach (var mode in new[] { ShinyForge.Services.HomeSorter.SortMode.LivingDex, ShinyForge.Services.HomeSorter.SortMode.BoxSorter })
            {
                var mo = new ShinyForge.Services.HomeSorter.HomeSorterOptions { Mode = mode, LivingDexStartBox = 2, RejectBoxStart = 250, RejectBoxEnd = 300, SortStartBox = 2, BoxCount = 5 };
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var mc = ShinyForge.Services.HomeSorter.HomeMemoryCheck.Run(mo);
                Console.WriteLine($"   --- from memory, {mode} ({clock.ElapsedMilliseconds} ms):\n   " + string.Join("\n   ", mc.Text.Split('\n').Take(25)));
                Check(mc.Text.Length > 0 && !mc.Text.StartsWith("Fix these"), $"from memory ({mode}): {mc.Swaps} swaps, {mc.Missing} missing, already sorted = {mc.AlreadySorted}");
            }
            // the user's own settings: GO Pokémon excluded - a spot only GO ones could fill says they're in HOME but left out
            var go = new ShinyForge.Services.HomeSorter.HomeSorterOptions { LivingDexStartBox = 2, RejectBoxStart = 104, RejectBoxEnd = 300, LivingDexStyle = "ajp_living_form", ShinyDex = true, ExcludeGo = true };
            var gc = ShinyForge.Services.HomeSorter.HomeMemoryCheck.Run(go);
            var lines = gc.Text.Split('\n').ToList();
            var li = lines.FindIndex(l => l.Contains("in HOME but left out (from Pokémon GO"));
            Check(li > 0 && lines[li - 1].StartsWith("• "), "from memory: a GO-only spot says it's in HOME but left out -> " + (li > 0 ? (lines[li - 1] + " |" + lines[li]).Trim() : "none"));
            Console.WriteLine("   " + string.Join("\n   ", gc.Text.Split('\n').Take(6)));
            ShinyForge.Services.HomeSorter.HomeSorterRunner.OutputDirOverride = before;
        }
    }

    // ---- CRC32C matches the board's (software table = SSE4.2 instruction; known value of "123456789" with ~0 seed and final ~)
    var crc = ~ShinyForge.Services.HomeSorter.PaBotBase2.Crc32C(0xFFFFFFFF, "123456789"u8);
    Check(crc == 0xE3069283, $"CRC32C check value {crc:X8}");
}
// Event files folder (Project Pokémon's Event Gallery, one folder per game): its cards join PKHeX's event database and the
// trade bot's catalogue, legal by PKHeX. Args: eventfiles [root=<folder>] (default D:\ShinyForge Files\Pokemon Event Files).
// Run it on its own: the catalogue is read once per process.
if (tests.Contains("nightly"))
{
    // run from a portable copy (portable.flag next to SelfTest.exe) so the PKHeX library folder is the test's own Data folder;
    // args after the mode: the PKHeX.Core.dll to serve as the nightly
    Console.WriteLine("== PKHeX nightly: download, checksum, library check ==");
    var dllPath = args.SkipWhile(a => a != "nightly").Skip(1).FirstOrDefault(File.Exists);
    if (!AppPaths.IsPortable || dllPath == null) Check(false, "needs portable.flag next to SelfTest.exe and a PKHeX.Core.dll after 'nightly'");
    else
    {
        var dllBytes = File.ReadAllBytes(dllPath);
        var good = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dllBytes)).ToLowerInvariant();
        var shaServed = good;
        var listener = new System.Net.HttpListener();
        var port = 47000 + Random.Shared.Next(1000);
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var served = 0;
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                System.Net.HttpListenerContext c;
                try { c = await listener.GetContextAsync(); } catch { break; }
                var body = c.Request.Url!.AbsolutePath.EndsWith("nightly.json")
                    ? System.Text.Encoding.UTF8.GetBytes($"{{\"commit\":\"86d58ed{new string('0', 33)}\",\"date\":\"2026-12-12T08:31:29Z\",\"sha256\":\"{shaServed}\"}}")
                    : dllBytes;
                if (!c.Request.Url.AbsolutePath.EndsWith("nightly.json")) Interlocked.Increment(ref served);
                c.Response.OutputStream.Write(body); c.Response.Close();
            }
        });
        PkhexLibrary.NightlyBase = $"http://127.0.0.1:{port}/";
        try
        {
            shaServed = new string('a', 64);
            var bad = "";
            try { await PkhexLibrary.InstallNightly(_ => { }); } catch (IOException e) { bad = e.Message; }
            Check(bad.Contains("checksum"), "a download whose checksum doesn't match is refused");
            shaServed = good;
            var said = await PkhexLibrary.InstallNightly(s => Console.WriteLine("   " + s));
            Console.WriteLine("   " + said);
            Check(said.Contains("downloaded and checked") && File.Exists(Path.Combine(PkhexLibrary.Folder, "PKHeX.Core.dll")),
                  "the nightly passes ShinyForge's library check and waits for the next start");
            Check(PkhexLibrary.NightlyStatus().Contains("86d58ed"), "the settings window names it: " + PkhexLibrary.NightlyStatus());
            var before = served;
            var again = await PkhexLibrary.InstallNightly(_ => { });
            Check(served == before && again.Contains("downloaded and checked"), "the same nightly again: not downloaded or checked twice");
        }
        finally { listener.Stop(); }
    }
}

if (tests.Contains("sfevents"))
{
    Console.WriteLine("== ShinyForge's own event cards (the repository's events folder) ==");
    Check(ShinyForgeEvents.MapPath("Legends Z-A/Some Gift.wa9") == Path.Combine(EventGallery.ZA, "ShinyForge Events", "Some Gift.wa9")
          && ShinyForgeEvents.MapPath("x.wc9") == Path.Combine(EventGallery.SV, "ShinyForge Events", "x.wc9")
          && ShinyForgeEvents.MapPath("README.md") == null && ShinyForgeEvents.MapPath("Legends Z-A/notes.txt") == null,
          "cards go in their game's ShinyForge Events folder by card type; other files are left out");
    var blobFile = Path.Combine(work, "blob.txt");
    File.WriteAllText(blobFile, "hello\n");
    Check(ShinyForgeEvents.BlobSha(blobFile) == "ce013625030ba8dba906f756967f9e9ca394464a", "a file's git blob hash matches GitHub's (unchanged cards aren't downloaded again)");
    var sfRoot = Path.Combine(work, "sf-events");
    if (Directory.Exists(sfRoot)) Directory.Delete(sfRoot, true);
    var gone = Path.Combine(EventGallery.ZA, "ShinyForge Events", "removed from the repo.wa9");
    var mine = Path.Combine(EventGallery.ZA, "my own card.wa9");
    foreach (var f in new[] { gone, mine }) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(sfRoot, f))!); File.WriteAllText(Path.Combine(sfRoot, f), "x"); }
    File.WriteAllText(Path.Combine(sfRoot, ShinyForgeEvents.StateFile),
        System.Text.Json.JsonSerializer.Serialize(new EventGalleryState { Commit = "old", Files = new() { gone } }));
    try
    {
        using var http = WebClients.Make(TimeSpan.FromMinutes(1), githubJson: false);
        var latest = await ShinyForgeEvents.LatestAsync(http);
        var said = await ShinyForgeEvents.UpdateAsync(s => Console.WriteLine("   " + s), sfRoot);
        var st = ShinyForgeEvents.ReadState(sfRoot);
        Console.WriteLine($"   {ShinyForgeEvents.Status}");
        if (latest == null)
            Check(said == null && File.Exists(Path.Combine(sfRoot, gone)), "no events folder on GitHub yet: nothing downloaded or removed");
        else
        {
            Check(st?.Commit == latest.Value.Commit && !File.Exists(Path.Combine(sfRoot, gone)) && File.Exists(Path.Combine(sfRoot, mine))
                  && st.Files.All(f => File.Exists(Path.Combine(sfRoot, f))),
                  $"the events folder on GitHub ({st?.Files.Count} cards): a card removed there is removed here, the user's own card stays");
            Check(await ShinyForgeEvents.UpdateAsync(_ => { }, sfRoot) == null, "second check: up to date, nothing downloaded");
        }
    }
    catch (Exception e) { Check(false, "ShinyForge events check: " + e.Message); }
    // the whole download for real: a folder of real cards on GitHub (Project Pokémon's Legends Z-A folder) stands in for ours
    var (repoWas, folderWas, branchWas) = (ShinyForgeEvents.Repo, ShinyForgeEvents.RepoFolder, ShinyForgeEvents.Branch);
    (ShinyForgeEvents.Repo, ShinyForgeEvents.RepoFolder, ShinyForgeEvents.Branch) = (EventGallery.Repo, "Released/Gen 9/ZA", "master");
    try
    {
        var real = Path.Combine(work, "sf-events-real");
        if (Directory.Exists(real)) Directory.Delete(real, true);
        var said = await ShinyForgeEvents.UpdateAsync(_ => { }, real);
        var st = ShinyForgeEvents.ReadState(real);
        var dir = Path.Combine(real, EventGallery.ZA, ShinyForgeEvents.SubFolder);
        var cards = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.wa9") : Array.Empty<string>();
        var readable = cards.Count(f => { try { return MysteryGift.GetMysteryGift(File.ReadAllBytes(f), ".wa9") != null; } catch { return false; } });
        Check(said != null && st != null && st.Files.Count == cards.Length && cards.Length > 0 && readable == cards.Length,
              $"a real card folder downloads into the game's ShinyForge Events folder ({cards.Length} Z-A cards, all readable by PKHeX)");
        var one = cards[0];
        File.WriteAllText(one, "damaged");
        var rel = Path.GetRelativePath(real, one);
        var s2 = ShinyForgeEvents.ReadState(real)!; s2.Commit = "older"; s2.Files.Add(Path.Combine(EventGallery.ZA, ShinyForgeEvents.SubFolder, "gone.wa9"));
        File.WriteAllText(Path.Combine(real, EventGallery.ZA, ShinyForgeEvents.SubFolder, "gone.wa9"), "x");
        File.WriteAllText(Path.Combine(real, ShinyForgeEvents.StateFile), System.Text.Json.JsonSerializer.Serialize(s2));
        var again = await ShinyForgeEvents.UpdateAsync(_ => { }, real);
        Check(again != null && MysteryGift.GetMysteryGift(File.ReadAllBytes(one), ".wa9") != null
              && !File.Exists(Path.Combine(real, EventGallery.ZA, ShinyForgeEvents.SubFolder, "gone.wa9")),
              "a newer folder: a changed card is downloaded again, a card no longer there is removed");
        Check(await ShinyForgeEvents.UpdateAsync(_ => { }, real) == null, "then up to date: nothing downloaded");
    }
    catch (Exception e) { Check(false, "real card folder: " + e.Message); }
    finally { (ShinyForgeEvents.Repo, ShinyForgeEvents.RepoFolder, ShinyForgeEvents.Branch) = (repoWas, folderWas, branchWas); }
}

if (tests.Contains("eventfiles"))
{
    var root = args.FirstOrDefault(a => a.StartsWith("root="))?[5..] ?? Path.Combine(devFiles, ShinyForge.Services.EventTrade.EventFiles.RootName);
    var oldRoot = AppSettings.Current.EventFilesRoot;
    AppSettings.Current.EventFilesRoot = root;
    try
    {
        var folders = ShinyForge.Services.EventTrade.EventFiles.CardFolders(root);
        Check(folders.Length > 0 && !folders.Any(f => f.Contains(Path.DirectorySeparatorChar + "_") || f.Contains("Raid Events") || f.Contains("Outbreak") || f.Contains("Wild Area")),
            $"event files: {folders.Length} card folders, none from '_' folders or raid / outbreak data");
        var cardFiles = folders.Sum(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories)
            .Count(x => Path.GetExtension(x).ToLowerInvariant() is ".pcd" or ".pgt" or ".wc4" or ".pgf" or ".wc5full" or ".wc6" or ".wc6full" or ".wc7" or ".wc7full" or ".wb7" or ".wb7full" or ".wc8" or ".wb8" or ".wa8" or ".wc9" or ".wa9"));
        var builtIn = EventCatalog.All.Count;   // loads the folder too
        var external = ShinyForge.Services.EventTrade.EventFiles.All().ToHashSet();
        Check(ShinyForge.Services.EventTrade.EventFiles.Loaded > cardFiles / 2,
            $"PKHeX read {ShinyForge.Services.EventTrade.EventFiles.Loaded} cards (incl. sub-folders) from {cardFiles} card files");
        var added = EventCatalog.All.Where(e => external.Contains(e.Gift)).ToList();
        var builtInKeys = EventCatalog.All.Where(e => !external.Contains(e.Gift)).Select(e => e.Key + "|" + e.Title).ToHashSet();
        Console.WriteLine($"   catalogue: {builtIn} event Pokémon; {added.Count} of them only in the event files folder");
        foreach (var v in TradeGames.EventGames)
        {
            var tr = new SimpleTrainerInfo(v) { OT = "Forge", TID16 = 12345, SID16 = 54321, Language = 2 };
            var mine = EventCatalog.For(v, new EventFilter()).Where(e => external.Contains(e.Gift)).ToList();
            int legal = 0;
            string firstWhy = "";
            foreach (var e in mine.Take(40))
                if (EventCatalog.Generate(e, v, tr, EventCatalog.LanguageFor(e, new EventFilter()), out var why) is { } pk && new LegalityAnalysis(pk).Valid) legal++;
                else if (firstWhy.Length == 0) firstWhy = why;
            if (firstWhy.Length > 0) Console.WriteLine("     why not: " + firstWhy);
            Console.WriteLine($"   {TradeGames.Name(v)}: {mine.Count} cards only in the folder, {legal} of the first {Math.Min(40, mine.Count)} generate legal" +
                              (mine.Count > 0 ? $" (e.g. {mine[0]})" : ""));
            // cards newer than this PKHeX (or PKHeX's own "fix" copies) can fail - Generate returns null and they're never offered
            Check(mine.All(e => !builtInKeys.Contains(e.Key + "|" + e.Title)), $"{TradeGames.Name(v)}: no folder card repeats one PKHeX already has");
        }
    }
    finally { AppSettings.Current.EventFilesRoot = oldRoot; }
}
// Event Gallery download / update (real GitHub, ~25 MB): sorting per game, up-to-date check, the user's own files kept,
// files a newer gallery dropped removed, the trade bot's catalogue reloaded. Args: eventgallery [root=<folder>].
if (tests.Contains("eventgallery"))
{
    Check(EventGallery.MapPath("Released/Gen 9/ZA/Wondercards/HOME Simulated/9034 ZA - Simulated HOME Shiny Volcanion.wa9")
          == Path.Combine(EventGallery.ZA, "Wondercards", "HOME Simulated", "9034 ZA - Simulated HOME Shiny Volcanion.wa9")
          && EventGallery.MapPath("Released/Gen 8/HOME Simulated WCs/x.wb8") == Path.Combine(EventGallery.BDSP, "HOME Simulated Wondercards", "x.wb8")
          && EventGallery.MapPath("Released/Gen 3/ENG/Aura Mew/a.pk3") == Path.Combine(EventGallery.G3, "ENG", "Aura Mew", "a.pk3")
          && EventGallery.MapPath("Released/Gen 10/NewGame/Wondercards/a.wc10") == Path.Combine(EventGallery.Other, "Gen 10", "NewGame", "Wondercards", "a.wc10")
          && EventGallery.MapPath("Unreleased/Gen 4/x.pk4") == Path.Combine(EventGallery.Unreleased, "Gen 4", "x.pk4")
          && EventGallery.MapPath("PKHeX Legality/0146 SWSH - Fix.wc8") == Path.Combine(EventGallery.SWSH, "PKHeX Legality Fixes", "0146 SWSH - Fix.wc8")
          && EventGallery.MapPath("PKHeX Legality/README.md") == null && EventGallery.MapPath(".gitignore") == null,
        "gallery paths go to the right game folders (Shiny Volcanion -> Legends Z-A, HOME .wb8 -> BDSP, new games -> Other Events)");

    // a deep folder on purpose: gallery paths are long (Japanese event names), so this also tests paths over 260 characters
    var root = args.FirstOrDefault(a => a.StartsWith("root="))?[5..]
               ?? Path.Combine(work, "gallery", new string('g', 120), "Pokemon Event Files");
    if (Directory.Exists(root)) Directory.Delete(root, true);
    Directory.CreateDirectory(Path.Combine(root, EventGallery.SV));
    var mine = Path.Combine(root, EventGallery.SV, "my own card.wc9");
    File.WriteAllBytes(mine, new byte[] { 1, 2, 3 });
    var oldAppRoot = AppSettings.Current.EventFilesRoot;
    AppSettings.Current.EventFilesRoot = root;
    try
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var said = await EventGallery.UpdateAsync(s => { if (!s.Contains("MB")) Console.WriteLine("   " + s); });
        var st = EventGallery.ReadState(root);
        Console.WriteLine($"   {said} in {sw.Elapsed.TotalSeconds:N0} s");
        Check(st != null && st.Files.Count > 15000 && st.Commit.Length == 40, $"gallery downloaded: {st?.Files.Count} files, commit {st?.Commit[..7]}");
        var volc = Path.Combine(root, EventGallery.ZA, "Wondercards", "HOME Simulated", "9034 ZA - Simulated HOME Shiny Volcanion.wa9");
        Check(File.Exists(volc), "Shiny Volcanion card is in the Legends Z-A folder");
        Check(st!.Files.Any(f => Path.Combine(root, f).Length > 260) && st.Files.All(f => File.Exists(Path.Combine(root, f))),
            $"every file written, also past 260 characters (longest {st.Files.Max(f => Path.Combine(root, f).Length)})");
        Check(EventFiles.Loaded > 4000, $"trade bot reads {EventFiles.Loaded} cards from it");
        var volcEntry = EventCatalog.For(PKHeX.Core.GameVersion.ZA, new EventFilter()).FirstOrDefault(e => e.Species == 721 && e.Shiny);
        Check(volcEntry != null, "Legends Z-A trade bot lists Shiny Volcanion");
        if (volcEntry != null)
        {
            var tr = new PKHeX.Core.SimpleTrainerInfo(PKHeX.Core.GameVersion.ZA) { OT = "Forge", TID16 = 12345, SID16 = 54321, Language = 2 };
            var pk = EventCatalog.Generate(volcEntry, PKHeX.Core.GameVersion.ZA, tr, EventCatalog.LanguageFor(volcEntry, new EventFilter()), out var why);
            Console.WriteLine($"   Shiny Volcanion ({volcEntry}, from {(EventFiles.All().Contains(volcEntry.Gift) ? "the event files" : "PKHeX's own database")}): " +
                              (pk != null ? "legal, tradeable" : "not legal with this PKHeX: " + why));
        }
        Check(await EventGallery.UpdateAsync(_ => { }) == null, "second check: already up to date, nothing downloaded");

        // a newer gallery that no longer has a file: it goes, the user's own card stays
        var gone = Path.Combine(EventGallery.SV, "removed upstream.wc9");
        File.WriteAllBytes(Path.Combine(root, gone), new byte[] { 9 });
        st.Files.Add(gone);
        st.Commit = new string('0', 40);
        File.WriteAllText(Path.Combine(root, EventGallery.StateFile), System.Text.Json.JsonSerializer.Serialize(st));
        Check(await EventGallery.UpdateAsync(_ => { }) != null, "an older commit in the folder is updated");
        Check(!File.Exists(Path.Combine(root, gone)) && File.Exists(mine), "file the gallery dropped is removed; the user's own card is kept");
    }
    finally { AppSettings.Current.EventFilesRoot = oldAppRoot; }
}
// Event distribution trade bot: the catalogue's game / region filters, PKHeX legality of what it offers, the Link Trade code
// presses. Offline - no Switch needed.
if (tests.Contains("events"))
{
    var cat = EventCatalog.All;
    Check(cat.Count > 1000, $"event catalogue: {cat.Count} event Pokémon cards from PKHeX's database");
    var none = new EventFilter();
    bool IsShinyMascot(EventEntry e, ushort species) => e.Species == species && e.Shiny;
    var violet = EventCatalog.For(GameVersion.VL, none);
    var scarlet = EventCatalog.For(GameVersion.SL, none);
    // PKHeX's cards: Shiny Koraidon is received in Violet, Shiny Miraidon in Scarlet (RestrictVersion) - the bot follows the card
    Check(violet.Any(e => IsShinyMascot(e, 1007)) && !violet.Any(e => IsShinyMascot(e, 1008)),
        $"Violet bot offers the Violet card (shiny Koraidon) but not the Scarlet one (shiny Miraidon): {string.Join(", ", violet.Where(e => e.Species is 1007 or 1008 && e.Shiny).Select(e => e.SpeciesName))}");
    Check(scarlet.Any(e => IsShinyMascot(e, 1008)) && !scarlet.Any(e => IsShinyMascot(e, 1007)),
        $"Scarlet bot offers shiny Miraidon but not shiny Koraidon: {string.Join(", ", scarlet.Where(e => e.Species is 1007 or 1008 && e.Shiny).Select(e => e.SpeciesName))}");
    Check(EventCatalog.For(GameVersion.SW, none).All(e => e.Gift is WC8) && EventCatalog.For(GameVersion.BD, none).All(e => e.Gift is WB8)
          && EventCatalog.For(GameVersion.PLA, none).All(e => e.Gift is WA8) && EventCatalog.For(GameVersion.ZA, none).All(e => e.Gift is WA9),
        "every game only gets its own cards (Sword: WC8, BDSP: WB8, Legends: Arceus: WA8, Z-A: WA9)");
    var swOnly = EventCatalog.For(GameVersion.SW, none).Where(e => !EventCatalog.CanBeReceivedBy(e, GameVersion.SH)).ToList();
    Console.WriteLine($"   Sword-only cards: {swOnly.Count} ({string.Join(", ", swOnly.Take(4))})");

    // a ticked region = its own events + the worldwide ones, never another region's own (in every game that has events)
    var jpn = new EventFilter { Regions = { EventRegion.Japan } };
    var jpnSv = EventCatalog.For(GameVersion.SL, jpn).Concat(EventCatalog.For(GameVersion.VL, jpn)).ToList();
    var jpnOnly = jpnSv.Where(e => !e.Worldwide).ToList();
    Check(jpnOnly.Count > 0 && jpnOnly.All(e => e.Regions.Contains(EventRegion.Japan)) && jpnSv.Any(e => e.Worldwide)
          && jpnSv.All(e => EventCatalog.LanguageFor(e, jpn) == 1),
        $"Japanese filter (Scarlet/Violet): {jpnOnly.Count} Japanese distributions plus {jpnSv.Count - jpnOnly.Count} worldwide, every copy in Japanese (e.g. {jpnOnly.FirstOrDefault()})");
    var wrong = new List<string>();
    var missing = new List<string>();
    foreach (var v in TradeGames.EventGames)
    {
        var all = EventCatalog.For(v, new EventFilter());
        foreach (var r in EventRegions.All)
        {
            var shown = EventCatalog.For(v, new EventFilter { Regions = { r } });
            var keys = shown.Select(e => e.Key + e.Title + string.Join(",", e.Languages)).ToHashSet();
            wrong.AddRange(shown.Where(e => !e.Worldwide && !e.Regions.Contains(r)).Select(e => $"{TradeGames.Name(v)} {EventRegions.Short(r)}: {e}"));
            missing.AddRange(all.Where(e => (e.Worldwide || e.Regions.Contains(r)) && !keys.Contains(e.Key + e.Title + string.Join(",", e.Languages)))
                                .Select(e => $"{TradeGames.Name(v)} {EventRegions.Short(r)} lacks {e}"));
        }
    }
    var worldCount = TradeGames.EventGames.Sum(v => EventCatalog.For(v, new EventFilter()).Count(e => e.Worldwide));
    Check(wrong.Count == 0 && missing.Count == 0 && worldCount > 0,
        $"every game, every region: only that region's events + all {worldCount} worldwide ones" +
        (wrong.Count + missing.Count > 0 ? ": " + string.Join("; ", wrong.Concat(missing).Take(5)) : ""));
    var engVl = EventCatalog.For(GameVersion.VL, new EventFilter { Regions = { EventRegion.International } });
    Check(!engVl.Any(e => e.Languages.SequenceEqual(new[] { 1 }) || e.Languages.SequenceEqual(new[] { 8 })) && engVl.Any(e => e.Worldwide),
        $"American / International (Violet): {engVl.Count} events, no Japan-only or Korea-only ones");
    var eng = new EventFilter { Regions = { EventRegion.International } };
    Check(EventCatalog.For(GameVersion.VL, eng).All(e => e.Languages.Contains(2)), "American/International filter: every card exists in English");
    Check(EventCatalog.For(GameVersion.VL, new EventFilter { ShinyOnly = true }).All(e => e.Shiny), "shiny-only filter");
    Check(EventCatalog.For(GameVersion.VL, new EventFilter { Search = "koraidon" }).All(e => e.SpeciesName == "Koraidon" || e.Title.Contains("Koraidon")), "search by species");

    // what the bot would trade: generated for a trainer, legal by PKHeX, in the chosen language
    var trainer = new SimpleTrainerInfo(GameVersion.VL) { OT = "Forge", TID16 = 12345, SID16 = 54321, Language = 2 };
    if (jpnSv.FirstOrDefault(e => EventCatalog.CanBeReceivedBy(e, GameVersion.VL)) is { } jp)
    {
        var pk = EventCatalog.Generate(jp, GameVersion.VL, trainer, EventCatalog.LanguageFor(jp, jpn), out var why);
        Check(pk != null && pk.Language == 1 && new LegalityAnalysis(pk).Valid, $"Japanese-only card made legal in Japanese: {jp} -> {(pk == null ? why : $"lang {pk.Language}, OT {pk.OriginalTrainerName}")}");
    }
    foreach (var v in new[] { GameVersion.SW, GameVersion.SH, GameVersion.BD, GameVersion.SP, GameVersion.PLA, GameVersion.SL, GameVersion.VL, GameVersion.ZA, GameVersion.GP, GameVersion.GE })
    {
        var tr = new SimpleTrainerInfo(v) { OT = "Forge", TID16 = 12345, SID16 = 54321, Language = 2 };
        var list = EventCatalog.For(v, none);
        int legal = 0;
        var bad = new List<string>();
        foreach (var e in list)
        {
            var pk = EventCatalog.Generate(e, v, tr, EventCatalog.LanguageFor(e, none), out var why);
            if (pk != null && new LegalityAnalysis(pk).Valid && pk.Species == e.Species) legal++;
            else bad.Add($"{e}: {why}");
        }
        // PKHeX itself can't make a few cards legal (e.g. three Z-A HOME gifts on 26.10.18) - those are skipped, never offered
        Check(list.Count > 0 && legal * 3 >= list.Count * 2, $"{TradeGames.Name(v)}: {legal} of {list.Count} events generate legal (the rest are never offered)");
        foreach (var b in bad.Take(3)) Console.WriteLine("     skipped " + b);
    }
    Check(!TradeGames.For(GameVersion.X).CanTrade && !TradeGames.For(GameVersion.HG).CanTrade && TradeGames.For(GameVersion.GP).CanTrade
          && TradeGames.For(GameVersion.VL).CanTrade && TradeGames.For(GameVersion.SW).CanTrade && TradeGames.For(GameVersion.ZA).CanTrade,
        "trade support: Switch games (Let's Go through the board) yes, 3DS / DS no");
    // local wireless (offline) = the ESP32 board with pokeldn: every Switch game it trades in, Let's Go included; online = sys-botbase
    Check(new[] { GameVersion.SW, GameVersion.SH, GameVersion.BD, GameVersion.SP, GameVersion.PLA, GameVersion.SL, GameVersion.VL, GameVersion.ZA, GameVersion.GP, GameVersion.GE }
              .All(v => TradeGames.For(v).Board && BoardDistributor.HostFor(v) != null)
          && !TradeGames.For(GameVersion.GP).Online && TradeGames.For(GameVersion.VL).Online && !new EventTradeOptions().Online,
        "local wireless through the board is the default and covers SwSh, BDSP, PLA, SV, Z-A and Let's Go; online stays sys-botbase");
    Check(BoardDistributor.CodeText(GameVersion.PLA, new EventTradeOptions(), null) == "0000 0000" && BoardDistributor.CodeText(GameVersion.SW, new EventTradeOptions(), 48261937) == "4826 1937"
          && BoardDistributor.CodeText(GameVersion.VL, new EventTradeOptions(), 48261937) == "no Link Code" && BoardDistributor.CodeText(GameVersion.GP, new EventTradeOptions(), null) == "pikachu, pikachu, pikachu",
        "board link codes per game (PLA default 0000 0000, SV none, Let's Go pictures)");
    Check(BoardDistributor.UnusedCode(GameVersion.VL, 48261937) is { } svWarn && svWarn.Contains("4826 1937") && svWarn.Contains("Scarlet and Violet") && BoardDistributor.UnusedCode(GameVersion.SL, 48261937) == svWarn && BoardDistributor.UnusedCode(GameVersion.VL, null) == null
          && BoardDistributor.UnusedCode(GameVersion.SW, 48261937) == null && BoardDistributor.UnusedCode(GameVersion.PLA, 48261937) == null && BoardDistributor.UnusedCode(GameVersion.GP, 48261937) == null,
        "a Link Code set for Scarlet/Violet board trades (which search without one) is warned about; games that use the code aren't");
    // the files pokeldn writes per trade: FILE, FILE-2, FILE-3 (BDSP: PREFIX_1, PREFIX_2) -> trades in order
    var recvDir = Directory.CreateDirectory(Path.Combine(work, "board-received")).FullName;
    foreach (var f in Directory.GetFiles(recvDir)) File.Delete(f);
    foreach (var n in new[] { "sv-1.pk9", "sv-1-3.pk9", "sv-1-2.pk9", "sv-10.pk9", "bdsp-1_2.pb8", "bdsp-1_1.pb8" }) File.WriteAllText(Path.Combine(recvDir, n), "x");
    var svFiles = BoardDistributor.ReceivedFiles(Path.Combine(recvDir, "sv-1.pk9"), BoardDistributor.HostFor(GameVersion.VL)!).Select(Path.GetFileName).ToList();
    var bdFiles = BoardDistributor.ReceivedFiles(Path.Combine(recvDir, "bdsp-1"), BoardDistributor.HostFor(GameVersion.BD)!).Select(Path.GetFileName).ToList();
    Check(svFiles.SequenceEqual(new[] { "sv-1.pk9", "sv-1-2.pk9", "sv-1-3.pk9" }) && bdFiles.SequenceEqual(new[] { "bdsp-1_1.pb8", "bdsp-1_2.pb8" }),
        $"received files counted as trades in order: {string.Join(" ", svFiles)} | {string.Join(" ", bdFiles)}");
    Check(TradeGames.FromGameId("sw_violet") == GameVersion.VL && TradeGames.FromGameId("sw_sword") == GameVersion.SW, "game page -> version");

    // Link Trade code presses walk the number pad to the right digits (pad: 1-9 in rows, 0 below; from 0, up -> 8)
    var codesOk = true;
    foreach (var code in new[] { 0, 12345678, 90909090, 10000001, 99999999, 73914620 }.Concat(Enumerable.Range(0, 200).Select(_ => Random.Shared.Next(0, 100_000_000))))
    {
        int r = 0, c = 0; // on 1
        var typed = "";
        foreach (var b in TradeRoutine.CodePresses(code))
        {
            if (b == "A") { typed += r == 3 ? "0" : (r * 3 + c + 1).ToString(); continue; }
            if (r == 3) { if (b == "DUP") { r = 2; c = 1; } continue; }
            if (b == "DDOWN") { r++; if (r == 3) c = 1; }
            else if (b == "DUP") r--;
            else if (b == "DRIGHT") c++;
            else if (b == "DLEFT") c--;
            if (r < 0 || c < 0 || c > 2 || r > 3) { codesOk = false; break; }
        }
        if (typed != code.ToString("00000000")) { codesOk = false; Console.WriteLine($"   code {code:00000000} typed as {typed}"); }
    }
    Check(codesOk, "Link Trade code presses type every code correctly");
}

// Touch trades and giveaways for the trade bot: trade evolutions from PKHeX's evolution data, the RoCs-PC folders of every game,
// random legal giveaways per game. Offline - no Switch or board needed.
if (tests.Contains("touchtrade"))
{
    PKM Mon(PKM pk, ushort species, int item = 0) { pk.Species = species; pk.HeldItem = item; return pk; }
    var haunterSv = TradeEvolution.Check(Mon(new PK9(), 93), GameVersion.VL, botIsGame: true);
    Check(haunterSv is { ByTrade: true, OnBot: true, OnPlayer: true, IntoSpecies: 94 }, $"Violet, sys-botbase: Haunter evolves into Gengar on the bot ({haunterSv.Why})");
    var haunterBoard = TradeEvolution.Check(Mon(new PK9(), 93), GameVersion.VL, botIsGame: false);
    Check(haunterBoard is { ByTrade: true, OnBot: false, OnPlayer: true }, $"Violet, ESP32 board: Haunter goes back as it came, evolves on the player's screen ({haunterBoard.Why})");
    var everstone = TradeEvolution.Check(Mon(new PK9(), 75, TradeEvolution.Everstone), GameVersion.SL, botIsGame: true);
    Check(everstone is { ByTrade: true, OnBot: false, OnPlayer: false }, $"Graveler holding an Everstone evolves nowhere ({everstone.Why})");
    var metalCoat = Array.IndexOf(GameInfo.Strings.itemlist, "Metal Coat");
    var onix = TradeEvolution.Check(Mon(new PK8(), 95), GameVersion.SW, botIsGame: true);
    var onixCoat = TradeEvolution.Check(Mon(new PK8(), 95, metalCoat), GameVersion.SW, botIsGame: true);
    Check(onix is { ByTrade: true, OnBot: false, OnPlayer: false } && onixCoat is { OnBot: true, IntoSpecies: 208 },
        $"Sword: Onix needs a Metal Coat ({onix.Why} | {onixCoat.Why})");
    var karrablast = TradeEvolution.Check(Mon(new PK8(), 588), GameVersion.SH, botIsGame: true, botOffered: 616);
    var karrablastAlone = TradeEvolution.Check(Mon(new PK8(), 588), GameVersion.SH, botIsGame: true, botOffered: 25);
    Check(karrablast is { OnBot: true, IntoSpecies: 589 } && karrablastAlone is { ByTrade: true, OnBot: false },
        $"Shield: Karrablast only evolves traded for Shelmet ({karrablast.Why} | {karrablastAlone.Why})");
    var pikachu = TradeEvolution.Check(Mon(new PK9(), 25), GameVersion.SL, botIsGame: true);
    var egg = Mon(new PK9(), 93);
    egg.IsEgg = true;
    Check(!pikachu.ByTrade && !TradeEvolution.Check(egg, GameVersion.SL, botIsGame: true).ByTrade, $"no trade evolution: Pikachu ({pikachu.Why}), an Egg");
    // Legends: Arceus has the Linking Cord, but a trade still evolves Kadabra (PKHeX keeps both ways)
    var laKadabra = TradeEvolution.Check(Mon(new PA8(), 64), GameVersion.PLA, botIsGame: true);
    Check(laKadabra is { ByTrade: true, OnBot: true, IntoSpecies: 65 }, $"Legends: Arceus: Kadabra evolves by trade too ({laKadabra.Why})");
    var haunter = TradeEvolution.Check(Mon(new PB7(), 93), GameVersion.GP, botIsGame: true);
    var bdHaunter = TradeEvolution.Check(Mon(new PB8(), 93), GameVersion.BD, botIsGame: false);
    var zaHaunter = TradeEvolution.Check(Mon(new PA9(), 93), GameVersion.ZA, botIsGame: true);
    Check(haunter is { ByTrade: true, IntoSpecies: 94 } && bdHaunter is { ByTrade: true, OnPlayer: true }, $"Let's Go and BDSP: Haunter evolves by trade ({haunter.Why} | {bdHaunter.Why})");
    Console.WriteLine($"   Legends: Z-A Haunter: {zaHaunter.Why}");

    // RoCs-PC: every ShinyForge game has its folders, and they all exist in the real collection
    var games = GameCatalog.All.Where(g => !g.AutomationOnly).ToList();
    var unmapped = games.Where(g => !Giveaways.Abbreviations.Values.Any(ids => ids.Contains(g.Id))).Select(g => g.Id).ToList();
    Check(unmapped.Count == 0, $"every one of {games.Count} games has a RoCs-PC abbreviation" + (unmapped.Count > 0 ? ": missing " + string.Join(", ", unmapped) : ""));
    var outer = Path.Combine(devFiles, "RoCs-PC-master");
    var rocsRoot = Giveaways.Normalize(outer);
    Check(rocsRoot != null && Giveaways.Normalize(rocsRoot) == rocsRoot && Giveaways.Normalize(work) == null,
        $"RoCs-PC folder found from the zip's outer folder or the inner one ({rocsRoot})");
    if (rocsRoot != null)
    {
        // each game's folders in the real collection: its Collection, RNG & Shiny and Events folders, by the folder's number
        var expectFolders = new Dictionary<string, string>
        {
            ["gb_red"] = "02", ["gbc_gold"] = "04", ["gba_ruby"] = "05 08", ["gba_firered"] = "06 08", ["sw_frlg_fr"] = "06 08",
            ["nds_diamond"] = "09 11 12", ["nds_heartgold"] = "10 11 12", ["nds_black"] = "14 16 17", ["nds_black2"] = "15 16 17",
            ["3ds_x"] = "19 21 22", ["3ds_or"] = "20 21 22", ["3ds_sun"] = "24 26 27", ["3ds_usun"] = "25 26 27", ["sw_lge"] = "29 30",
            ["sw_sword"] = "31 32 37", ["sw_bd"] = "33 34 37", ["sw_pla"] = "35 36 37", ["sw_violet"] = "38 39 40", ["sw_za"] = "41 42 43",
        };
        string Numbers(string id) => string.Join(" ", Giveaways.Folders(rocsRoot, id).Select(d => Path.GetFileName(d)[..2]));
        var wrongDirs = games.Select(g => (g.Id, Got: Numbers(g.Id), Want: expectFolders[Giveaways.Abbreviations.Values.First(ids => ids.Contains(g.Id)).First(expectFolders.ContainsKey)]))
            .Where(x => x.Got != x.Want).Select(x => $"{x.Id}: {x.Got} (should be {x.Want})").ToList();
        Check(wrongDirs.Count == 0, $"every game reads its Collection, RNG & Shiny and Events folders (Violet: {Numbers("sw_violet")}, Z-A: {Numbers("sw_za")}, Sword: {Numbers("sw_sword")})"
            + (wrongDirs.Count > 0 ? ": " + string.Join("; ", wrongDirs) : ""));

        // nothing left out: every file of the game's format in those folders can be ticked, and a shared folder gives each game only its own
        foreach (var (v, ext) in new[] { (GameVersion.VL, ".pk9"), (GameVersion.ZA, ".pa9"), (GameVersion.SW, ".pk8"), (GameVersion.BD, ".pb8"), (GameVersion.PLA, ".pa8"), (GameVersion.GP, ".pb7") })
        {
            var id = Giveaways.GameIdOf(v)!;
            var started = DateTime.Now;
            var list = GiveawayCatalog.For(rocsRoot, id, v);
            var all = Giveaways.Folders(rocsRoot, id).SelectMany(d => Directory.EnumerateFiles(d, "*" + ext, SearchOption.AllDirectories)).Where(f => !f.Contains(@"\Save Data\")).ToList();
            // only the chosen game's own, legal Pokémon: every file behind every line, checked from scratch
            var table = v switch { GameVersion.VL => (IPersonalTable)PersonalTable.SV, GameVersion.ZA => PersonalTable.ZA, GameVersion.SW => PersonalTable.SWSH, GameVersion.BD => PersonalTable.BDSP, GameVersion.PLA => PersonalTable.LA, _ => PersonalTable.GG };
            var gameDirs = Giveaways.Folders(rocsRoot, id);
            var listed = list.SelectMany(e => e.Files).Distinct().Select(f => (File: f, Pk: EntityFormat.GetFromBytes(File.ReadAllBytes(f), v.Context)!)).ToList();
            var wrong = listed.Where(x => x.Pk.Context != v.Context || !table.IsPresentInGame(x.Pk.Species, x.Pk.Form) || !new LegalityAnalysis(x.Pk).Valid
                                          || !gameDirs.Any(d => x.File.StartsWith(d + Path.DirectorySeparatorChar))).Select(x => Path.GetFileName(x.File)).ToList();
            var illegal = all.Where(f => !new LegalityAnalysis(EntityFormat.GetFromBytes(File.ReadAllBytes(f), v.Context)!).Valid).ToHashSet();
            var notLegal = GiveawayCatalog.NotLegal(rocsRoot, id, v);
            Check(wrong.Count == 0 && notLegal.Count == illegal.Count && listed.Count + illegal.Count == all.Count,
                $"{TradeGames.Name(v)}: only its own legal Pokémon are listed ({listed.Count} files; {notLegal.Count} not legal left out)" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong.Take(5)) : ""));
            // Kadabra, Haunter...: an Everstone keeps them from evolving in the trade. Let's Go, Legends: Arceus and Z-A have none to hold
            var evolve = listed.Where(x => !x.Pk.IsEgg && TradeEvolution.Check(x.Pk, v, botIsGame: false).OnPlayer).ToList();
            var noEverstone = v is GameVersion.GP or GameVersion.PLA or GameVersion.ZA;
            Check(noEverstone || evolve.Count == 0, $"  {(noEverstone ? $"no Everstone in this game: {evolve.Count} files evolve when traded" : "nothing evolves in the trade")}"
                + (!noEverstone && evolve.Count > 0 ? ": without an Everstone " + string.Join(", ", evolve.Select(x => Path.GetFileName(x.File))) : ""));
            var offered = list.Select(e => e.Files[0]).ToHashSet();
            var hidden = all.Where(f => !offered.Contains(f) && !illegal.Contains(f)).Select(f => (File: f, Pk: EntityFormat.GetFromBytes(File.ReadAllBytes(f), v.Context))).Where(x => x.Pk is { Species: > 0 })
                .Where(x => !offered.Any(o => Path.GetFileName(o) == Path.GetFileName(x.File))).ToList();
            var eventFiles = all.Where(f => f.Contains(" Events" + Path.DirectorySeparatorChar)).ToList();
            var refused = eventFiles.Select(f => (File: f, Ok: Giveaways.Load(f, v, out var no) != null, Why: no)).Where(x => !x.Ok).ToList();
            Check(hidden.Count == 0 && list.All(e => e.Files.All(f => !Path.GetExtension(f).StartsWith(".p") || Path.GetExtension(f) is ".pkm" || Path.GetExtension(f) == ext)) && (v == GameVersion.GP || eventFiles.Count > 0),
                $"{TradeGames.Name(v)}: all {all.Count - illegal.Count} legal {ext} files can be ticked ({list.Count} lines, {eventFiles.Count} event files, {eventFiles.Count - refused.Count} of them legal; {(DateTime.Now - started).TotalSeconds:0.0} s)"
                + (hidden.Count > 0 ? $"; hidden: {string.Join(", ", hidden.Take(5).Select(x => Path.GetFileName(x.File)))}" : ""));
            // Eggs: a line of their own that gives the Egg, and never part of random giveaways or the Pokédex trade
            var eggFiles = all.Where(f => EntityFormat.GetFromBytes(File.ReadAllBytes(f), v.Context) is { IsEgg: true }).ToList();
            var eggs = list.Where(e => e.Egg).ToList();
            var wantEggs = v switch { GameVersion.BD => 6, GameVersion.VL => 3, _ => 0 };
            var eggOptions = new EventTradeOptions { Game = v.ToString(), Pick = true, GiveawayFolder = outer };
            foreach (var e in eggs) eggOptions.PickedFor(v).Add(e.Key);
            var eggQueue = eggs.Count > 0 ? OfferQueue.Create(eggOptions, v, new SimpleTrainerInfo(v), _ => { }) : null;
            var eggsGiven = eggs.Select(_ => eggQueue!.Next()).ToList();
            Check(eggFiles.Count == wantEggs && eggs.Count == wantEggs && eggs.All(e => e.Label.Contains(" Egg")) && eggsGiven.All(g => g.Pk.IsEgg && new LegalityAnalysis(g.Pk).Valid)
                  && eggsGiven.Select(g => g.Pk.EncryptionConstant).Distinct().Count() == wantEggs
                  && eggFiles.All(f => Giveaways.Load(f, v, out _) == null) && DexTrade.PlanForms(rocsRoot, id, v).All(g => !g.Pk.IsEgg),
                $"  Eggs: {eggs.Count} of {eggFiles.Count} can be ticked and are given as Eggs ({string.Join(", ", eggs.Select(e => e.Label))}); giveaways and the Pokédex trade leave them out");
            foreach (var x in refused) Console.WriteLine($"     PKHeX refuses {Path.GetFileName(x.File)}: {x.Why}");
            if (list.FirstOrDefault(e => e.OneFile && e.Label.Contains("Events")) is { } ev)
            {
                var o = new EventTradeOptions { Game = v.ToString(), Pick = true, GiveawayFolder = outer };
                var pick = list.First(e => e.OneFile && e.Label.Contains("Events") && Giveaways.Load(e.Files[0], v, out _) != null);
                o.PickedFor(v).Add(pick.Key);
                var given = OfferQueue.Create(o, v, new SimpleTrainerInfo(v), _ => { }).Next();
                Check(given.Pk.Data.SequenceEqual(Giveaways.Load(pick.Files[0], v, out _)!.Data), $"  ticking \"{pick.Label}\" gives exactly that file");
            }
        }
        // folders of a collection laid out differently: abbreviation decides, unknown games and transfer folders stay out
        var toy = Path.Combine(work, "rocs-toy");
        if (Directory.Exists(toy)) Directory.Delete(toy, true);
        var sample = Giveaways.Files(rocsRoot, "sw_violet")[0];
        foreach (var d in new[] { "50 - Gen IX - SV Events", "51 - Gen IX - SV Shinies", "52 - Gen IX - NEW Collection", "53 - Gen IX - Events", "54 - Gen IX - Gen VIII HOME Transfer", "55 - Gen IX - SV Collection", "56 - Gen IX - PLZA Events" })
            File.Copy(sample, Path.Combine(Directory.CreateDirectory(Path.Combine(toy, d)).FullName, "0001 - Test.pk9"));
        Check(string.Join(" ", Giveaways.Folders(toy, "sw_scarlet").Select(d => Path.GetFileName(d)[..2])) == "55 51 50 53" && Numbers2("sw_za") == "56",
            "a renumbered collection works: SV folders by name, a shared Events folder only for the game whose files it has");
        string Numbers2(string id) => string.Join(" ", Giveaways.Folders(toy, id).Select(d => Path.GetFileName(d)[..2]));

        // a random legal file per trade game, always of that game's format, never from Save Data
        var rng = new Random(1234);
        foreach (var v in new[] { GameVersion.SW, GameVersion.SH, GameVersion.BD, GameVersion.SP, GameVersion.PLA, GameVersion.SL, GameVersion.VL, GameVersion.ZA, GameVersion.GP, GameVersion.GE })
        {
            var id = Giveaways.GameIdOf(v)!;
            var files = Giveaways.Files(rocsRoot, id);
            var dirs = Giveaways.Folders(rocsRoot, id);
            var picks = new List<Giveaway>();
            var skipped = 0;
            for (var i = 0; i < 6; i++) if (Giveaways.Pick(files, v, rng, _ => skipped++) is { } g) picks.Add(g);
            var ok = picks.Count == 6 && picks.All(g => g.Pk.Context == v.Context && new LegalityAnalysis(g.Pk).Valid
                                                       && dirs.Any(d => g.File.StartsWith(d + Path.DirectorySeparatorChar)) && !g.File.Contains("Save Data"));
            Check(ok && files.Count > 100, $"{TradeGames.Name(v)}: {files.Count} RoCs-PC files, 6 random legal giveaways ({string.Join(", ", picks.Select(g => g.Name))}; {skipped} illegal skipped)");
        }
        var bad = Path.Combine(work, "giveaway-bad.pk9");
        File.WriteAllBytes(bad, new byte[0x158]);
        Check(Giveaways.Load(bad, GameVersion.VL, out var why) == null, $"an empty / broken file is never offered ({why})");

        // the trade bot's giveaway queue: picked from the folder in the options, legal, a new one every trade
        var opts = new EventTradeOptions { Game = "VL", Giveaway = true, GiveawayFolder = outer, TouchTrade = true };
        var queue = OfferQueue.Create(opts, GameVersion.VL, new SimpleTrainerInfo(GameVersion.VL), _ => { });
        var a = queue.Next();
        var b = queue.Next();
        queue.PutBack(b);
        var c = queue.Next();
        Check(a.Pk is PK9 && new LegalityAnalysis(a.Pk).Valid && ReferenceEquals(b, c) && a.FileName.StartsWith("giveaway "),
            $"giveaway queue for Violet: {a.Label}; an untraded offer comes back first");
        var eventQueue = OfferQueue.Create(new EventTradeOptions { Game = "VL" }, GameVersion.VL, new SimpleTrainerInfo(GameVersion.VL) { OT = "Forge" }, _ => { });
        var e1 = eventQueue.Next();
        Check(new LegalityAnalysis(e1.Pk).Valid, $"event queue still works: {e1.Label}");

        // the Pokédex trade: one legal Pokémon per species in National Dex order, for every board / online game
        foreach (var v in new[] { GameVersion.VL, GameVersion.SW, GameVersion.ZA, GameVersion.BD, GameVersion.PLA, GameVersion.GP })
        {
            var started = DateTime.Now;
            var dropped = new List<string>();
            var plan = DexTrade.Plan(rocsRoot, Giveaways.GameIdOf(v)!, v, dropped.Add);
            var species = plan.Select(g => g.Pk.Species).ToList();
            var ordered = species.Zip(species.Skip(1)).All(x => x.First < x.Second);
            var allLegal = plan.All(g => g.Pk.Context == v.Context && new LegalityAnalysis(g.Pk).Valid);
            var shinies = plan.Count(g => g.Pk.IsShiny);
            var files = Giveaways.Files(rocsRoot, Giveaways.GameIdOf(v)!);
            var inFolders = files.Select(f => { var n = new string(Path.GetFileName(f).TakeWhile(char.IsDigit).ToArray()); return n; }).Where(n => n.Length > 0).Distinct().Count();
            Check(plan.Count > 100 && ordered && allLegal && plan.Count >= inFolders * 9 / 10,
                $"{TradeGames.Name(v)} Pokédex trade: {plan.Count} species (of {inFolders} dex numbers in the folders), National Dex order, all legal, {shinies} shiny " +
                $"(first {plan[0].Name}, last {plan[^1].Name}; {(DateTime.Now - started).TotalSeconds:0.0} s)");
            var have = species.Select(x => (int)x).ToHashSet();
            var missing = dropped.Where(d => int.TryParse(new string(d.TakeWhile(char.IsDigit).ToArray()), out var n) && !have.Contains(n)).ToList();
            foreach (var m in missing.Take(12)) Console.WriteLine("     no legal file for " + m);
        }

        // a run: the first trade keeps the player's Pokémon, every species goes out in turn, then theirs goes back, then it's over
        var dexDir = Path.Combine(work, "dex-out");
        if (Directory.Exists(dexDir)) Directory.Delete(dexDir, true);
        EventTradeRunner.OutputDirOverride = dexDir;
        try
        {
            var small = DexTrade.Plan(rocsRoot, "sw_violet", GameVersion.VL).Take(3).ToList();
            var theirs = Giveaways.Load(Giveaways.Files(rocsRoot, "sw_violet").First(f => Path.GetFileName(f).StartsWith("0025")), GameVersion.VL, out _)!;
            var run = DexTrade.Progress.Load(GameVersion.VL);
            var order = new List<ushort>();
            var next = run.Next(small);
            var steps = 0;
            for (PKM? received = theirs; next != null && steps < 10; steps++)
            {
                order.Add(next.Species);
                var givingTheirs = run.GivingTheirs(small);
                next = run.Traded(GameVersion.VL, small, received, null, givingTheirs);
                received = givingTheirs ? null : next != null && !run.GivingTheirs(small) ? small[run.Given - 1].Pk : small[^1].Pk;
                if (steps == 1)
                {
                    // stopped and started again: carries on at the same species, the player's Pokémon still kept
                    var reloaded = DexTrade.Progress.Load(GameVersion.VL);
                    Check(reloaded.Given == 2 && reloaded.PlayerPokemon()?.Species == 25 && reloaded.Next(small)?.Species == small[2].Pk.Species,
                        $"a stopped Pokédex trade carries on at species 3 with the player's Pikachu kept ({reloaded.Given} given)");
                }
            }
            var expected = small.Select(g => g.Pk.Species).Append((ushort)25).ToList();
            Check(order.SequenceEqual(expected) && run.Returned && DexTrade.Progress.Load(GameVersion.VL).Given == 0,
                $"Pokédex trade order: {string.Join(" -> ", order.Select(TradeEvolutionInfo.SpeciesName))} (their own Pikachu only after the last species), then a fresh run");
            DexTrade.Progress.Reset(GameVersion.VL);
            // the Pokémon players trade to the bot: the game's Received Pokémon folder, each file named the way PKHeX exports it
            var first = ReceivedPokemon.Save(theirs, GameVersion.VL);
            var second = ReceivedPokemon.Save(theirs, GameVersion.VL);
            var violet = Path.GetFullPath(Path.Combine(AppSettings.Current.GamesRoot, "Pokemon Violet", GameFolders.Received));
            var pika = string.Concat(EntityFileNamer.GetName(theirs).Split(Path.GetInvalidFileNameChars()));
            Check(first == Path.Combine(violet, pika + ".pk9") && second == first && Directory.GetFiles(violet).Length == 1,
                $"received Pokémon are saved like a PKHeX export in the game's folder: {Path.GetFileName(Path.GetDirectoryName(first))}/{Path.GetFileName(first)} (the same one again: no second copy)");
            // files from before (loose in Received, pokeldn's names and the old dated names) are sorted into game folders by name
            var raw = File.ReadAllBytes(first!);
            File.WriteAllBytes(Path.Combine(EventTradeRunner.ReceivedDir, "sv-20261206-121424-3.pk9"), raw);
            File.WriteAllBytes(Path.Combine(EventTradeRunner.ReceivedDir, "20261126-181906 Pikachu.pk9"), raw);
            File.WriteAllText(Path.Combine(EventTradeRunner.ReceivedDir, "notes.txt"), "not a Pokémon");
            var moved = ReceivedPokemon.Organize(GameVersion.VL);
            Check(moved == 2 && File.Exists(Path.Combine(violet, pika + " (2).pk9")) && File.Exists(Path.Combine(violet, pika + " (3).pk9"))
                  && !Directory.EnumerateFiles(EventTradeRunner.ReceivedDir, "*.pk9").Any() && File.Exists(Path.Combine(EventTradeRunner.ReceivedDir, "notes.txt")),
                $"older received files are sorted into the game folder by name ({moved} moved, other files left alone)");
            // pokeldn's staging file is copied in under the Pokémon's name
            var staged = Path.Combine(ReceivedPokemon.IncomingDir, "sv-20261208-100000.pk9");
            File.WriteAllBytes(staged, raw);
            var kept = ReceivedPokemon.Store(staged, null, GameVersion.SL);
            Check(kept == Path.GetFullPath(Path.Combine(AppSettings.Current.GamesRoot, "Pokemon Scarlet", GameFolders.Received, pika + ".pk9")) && ReceivedPokemon.All().Count == 4,
                $"a board trade's file is kept as {Path.GetFileName(Path.GetDirectoryName(kept))}/{Path.GetFileName(kept)}; the window lists {ReceivedPokemon.All().Count}");
            // the details: what it is and where it goes in HOME (pictures from Pokémon Automation's HOME sprites)
            var paRes = Directory.EnumerateDirectories(devFiles, "PA-SerialPrograms*").SelectMany(d => Directory.EnumerateDirectories(d, "Resources", SearchOption.AllDirectories)).FirstOrDefault();
            ShinyForge.Services.HomeSorter.HomeVision.References.Folder = paRes;
            var det = PokemonDetails.Of(theirs, new ShinyForge.Services.HomeSorter.HomeSorterOptions());
            var rows = det.Sections.SelectMany(x => x.Rows).ToDictionary(r => r.Label, r => r.Value);
            Check(det.Sections[0].Title.Contains("HOME") && rows["Types"] == "Electric" && rows.ContainsKey("Gender") && rows["Form"].Length > 0
                  && rows["National Dex order"].Contains("#0025") && rows.ContainsKey("Your living dex spot") && rows.ContainsKey("Origin mark in HOME"),
                $"details: {det.Title} - {det.Subtitle}; living dex: {rows["Your living dex spot"]}");
            foreach (var sec in det.Sections) { Console.WriteLine("     [" + sec.Title + "]"); foreach (var r in sec.Rows) Console.WriteLine($"       {r.Label}: {r.Value}"); }
            // Tandemaus / Dunsparce: the encryption constant decides the evolved form (divisible by 100 = Family of Three / three segments)
            string? Evo(ushort sp, uint ec) => PokemonDetails.EvolvesInto(new PK9 { Species = sp, EncryptionConstant = ec });
            var maus3 = Evo((ushort)Species.Tandemaus, 4_000_000_000); var maus4 = Evo((ushort)Species.Tandemaus, 4_000_000_001);
            var duns3 = Evo((ushort)Species.Dunsparce, 300); var duns2 = Evo((ushort)Species.Dunsparce, 377);
            Check(maus3!.Contains("Three") && maus3.Contains("rare one (1") && maus4!.Contains("Four") && duns3!.Contains("Three") && duns2!.Contains("Two")
                  && Evo(25, 100) == null && rows.ContainsKey("Evolves into") == false,
                $"evolved form from the encryption constant: {maus3} | {maus4} | {duns3} | {duns2}");
            // with Pokémon Automation's living dex templates (AJP Living Form from box 2, shiny dex after it): the exact spot and its picture
            if (paRes != null)
            {
                var ho = new ShinyForge.Services.HomeSorter.HomeSorterOptions
                {
                    LivingDexStyle = "custom", CustomDexFile = Path.Combine(paRes, "PokemonHome", "DexTemplates", "ajp_living_form.json"),
                    LivingDexStartBox = 2, ShinyDex = true, ShinyAfterRegular = true,
                };
                var shinyPika = theirs.Clone(); shinyPika.SetShiny();
                var vulpix = Giveaways.Files(rocsRoot, "sw_violet").Select(f => Giveaways.Load(f, GameVersion.VL, out _)).FirstOrDefault(p => p is { Species: 37, Form: 1 });
                foreach (var mon in new[] { theirs, shinyPika, vulpix }.Where(m => m != null))
                {
                    var dd = PokemonDetails.Of(mon!, ho);
                    var spot = dd.Sections[0].Rows[0].Value;
                    var png = dd.SpriteSlug is { } sl ? ShinyForge.Services.HomeSorter.HomeVision.References.SpritePng(sl) : null;
                    Check(spot.StartsWith("Box ") && png is { Length: > 100 }, $"{dd.Title} ({(mon!.Gender == 1 ? "female" : "male/none")}): {spot}; picture {dd.SpriteSlug}");
                }
            }
            ShinyForge.Services.HomeSorter.HomeVision.References.Folder = null;
        }
        finally { EventTradeRunner.OutputDirOverride = null; }

        // the Pokédex trade with every form and gender: more entries than species, each (species, form, gender) once, all legal, in order
        foreach (var v in new[] { GameVersion.VL, GameVersion.SW, GameVersion.BD })
        {
            var started = DateTime.Now;
            var species = DexTrade.Plan(rocsRoot, Giveaways.GameIdOf(v)!, v);
            var forms = DexTrade.PlanForms(rocsRoot, Giveaways.GameIdOf(v)!, v);
            var keys = forms.Select(g => (g.Pk.Species, g.Pk.Form, Gender: g.Pk.PersonalInfo.IsDualGender ? g.Pk.Gender : (byte)2)).ToList();
            var unique = keys.Distinct().Count() == keys.Count;
            var ordered = keys.Zip(keys.Skip(1)).All(x => x.First.Species <= x.Second.Species);
            var allLegal = forms.All(g => g.Pk.Context == v.Context && new LegalityAnalysis(g.Pk).Valid);
            var coversSpecies = species.All(g => forms.Any(f => f.Pk.Species == g.Pk.Species));
            var extra = forms.Where(g => g.Pk.Form > 0).Take(5).Select(g => g.Name);
            Check(forms.Count > species.Count && unique && ordered && allLegal && coversSpecies,
                $"{TradeGames.Name(v)} Pokédex trade with forms and genders: {forms.Count} (vs {species.Count} species), each once, in order, all legal; " +
                $"e.g. {string.Join(", ", extra)}; {forms.Count(g => g.Pk.PersonalInfo.IsDualGender && g.Pk.Gender == 1)} female ({(DateTime.Now - started).TotalSeconds:0.0} s)");
        }

        // the chosen-Pokémon list: every species / form / gender / pickShiny the folders have, and a pick gives exactly those
        var catalog = GiveawayCatalog.For(rocsRoot, "sw_violet", GameVersion.VL);
        var pickAlolan = catalog.FirstOrDefault(e => e.Species == 26 && e.Form == 1);
        var pickPika = catalog.FirstOrDefault(e => e.Species == 25 && !e.Shiny);
        var pickShiny = catalog.FirstOrDefault(e => e.Shiny);
        Check(catalog.Count > 400 && pickAlolan != null && pickPika != null && pickShiny != null && catalog.Select(e => e.Key).Distinct().Count() == catalog.Count,
            $"Violet's list to pick from: {catalog.Count} entries ({pickAlolan?.Label}, {pickPika?.Label}, {pickShiny?.Label}, ...)");
        if (pickAlolan != null && pickPika != null && pickShiny != null)
        {
            var pickOpts = new EventTradeOptions { Game = "VL", Pick = true, GiveawayFolder = outer };
            pickOpts.PickedFor(GameVersion.VL).AddRange(new[] { pickAlolan.Key, pickShiny.Key, pickPika.Key });
            pickOpts.PickedFor(GameVersion.SW).Add(GiveawayCatalog.KeyOf(1, 0, 0, false)); // another game's pick isn't given in Violet
            var chosenQueue = OfferQueue.Create(pickOpts, GameVersion.VL, new SimpleTrainerInfo(GameVersion.VL), _ => { });
            var got = Enumerable.Range(0, 4).Select(_ => chosenQueue.Next()).ToList();
            var expectOrder = new[] { pickPika, pickAlolan, pickShiny }.OrderBy(e => e.Species).ThenBy(e => e.Form).Select(e => e.Key).ToList();
            string KeyOfPk(PKM p) => GiveawayCatalog.KeyOf(p.Species, p.Form, p.PersonalInfo.IsDualGender ? Math.Min(p.Gender, (byte)2) : (byte)2, p.IsShiny);
            Check(got.Take(3).Select(o => KeyOfPk(o.Pk)).SequenceEqual(expectOrder) && KeyOfPk(got[3].Pk) == expectOrder[0] && got.All(o => new LegalityAnalysis(o.Pk).Valid),
                $"chosen Pokémon, the player keeps them: {string.Join(" -> ", got.Select(o => o.Name))} (National Dex order, then from the start)");

            var key = "";
            pickOpts.PickTradeBack = true;
            var pickPlan = DexTrade.PlanFor(pickOpts, rocsRoot, "sw_violet", GameVersion.VL, out key);
            var dexForms = new EventTradeOptions { DexTrade = true, DexForms = true };
            Check(pickOpts.DexStyle && pickPlan.Select(g => KeyOfPk(g.Pk)).SequenceEqual(expectOrder) && key.StartsWith("picked:")
                  && DexTrade.Describe(key) == "3 chosen Pokémon" && dexForms.DexStyle && !new EventTradeOptions { Pick = true }.DexStyle,
                $"chosen Pokémon traded back one for the next use the Pokédex trade's run: {string.Join(", ", pickPlan.Select(g => g.Name))}");
            var underWay = new DexTrade.Progress { Given = 2, PlanKey = key };
            Check(underWay.OtherPlan(DexTrade.KeySpecies) && !underWay.OtherPlan(key) && new DexTrade.Progress { Given = 5 }.OtherPlan(DexTrade.KeyForms)
                  && !new DexTrade.Progress { Given = 5 }.OtherPlan(DexTrade.KeySpecies) && !new DexTrade.Progress().OtherPlan(DexTrade.KeyForms),
                "a run under way is only carried on with the same list (an old run without a list counts as the whole Pokédex)");
        }

        // pokeldn's trade back: only hosts whose script takes --trade-back (v0.66.4 lacks it for Sword/Shield and Z-A)
        var fakeBin = Directory.CreateDirectory(Path.Combine(work, "pokeldn-fake", "_internal", "bin")).FullName;
        File.WriteAllText(Path.Combine(fakeBin, "sv_host.py"), "    trade_back.add_arguments(ap)");
        File.WriteAllText(Path.Combine(fakeBin, "swsh_host.py"), "    ap.add_argument('--offer-file')");
        var fakeExe = Path.Combine(work, "pokeldn-fake", "pokeldn.exe");
        Check(BoardDistributor.SupportsTradeBack(fakeExe, BoardDistributor.HostFor(GameVersion.VL)!) && !BoardDistributor.SupportsTradeBack(fakeExe, BoardDistributor.HostFor(GameVersion.SW)!),
            "touch trades through the board only start when pokeldn's trade host takes --trade-back");
    }
}

// Event trade bot against the real Switch, READ-ONLY: running game + update, the bot's memory addresses, trainer, box 1 slot 1.
// Presses nothing and never goes online (the session doesn't attach a controller).
if (tests.Contains("eventlive"))
{
    var s = AppSettings.Current;
    using var sb = new SysBotSession(s.SwitchIP, s.SwitchPort, controller: false);
    var title = sb.TitleId();
    var ver = sb.GameVersionText();
    Console.WriteLine($"   running title {title ?? "(none)"}, game update {ver ?? "(unknown)"}");
    var game = TradeGames.EventGames.Where(v => TradeGames.For(v).CanTrade).FirstOrDefault(v => TradeGames.TitleIds(v).Contains(title ?? ""));
    if (game == 0) Console.WriteLine("   no tradeable game running - only the connection was checked");
    else
    {
        var routine = TradeRoutine.Create(game, title, sb, l => Console.WriteLine("   " + l))!;
        routine.Init();
        var tr = routine.ReadTrainer();
        Check(tr != null, $"{TradeGames.Name(game)}: trainer read from the game ({(tr == null ? "-" : $"OT length {tr.OT.Length}, language {tr.Language}")})");
        var slot = routine.ReadSlotRaw();
        Check(slot != null, $"{TradeGames.Name(game)}: box 1 slot 1 readable ({slot?.Length} bytes)");
        var mon = routine.ReadSlot();
        Check(slot != null && (mon == null ? slot.All(b => b == 0) : mon.ChecksumValid && mon.Species > 0),
            $"{TradeGames.Name(game)}: box 1 slot 1 decodes: {(mon == null ? "empty" : $"{GameInfo.Strings.Species[mon.Species]} Lv. {mon.CurrentLevel}, checksum ok")}");
        Console.WriteLine($"   flags: {routine.State()}");
    }
}

// FullDex (mamesj/fulldex): its save names, finding a game's save among every game's in one folder, ROMs by header, the window.
if (tests.Contains("fulldex"))
{
    var names = new (string File, string? Id, string Lang)[]
    {
        ("black2.sav", "nds_black2", ""), ("white2-fr.sav", "nds_white2", "FR"), ("heartgold-ko.sav", "nds_heartgold", "KO"),
        ("black.sav", "nds_black", ""), ("platinum-es.sav", "nds_platinum", "ES"), ("diamond.sav", "nds_diamond", ""), ("Pearl-DE.sav", "nds_pearl", "DE"),
        ("emerald.sav", "gba_emerald", ""), ("rubyde.sav", "gba_ruby", "DE"), ("sapphirejp.sav", "gba_sapphire", "JP"), ("leafgreen.sav", "gba_leafgreen", ""),
        ("ultraviolet.sav", null, ""), ("Pokemon Black 2.sav", null, ""), ("black2.sav.bak", null, ""), ("rubyxx.sav", null, ""), ("black3.sav", null, ""),
    };
    var wrongNames = names.Where(n => FullDexService.GameIdOfSave(n.File) != n.Id || (n.Id != null && FullDexService.LanguageOfSave(n.File) != n.Lang)).ToList();
    Check(wrongNames.Count == 0, $"FullDex save names: {names.Length} names read right" + (wrongNames.Count > 0 ? ": " + string.Join(", ", wrongNames.Select(n => n.File)) : ""));
    var dsGba = GameCatalog.All.Where(g => g.Platform is Platform.NDS or Platform.GBA).ToList();
    Check(dsGba.All(FullDexService.Supports) && !FullDexService.Supports(GameCatalog.Get("3ds_x")) && !FullDexService.Supports(GameCatalog.Get("gb_red"))
          && FullDexService.CodeOf(GameCatalog.Get("nds_black2")) == "IREO" && FullDexService.CodeOf(GameCatalog.Get("gba_emerald")) == "BPEE",
        $"FullDex: all {dsGba.Count} DS / GBA games have a --game code (Black 2 IREO, Emerald BPEE), Game Boy and 3DS games none");

    // one FullDex saves folder with several games' saves, as FullDex keeps them
    var folder = Path.Combine(work, "fulldex", "saves");
    if (Directory.Exists(Path.GetDirectoryName(folder))) Directory.Delete(Path.GetDirectoryName(folder)!, true);
    Directory.CreateDirectory(folder);
    var made = new List<string>();
    // real saves from the dev files where there are some (PKHeX can't write a blank Gen 4 save), else blank ones
    var rocs = Path.Combine(devFiles, "RoCs-PC-master", "RoCs-PC-master");
    foreach (var (ver, file, real) in new[] { (GameVersion.D, "diamond.sav", @"09 - Gen IV - DPPt Collection\Save Data\Pokemon Diamond.sav"),
                                              (GameVersion.P, "pearl-de.sav", @"09 - Gen IV - DPPt Collection\Save Data\Pokemon Pearl.sav"),
                                              (GameVersion.B2, "black2-fr.sav", @"15 - Gen V - B2W2 Collection\Save Data\Pokemon Black 2.sav"),
                                              (GameVersion.W2, "white2.sav", @"15 - Gen V - B2W2 Collection\Save Data\Pokemon White 2.sav"),
                                              (GameVersion.HG, "heartgold.sav", @"10 - Gen IV - HGSS Collection\Save Data\Pokemon HeartGold.sav"),
                                              (GameVersion.E, "emerald.sav", @"05 - Gen III - RSE Collection\Save Data\Pokemon Emerald.sav"),
                                              (GameVersion.R, "rubyde.sav", @"05 - Gen III - RSE Collection\Save Data\Pokemon Ruby.sav"),
                                              (GameVersion.B2, "Pokemon Black 2 hack.sav", "") })
    {
        var p = Path.Combine(folder, file);
        try
        {
            if (real.Length > 0 && File.Exists(Path.Combine(rocs, real))) File.Copy(Path.Combine(rocs, real), p);
            else File.WriteAllBytes(p, BlankSaveFile.Get(ver, "Dex").Write().ToArray());
        }
        catch (Exception e) { Console.WriteLine($"   no {ver} test save ({e.GetType().Name}) - {file} left out of the checks"); continue; }
        if (SaveUtil.TryGetSaveFile(p, out _)) made.Add(file);
        else Console.WriteLine($"   PKHeX doesn't detect the {ver} test save - {file} left out of the checks");
    }
    Console.WriteLine($"   FullDex test saves: {string.Join(", ", made)}");
    File.WriteAllBytes(Path.Combine(folder, "black2.sav.bak"), new byte[0x80000]);
    foreach (var (id, file) in new[] { ("nds_diamond", "diamond.sav"), ("nds_pearl", "pearl-de.sav"), ("nds_black2", "black2-fr.sav"), ("nds_white2", "white2.sav"),
                                       ("nds_heartgold", "heartgold.sav"), ("gba_emerald", "emerald.sav"), ("gba_ruby", "rubyde.sav") })
    {
        if (!made.Contains(file)) continue;
        var g = GameCatalog.Get(id);
        var fd = FullDexService.FindSaves(g, new[] { folder });
        var sv = SaveService.FindSaves(folder, g);
        Check(fd.Count == 1 && Path.GetFileName(fd[0].Path) == file && sv.Any(s => Path.GetFileName(s.Path) == file)
              && sv.All(s => FullDexService.GameIdOfSave(Path.GetFileName(s.Path)) is var x && (x == null || x == id)),
            $"FullDex folder: {g.Title} finds {file} (FullDex: {string.Join(", ", fd.Select(s => Path.GetFileName(s.Path)))}; game folder scan: {string.Join(", ", sv.Select(s => Path.GetFileName(s.Path)))})");
    }
    if (made.Contains("diamond.sav") && made.Contains("pearl-de.sav"))
        Check(SaveService.FindSaves(folder, GameCatalog.Get("nds_pearl")).All(s => Path.GetFileName(s.Path) != "diamond.sav")
              && SaveService.FindSaves(folder, GameCatalog.Get("nds_diamond")).All(s => Path.GetFileName(s.Path) != "pearl-de.sav"),
            "FullDex folder: Diamond and Pearl saves (one save format) are told apart by their names");

    // a game started in FullDex but never saved in the game: FullDex's file is there, blank (a Gen 5 save of 0xFF)
    var unsaved = Path.Combine(work, "fulldex", "switch-copy");
    Directory.CreateDirectory(unsaved);
    var blank = new byte[0x80000]; Array.Fill(blank, (byte)0xFF);
    File.WriteAllBytes(Path.Combine(unsaved, "black.sav"), blank);
    var blackGame = GameCatalog.Get("nds_black");
    Check(FullDexService.FindSaves(blackGame, new[] { unsaved }).Count == 0
          && FullDexService.FindUnreadSaves(blackGame, new[] { unsaved }).Select(Path.GetFileName).SequenceEqual(new[] { "black.sav" })
          && FullDexService.FindUnreadSaves(GameCatalog.Get("nds_white"), new[] { unsaved }).Count == 0,
        "FullDex: a never-saved black.sav is reported as 'no saved game yet', not listed as a save");

    // ROMs by their header's game code (any language), a Switch SD card's FullDex folder
    var roms = Path.Combine(work, "fulldex", "roms");
    Directory.CreateDirectory(roms);
    void Rom(string name, int at, string code) { var b = new byte[0x200]; System.Text.Encoding.ASCII.GetBytes(code).CopyTo(b, at); File.WriteAllBytes(Path.Combine(roms, name), b); }
    Rom("my black 2 (fr).nds", 0x0C, "IREF"); Rom("w2.NDS", 0x0C, "IRDO"); Rom("emerald.gba", 0xAC, "BPEE"); Rom("notes.nds", 0x0C, "ABCD");
    var b2 = FullDexService.RomsFor(GameCatalog.Get("nds_black2"), roms).Select(Path.GetFileName).ToList();
    var w2 = FullDexService.RomsFor(GameCatalog.Get("nds_white2"), roms).Select(Path.GetFileName).ToList();
    var em = FullDexService.RomsFor(GameCatalog.Get("gba_emerald"), roms).Select(Path.GetFileName).ToList();
    Check(b2.SequenceEqual(new[] { "my black 2 (fr).nds" }) && w2.SequenceEqual(new[] { "w2.NDS" }) && em.SequenceEqual(new[] { "emerald.gba" }),
        $"FullDex ROMs folder: ROMs found by their game code (Black 2: {string.Join(",", b2)}; White 2: {string.Join(",", w2)}; Emerald: {string.Join(",", em)})");
    // saves named after the ROM, beside it (another emulator's): FullDex doesn't play them, ShinyForge lists and warns
    Check(FullDexService.SaveNameFor(GameCatalog.Get("nds_black"), "IRBO") == "black.sav" && FullDexService.SaveNameFor(GameCatalog.Get("nds_heartgold"), "IPKF") == "heartgold-fr.sav"
          && FullDexService.SaveNameFor(GameCatalog.Get("gba_ruby"), "AXVD") == "rubyde.sav" && FullDexService.SaveNameFor(GameCatalog.Get("gba_emerald")) == "emerald.sav",
        "FullDex: the save it plays for a cartridge (black.sav, heartgold-fr.sav, rubyde.sav, emerald.sav)");
    var bwSave = Path.Combine(rocs, "14 - Gen V - BW Collection", "Save Data", "Pokemon Black.sav");
    if (File.Exists(bwSave))
    {
        var bw = Path.Combine(work, "fulldex", "rom-named");
        if (Directory.Exists(bw)) Directory.Delete(bw, true);
        Directory.CreateDirectory(bw);
        void Nds(string name, string code) { var b = new byte[0x200]; System.Text.Encoding.ASCII.GetBytes(code).CopyTo(b, 0x0C); File.WriteAllBytes(Path.Combine(bw, name), b); }
        Nds("Pokemon Black.nds", "IRBO"); Nds("Pokemon White.nds", "IRAO");
        File.Copy(bwSave, Path.Combine(bw, "Pokemon Black.sav"));
        File.Copy(bwSave, Path.Combine(bw, "Pokemon White.sav"));   // the same bytes: only the ROM beside it says White
        var black = GameCatalog.Get("nds_black");
        var white = GameCatalog.Get("nds_white");
        var rb = FullDexService.FindRomNamedSaves(black, new[] { bw }, Path.Combine(bw, "none"));
        var rw = FullDexService.FindRomNamedSaves(white, new[] { bw }, Path.Combine(bw, "none"));
        var scan = SaveService.FindSaves(bw, black);
        Check(rb.Saves.Select(s => Path.GetFileName(s.Path)).SequenceEqual(new[] { "Pokemon Black.sav" }) && rw.Saves.Select(s => Path.GetFileName(s.Path)).SequenceEqual(new[] { "Pokemon White.sav" })
              && scan.Select(s => Path.GetFileName(s.Path)).SequenceEqual(new[] { "Pokemon Black.sav" }),
            $"FullDex: saves named after the ROM are found and told apart by the ROM (Black: {string.Join(",", rb.Saves.Select(s => Path.GetFileName(s.Path)))}; " +
            $"White: {string.Join(",", rw.Saves.Select(s => Path.GetFileName(s.Path)))}; game folder scan: {string.Join(",", scan.Select(s => Path.GetFileName(s.Path)))})");
        var warn = FullDexService.NotPlayingWarning(black, Array.Empty<FoundSave>(), new[] { Path.Combine(bw, "black.sav") }, rb.Saves);
        var warnNone = FullDexService.NotPlayingWarning(black, Array.Empty<FoundSave>(), Array.Empty<string>(), rb.Saves);
        var quiet = FullDexService.NotPlayingWarning(black, rb.Saves, Array.Empty<string>(), rb.Saves);
        Check(warn != null && warn.Contains("is empty") && warn.Contains("as black.sav") && warnNone != null && warnNone.Contains("no save of its own") && quiet == null,
            "FullDex: warns when its own save is empty or missing but a save named after the ROM has the progress (and not when its own is fine)");
    }
    Check(FullDexService.AppAsset == "pokemon-ds-wide-pc-windows-x86_64.zip", $"FullDex download for this PC: {FullDexService.AppAsset}");

}

// mGBA (Game Boy / Game Boy Color): games told apart by the ROM header, the save beside each ROM, saves read from the Switch.
if (tests.Contains("mgba"))
{
    byte[] Header(string title)
    {
        var b = new byte[0x8000];
        var t = System.Text.Encoding.ASCII.GetBytes(title);
        Array.Copy(t, 0, b, 0x134, Math.Min(16, t.Length));
        return b;
    }
    var titles = new (string Title, string? Id)[]
    {
        ("POKEMON RED", "gb_red"), ("POKEMON BLUE", "gb_blue"), ("POKEMON YELLOW", "gb_yellow"), ("POKEMON GREEN", "gb_green"),
        ("POKEMON ROT", "gb_red"), ("POKEMON BLEU", "gb_blue"), ("POKEMON_GLDAAUE", "gbc_gold"), ("POKEMON_GLDAAUF", "gbc_gold"),
        ("POKEMON_SLVAAXE", "gbc_silver"), ("PM_CRYSTAL\0BYTE", "gbc_crystal"), ("POKEMON PINBALL", null), ("TETRIS", null),
    };
    var wrongTitles = titles.Where(x => MgbaService.GameIdOfHeader(Header(x.Title)) != x.Id).Select(x => x.Title).ToList();
    Check(wrongTitles.Count == 0, $"mGBA: {titles.Length} ROM headers read right (Red/Blue/Yellow/Green in other languages, Gold/Silver/Crystal by game code)" +
        (wrongTitles.Count > 0 ? ": " + string.Join(", ", wrongTitles) : ""));
    var gbGames = GameCatalog.All.Where(g => g.Platform is Platform.GB or Platform.GBC).ToList();
    Check(gbGames.Count == 7 && gbGames.All(MgbaService.Supports) && !MgbaService.Supports(GameCatalog.Get("gba_emerald")) && !MgbaService.Supports(GameCatalog.Get("nds_black")),
        $"mGBA: the {gbGames.Count} Game Boy / Game Boy Color games, no GBA or DS game");

    // a ROMs folder as mGBA keeps it: each save beside its ROM, under the ROM's name
    var root = Path.Combine(work, "mgba");
    if (Directory.Exists(root)) Directory.Delete(root, true);
    var roms = Path.Combine(root, "roms");
    Directory.CreateDirectory(roms);
    File.WriteAllBytes(Path.Combine(roms, "Pokemon Red.gb"), Header("POKEMON RED"));
    File.WriteAllBytes(Path.Combine(roms, "Pokemon Blue.gb"), Header("POKEMON BLUE"));
    File.WriteAllBytes(Path.Combine(roms, "Pokemon Gold.gbc"), Header("POKEMON_GLDAAUE"));
    File.WriteAllBytes(Path.Combine(roms, "Pokemon Crystal.gbc"), Header("PM_CRYSTAL\0BYTE"));
    File.WriteAllBytes(Path.Combine(roms, "Pokemon Silver.gbc"), Header("POKEMON_SLVAAXE"));
    File.WriteAllBytes(Path.Combine(roms, "Pokemon Green.gb"), Header("POKEMON GREEN"));   // no save yet
    byte[]? gen1 = null;
    try { gen1 = BlankSaveFile.Get(GameVersion.RD, "RED").Write().ToArray(); } catch (Exception e) { Console.WriteLine($"   no blank Gen 1 save ({e.GetType().Name})"); }
    var gsc = Path.Combine(devFiles, "RoCs-PC-master", "RoCs-PC-master", "03 - Gen II - GSC Collection", "Save Data");
    if (gen1 != null)
    {
        File.WriteAllBytes(Path.Combine(roms, "Pokemon Red.sav"), gen1);
        File.WriteAllBytes(Path.Combine(roms, "Pokemon Blue.sav"), gen1);   // the same bytes: only the ROM tells them apart
    }
    foreach (var n in new[] { "Pokemon Gold.sav", "Pokemon Crystal.sav" })
        if (File.Exists(Path.Combine(gsc, n))) File.Copy(Path.Combine(gsc, n), Path.Combine(roms, n));
    // Silver gets Gold's very bytes: a Gold and a Silver save are one format, only the ROM beside it tells them apart
    if (File.Exists(Path.Combine(gsc, "Pokemon Gold.sav"))) File.Copy(Path.Combine(gsc, "Pokemon Gold.sav"), Path.Combine(roms, "Pokemon Silver.sav"));
    var folders = new[] { roms };
    var copyRoot = Path.Combine(root, "switch-copies");
    string Names(IEnumerable<FoundSave> s) => string.Join(", ", s.Select(x => Path.GetFileName(x.Path)));
    foreach (var (id, file) in new[] { ("gb_red", "Pokemon Red.sav"), ("gb_blue", "Pokemon Blue.sav"), ("gbc_gold", "Pokemon Gold.sav"), ("gbc_silver", "Pokemon Silver.sav"), ("gbc_crystal", "Pokemon Crystal.sav") })
    {
        if (!File.Exists(Path.Combine(roms, file)) || !SaveUtil.TryGetSaveFile(Path.Combine(roms, file), out _)) { Console.WriteLine($"   {file}: no readable test save - left out"); continue; }
        var g = GameCatalog.Get(id);
        var mg = MgbaService.FindSaves(g, folders, copyRoot);
        var sv = SaveService.FindSaves(roms, g);
        Check(mg.Count == 1 && Path.GetFileName(mg[0].Path) == file && sv.Count == 1 && Path.GetFileName(sv[0].Path) == file,
            $"mGBA ROMs folder: {g.Title} finds {file} only (mGBA: {Names(mg)}; game folder scan: {Names(sv)})");
    }
    var green = MgbaService.RomsFor(GameCatalog.Get("gb_green"), folders);
    Check(green.Count == 1 && !File.Exists(green[0].SavePath) && MgbaService.FindSaves(GameCatalog.Get("gb_green"), folders, copyRoot).Count == 0,
        "mGBA: Green's ROM is found, with no save beside it yet");

    // saves read from the Switch land in a folder per game
    if (File.Exists(Path.Combine(gsc, "Pokemon Gold.sav")))
    {
        Directory.CreateDirectory(Path.Combine(copyRoot, "gbc_gold"));
        File.Copy(Path.Combine(gsc, "Pokemon Gold.sav"), Path.Combine(copyRoot, "gbc_gold", "Pokemon Gold (Switch).sav"));
        var gold = MgbaService.FindSaves(GameCatalog.Get("gbc_gold"), folders, copyRoot);
        Check(gold.Count == 2 && MgbaService.FindSaves(GameCatalog.Get("gbc_silver"), folders, copyRoot).Count == 1,
            $"mGBA: a save read from the Switch counts for its game only (Gold: {Names(gold)})");
    }
    var junk = Path.Combine(roms, "Pokemon Yellow.gbc");
    File.WriteAllBytes(junk, Header("POKEMON YELLOW"));
    File.WriteAllBytes(Path.ChangeExtension(junk, ".sav"), new byte[0x8000]);
    Check(MgbaService.FindUnreadSaves(GameCatalog.Get("gb_yellow"), folders, copyRoot).Select(Path.GetFileName).SequenceEqual(new[] { "Pokemon Yellow.sav" }),
        "mGBA: an empty save beside Yellow's ROM is reported, not listed");
}

if (tests.Contains("savefolders"))
{
    // one folder per game with its Save files folder: clear unique names, saves found from the selected game's folder (and the chosen game folder), PKHeX told
    var names = GameCatalog.All.Select(GameFolders.Name).ToList();
    Check(names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == GameCatalog.All.Length, $"{names.Count} game folder names, all different");
    Check(names.All(n => n.StartsWith("Pokemon ") && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0), "game folder names are valid");
    Check(GameCatalog.All.Select(GameSaveFolders.LegacyFolderName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == GameCatalog.All.Length, "older versions' save folder names are still known, all different");
    Console.WriteLine("   " + string.Join(" | ", names));
    var root = Path.Combine(work, "game-saves");
    if (Directory.Exists(root)) Directory.Delete(root, true);
    var oldRoot = AppSettings.Current.GamesRoot;
    try
    {
        AppSettings.Current.GamesRoot = root;
        GameSaveFolders.EnsureAll();
        Check(GameCatalog.All.All(g => Directory.Exists(GameSaveFolders.For(g)) && GameSaveFolders.For(g) == Path.Combine(root, GameFolders.Name(g), "Save files"))
              && File.Exists(Path.Combine(root, "README.txt")), "EnsureAll made every game's folder with its Save files folder, and the README");
        var lgSav = Path.Combine(devFiles, "PKHeX (26.12.02)", "LeafGreen_e.sav");
        if (!File.Exists(lgSav)) Console.WriteLine("   no LeafGreen test save - save search left out");
        else
        {
            var lg = GameCatalog.Get("gba_leafgreen");
            var inFolder = Path.Combine(GameSaveFolders.For(lg), "LeafGreen.sav");
            File.Copy(lgSav, inFolder);
            File.SetLastWriteTime(inFolder, DateTime.Now.AddDays(-1));
            var found = SaveService.FindSaves(lg, new GameSettings());
            Check(found.Count == 1 && found[0].Path == inFolder, "LeafGreen's save is found in its own folder with no game folder set");
            Check(SaveService.FindSaves(GameCatalog.Get("gba_firered"), new GameSettings()).Count == 0, "FireRed doesn't take LeafGreen's save");
            var other = Path.Combine(work, "game-saves-other");
            Directory.CreateDirectory(other);
            File.Copy(lgSav, Path.Combine(other, "newer.sav"), true);
            File.SetLastWriteTime(Path.Combine(other, "newer.sav"), DateTime.Now);
            var both = SaveService.FindSaves(lg, new GameSettings { GameFolder = other });
            Check(both.Count == 2 && Path.GetFileName(both[0].Path) == "newer.sav", "the chosen game folder still works too (newest first)");
            Check(SaveService.FindSaves(lg, new GameSettings { GameFolder = GameSaveFolders.For(lg) + Path.DirectorySeparatorChar }).Count == 1, "no double when the game folder is the save folder");
            Directory.Delete(other, true);
        }
        // PKHeX's cfg.json: the folder is added once, everything else kept
        var pk = Path.Combine(work, "pkhex-cfg");
        Directory.CreateDirectory(pk);
        File.WriteAllText(Path.Combine(pk, "cfg.json"), "{\"Startup\":{\"Language\":\"en\"},\"Backup\":{\"BAKEnabled\":true,\"OtherBackupPaths\":[\"C:\\\\Elsewhere\"]}}");
        var sw = GameSaveFolders.For(GameCatalog.Get("sw_scarlet"));
        var exe = Path.Combine(pk, "PKHeX-selftest.exe");
        Check(GameSaveFolders.AddToPkhex(exe, sw) && GameSaveFolders.AddToPkhex(exe, sw), "added to PKHeX's save folder list");
        var cfg = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(pk, "cfg.json")))!;
        var paths = cfg["Backup"]!["OtherBackupPaths"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        Check(paths.Count == 2 && paths[0] == @"C:\Elsewhere" && paths[1] == Path.GetFullPath(sw) && cfg["Startup"]!["Language"]!.GetValue<string>() == "en" && cfg["Backup"]!["BAKEnabled"]!.GetValue<bool>(),
            "PKHeX cfg.json: folder added once, the user's paths and settings kept");
    }
    finally { AppSettings.Current.GamesRoot = oldRoot; }
}

// Moving an older version's files into one folder per game (GameFolderMigration), all in the work folder: save folders (with a
// HOME export inside), Checkpoint copies, received / inspected Pokémon (renamed like PKHeX, reports into Reports), the Pokédex
// trade (its progress.json follows), a game's own tracker (a tracker two games share stays), settings that follow the files,
// same file = no copy, different file = " (2)", the old folders removed, the log. Offline.
if (tests.Contains("gamefolders"))
{
    var rocs = Path.Combine(devFiles, "RoCs-PC-master", "RoCs-PC-master");
    var svFile = Path.Combine(rocs, @"38 - Gen IX - SV Collection\0854-01 - Sinistea - AD2B947FDA5F.pk9");
    var sin = ReceivedPokemon.Read(svFile)!;
    var bd = PokemonInspector.StandIn(GameVersion.BD, EventTradeRunner.FallbackTrainer(new EventTradeOptions(), GameVersion.BD));
    var baseDir = Path.Combine(work, "gamefolders");
    if (Directory.Exists(baseDir)) Directory.Delete(baseDir, true);
    var oldDir = Path.Combine(baseDir, "old");
    var root = Path.Combine(baseDir, "ShinyForge Games");
    var old = new GameFolderMigration.OldPlaces(new[] { Path.Combine(oldDir, "Pokemon Game Save files") }, Path.Combine(oldDir, "Saves"),
                                                Path.Combine(oldDir, "Event Trades"), Path.Combine(oldDir, "Bot Spreadsheets"));
    void Put(string rel, byte[] data) { var f = Path.Combine(oldDir, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, data); }
    Put(@"Pokemon Game Save files\Pokemon Scarlet (Switch save)\main", new byte[] { 1, 2, 3 });
    Put(@"Pokemon Game Save files\Pokemon Scarlet (Switch save)\Pokemon Home for Scarlet\Box 01\01 - x.pk9", new byte[] { 4 });
    Put(@"Pokemon Game Save files\README.txt", new byte[] { 5 });
    Put(@"Saves\LeafGreen (Switch)\Checkpoint\Challenge\LeafGreen_e.sav", new byte[] { 6, 6 });
    Put(@"Saves\LeafGreen (Switch)\Pokemon Home for LeafGreen (Switch)\Party\01 - y.pk3", new byte[] { 7 });
    Put(@"Event Trades\Received\Pokémon Scarlet\Sinistea (Antique).pk9", File.ReadAllBytes(svFile));
    Put(@"Event Trades\Inspected\Pokémon Brilliant Diamond\2026-12-12 1632 Bidoof.pb8", Bytes.PlainParty(bd));
    Put(@"Event Trades\Inspected\Pokémon Brilliant Diamond\2026-12-12 1632 Bidoof.txt", "report"u8.ToArray());
    // an older look at the same Bidoof (another name): only the newest is kept
    Put(@"Event Trades\Inspected\Pokémon Brilliant Diamond\2026-12-12 1500 Bidoof.pb8", Bytes.PlainParty(bd));
    Put(@"Event Trades\Inspected\Pokémon Brilliant Diamond\2026-12-12 1500 Bidoof.txt", "older report"u8.ToArray());
    File.SetLastWriteTimeUtc(Path.Combine(oldDir, @"Event Trades\Inspected\Pokémon Brilliant Diamond\2026-12-12 1500 Bidoof.pb8"), DateTime.UtcNow.AddHours(-2));
    var playerOld = Path.Combine(oldDir, @"Event Trades\Pokedex trade\VL\player 20261201 Lechonk.pk9");
    Put(@"Event Trades\Pokedex trade\VL\player 20261201 Lechonk.pk9", new byte[] { 8 });
    Put(@"Event Trades\Pokedex trade\VL\progress.json", System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { Given = 3, PlayerFile = playerOld })));
    Put(@"Bot Spreadsheets\Gen 9\(36) Scarlet\Scarlet Pokedex Tracker.xlsm", new byte[] { 9 });
    Put(@"Bot Spreadsheets\Gen 3\(10) Fire Red\Fire Red Pokedex Tracker.xlsm", new byte[] { 10 });
    // already in the new place: the same Sinistea (no second copy) and a different "main" (the moved one gets " (2)")
    var sinName = string.Concat(EntityFileNamer.GetName(sin).Split(Path.GetInvalidFileNameChars())) + ".pk9";
    Directory.CreateDirectory(Path.Combine(root, "Pokemon Scarlet", "Received Pokémon"));
    File.Copy(svFile, Path.Combine(root, "Pokemon Scarlet", "Received Pokémon", sinName));
    Directory.CreateDirectory(Path.Combine(root, "Pokemon Scarlet", "Save files"));
    File.WriteAllBytes(Path.Combine(root, "Pokemon Scarlet", "Save files", "main"), new byte[] { 0 });

    var s = AppSettings.Current;
    var keep = (s.GamesRoot, s.SpreadsheetRoot, s.GameFoldersOrganized, Games: s.Games.ToDictionary(k => k.Key, k => (k.Value.GameFolder, k.Value.SaveFilePath, k.Value.SpreadsheetPath, k.Value.RecordingFolder)));
    try
    {
        s.GamesRoot = root;
        s.SpreadsheetRoot = old.SpreadsheetRoot;
        s.GameFoldersOrganized = false;
        foreach (var gs in s.Games.Values) { gs.GameFolder = gs.SaveFilePath = gs.SpreadsheetPath = gs.RecordingFolder = ""; }
        var lgs = s.For("sw_frlg_lg");
        lgs.GameFolder = Path.Combine(oldDir, @"Saves\LeafGreen (Switch)");
        lgs.SaveFilePath = Path.Combine(oldDir, @"Saves\LeafGreen (Switch)\Checkpoint\Challenge\LeafGreen_e.sav");
        s.For("sw_scarlet").RecordingFolder = Path.Combine(baseDir, "Videos");

        var plan = GameFolderMigration.Plan(root, old);
        Console.WriteLine("   plan: " + string.Join(" | ", plan.Select(m => $"{GameFolders.Name(m.Game)}: {m.What}")));
        Check(plan.Count == 6, $"6 places to move found ({plan.Count})");
        var r = GameFolderMigration.Run(root, old);
        Console.WriteLine($"   moved {r.Files}, failed {r.Failed}");
        string N(string game, params string[] rel) => Path.Combine(new[] { root, game }.Concat(rel).ToArray());
        Check(File.ReadAllBytes(N("Pokemon Scarlet", "Save files", "main"))[0] == 0 && File.ReadAllBytes(N("Pokemon Scarlet", "Save files", "main (2)"))[0] == 1,
            "save files moved; a different file with the same name kept both (main, main (2))");
        Check(File.Exists(N("Pokemon Scarlet", "HOME exports", "Box 01", "01 - x.pk9")), "a HOME export inside the save folder went to HOME exports");
        Check(File.Exists(N("Pokemon LeafGreen (Switch)", "Save backups", "Checkpoint", "Challenge", "LeafGreen_e.sav")) && File.Exists(N("Pokemon LeafGreen (Switch)", "HOME exports", "Party", "01 - y.pk3")),
            "Checkpoint copies went to Save backups, their HOME export to HOME exports");
        Check(Directory.GetFiles(N("Pokemon Scarlet", "Received Pokémon")).Length == 1, "the received Sinistea already there wasn't copied twice");
        var bdName = string.Concat(EntityFileNamer.GetName(bd).Split(Path.GetInvalidFileNameChars()));
        Check(File.Exists(N("Pokemon Brilliant Diamond", "Inspected Pokémon", bdName + ".pb8")) && File.Exists(N("Pokemon Brilliant Diamond", "Inspected Pokémon", "Reports", bdName + ".txt"))
              && Directory.GetFiles(N("Pokemon Brilliant Diamond", "Inspected Pokémon")).Length == 1 && File.ReadAllText(N("Pokemon Brilliant Diamond", "Inspected Pokémon", "Reports", bdName + ".txt")) == "report"
              && Directory.GetFiles(N("Pokemon Brilliant Diamond", "Inspected Pokémon", "Reports")).Length == 1,
            $"inspected Pokémon renamed like PKHeX ({bdName}.pb8), its report in Reports under the same name; of two looks at it only the newest is kept");
        var progress = File.ReadAllText(N("Pokemon Violet", "Pokédex trade", "progress.json"));
        Check(File.Exists(N("Pokemon Violet", "Pokédex trade", "player 20261201 Lechonk.pk9")) && progress.Contains(System.Text.Json.JsonSerializer.Serialize(N("Pokemon Violet", "Pokédex trade", "player 20261201 Lechonk.pk9"))[1..^1]),
            "Pokédex trade moved and its progress.json points at the moved player file");
        Check(File.Exists(N("Pokemon Scarlet", "Collection tracker", "Scarlet Pokedex Tracker.xlsm")) && File.Exists(Path.Combine(old.SpreadsheetRoot, @"Gen 3\(10) Fire Red\Fire Red Pokedex Tracker.xlsm")),
            "Scarlet's tracker moved into its Collection tracker folder; Fire Red's (shared by two games) stayed");
        Check(SpreadsheetService.FindWorkbook(GameCatalog.Get("sw_scarlet")) == N("Pokemon Scarlet", "Collection tracker", "Scarlet Pokedex Tracker.xlsm"), "the tracker is found in the game's folder");
        Check(lgs.GameFolder == N("Pokemon LeafGreen (Switch)", "Save backups") && lgs.SaveFilePath == N("Pokemon LeafGreen (Switch)", "Save backups", "Checkpoint", "Challenge", "LeafGreen_e.sav"),
            "LeafGreen's game folder and chosen save follow the files");
        Check(s.For("sw_scarlet").RecordingFolder == "" && s.GamesRoot == root && s.GameFoldersOrganized, "recordings go to the game's folder now; games folder saved; not offered again");
        Check(!Directory.Exists(old.SaveRoots[0]) && !Directory.Exists(old.SavesDir) && !Directory.Exists(Path.Combine(old.TradeDir, "Received")) && !Directory.Exists(Path.Combine(old.TradeDir, "Inspected"))
              && !Directory.Exists(Path.Combine(old.TradeDir, "Pokedex trade")), "the emptied old folders are gone");
        Check(r.Failed == 0 && r.LogFile != null && File.ReadAllText(r.LogFile).Contains("LeafGreen_e.sav") && GameFolderMigration.Plan(root, old).Count == 0,
            "nothing failed, every move is in 'Moved files.txt', and nothing is left to move");
    }
    finally
    {
        (s.GamesRoot, s.SpreadsheetRoot, s.GameFoldersOrganized) = (keep.GamesRoot, keep.SpreadsheetRoot, keep.GameFoldersOrganized);
        foreach (var (id, v) in keep.Games) { var gs = s.For(id); (gs.GameFolder, gs.SaveFilePath, gs.SpreadsheetPath, gs.RecordingFolder) = v; }
        s.Save();
    }
}

// The Pokémon inspector's report from sample files (RoCs-PC): form meanings people ask about (Antique / Phony, Alcremie's
// cream + sweet, Pumpkaboo's size, Minior's core, Poltchageist's Artisan), size, the legality verdict for a legal file and an
// edited copy, the text report; and a legal stand-in Pokémon for every game the inspector trades in. Offline.
if (tests.Contains("inspector"))
{
    var rocs = Path.Combine(devFiles, "RoCs-PC-master", "RoCs-PC-master");
    PKM Load(string rel) => ReceivedPokemon.Read(Path.Combine(rocs, rel)) ?? throw new FileNotFoundException(rel);
    string Row(PokemonDetails d, string label) => d.Sections.SelectMany(x => x.Rows).FirstOrDefault(r => r.Label == label)?.Value ?? "";
    var samples = new (string File, string Form, string Meaning)[]
    {
        (@"38 - Gen IX - SV Collection\0854-01 - Sinistea - AD2B947FDA5F.pk9", "Antique", "Antique (authentic)"),
        (@"38 - Gen IX - SV Collection\0854 - Sinistea - 77BA1CE70ECC.pk9", "Phony", "Phony form"),
        (@"31 - Gen VIII - SWSH Collection\855 - Polteageist - B56B7E744A32.pk8", "Phony", "Phony form"),
        (@"38 - Gen IX - SV Collection\1012-01 - Poltchageist - D1B6D179B49B.pk9", "Artisan", "Artisan"),
        (@"31 - Gen VIII - SWSH Collection\869 - Alcremie - 2B3170994012.pk8", "Cream", "Sweet: "),
        (@"31 - Gen VIII - SWSH Collection\Gigantamax\869 - Alcremie - C18053617183.pk8", "Cream", "can Gigantamax"),
        (@"24 - Gen VII - SM Collection\From Pokemon Bank\710 - Pumpkaboo - FA0861BEE098.pk7", "", "Size form"),
        (@"38 - Gen IX - SV Collection\0774-07 - Minior - F32EF278847D.pk9", "C-", "Core colour"),
    };
    foreach (var (file, form, meaning) in samples)
    {
        var pk = Load(file);
        var d = PokemonReport.Of(pk);
        var verdict = Row(d, "Verdict");
        var legal = PokemonReport.Legal(pk);
        var ok = PokemonReport.FormLabel(pk).Contains(form) && (PokemonReport.FormMeaning(pk) ?? "").Contains(meaning)
                 && (legal == true ? verdict.StartsWith("✔ LEGAL") : verdict.StartsWith("✖ NOT LEGAL")) && Row(d, "Shiny").Length > 0;
        Check(ok, $"{d.Title}: \"{PokemonReport.FormMeaning(pk)}\" - {verdict[..Math.Min(verdict.Length, 40)]}");
    }
    var alc = Load(@"31 - Gen VIII - SWSH Collection\869 - Alcremie - 2B3170994012.pk8");
    var sweet = ((IFormArgument)alc).FormArgument;
    Console.WriteLine($"   Alcremie: form {alc.Form} ({PokemonReport.FormLabel(alc)}), form argument {sweet}");
    Check(sweet <= 6 && PokemonReport.FormMeaning(alc)!.Contains("Sweet: " + new[] { "Strawberry", "Berry", "Love", "Star", "Clover", "Flower", "Ribbon" }[sweet]), "Alcremie's sweet is read from its form argument");

    // size: the bands and an absolute height in a sane range
    var sv = Load(@"38 - Gen IX - SV Collection\0854-01 - Sinistea - AD2B947FDA5F.pk9");
    var size = PokemonReport.Of(sv);
    Console.WriteLine($"   Sinistea size: {Row(size, "Height")} | {Row(size, "Height and weight")} | {Row(size, "Scale (how big it looks)")}");
    Check(Row(size, "Height").Length > 0 && Row(size, "Height and weight").Contains(" m, ") && Row(size, "Scale (how big it looks)").Contains("of 255"), "size rows: height band, absolute height and weight, scale");
    Check(PokemonReport.SizeWord(0).StartsWith("XXXS") && PokemonReport.SizeWord(255).StartsWith("XXXL") && PokemonReport.SizeWord(128) == "Average", "size bands XXXS / Average / XXXL");

    // an edited copy: impossible EVs make it NOT legal, with PKHeX's reason
    var bad = sv.Clone();
    bad.EV_HP = bad.EV_ATK = bad.EV_DEF = 252;
    bad.RefreshChecksum();
    var badReport = PokemonReport.Of(bad);
    var why = Row(badReport, "Why");
    Console.WriteLine($"   edited copy: {Row(badReport, "Verdict")[..30]}... why: {why}");
    Check(PokemonReport.Legal(sv) == true && Row(badReport, "Verdict").StartsWith("✖ NOT LEGAL") && why.Length > 0, "an edited copy (756 EVs) is NOT legal, with the reason");
    var broken = sv.Clone();
    broken.Data[0x20] ^= 0xFF; // change data without its checksum
    Check(Row(PokemonReport.Of(broken), "Checksum").StartsWith("✖"), "wrong checksum is reported");

    var text = PokemonReport.Text(size);
    Check(new[] { "Authentic?", "What it is", "Size", "Battle", "Origin and trainer", "ID numbers", "Ribbons and marks" }.All(t => text.Contains("== " + t)) && text.Contains("Antique"),
        $"text report ({text.Length} characters, {size.Sections.Count} sections)");

    // a legal stand-in for every game, saved copies + report text
    EventTradeRunner.OutputDirOverride = Path.Combine(work, "inspector-out");
    var gamesRootWas = AppSettings.Current.GamesRoot;
    AppSettings.Current.GamesRoot = Path.Combine(work, "inspector-games");   // never the user's games folder
    try
    {
        foreach (var v in new[] { GameVersion.SW, GameVersion.SH, GameVersion.BD, GameVersion.SP, GameVersion.PLA, GameVersion.SL, GameVersion.VL, GameVersion.ZA, GameVersion.GP, GameVersion.GE })
        {
            var tr = EventTradeRunner.FallbackTrainer(new EventTradeOptions(), v);
            var bait = PokemonInspector.StandIn(v, tr);
            Check(bait.Context == v.Context && !bait.IsShiny && new LegalityAnalysis(bait).Valid && bait.OriginalTrainerName == "ShinyForge",
                $"{TradeGames.Name(v)}: legal stand-in {ReceivedPokemon.NameOf(bait)} lv {bait.CurrentLevel} ({bait.Extension})");
            // read back from its file as the same games' format (a .pb8/.pa8 is the size of a .pk8 and was misread as one)
            var file = PokemonInspector.Save(bait, v, null);
            var back = ReceivedPokemon.Read(file);
            Check(back?.GetType() == bait.GetType() && new LegalityAnalysis(back).Valid,
                $"{TradeGames.Name(v)}: its saved .{bait.Extension} reads back as {back?.GetType().Name ?? "nothing"} and stays legal");
        }
        var saved = PokemonInspector.Save(sv, GameVersion.VL, null);
        var report = Path.Combine(Path.GetDirectoryName(saved)!, "Reports", Path.GetFileNameWithoutExtension(saved) + ".txt");
        Check(File.Exists(saved) && File.Exists(report) && ReceivedPokemon.Read(saved)?.EncryptionConstant == sv.EncryptionConstant
              && Path.GetDirectoryName(saved) == Path.GetFullPath(Path.Combine(AppSettings.Current.GamesRoot, "Pokemon Violet", GameFolders.Inspected))
              && Path.GetFileName(saved) == EntityFileNamer.GetName(sv) + ".pk9",
            $"copy saved like a PKHeX export in the game's folder: {Path.Combine("Pokemon Violet", GameFolders.Inspected, Path.GetFileName(saved))} (report in Reports)");
        Check(PokemonInspector.Save(sv, GameVersion.VL, null) == saved && Directory.GetFiles(Path.GetDirectoryName(saved)!, Path.GetFileNameWithoutExtension(saved) + "*").Length == 1,
            "the same Pokémon saved again is not copied twice");
        // a newer look at the same Pokémon (same EC + PID: levelled up here, and an old copy under another name) replaces the older ones
        var insDir = Path.GetDirectoryName(saved)!;
        File.WriteAllBytes(Path.Combine(insDir, "old copy.pk8"), File.ReadAllBytes(saved));   // e.g. a copy saved under the wrong file type
        File.WriteAllText(Path.Combine(insDir, "Reports", "old copy.txt"), "old report");
        var later = sv.Clone(); later.CurrentLevel = (byte)Math.Min(100, sv.CurrentLevel + 5); later.RefreshChecksum();
        var resaved = PokemonInspector.Save(later, GameVersion.VL, null);
        var sameLeft = GameFolders.SameIn(insDir, sv);
        Check(sameLeft.Count == 1 && sameLeft[0] == resaved && ReceivedPokemon.Read(resaved)!.CurrentLevel == later.CurrentLevel
              && !File.Exists(Path.Combine(insDir, "Reports", "old copy.txt")) && File.Exists(Path.Combine(insDir, "Reports", Path.GetFileNameWithoutExtension(resaved) + ".txt")),
            $"a newer look at the same Pokémon replaces the older copies and their reports (left: {Path.GetFileName(resaved)}, level {later.CurrentLevel})");
        Check(GameFolders.Name(GameFolders.GameOf(GameVersion.BD)) == "Pokemon Brilliant Diamond" && GameFolders.Name(GameFolders.GameOf(GameVersion.PLA)) == "Pokemon Legends Arceus"
              && GameFolders.Name(GameFolders.GameOf(GameVersion.FR)) == "Pokemon FireRed (Switch)" && GameFolders.Name(GameCatalog.All.First(g => g.Title == "FireRed")) == "Pokemon FireRed",
            "master folder names: Pokemon Brilliant Diamond, Pokemon Legends Arceus, Pokemon FireRed (Switch) vs Pokemon FireRed");
        // look without trading: pokeldn's --save-shown files are read once each (a file shown again, a half-written file are skipped)
        var shownDir = Directory.CreateDirectory(Path.Combine(work, "inspector-shown")).FullName;
        File.WriteAllText(Path.Combine(shownDir, "old-session.pk9"), "left over");
        var watcher = new PokemonInspector.ShownWatcher(shownDir, GameVersion.VL, null);
        Check(Directory.GetFiles(shownDir).Length == 0, "a new session starts with an empty shown folder");
        File.WriteAllBytes(Path.Combine(shownDir, $"sv-{sv.EncryptionConstant:x8}.pk9"), Bytes.PlainParty(sv));
        File.WriteAllBytes(Path.Combine(shownDir, "sv-half.pk9"), Bytes.PlainParty(sv)[..40]);
        var shownFile = Path.Combine(shownDir, $"sv-{sv.EncryptionConstant:x8}.pk9");
        var first = watcher.Poll();
        var idle = watcher.Poll();                                   // nothing rewritten: nothing to show
        File.WriteAllBytes(shownFile, Bytes.PlainParty(sv));          // the cursor back on it
        File.SetLastWriteTimeUtc(shownFile, DateTime.UtcNow.AddSeconds(5));
        var second = watcher.Poll();
        var inspectedFiles = Directory.GetFiles(Path.GetDirectoryName(first.FirstOrDefault().Seen?.File ?? shownDir)!).Length;
        Check(first.Count == 1 && !first[0].Again && first[0].Seen.Pokemon.EncryptionConstant == sv.EncryptionConstant && File.Exists(first[0].Seen.File)
              && idle.Count == 0 && second.Count == 1 && second[0].Again && second[0].Seen.File == first[0].Seen.File
              && watcher.Count == 1 && inspectedFiles == Directory.GetFiles(Path.GetDirectoryName(first[0].Seen.File)!).Length,
            $"shown Pokémon saved once ({Path.GetFileName(first.FirstOrDefault().Seen?.File ?? "")}); shown again: shown again, no new copy; half-written: skipped");
    }
    finally { EventTradeRunner.OutputDirOverride = null; AppSettings.Current.GamesRoot = gamesRootWas; }
    Check(PokemonInspector.CantInspect(GameVersion.VL, false) == null && PokemonInspector.CantInspect(GameVersion.VL, true) == null
          && PokemonInspector.CantInspect(GameVersion.GP, true) != null && PokemonInspector.CantInspect(GameVersion.HG, false) is { } hgNo && hgNo.Contains("Open a file") && PokemonInspector.CantInspect(GameVersion.UM, false) == null
          && PokemonInspector.CantInspect(GameVersion.X, false) == null && !TradeGames.For(GameVersion.UM).CanTrade,
        "which games can be inspected how (DS: open a file; 3DS Gen 6/7: through ShinyForge Link; Let's Go: local only)");
}

if (tests.Contains("sos"))
{
    // SOS chaining (Gen 7): a pretend Ultra Moon battle - Harvest set-up, helpers knocked out, never the caller, stop on a shiny
    var layout = new ShinyForge.Services.ThreeDS.SosLayout();
    var sim = new SosSim(layout);
    var um = ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_umoon");
    var sosLog = new List<string>();
    // the top screen as the real game shows it: the left name box while a helper is out (real Ultra Moon pictures)
    var simHelperTop = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-helperleft_top.png"), 400, 240);
    {
        // your Pokémon's HP bar on the top screen (real Ultra Moon pictures; half and low made from the full one)
        double? H(string f) => ShinyForge.Services.ThreeDS.SosChain7.OwnHp(ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", f), 400, 240));
        var full = H("sos-helperleft_top.png"); var part = H("battlemenu-2_top.png");
        Check(full is > 0.97 && part is > 0.88 and < 0.97, $"SOS HP: the bar read on real battles (full {full:P0}, hurt {part:P0})");
        Check(new[] { "map-1_top.png", "overworld-2_top.png", "overworld-4_top.png", "dark-1_top.png", "sos-helpergone_top.png", "unknown-2_top.png" }.All(f => H(f) == null),
              "SOS HP: nothing else is taken for the HP bar (map, overworld, dark, fading screens)");
        ShinyForge.Services.ThreeDS.Frame Hurt(double frac, (byte, byte, byte) colour)
        {
            var src = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-helperleft_top.png"), 400, 240);
            var px = (byte[])src.Rgb.Clone();
            int edge = 4 + (int)Math.Round(86 * frac);
            for (int y = 217; y <= 220; y++)
                for (int x = 4; x <= 89; x++)
                {
                    int i = (y * 400 + x) * 3;
                    (px[i], px[i + 1], px[i + 2]) = x < edge ? colour : ((byte)64, (byte)64, (byte)64);
                }
            return new ShinyForge.Services.ThreeDS.Frame(400, 240, px);
        }
        var half = ShinyForge.Services.ThreeDS.SosChain7.OwnHp(Hurt(0.48, (248, 200, 40))); var low = ShinyForge.Services.ThreeDS.SosChain7.OwnHp(Hurt(0.15, (248, 60, 40))); var ok = ShinyForge.Services.ThreeDS.SosChain7.OwnHp(Hurt(0.62, (60, 240, 40)));
        Check(half is > 0.4 and <= 0.5 && low is < 0.2 && ok is > 0.55, $"SOS HP: half (yellow) {half:P0}, low (red) {low:P0}, 62% (green) {ok:P0}");
        Check(ShinyForge.Services.ThreeDS.SosChain7.RowIs("Max Potion", "Max Potion") && ShinyForge.Services.ThreeDS.SosChain7.RowIs("> Nax Potion", "Max Potion") && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Potion", "Max Potion")
              && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Hyper Potion", "Max Potion") && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Max Elixir", "Max Potion"), "SOS HP: Max Potion is found in the Bag (not Potion, Hyper Potion or Max Elixir)");
    }
    var simAloneTop = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-helpergone_top.png"), 400, 240);
    // the pictures show Scyther's name box but this battle starts with Exeggutor: the name box blanked (the bot reads who is in battle from it)
    ShinyForge.Services.ThreeDS.Frame NoName(ShinyForge.Services.ThreeDS.Frame f)
    {
        var q = (byte[])f.Rgb.Clone();
        for (int y = 190; y < 228; y++) for (int x = 0; x < 400; x++) { int i = (y * 400 + x) * 3; if (x < 110 || y >= 198) q[i] = q[i + 1] = q[i + 2] = 0; }
        return new ShinyForge.Services.ThreeDS.Frame(400, 240, q);
    }
    var simHelperTopN = NoName(simHelperTop); var simAloneTopN = NoName(simAloneTop);
    var bot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions { Layout = layout, Screen = sim.Screen, Top = () => sim.HelperOut ? simHelperTopN : simAloneTopN, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test.csv") }, um, sim, sim);
    bot.Log += sosLog.Add;
    bool found = false;
    var run = Task.Run(() => found = bot.Run(new CancellationTokenSource(TimeSpan.FromSeconds(90)).Token));
    run.Wait(TimeSpan.FromSeconds(100));
    foreach (var t in sim.Turns) Console.WriteLine("   turn: " + t);
    // the HP bars on a real Ultra Moon top screen: the new helper (full, green) on the left, the False Swiped caller on the right
    var barsTop = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-helperleft_top.png"), 400, 240);
    Check(ShinyForge.Services.ThreeDS.SosChain7.HelperSideFromBars(barsTop) == "Left", "SOS: the helper is found on the left by its green HP bar (real Ultra Moon picture)");
    var singleTop = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "battle-1_top.png"), 400, 240);
    Check(ShinyForge.Services.ThreeDS.SosChain7.HelperSideFromBars(singleTop) != "Left", "SOS: a single wild Pokémon's bar is never taken for a helper on the left");
    {
        string P(string n) => Path.Combine(AppContext.BaseDirectory, "frames3ds", n);
        var gone = ShinyForge.Services.ThreeDS.Frame.Load(P("sos-helpergone_top.png"), 400, 240);
        Check(ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(barsTop) == true && ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(singleTop) == false
              && ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(gone) == false, "SOS: a helper on the field is seen by its name box; none after it's knocked out, none in a one-on-one battle (real pictures)");
        var leftEmpty = ShinyForge.Services.ThreeDS.Frame.Load(P("sos-targets-leftempty_bot.png"), 320, 240);
        var both = ShinyForge.Services.ThreeDS.Frame.Load(P("sos-targets-both_bot.png"), 320, 240);
        Check(!ShinyForge.Services.ThreeDS.SosChain7.TargetBoxFilled(leftEmpty, true) && ShinyForge.Services.ThreeDS.SosChain7.TargetBoxFilled(leftEmpty, false)
              && ShinyForge.Services.ThreeDS.SosChain7.TargetBoxFilled(both, true) && ShinyForge.Services.ThreeDS.SosChain7.TargetBoxFilled(both, false),
              "SOS: an empty target box is never taken for the helper (the picture from the run where the caller was knocked out)");
        var dimMenu = ShinyForge.Services.ThreeDS.Frame.Load(P("sos-dimmenu_bot.png"), 320, 240);
        var menuBot = ShinyForge.Services.ThreeDS.Frame.Load(P("battlemenu-sos1_bot.png"), 320, 240);
        var movesBot = ShinyForge.Services.ThreeDS.Frame.Load(P("battle-sosmoves1_bot.png"), 320, 240);
        Check(ShinyForge.Services.ThreeDS.SosChain7.TargetScreen(both) && ShinyForge.Services.ThreeDS.SosChain7.TargetScreen(leftEmpty)
              && !ShinyForge.Services.ThreeDS.SosChain7.TargetScreen(dimMenu) && !ShinyForge.Services.ThreeDS.SosChain7.TargetScreen(menuBot)
              && !ShinyForge.Services.ThreeDS.SosChain7.TargetScreen(movesBot),
              "SOS: the target screen is told from the fading menu, the menu and the move list (the fade was judged as an empty box on a real 3DS)");
    }
    Console.WriteLine("   one-on-one battle bars read as: " + (ShinyForge.Services.ThreeDS.SosChain7.HelperSideFromBars(singleTop) ?? "alike"));
    // the 3DS dropping off Wi-Fi for longer than ShinyForge Link's own reconnect: the bot keeps trying and carries on
    {
        using var fake = new FakeLinkServer();
        fake.Up();
        var rbot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions { Host = "127.0.0.1" });
        rbot.Connect(null);
        fake.Down();
        var back = Task.Run(() => rbot.ReconnectForTest(TimeSpan.FromSeconds(20)));
        Thread.Sleep(3000);
        bool waited = !back.IsCompleted;
        fake.Up();
        bool came = back.Wait(TimeSpan.FromSeconds(25)) && back.Result;
        Check(waited && came, $"SOS: the 3DS gone for a while - the bot waits and reconnects to it (waited {waited}, back {came})");
        fake.Down();
        var sw2 = System.Diagnostics.Stopwatch.StartNew();
        bool never = rbot.ReconnectForTest(TimeSpan.FromSeconds(4));
        Check(!never && sw2.Elapsed.TotalSeconds >= 3.5, $"SOS: a 3DS that never comes back - the bot gives up after its wait ({sw2.Elapsed.TotalSeconds:0.0} s)");
        rbot.Close();
    }
    // Bag rows as Windows text recognition really read them on Ultra Moon (a stray letter from the cursor / row edge)
    Check(ShinyForge.Services.ThreeDS.SosChain7.RowIs("?Adrenaline Orb", "Adrenaline Orb") && ShinyForge.Services.ThreeDS.SosChain7.RowIs("eRoto Boost", "Roto Boost")
          && ShinyForge.Services.ThreeDS.SosChain7.RowIs("Max Elixir", "Max Elixir") && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Max Elixir", "Elixir")
          && ShinyForge.Services.ThreeDS.SosChain7.RowIs("Elixir", "Elixir") && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Max Ether", "Ether")
          && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Poké Toy", "Adrenaline Orb") && ShinyForge.Services.ThreeDS.SosChain7.RowIs("Nax Elixir", "Max Elixir") && ShinyForge.Services.ThreeDS.SosChain7.RowIs("lax Elixir", "Max Elixir")
          && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("lax Elixir", "Elixir") && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("(Elixir", "Max Elixir") && ShinyForge.Services.ThreeDS.SosChain7.RowIs("drenaline Orb", "Adrenaline Orb") && !ShinyForge.Services.ThreeDS.SosChain7.RowIs("Orb", "Adrenaline Orb"), "SOS: Bag rows read as the right item (Elixir is not Max Elixir)");
    // live PP: the battle's move entries as read from a real Ultra Moon (Exeggutor, Attract used once: 14 / 15)
    {
        var heap = Convert.FromHexString("1D-01-10-10-03-00-1D-01-10-10-03-00-01-00-5F-00-20-20-03-00-5F-00-20-20-03-00-01-00-04-02-0F-0F-00-00-04-02-0F-0F-00-00-01-00-D5-00-0E-0F-00-11-D5-00-0E-0F-00-11-01-00".Replace("-", ""));
        var simMem = new SosPpMem(heap);
        var ppBot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions(), um, simMem, sim);
        var live = ppBot.LivePp(new ushort[] { 285, 95, 516, 213 });
        var bagOrb = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-bagorb_bot.png"), 320, 240);
        Check(ppBot.CursorRow(bagOrb) == 4, "SOS: the Bag's pointer is found on the Adrenaline Orb's row (real Ultra Moon picture: row " + ppBot.CursorRow(bagOrb) + ")");
        Check(live != null && live.SequenceEqual(new[] { 16, 32, 15, 14 }), "SOS: live PP read from the battle's move entries: " + (live == null ? "none" : string.Join("/", live)));
    }
    // the Pokémon in battle by its name as Windows read it on Ultra Moon: the set-up is skipped when the False Swipe one is in
    Check(ShinyForge.Services.ThreeDS.SosChain7.CloserTo("Scyther", "Scyther", "Exeggutor") == true
          && ShinyForge.Services.ThreeDS.SosChain7.CloserTo("&gggutor", "Scyther", "Exeggutor") == false
          && ShinyForge.Services.ThreeDS.SosChain7.CloserTo("", "Scyther", "Exeggutor") == null
          && ShinyForge.Services.ThreeDS.SosChain7.CloserTo("Rattata", "Scyther", "Exeggutor") == null, "SOS: the Pokémon in battle told apart by its name (\"&gggutor\" = Exeggutor)");
    // an old saved file without "Version" (the first one written) must be replaced, not kept
    var oldFile = System.Text.Json.JsonSerializer.Deserialize<ShinyForge.Services.ThreeDS.SosLayout>("{\"Moves\":[[85,75],[235,75],[85,140],[235,140]]}")!;
    Check(oldFile.Version < ShinyForge.Services.ThreeDS.SosLayout.CurrentVersion, "SOS: a saved tap-spot file from before versions counts as old (replaced)");
    Check(ShinyForge.Services.ThreeDS.SosMap.HelperSlot(1) == 1 && ShinyForge.Services.ThreeDS.SosMap.HelperSlot(3) == 3 && ShinyForge.Services.ThreeDS.SosMap.HelperSlot(4) == 1 && ShinyForge.Services.ThreeDS.SosMap.For(um) == ShinyForge.Services.ThreeDS.SosMap.UltraSunMoon
          && ShinyForge.Services.ThreeDS.SosMap.For(ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_sun")) == ShinyForge.Services.ThreeDS.SosMap.SunMoon, "SOS: helper slots turn 1, 2, 3, 1...; the right memory map per game");
    Check(sim.Turns.Count >= 3 && sim.Turns[0].StartsWith("Skill Swap→") && sim.Turns[1].StartsWith("Bestow→") && sim.Turns[2] == "switch 1"
          && sim.CallerHarvest && sim.CallerLeppa, "SOS: set-up = Skill Swap, Bestow on the caller, then switch to the False Swipe Pokémon (" + string.Join(", ", sim.Turns.Take(3)) + ")");
    Check(sim.Turns.Count >= 4 && sim.Turns[3].StartsWith("False Swipe"), "SOS: the caller is False Swiped right after the set-up, before any Adrenaline Orb or knock-out (" + (sim.Turns.Count > 3 ? sim.Turns[3] : "none") + ")");
    Check(!sim.CallerFainted && !sim.Untargeted && !sim.Turns.Any(t => t.EndsWith("?")), "SOS: the caller is never knocked out and every move had a target while a helper was out");
    Check(found && bot.Chain == sim.ShinyAt && sosLog.Any(l => l.Contains("SHINY")), $"SOS: stopped on the shiny helper at chain {bot.Chain} (expected {sim.ShinyAt})");
    Check(sim.Turns.Count(t => t.StartsWith("X-Scissor→helper")) >= sim.ShinyAt, "SOS: a helper that survived a hit is attacked again (no stalled chain)");
    // past the game's counter (it stops at 255): no stop at 255, the bot counts on and still stops on the shiny
    {
        var sim2 = new SosSim(layout) { ShinyAt = 259, MissAt = -1 };
        sim2.StartAt(252);
        var log2 = new List<string>();
        var bot2 = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions { Layout = layout, Screen = sim2.Screen, Top = () => sim2.HelperOut ? simHelperTop : simAloneTop, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test2.csv") }, um, sim2, sim2);
        bot2.Log += log2.Add;
        bool found2 = false;
        var run2 = Task.Run(() => found2 = bot2.Run(new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token));
        run2.Wait(TimeSpan.FromSeconds(130));
        Check(found2 && bot2.Chain == 259 && !log2.Any(l => l.Contains("chain target") || l.Contains("went back")) && !sim2.CallerFainted,
              $"SOS: no stop at the game's 255 - counted on to the shiny at chain {bot2.Chain} (expected 259)");
    }
}

// "soshunt" runs all of it; "soshunt-chain", "-imprison", "-resume", "-party", "-struggle" and "-plan" one slow part each, to run side by side
bool SosPart(string part) => tests.Contains("soshunt") || tests.Contains("soshunt-" + part);
if (tests.Any(t => t.StartsWith("soshunt")))
{
    // the SOS hunt window's parts: the target, the odds, the caller's HP bar, the Bag from memory, and the chain with a target
    var T = typeof(ShinyForge.Services.ThreeDS.SosTarget);
    PKM Mk(Species s, int level, bool shiny, int ivHp = 31, int gender = 0, int abilityNumber = 1)
    {
        var pk = SosSim.Make(s, level, new ushort[] { 33, 0, 0, 0 }, 55, 0, shiny);
        pk.IV_HP = ivHp; pk.IV_ATK = 31; pk.IV_DEF = 31; pk.IV_SPA = 20; pk.IV_SPD = 31; pk.IV_SPE = 31;
        pk.Gender = (byte)gender; pk.AbilityNumber = abilityNumber;
        return pk;
    }
    var target = new ShinyForge.Services.ThreeDS.SosTarget { Species = (int)Species.Rattata, MustBeShiny = true, Gender = "female", PerfectIvs = 4 };
    Check(target.Judge(Mk(Species.Rattata, 3, true, gender: 1)).Stop, "SOS target: a shiny female Rattata with 5 perfect IVs is the target");
    var maleShiny = target.Judge(Mk(Species.Rattata, 3, true, gender: 0));
    Check(!maleShiny.Stop && maleShiny.Why.Contains("female wanted"), $"SOS target: a shiny male isn't - treated like any helper ({maleShiny.Why})");
    Check(!target.Judge(Mk(Species.Rattata, 3, false, gender: 1)).Stop, "SOS target: a non-shiny one isn't the target");
    Check(!target.Judge(Mk(Species.Raticate, 3, true, gender: 1)).Stop, "SOS target: another Pokémon isn't the target");
    var five = new ShinyForge.Services.ThreeDS.SosTarget { PerfectIvs = 5 };
    Check(!five.Judge(Mk(Species.Rattata, 3, true, ivHp: 10)).Stop && five.Judge(Mk(Species.Rattata, 3, true, ivHp: 10)).Why.Contains("perfect IVs") && five.Judge(Mk(Species.Rattata, 3, true)).Stop,
          "SOS target: too few perfect IVs isn't the target");
    target.StopAtAnyShiny = true;
    Check(target.Judge(Mk(Species.Rattata, 3, true, gender: 0)).Stop && !target.Judge(Mk(Species.Rattata, 3, false, gender: 0)).Stop,
          "SOS target: \"Stop at any shiny\" stops for every shiny (still not for a plain one)");
    var notShiny = new ShinyForge.Services.ThreeDS.SosTarget { MustBeShiny = false, HiddenAbility = true, MinIvs = new[] { 31, 0, 0, 0, 0, 31 } };
    Check(notShiny.Judge(Mk(Species.Rattata, 3, false, abilityNumber: 4)).Stop && !notShiny.Judge(Mk(Species.Rattata, 3, false, abilityNumber: 1)).Stop
          && !notShiny.Judge(Mk(Species.Rattata, 3, false, ivHp: 30, abilityNumber: 4)).Stop,
          "SOS target: a non-shiny target (Hidden Ability, HP and Speed 31) is found by its ability and IVs");
    Check(ShinyForge.Services.ThreeDS.SosOdds.OneIn(0, false) == "1 in 4,096" && ShinyForge.Services.ThreeDS.SosOdds.Rolls(31, true) == 15
          && ShinyForge.Services.ThreeDS.SosOdds.PerfectIvs(30) == 4 && ShinyForge.Services.ThreeDS.SosOdds.PerfectIvs(9) == 1 && ShinyForge.Services.ThreeDS.SosOdds.HiddenAbilityPercent(31) == 15,
          $"SOS odds: 1 in 4,096 at the start, {ShinyForge.Services.ThreeDS.SosOdds.OneIn(31, true)} from chain 31 with the Shiny Charm, 4 perfect IVs from 30");

    // the caller's HP bar (real Ultra Moon pictures): full alone, 1 HP after False Swipe with and without a helper
    ShinyForge.Services.ThreeDS.Frame F(string f) => ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", f), 400, 240);
    var rattata = Mk(Species.Rattata, 2, false, ivHp: 31);
    var full = ShinyForge.Services.ThreeDS.SosChain7.CallerBar(F("battle-1_top.png"));
    var gone = ShinyForge.Services.ThreeDS.SosChain7.CallerBar(F("sos-helpergone_top.png"));
    var withHelper = ShinyForge.Services.ThreeDS.SosChain7.CallerBar(F("sos-helperleft_top.png"));
    Check(full == (70, 70) && gone is { Width: 83, Fill: >= 5 and <= 7 } && withHelper is { Width: 83, Fill: >= 5 and <= 8 },
          $"SOS caller bar: read on real pictures (alone, full {full}; after False Swipe {gone}; with a helper out {withHelper})");
    Check(ShinyForge.Services.ThreeDS.SosChain7.AtOneHp(rattata, F("battle-1_top.png")) == false && ShinyForge.Services.ThreeDS.SosChain7.AtOneHp(rattata, F("sos-helpergone_top.png")) == true
          && ShinyForge.Services.ThreeDS.SosChain7.AtOneHp(rattata, F("sos-helperleft_top.png")) == true,
          $"SOS caller bar: a full bar isn't 1 HP, the False Swiped Rattata's is (max HP {ShinyForge.Services.ThreeDS.SosChain7.MaxHp(rattata)})");
    Check(new[] { "map-1_top.png", "overworld-2_top.png", "dark-1_top.png", "unknown-2_top.png" }.All(f => ShinyForge.Services.ThreeDS.SosChain7.CallerBar(F(f)) == null),
          "SOS caller bar: nothing else is taken for it (map, overworld, dark screens)");
    // Sun / Moon (real Sun pictures): the caller's bar has its own place and colours, and so has your own HP bar
    var sunFull = ShinyForge.Services.ThreeDS.SosChain7.CallerBar(F("battlemenu-sun1_top.png"));
    var sunHit = ShinyForge.Services.ThreeDS.SosChain7.CallerBar(F("battle-sun1_top.png"));
    var sunOwn = ShinyForge.Services.ThreeDS.SosChain7.OwnHp(F("battlemenu-sun1_top.png"));
    Check(sunFull == (99, 99) && sunHit is { Width: 99, Fill: >= 68 and <= 76 } && sunOwn is > 0.97,
          $"SOS on Sun: caller bar full {sunFull}, losing HP {sunHit}; own HP {sunOwn:0.00} (Exeggutor 318/318)");
    // Sun: white clouds where Ultra Moon shows a helper's name box aren't a helper; the Pokémon in battle is read from "What will
    // NAME do?" (that box covers the name box on Sun), and from the name box while a move plays out
    Check(ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(F("battlemenu-sun3_top.png")) == false
          && ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(F("battlemenu-sun2_top.png")) == false,
          "SOS on Sun: clouds in the sky aren't a helper (one wild Pokémon out)");
    if (TextRecognition.Available)
    {
        var nExeg = ShinyForge.Services.ThreeDS.SosChain7.ActiveName(F("battlemenu-sun2_top.png")) ?? "";
        var nPara = ShinyForge.Services.ThreeDS.SosChain7.ActiveName(F("unknown-sun1_top.png")) ?? "";
        var nScy = ShinyForge.Services.ThreeDS.SosChain7.ActiveName(F("battlemenu-1_top.png")) ?? "";
        Check(ShinyForge.Services.ThreeDS.SosChain7.CloserTo(nExeg, "Exeggutor", "Parasect") == true && ShinyForge.Services.ThreeDS.SosChain7.CloserTo(nPara, "Parasect", "Exeggutor") == true
              && ShinyForge.Services.ThreeDS.SosChain7.CloserTo(nScy, "Scyther", "Exeggutor") == true,
              $"SOS: the Pokémon in battle is read on Sun and Ultra Moon (\"{nExeg}\", \"{nPara}\", \"{nScy}\")");
    }
    // Sun with a helper out (real Sun picture: a full Geodude helper, the caller at 1 HP): the helper's bar has its own box left
    // of the caller's, which stays where it was - the caller's box alone is not "no helper" (the bot False Swiped the caller
    // turn after turn while the helper hit Parasect)
    {
        var sunTwo = F("sos-sun-helper_top.png");
        Check(ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(sunTwo) == true && ShinyForge.Services.ThreeDS.SosChain7.HelperSideFromBars(sunTwo) == "Left"
              && ShinyForge.Services.ThreeDS.SosChain7.HelperBarSunMoon(sunTwo) == (99, 99) && ShinyForge.Services.ThreeDS.SosChain7.CallerBar(sunTwo) is { Fill: <= 2, Width: 99 }
              && ShinyForge.Services.ThreeDS.SosChain7.HelperBarSunMoon(F("battlemenu-sun1_top.png")) == null,
              "SOS on Sun: a helper is seen by its own HP bar box on the left; the caller at 1 HP on the right");
    }
    // a status condition on the badge of your Pokémon's HP box (real Sun pictures: Parasect paralysed; the badge takes turns
    // with the level), and as text recognition read it on the way
    Check(ShinyForge.Services.ThreeDS.SosChain7.StatusWord(", PAR.QLYSTS") == "paralysis" && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("- P4RAYSiS") == "paralysis"
          && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("SLEEP") == "sleep" && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("POISON") == "poison"
          && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("BURN") == "a burn" && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("FROZEN") == "freezing"
          && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("Lv. 100") == null && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("L v. IOO") == null
          && ShinyForge.Services.ThreeDS.SosChain7.StatusWord("Parasect") == null, "SOS: status badges read as their condition (not the level or a name)");
    if (TextRecognition.Available)
        Check(ShinyForge.Services.ThreeDS.SosChain7.StatusOnBox(F("sos-sun-paralysis_top.png")) == "paralysis" && ShinyForge.Services.ThreeDS.SosChain7.StatusOnBox(F("sos-sun-level_top.png")) == null
              && ShinyForge.Services.ThreeDS.SosChain7.StatusOnBox(F("battle-sun1_top.png")) == null && ShinyForge.Services.ThreeDS.SosChain7.StatusOnBox(F("sos-helperleft_top.png")) == null,
              "SOS: paralysis read from the badge on Parasect's HP box (real Sun); none on the level or on healthy Pokémon");
    if (TextRecognition.Available)
        Check(ShinyForge.Services.ThreeDS.SosChain7.OwnHp(F("sos-sun-menuparalysis_top.png")) is > 0.5 and < 0.7
              && ShinyForge.Services.ThreeDS.SosChain7.StatusOnBox(F("sos-sun-menuparalysis_top.png")) == "paralysis",
              "SOS on Sun: at the battle menu the HP box and its paralysis badge are read (real Sun: missed during the turns for 4 minutes)");
    // after an item the bot waits for the turn to start: the cloud screen counts as the turn, the Bag (with its Pokémon list)
    // and the battle menu don't (a real Sun showed the menu for a moment after the Bag, and the next Orb was tried mid-turn)
    {
        ShinyForge.Services.ThreeDS.Frame Bt(string n) => ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", n), 320, 240);
        var uSim = new SosSim(new ShinyForge.Services.ThreeDS.SosLayout());
        var sunB = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions(), ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_sun"), uSim, uSim);
        bool InTurn(string n) => sunB.CursorRow(Bt(n)) == null && !ShinyForge.Services.ThreeDS.SosChain7.PartyListShown(Bt(n));
        Check(InTurn("sos-sun-turnclouds_bot.png") && !InTurn("sos-sun-bagparty_bot.png") && !InTurn("sos-sunbag-items_bot.png"),
              "SOS on Sun: after an item, the turn is seen to start on the cloud screen - not on the Bag or its Pokémon list");
    }
    // Moon is played exactly like Sun, and Ultra Sun exactly like Ultra Moon: everything learned on a real Sun / Ultra Moon
    // (memory map, Bag layout and tabs, Bag in memory, Max Potion / Elixir / Full Restore pockets, the planner's move lists,
    // the 3DS game data) must come out the same for its partner game
    {
        var T3 = typeof(ShinyForge.Services.ThreeDS.SosChain7);
        var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        ShinyForge.Services.ThreeDS.Game3DS G(string id) => ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == id);
        string BotShape(string id)
        {
            var sim0 = new SosSim(new ShinyForge.Services.ThreeDS.SosLayout());
            var bot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions(), G(id), sim0, sim0);
            object? P(string n) => T3.GetProperty(n, bf)?.GetValue(bot);
            var tabs = (int[][])P("BagTabs")!;
            var rows = string.Join(",", Enumerable.Range(0, 7).Select(r => T3.GetMethod("RowY", bf)!.Invoke(bot, new object[] { r })));
            var bagFrame = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-sunbag-items_bot.png"), 320, 240);
            return $"map {ShinyForge.Services.ThreeDS.SosMap.For(G(id))} sunBag {P("SunMoonBag")} tabs {string.Join(" ", tabs.Select(t => t[0] + "/" + t[1]))} rows {rows} "
                 + $"medicine {P("MedicineTab")} status {P("StatusTab")} battle {P("BattleItemsTab")} pointer {bot.CursorRow(bagFrame)}";
        }
        string Bag7Shape(string id)
        {
            var b7 = typeof(ShinyForge.Services.ThreeDS.Bag7);
            object? S(string n) => b7.GetMethod(n, bf)?.Invoke(null, new object[] { G(id) });
            var pouches = (System.Collections.IEnumerable)S("Pouches")!;
            var lay = S("Layout")!; var lt = lay.GetType();
            return string.Join(";", pouches.Cast<object>()) + $" len {lt.GetField("Item2")!.GetValue(lay)} from {lt.GetField("Item3")!.GetValue(lay)} measured {S("MeasuredFromTrainer")}";
        }
        string GameShape(string id)
        {
            var g = G(id);
            return string.Join("|", g.GetType().GetProperties().Where(pr => pr.Name is not ("Name" or "ShinyForgeId" or "TitleIds"))
                .Select(pr => pr.Name + "=" + (pr.GetValue(g) is System.Collections.IEnumerable e and not string ? string.Join(",", e.Cast<object>()) : pr.GetValue(g))));
        }
        bool Ultra(string id) => ShinyForge.Services.ThreeDS.SosPlanner.LearnableThreats(74, id is "3ds_usun" or "3ds_umoon") is { } t && t.Count >= 0;
        foreach (var (a2, b2, what) in new[] { ("3ds_sun", "3ds_moon", "Moon plays like Sun"), ("3ds_umoon", "3ds_usun", "Ultra Sun plays like Ultra Moon") })
        {
            string sa = BotShape(a2), sb = BotShape(b2), ba = Bag7Shape(a2), bb = Bag7Shape(b2), ga = GameShape(a2), gb = GameShape(b2);
            Check(sa == sb && ba == bb && ga == gb && Ultra(a2) == Ultra(b2),
                  $"SOS: {what} - same memory map, Bag tabs / rows / pockets, Bag in memory and 3DS data ({sb})" + (sa == sb ? "" : $" vs {sa}") + (ba == bb ? "" : $" Bag7 {bb} vs {ba}") + (ga == gb ? "" : $" game {gb} vs {ga}"));
        }
        Check(BotShape("3ds_sun") != BotShape("3ds_umoon"), "SOS: Sun / Moon and Ultra Sun / Ultra Moon are told apart (their Bags differ)");
    }
    // Sun's battle Bag: the item rows start lower than Ultra Moon's (the pocket tabs are along the top) - the pointer on X Sp. Def
    {
        var sunGame = ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_sun");
        var sunSim = new SosSim(new ShinyForge.Services.ThreeDS.SosLayout()); var sunBot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions(), sunGame, sunSim, sunSim);
        var sunBag = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", "sos-sunbag-items_bot.png"), 320, 240);
        Check(sunBot.CursorRow(sunBag) == 3, "SOS on Sun: the Bag's pointer is found on X Sp. Def's row (row " + sunBot.CursorRow(sunBag) + ")");
        ShinyForge.Services.ThreeDS.Frame B(string n) => ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", n), 320, 240);
        Check(!ShinyForge.Services.ThreeDS.SosChain7.ListMoved(B("sos-sunbag-pointer1_bot.png"), B("sos-sunbag-pointer2_bot.png"))
              && ShinyForge.Services.ThreeDS.SosChain7.ListMoved(B("sos-sunbag-pointer2_bot.png"), B("sos-sunbag-end_bot.png"))
              && ShinyForge.Services.ThreeDS.SosChain7.ListMoved(sunBag, B("sos-sunbag-pointer1_bot.png")),
              "SOS on Sun: the Bag search tells the list scrolling from the pointer moving inside the page (real Sun pictures)");
    }

    // the Bag from memory: a made-up Ultra Moon item block, found away from where the save layout says
    var um = ShinyForge.Services.ThreeDS.Games3DS.All.First(g => g.ShinyForgeId == "3ds_umoon");
    var block = new byte[0xE28];
    void Entry(int at, int item, int count) => BitConverter.GetBytes((uint)(item | count << 10)).CopyTo(block, at);
    var usum = new SAV7USUM();
    bool orbInItems = usum.Inventory.Pouches.First(p => p.Type == InventoryType.Items).CanContain((ushort)ShinyForge.Services.ThreeDS.Bag7.AdrenalineOrb);
    Entry(orbInItems ? 0 : 0xDFC, ShinyForge.Services.ThreeDS.Bag7.AdrenalineOrb, 12);
    Entry(orbInItems ? 4 : 0, (int)PKHeX.Core.GameInfo.Strings.Item.ToList().IndexOf("Poké Doll"), 3);
    Entry(0xB74, ShinyForge.Services.ThreeDS.Bag7.MaxElixir, 991);
    Entry(0xB78, ShinyForge.Services.ThreeDS.Bag7.Elixir, 20);
    Entry(0xB7C, ShinyForge.Services.ThreeDS.Bag7.MaxPotion, 4);
    Entry(0x6AC, ShinyForge.Services.ThreeDS.Bag7.ShinyCharm, 1);
    var parsed = ShinyForge.Services.ThreeDS.Bag7.Parse(um, block);
    Check(parsed != null && parsed[ShinyForge.Services.ThreeDS.Bag7.MaxElixir] == 991 && parsed[ShinyForge.Services.ThreeDS.Bag7.MaxPotion] == 4 && parsed.ContainsKey(ShinyForge.Services.ThreeDS.Bag7.ShinyCharm),
          $"SOS Bag: an item block reads as the Bag (Max Elixir {parsed?.GetValueOrDefault(ShinyForge.Services.ThreeDS.Bag7.MaxElixir)}, Max Potion {parsed?.GetValueOrDefault(ShinyForge.Services.ThreeDS.Bag7.MaxPotion)}, Shiny Charm)");
    // a key item kept with a count of 0 (a real Sun's Professor's Mask) doesn't make it "not a Bag", and counts as owned
    Entry(0x6B0, 843, 0);
    var withZero = ShinyForge.Services.ThreeDS.Bag7.Parse(um, block);
    Check(withZero != null && withZero.ContainsKey(843) && withZero[ShinyForge.Services.ThreeDS.Bag7.MaxElixir] == 991, "SOS Bag: a key item kept with no count is still read as the Bag (real Sun)");
    var junk = new byte[0xE28]; new Random(7).NextBytes(junk);
    Check(ShinyForge.Services.ThreeDS.Bag7.Parse(um, junk) == null && ShinyForge.Services.ThreeDS.Bag7.Parse(um, new byte[0xE28]) == null, "SOS Bag: random or empty memory isn't taken for the Bag");
    if (AppPaths.IsPortable)
    {
        var bagAt = um.TrainerTID - 0x2340;
        var bagMem = new BagMem(um.TrainerTID - 0x30000, 0x40000 + 0x1000);
        bagMem.Put(bagAt, block);
        var foundAt = ShinyForge.Services.ThreeDS.Bag7.Find(bagMem, um);
        Check(foundAt == bagAt, $"SOS Bag: found in memory when it isn't where the save layout says (0x{foundAt:X8}, put at 0x{bagAt:X8})");
    }
    else Console.WriteLine("   (Bag search skipped: it remembers the address it finds, so it runs only in a portable copy)");

    // the chain with a target: a shiny that doesn't match is knocked out and the chain goes on; "Stop at any shiny" stops
    var layout = new ShinyForge.Services.ThreeDS.SosLayout();
    var helperTop = F("sos-helperleft_top.png"); var aloneTop = F("sos-helpergone_top.png");
    (bool Found, ShinyForge.Services.ThreeDS.SosChain7 Bot, SosSim Sim, List<string> Log) Chain(ShinyForge.Services.ThreeDS.SosTarget? t, int maxChain, Func<SosSim, ShinyForge.Services.ThreeDS.Frame>? top = null)
    {
        // battle-1_top shows Scyther in battle: the sim starts with it out (set-up done)
        var sim = new SosSim(layout) { ShinyAt = 6, MissAt = -1, Active = top == null ? 0 : 1, CallerHarvest = true, CallerLeppa = true };
        var log = new List<string>();
        var bot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions
        {
            Layout = layout, Screen = sim.Screen, Top = () => top?.Invoke(sim) ?? (sim.HelperOut ? helperTop : aloneTop), Target = t, MaxChain = maxChain,
            LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test3.csv"),
        }, um, sim, sim);
        bot.Log += log.Add;
        bool found = false;
        Task.Run(() => found = bot.Run(new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token)).Wait(TimeSpan.FromSeconds(130));
        return (found, bot, sim, log);
    }
    if (SosPart("chain"))
    {
    var picky = new ShinyForge.Services.ThreeDS.SosTarget { Species = (int)Species.Rattata, MinIvs = new[] { 31, 0, 0, 0, 0, 0 } };   // the sim's helpers have 0 IVs
    var a = Chain(picky, 9);
    Check(!a.Found && a.Bot.Chain == 9 && a.Log.Any(l => l.Contains("not your target")) && a.Bot.Recent.Any(m => m.Pokemon.IsShiny && !m.Stop) && !a.Sim.CallerFainted,
          $"SOS chain: a shiny that isn't the target is knocked out and the chain goes on (ended at chain {a.Bot.Chain})");
    picky.StopAtAnyShiny = true;
    var b = Chain(picky, 9);
    Check(b.Found && b.Bot.Chain == 6, $"SOS chain: with \"Stop at any shiny\" it stops on that shiny (chain {b.Bot.Chain})");
    // False Swipe again until the caller's bar shows 1 HP: the bar stays full for the first two False Swipes (as the game
    // shows it: alone before the first helper, then with the helper on the left and the caller's longer bar full)
    var px = (byte[])helperTop.Rgb.Clone();
    foreach (var y in new[] { 22, 23 })
        for (int x = 286; x < 286 + 83; x++) { int i = (y * 400 + x) * 3; (px[i], px[i + 1], px[i + 2]) = ((byte)60, (byte)220, (byte)80); }
    var helperFullTop = new ShinyForge.Services.ThreeDS.Frame(400, 240, px);
    Check(ShinyForge.Services.ThreeDS.SosChain7.CallerBar(helperFullTop) == (83, 83), "SOS caller bar: a full bar with a helper out reads full");
    var c = Chain(null, 3, sim => sim.Turns.Count(t => t.StartsWith("False Swipe→caller")) < 3 ? (sim.HelperOut ? helperFullTop : F("battle-1_top.png")) : sim.HelperOut ? helperTop : aloneTop);
    var swipesFirst = c.Sim.Turns.TakeWhile(t => !t.StartsWith("X-Scissor")).Count(t => t == "False Swipe→caller");
    bool cOk = swipesFirst == 3 && c.Log.Any(l => l.Contains("False Swipe again")) && !c.Sim.CallerFainted && !c.Sim.Turns.Any(t => t.StartsWith("False Swipe→helper") || t.EndsWith("?")) && c.Bot.Chain == 3;
    if (!cOk) Console.WriteLine($"   chain {c.Bot.Chain}, turns: " + string.Join(", ", c.Sim.Turns.Take(30)));
    Check(cOk, $"SOS chain: False Swipe is used again on the caller until its bar shows 1 HP ({swipesFirst} False Swipes on it before the first knock-out, never on a helper)");
    // a bar that never moves (misread, or every False Swipe missed): retried only 3 times, then the chain goes on
    var d = Chain(null, 3, sim => sim.HelperOut ? helperFullTop : F("battle-1_top.png"));
    var stuck = d.Sim.Turns.TakeWhile(t => !t.StartsWith("X-Scissor")).Count(t => t == "False Swipe→caller");
    Check(stuck == 4 && d.Bot.Chain == 3 && !d.Sim.CallerFainted && d.Log.Any(l => l.Contains("doesn't move")),
          $"SOS chain: a caller bar that never moves is False Swiped only 3 more times, then the chain goes on ({stuck} False Swipes, chain {d.Bot.Chain})");

    }
    // ---- Imprison: once the caller is at 1 HP, the Pokémon with Imprison comes in, uses it, then knocks out the helpers with
    // its own moves (never Surf - it would hit the caller too)
    Check(ShinyForge.Services.ThreeDS.SosMoves.HitsBothFoes(57) && ShinyForge.Services.ThreeDS.SosMoves.FaintsUser(153) && !ShinyForge.Services.ThreeDS.SosMoves.HitsBothFoes(94)
          && ShinyForge.Services.ThreeDS.SosMoves.KnockOutChoices(new[] { 286, 57, 94, 247 }, null).SequenceEqual(new[] { 2, 3 })
          && ShinyForge.Services.ThreeDS.SosMoves.KnockOutChoices(new[] { 286, 57, 94, 247 }, new[] { 3, 1 }).SequenceEqual(new[] { 3 }),
          "SOS Imprison: Surf and Explosion are never knock-out moves; the chosen order is kept (Imprison, Surf, Psychic, Shadow Ball → Psychic, Shadow Ball)");
    // Imprison, Surf, Psychic, Teleport - the caller knows Teleport too, so the plan needs Imprison (Imprison stops only moves its Pokémon knows)
    PKM Mime() => SosSim.Make(Species.MrMime, 60, new ushort[] { 286, 57, 94, 100 }, 43, 0, false);
    (ShinyForge.Services.ThreeDS.SosChain7 Bot, SosSim Sim, List<string> Log) ImpChain(int maxChain, Func<SosSim, ShinyForge.Services.ThreeDS.Frame?>? top, bool useImprison = true, int knocker = -1, int imprisoner = -1, bool teleport = true, int lose = -1, Func<SosSim, bool>? noHelp = null)
    {
        var sim = new SosSim(layout, Mime()) { ShinyAt = 999, MissAt = -1, NoHelp = noHelp };
        if (lose >= 0) { sim.ShowPp(2); sim.LoseImprison = lose; }
        if (teleport) sim.CallerKnows(33, 100);   // Tackle, Teleport
        var log = new List<string>();
        var bot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions
        {
            Layout = layout, Screen = sim.Screen, Top = top == null ? null : () => top(sim), MaxChain = maxChain, UseImprison = useImprison, KnockerSlot = knocker, ImprisonSlot = imprisoner,
            LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test4.csv"),
        }, um, sim, sim);
        bot.Log += log.Add;
        Task.Run(() => bot.Run(new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token)).Wait(TimeSpan.FromSeconds(130));
        return (bot, sim, log);
    }
    ShinyForge.Services.ThreeDS.Frame Blank(ShinyForge.Services.ThreeDS.Frame f, bool fullBar)
    {
        var q = (byte[])f.Rgb.Clone();
        for (int y = 198; y < 216; y++) for (int x = 0; x < 80; x++) { int i = (y * 400 + x) * 3; q[i] = q[i + 1] = q[i + 2] = 0; }
        if (fullBar)
            foreach (var y in new[] { 22, 23 })
                for (int x = 286; x < 286 + 83; x++) { int i = (y * 400 + x) * 3; (q[i], q[i + 1], q[i + 2]) = ((byte)60, (byte)220, (byte)80); }
        return new ShinyForge.Services.ThreeDS.Frame(400, 240, q);
    }
    var hOne = Blank(helperTop, false); var hFull = Blank(helperTop, true); var aOne = Blank(aloneTop, false);
    if (SosPart("imprison"))
    {
    // the trainer's white shorts or a Smeargle's hat passing at the top of the screen at night were taken for a helper's name box,
    // and the caller was attacked (a real Ultra Moon): the helper's own HP bar is looked for now
    var shorts = F("sos-trainerpasses_top.png"); var hat = F("sos-hatpasses_top.png");
    Check(ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(shorts) == false && ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(hat) == false,
          "SOS helper check: the trainer or a Smeargle passing by isn't a helper (the picture from the chain that ended)");
    Check(ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(F("sos-helperday_top.png")) == true && ShinyForge.Services.ThreeDS.SosChain7.HelperOnField(F("sos-helpercave_top.png")) == true,
          "SOS helper check: a helper is seen by its HP bar by day and in a cave (real Ultra Moon)");
    // helpers with Pickup can take the caller's Leppa Berry when they survive a turn (two real Meowth chains ended with Struggle):
    // they get the surest knock-out move, the others the picked order; a move one survived isn't tried on it first again
    const int PlayRough = 583, Moonblast = 585, Bite = 44, Psychic = 94;
    var alola = new PK7 { Species = (ushort)Species.Meowth, Form = 1, Ability = 53, CurrentLevel = 8 }; var tech = new PK7 { Species = (ushort)Species.Meowth, Form = 1, Ability = 101, CurrentLevel = 8 };
    var paint = new[] { 286, PlayRough, Moonblast, Bite };
    Check(ShinyForge.Services.ThreeDS.SosMoves.OrderFor(alola, paint, new[] { 1, 2, 3 }).SequenceEqual(new[] { 2, 3, 1 })
          && ShinyForge.Services.ThreeDS.SosMoves.OrderFor(tech, paint, new[] { 1, 2, 3 }).SequenceEqual(new[] { 1, 2, 3 })
          && ShinyForge.Services.ThreeDS.SosMoves.OrderFor(alola, new[] { 286, Psychic, PlayRough, Bite }, new[] { 1, 2, 3 }).SequenceEqual(new[] { 3, 2, 1 }),
          "SOS Pickup: a Pickup helper gets Moonblast before Play Rough, one without it the picked order, and never first a move that can't touch it (Psychic on a Dark type)");
    foreach (var useless in new[] { 0, Moonblast })
    {
        var ps = new SosSim(layout, SosSim.Make(Species.Smeargle, 100, new ushort[] { 286, PlayRough, Moonblast, Bite }, 101, 0, false)) { ShinyAt = 999, MissAt = -1, HelperAbility = c => c % 2 == 0 ? 53 : 55, Useless = useless };
        ps.CallerKnows(33, 44);
        var pl = new List<string>();
        var pb = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions { Layout = layout, Screen = ps.Screen, Top = () => ps.HelperOut ? hOne : aOne, MaxChain = 7, UseImprison = true, ImprisonSlot = 2, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test8.csv") }, um, ps, ps);
        pb.Log += pl.Add;
        Task.Run(() => pb.Run(new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token)).Wait(TimeSpan.FromSeconds(70));
        var kos = ps.Turns.SkipWhile(t => t != "Imprison").Skip(1).ToList();
        var want = useless == 0 ? new[] { "Play Rough→helper", "Moonblast→helper" } : new[] { "Play Rough→helper", "Moonblast→helper", "Bite→helper" };
        int at0 = kos.IndexOf("Play Rough→helper");
        Check(!ps.CallerFainted && pb.Chain == 7 && at0 is 0 or 1 or 2 && kos.Skip(at0).Take(want.Length * 2).SequenceEqual(want.Concat(want)),
              $"SOS Pickup: every other helper has it{(useless == 0 ? "" : " and survives Moonblast")} ({string.Join(", ", kos.Take(8))})");
    }
    var passing = Blank(shorts, false);
    var np = ImpChain(4, sim => sim.HelperOut ? hOne : passing, noHelp: sim => sim.Turns.Count is <= 8 or 11 or 12);
    Check(!np.Sim.CallerFainted && np.Bot.Chain == 4 && np.Sim.Turns.Any(t => t is "Psychic→helper" or "X-Scissor→helper") && !np.Sim.Turns.Any(t => t is "Psychic→caller" or "X-Scissor→caller"),
          $"SOS chain: calls that go unanswered with the trainer passing by - the caller is never attacked (chain {np.Bot.Chain}: {string.Join(", ", np.Sim.Turns.Take(14))})");
    var e = ImpChain(6, null);
    var afterSwipe = e.Sim.Turns.SkipWhile(t => t != "False Swipe→caller").Skip(1).ToList();
    bool eOk = afterSwipe.Count >= 4 && afterSwipe[0] == "switch 2" && afterSwipe[1] == "Imprison"
               && afterSwipe.Skip(2).All(t => t == "Psychic→helper") && !e.Sim.Turns.Any(t => t.StartsWith("Surf") || t.EndsWith("?"))
               && !e.Sim.CallerFainted && e.Bot.Chain == 6 && e.Bot.ActiveSlot == 2 && e.Sim.Active == 2 && e.Sim.Imprisoned;
    if (!eOk) Console.WriteLine($"   chain {e.Bot.Chain}, turns: " + string.Join(", ", e.Sim.Turns.Take(30)));
    Check(eOk, "SOS Imprison: set-up, False Swipe, switch to Mr. Mime, Imprison, then Psychic on every helper - never Surf, never the caller (" +
               string.Join(", ", e.Sim.Turns.Take(7)) + " ...)");
    // a caller with nothing to stop: the picked Imprison Pokémon - or, on Auto, the one picked to knock out helpers - still uses
    // Imprison as its first move, with a helper out (the simulated caller always calls at the end of a turn)
    foreach (var (how, pick, knock) in new[] { ("picked for Imprison", 2, -1), ("picked for both", 2, 2), ("picked to knock out helpers", -1, 2) })
    {
        var ic = ImpChain(6, null, knocker: knock, imprisoner: pick, teleport: false);
        var aAfter = ic.Sim.Turns.SkipWhile(t => t != "False Swipe→caller").Skip(1).ToList();
        Check(aAfter.Count >= 3 && aAfter[0] == "switch 2" && aAfter[1] == "Imprison" && aAfter.Skip(2).All(t => t == "Psychic→helper")
              && ic.Sim.Imprisoned && !ic.Sim.CallerFainted && ic.Bot.Chain == 6,
              $"SOS Imprison: Mr. Mime {how}, a caller with nothing to stop - Imprison is still its first move ({string.Join(", ", ic.Sim.Turns.Take(7))} ...)");
    }
    // Imprison that didn't go through (its PP stays the same) is used again before anything else, 3 times at most
    foreach (var (lose, want) in new[] { (0, "Imprison"), (1, "Imprison lost, Imprison"), (5, "Imprison lost, Imprison lost, Imprison lost") })
    {
        var lost = ImpChain(7, null, imprisoner: 2, teleport: false, lose: lose);
        var tried = string.Join(", ", lost.Sim.Turns.SkipWhile(t => t != "switch 2").Skip(1).TakeWhile(t => t.StartsWith("Imprison")));
        Check(tried == want && !lost.Sim.Turns.SkipWhile(t => t != "Psychic→helper").Any(t => t.StartsWith("Imprison")) && lost.Bot.Chain == 7,
              $"SOS Imprison: not going through {lose} times → {tried}, then Psychic");
    }
    var off = ImpChain(4, null, useImprison: false);
    // the plan edited: Imprison off, Mr. Mime picked to knock out helpers - it comes in at 1 HP and uses Psychic, never Imprison
    var kn = ImpChain(6, null, useImprison: false, knocker: 2);
    var knAfter = kn.Sim.Turns.SkipWhile(t => t != "False Swipe→caller").Skip(1).ToList();
    bool knOk = knAfter.Count >= 3 && knAfter[0] == "switch 2" && knAfter.Skip(1).All(t => t == "Psychic→helper" || t == "Adrenaline Orb")
                && knAfter.Contains("Psychic→helper") && !kn.Sim.Turns.Any(t => t.StartsWith("Imprison") || t.StartsWith("Surf") || t.EndsWith("?"))
                && !kn.Sim.CallerFainted && kn.Bot.Chain == 6 && kn.Bot.ActiveSlot == 2;
    if (!knOk) Console.WriteLine($"   chain {kn.Bot.Chain}, turns: " + string.Join(", ", kn.Sim.Turns.Take(30)));
    Check(knOk, "SOS plan edited: Mr. Mime picked to knock out helpers comes in at 1 HP and uses Psychic on each - no Imprison (" +
                string.Join(", ", kn.Sim.Turns.Take(7)) + " ...)");
    Check(!off.Sim.Turns.Any(t => t.StartsWith("Imprison") || t == "switch 2") && off.Bot.Chain == 4, "SOS Imprison: turned off, the False Swipe Pokémon chains on its own");

    // the caller healed above 1 HP after Imprison (it's Mr. Mime in battle, which has no False Swipe): the False Swipe Pokémon
    // comes back, False Swipes, then Mr. Mime comes in again and uses Imprison again - each switch tapping the right place on
    // the battle's Pokémon screen (the one in battle is listed first). The name box is blanked: the frames show a Scyther
    var g = ImpChain(8, sim =>
    {
        int imp = sim.Turns.IndexOf("Imprison");
        bool healed = imp >= 0 && !sim.Turns.Skip(imp).Contains("switch 1");   // after the first Imprison, until Scyther is back
        return healed && sim.HelperOut ? hFull : sim.HelperOut ? hOne : aOne;
    });
    var gt = g.Sim.Turns;
    int firstImp = gt.IndexOf("Imprison");
    var back = firstImp < 0 ? new List<string>() : gt.Skip(firstImp + 1).Where(t => !t.EndsWith("→helper")).Take(4).ToList();
    bool gOk = back.SequenceEqual(new[] { "switch 1", "False Swipe→caller", "switch 2", "Imprison" }) && !g.Sim.CallerFainted
               && !gt.Any(t => t.StartsWith("Surf") || t.EndsWith("?") || t == "switch 0") && g.Bot.Chain == 8 && g.Sim.Active == 2;
    if (!gOk) { Console.WriteLine($"   chain {g.Bot.Chain}, turns: " + string.Join(", ", gt.Take(40))); foreach (var l in g.Log.TakeLast(12)) Console.WriteLine("   log: " + l); }
    Check(gOk, $"SOS Imprison: the caller above 1 HP after Imprison → back to Scyther, False Swipe, back to Mr. Mime, Imprison again ({string.Join(", ", back)})");

    {
        // the numbers the window shows, as published: 1 in 4,096 / 820 / 455 / 315, with the Shiny Charm 1 in 1,366 / 586 / 373 / 273
        string O(int chain, bool charm) => ShinyForge.Services.ThreeDS.SosOdds.OneIn(chain, charm);
        Check(new[] { 0, 10, 11, 16, 20, 21, 30, 31, 255 }.Select(c => O(c, false)).SequenceEqual(new[] { "1 in 4,096", "1 in 4,096", "1 in 820", "1 in 820", "1 in 820", "1 in 456", "1 in 456", "1 in 316", "1 in 316" })
              && new[] { 0, 11, 21, 31 }.Select(c => O(c, true)).SequenceEqual(new[] { "1 in 1,366", "1 in 586", "1 in 373", "1 in 274" }), "SOS odds: every step, with and without the Shiny Charm");
        int C(int chain, bool sun) => ShinyForge.Services.ThreeDS.SosOdds.PerfectIvs(ShinyForge.Services.ThreeDS.SosOdds.Counter(chain, sun));
        // sure perfect IVs of the next helper as really logged (2026-12-14 to 20): Sun starts over after 255, Ultra Moon doesn't
        Check(new[] { 255, 256, 260, 261, 266, 276, 286, 511, 512, 517, 542 }.Select(c => C(c, true)).SequenceEqual(new[] { 4, 0, 0, 1, 2, 3, 4, 4, 0, 1, 4 })
              && new[] { 255, 256, 300, 512, 613 }.All(c => C(c, false) == 4), "SOS odds: past 255 Sun / Moon start over, Ultra Sun / Ultra Moon keep the best (as in real logged chains)");
        int? R(int noted, int counter, bool sun) => ShinyForge.Services.ThreeDS.SosResume.RealChain(noted, counter, sun);
        Check(R(300, 44, true) == 300 && R(254, 1, true) == 257 && R(300, 46, true) == 302 && R(20, 3, true) == null && R(300, 255, false) == 300 && R(20, 3, false) == null && R(14, 15, false) == 15,
              "SOS resume: the real chain past 255 from the note and the game's counter (Sun starts over, Ultra Moon stands still)");
    }
    }

    // ---- stopped and started again: the chain goes on where it was, nothing of the set-up is done twice
    if (SosPart("resume"))
    {
        var note = Path.Combine(work, "sos_resume_test.json");
        var resumeLog = new List<string>();
        ShinyForge.Services.ThreeDS.SosChain7 Resumed(SosSim sim, int stopAtTurn, int maxChain, Func<ShinyForge.Services.ThreeDS.Frame?>? top = null, bool names = true, int? imprisoner = 2)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var bot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions
            {
                Layout = layout, Top = top, MaxChain = maxChain, ImprisonSlot = imprisoner ?? -1, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test7.csv"), ResumeFile = note,
                Screen = () => { var r = sim.Screen(); if (sim.Turns.Count >= stopAtTurn) cts.Cancel(); return r; },
                ReadName = () => names ? GameInfo.Strings.Species[sim.Party[sim.Active].Species] : null,
            }, um, sim, sim);
            bot.Log += resumeLog.Add;
            var run = Task.Run(() => bot.Run(cts.Token));
            run.Wait(TimeSpan.FromSeconds(65));
            return bot;
        }
        SosSim NewSim() => new(layout, Mime()) { ShinyAt = 999, MissAt = -1 };
        var first = new[] { "Skill Swap→caller", "Bestow→caller", "switch 1", "False Swipe→caller", "switch 2", "Imprison" };
        foreach (var names in new[] { true, false })
        {
            var wrong = new List<string>();
            for (int at = 1; at <= 8; at++)
            {
                File.Delete(note);
                var sim = NewSim();
                Resumed(sim, at, 99, names: names);
                int atStop = sim.Turns.Count, chainAtStop = sim.Chain;
                var rb = Resumed(sim, int.MaxValue, chainAtStop + 5, names: names);
                // sim.Turns holds both runs: the opening once, then only knock-outs (a set-up move needs a target with a helper out)
                var t = sim.Turns;
                if (!(t.Take(6).SequenceEqual(first) && t.Skip(6).All(x => x == "Psychic→helper") && !sim.CallerFainted && rb.Chain == chainAtStop + 5 && atStop == at))
                    wrong.Add($"stopped after {at}: {string.Join(", ", t.Take(14))} (chain {rb.Chain})");
            }
            foreach (var w in wrong) Console.WriteLine("   " + w);
            Check(wrong.Count == 0, $"SOS resume: stopped after any of the first 8 turns and started again, the chain goes on - no step done twice ({(names ? "names read" : "names not readable")})");
        }
        // the note lost (or the chain was run by an older version): still no set-up with Mr. Mime in battle
        {
            File.Delete(note);
            var sim = NewSim(); Resumed(sim, 8, 99); File.Delete(note);
            int n = sim.Turns.Count; var rb = Resumed(sim, int.MaxValue, sim.Chain + 4);
            var t = sim.Turns.Skip(n).ToList();
            Check(t.Count > 2 && t[0] == "Imprison" && t.Skip(1).All(x => x == "Psychic→helper") && !sim.CallerFainted, $"SOS resume: without its note, the chain still goes on from the game ({string.Join(", ", t)})");
            // another Pokémon switched in by hand in between: the screen is believed, not the note
            File.Delete(note);
            sim = NewSim(); Resumed(sim, 8, 99); sim.StartWith(1); n = sim.Turns.Count;
            Resumed(sim, int.MaxValue, sim.Chain + 4); t = sim.Turns.Skip(n).ToList();
            Check(t.Count > 3 && t[0] == "switch 2" && t[1] == "Imprison" && t.Skip(2).All(x => x == "Psychic→helper") && !sim.CallerFainted, $"SOS resume: Scyther put in by hand while stopped - Mr. Mime comes back in and uses Imprison ({string.Join(", ", t)})");
            // names unreadable, no note, a chain going: nothing is pressed
            File.Delete(note);
            sim = NewSim(); Resumed(sim, 8, 99); File.Delete(note); n = sim.Turns.Count;
            Resumed(sim, int.MaxValue, 99, names: false);
            Check(sim.Turns.Count == n && resumeLog.Any(l => l.Contains("nothing was pressed")), "SOS resume: no way to tell who is in battle - nothing is pressed");
        }
        // a real Ultra Moon, 2026-12-20: the lead back in battle with the set-up long done, the caller at 1 HP, a new helper out
        foreach (var shiny in new[] { false, true })
        {
            File.Delete(note);
            var sim = NewSim(); sim.StartAt(14); sim.HelperNow(shiny); sim.ShowPp(0);
            var rb = Resumed(sim, int.MaxValue, 18, () => sim.HelperOut ? hOne : aOne);
            var t = sim.Turns;
            Check(shiny ? t.Count == 0 && rb.Chain == 14 && rb.Recent.Any(m => m.Stop)
                        : t.Count > 3 && t[0] == "switch 2" && t[1] == "Imprison" && t.Skip(2).All(x => x == "Psychic→helper") && rb.Chain == 18 && !sim.CallerFainted,
                  shiny ? "SOS resume: the helper out when it starts is shiny - it stops at once" : $"SOS resume: the lead in battle with the set-up done - no set-up again, Mr. Mime comes in ({string.Join(", ", t)})");
        }
        // past 255 the game's counter stands still: the note has the real number
        {
            File.Delete(note);
            var sim = NewSim(); sim.StartAt(254); sim.StartWith(2); sim.HelperNow(false);
            var b1 = Resumed(sim, 8, 999); var b2 = Resumed(sim, int.MaxValue, b1.Chain + 3);
            Check(b1.Chain > 256 && b2.Chain == b1.Chain + 3, $"SOS resume: a chain past 255 keeps its number ({b1.Chain} → {b2.Chain})");
        }
        File.Delete(note);
        // the battle's Pokémon list after switches (real Ultra Moon picture): Smeargle, Exeggutor, Trevenant, Scyther
        foreach (var (file, want) in new[] { ("sos-party-switched_bot.png", new[] { 3, 0, 2, 1, -1, -1 }), ("sos-party-switched2_bot.png", new[] { 0, 3, 2, 1, -1, -1 }) })
        {
            var list = ShinyForge.Services.ThreeDS.Frame.Load(Path.Combine(AppContext.BaseDirectory, "frames3ds", file), 320, 240);
            var listed = ShinyForge.Services.ThreeDS.SosChain7.PartyScreenNames(list);
            var places = ShinyForge.Services.ThreeDS.SosChain7.PartyScreenOrder(listed, new[] { "Exeggutor", "Scyther", "Trevenant", "Smeargle", "", "" });
            Check(places.SequenceEqual(want), $"SOS: the battle's Pokémon list is read for who is where ({string.Join(", ", listed.Select(x => x ?? "-"))} = {string.Join(" ", places)})");
        }
    }

    // the caller's PP: it stops before a caller that lost its Leppa Berry uses Struggle
    if (SosPart("struggle"))
    {
        var note = Path.Combine(work, "sos_struggle_test.json");
        var giftLog = new List<string>();
        PKM Smeargle() => SosSim.Make(Species.Smeargle, 100, new ushort[] { 286, 76, 363, 141 }, 101, 0, false);
        SosSim GiftSim() { var s = new SosSim(layout, SosSim.Make(Species.Trevenant, 60, new ushort[] { 285, 271, 241, 275 }, 139, 0, false), Smeargle()) { ShinyAt = 999, MissAt = -1 }; s.CallerKnows(93, 388, 363, 76); return s; }
        ShinyForge.Services.ThreeDS.SosChain7 Gift(SosSim sim, int stopAtTurn, int maxChain, Func<SosSim, ShinyForge.Services.ThreeDS.Frame?>? top = null)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var bot = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions
            {
                Layout = layout, Top = top == null ? null : () => top(sim), MaxChain = maxChain, ImprisonSlot = 3, ImprisonKoMoves = new[] { 3 }, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test8.csv"), ResumeFile = note,
                Screen = () => { var r = sim.Screen(); if (sim.Turns.Count >= stopAtTurn) cts.Cancel(); return r; },
                ReadName = () => GameInfo.Strings.Species[sim.Party[sim.Active].Species],
            }, um, sim, sim);
            bot.Log += giftLog.Add;
            Task.Run(() => bot.Run(cts.Token)).Wait(TimeSpan.FromSeconds(65));
            return bot;
        }
        // the caller's PP: with its berry the chain goes on; without it the bot stops before Struggle
        {
            File.Delete(note);
            var with = GiftSim(); with.ShowCallerPp(6, 3, 15, 10);
            var b1 = Gift(with, int.MaxValue, 40);
            Check(b1.Chain == 40 && !with.Struggled, $"SOS struggle: a caller with its Leppa Berry chains on past its own PP (chain {b1.Chain})");
            File.Delete(note); giftLog.Clear();
            var noBerry = GiftSim(); noBerry.ShowCallerPp(8, 12, 15, 10); noBerry.LoseLeppaAt = 9;
            var b2 = Gift(noBerry, int.MaxValue, 60);
            foreach (var l in giftLog.Where(l => l.Contains("PP left"))) Console.WriteLine("   log: " + l);
            var firstTurns = noBerry.Turns.Take(6).ToArray();
            Check(firstTurns.SequenceEqual(new[] { "Skill Swap→caller", "Bestow→caller", "switch 1", "False Swipe→caller", "switch 3", "Imprison" }), $"SOS struggle: the order of the set-up is the usual one for a caller with Natural Gift ({string.Join(", ", firstTurns)})");
            Check(!noBerry.Struggled && !noBerry.CallerFainted && b2.Chain is > 5 and < 40 && giftLog.Count(l => l.Contains("seems to be gone")) == 1 && giftLog.Count(l => l.Contains("almost no PP left")) == 1,
                  $"SOS struggle: the berry is lost for good - a warning, then it stops before Struggle with the battle open (chain {b2.Chain})");
            // stopped by hand and started again (with its note, and without it): the berry counts as given, so it still stops in time
            foreach (var keepNote in new[] { true, false })
            {
                File.Delete(note); giftLog.Clear();
                var again = GiftSim(); again.ShowCallerPp(8, 12, 15, 10); again.LoseLeppaAt = 9;
                Gift(again, 12, 60);
                if (!keepNote) File.Delete(note);
                var b3 = Gift(again, int.MaxValue, 60);
                Check(!again.Struggled && !again.CallerFainted && b3.Chain < 40 && giftLog.Count(l => l.Contains("almost no PP left")) == 1, $"SOS struggle: also after a stop and a new start {(keepNote ? "with" : "without")} the saved note (chain {b3.Chain})");
            }
            // given another berry after that stop: it goes on
            File.Delete(note);
            noBerry.LoseLeppaAt = int.MaxValue; noBerry.CallerLeppa = true;
            int was = noBerry.Chain;
            var b4 = Gift(noBerry, int.MaxValue, was + 15);
            Check(b4.Chain == was + 15 && !noBerry.Struggled, $"SOS struggle: with a new Leppa Berry the same chain goes on ({was} to {b4.Chain})");
        }
        File.Delete(note);
    }

    if (SosPart("party"))
    {
    // the battle's copy of the party is in battle order (Scyther switched in: Scyther, Exeggutor, Mr. Mime): "Fill from my 3DS"
    // gives the real party order, and the bot knows Scyther is in battle and where each one is on the battle's Pokémon screen
    var simP = new SosSim(layout, Mime()) { ShinyAt = 999, MissAt = -1 };
    simP.CallerKnows(33, 100);
    simP.RealParty(um, new[] { 1, 0, 2 });
    var logP = new List<string>();
    // the screen shows Scyther's name box (a real Ultra Moon picture) when the bot starts; after that no picture
    var scytherTop = F("battle-1_top.png"); int topCalls = 0;
    var botP = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions
    {
        Layout = layout, Screen = simP.Screen, MaxChain = 5, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test5.csv"),
        Top = () => topCalls++ < 5 ? scytherTop : null,
    }, um, simP, simP);
    botP.Log += logP.Add;
    var filled = botP.ReadParty().Select(m => (Species)m.Species).ToList();
    Check(filled.SequenceEqual(new[] { Species.Exeggutor, Species.Scyther, Species.MrMime }),
          $"SOS party: Fill from my 3DS gives the real party order, not the battle's ({string.Join(", ", filled)})");
    var simQ = new SosSim(layout, Mime());
    simQ.RealParty(um, new[] { 0, 1, 2 }, inBattle: false);
    var filledQ = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions { Layout = layout }, um, simQ, simQ).ReadParty().Select(m => (Species)m.Species).ToList();
    Check(filledQ.SequenceEqual(new[] { Species.Exeggutor, Species.Scyther, Species.MrMime }), $"SOS party: outside a battle, Fill reads the party next to the trainer data ({string.Join(", ", filledQ)})");
    Task.Run(() => botP.Run(new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token)).Wait(TimeSpan.FromSeconds(130));
    var pt = simP.Turns;
    bool pOk = logP.Any(l => l.StartsWith("In battle now: Scyther")) && pt.Count > 2 && pt[0] == "False Swipe→caller" && pt[1] == "switch 2" && pt[2] == "Imprison"
               && !pt.Any(t => t.StartsWith("Skill Swap") || t.EndsWith("?") || t == "switch 0") && !simP.CallerFainted && botP.Chain == 5;
    if (!pOk) { Console.WriteLine("   turns: " + string.Join(", ", pt.Take(20))); foreach (var l in logP.Take(12)) Console.WriteLine("   log: " + l); }
    Check(pOk, $"SOS party: Scyther already in battle (its name read from the screen) - no set-up, False Swipe, then the right switch to Mr. Mime ({string.Join(", ", pt.Take(4))})");

    // a caller that knows nothing to stop: Imprison isn't used, the False Swipe Pokémon chains on its own
    var simN = new SosSim(layout, Mime()) { ShinyAt = 999, MissAt = -1 };
    var botN = new ShinyForge.Services.ThreeDS.SosChain7(new ShinyForge.Services.ThreeDS.SosOptions
    {
        Layout = layout, Screen = simN.Screen, MaxChain = 4, LogFile = Path.Combine(Path.GetTempPath(), "sf_sos_test6.csv"),
    }, um, simN, simN);
    Task.Run(() => botN.Run(new CancellationTokenSource(TimeSpan.FromSeconds(120)).Token)).Wait(TimeSpan.FromSeconds(130));
    Check(!simN.Turns.Any(t => t == "Imprison" || t == "switch 2") && botN.Chain == 4,
          $"SOS plan: the caller knows nothing Imprison must stop - no switch to Mr. Mime ({string.Join(", ", simN.Turns.Take(5))})");

    }
    // ---- the planner: target + party → who does what (the user's real Sun party, then with a Damp Parasect)
    if (SosPart("plan"))
    {
        var P = typeof(ShinyForge.Services.ThreeDS.SosPlanMon);
        ShinyForge.Services.ThreeDS.SosPlanMon Mon(Species s, int ability, params int[] moves) => new() { Species = (int)s, Ability = ability, Moves = moves };
        var exeggutor = Mon(Species.Exeggutor, 139, 285, 95, 516, 213);           // Harvest: Skill Swap, Hypnosis, Bestow, Attract
        var smeargle = Mon(Species.Smeargle, 20, 286, 414, 7, 120);               // Imprison, Earth Power, Thunder Punch... Self-Destruct
        var trevenant = Mon(Species.Trevenant, 139, 285, 271, 241, 275);
        var kartana = Mon(Species.Kartana, 224, 206, 404, 533, 348);              // False Swipe, X-Scissor, Sacred Sword, Leaf Blade
        var parasect = Mon(Species.Parasect, 6, 147, 206, 404, 141);              // Damp: Spore, False Swipe, X-Scissor, Leech Life
        var geodude = new ShinyForge.Services.ThreeDS.SosPlanCaller { Species = (int)Species.Geodude };
        var threats = ShinyForge.Services.ThreeDS.SosPlanner.LearnableThreats((int)Species.Geodude, false);
        int sdLevel = threats.FirstOrDefault(t => t.Move == 120).Level;
        var before = ShinyForge.Services.ThreeDS.SosPlanner.WildMoves((int)Species.Geodude, 0, sdLevel - 1, false);
        var at = ShinyForge.Services.ThreeDS.SosPlanner.WildMoves((int)Species.Geodude, 0, sdLevel, false);
        Check(sdLevel > 1 && threats.Any(t => t.Move == 153) && !before.Contains(120) && at.Contains(120) && at.Length == 4,
              $"SOS plan: Geodude learns Self-Destruct at Lv {sdLevel} and Explosion; a wild one knows its last four level-up moves (Lv {sdLevel}: {string.Join(", ", at.Select(m => GameInfo.Strings.Move[m]))})");
        var withParasect = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevenant, kartana, parasect }, geodude, new());
        bool okP = withParasect.Main == 4 && withParasect.MainKo == 2 && withParasect.Imprisoner == -1 && withParasect.Setup && withParasect.Works
                   && withParasect.Notes.Any(n => n.Text.Contains("Damp stops Self-Destruct and Explosion")) && withParasect.Notes.Any(n => n.Text.Contains("Spore is never used"))
                   && withParasect.Steps.Any(t => t.StartsWith("Switch to Parasect"));
        if (!okP) { foreach (var t in withParasect.Steps) Console.WriteLine("   step: " + t); foreach (var n in withParasect.Notes) Console.WriteLine($"   note {n.Level}: {n.Text}"); }
        Check(okP, "SOS plan: Geodude + a Damp Parasect - Parasect stays in (Damp stops Self-Destruct / Explosion), X-Scissor for helpers, no Imprison, Spore never used");
        var noParasect = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevenant, kartana }, geodude, new());
        bool okK = noParasect.Main == 3 && noParasect.Imprisoner == 1 && noParasect.ImprisonKo.SequenceEqual(new[] { 1, 2 })
                   && noParasect.Notes.Any(n => n.Level == 1 && n.Text.Contains("Explosion"));
        if (!okK) { foreach (var t in noParasect.Steps) Console.WriteLine("   step: " + t); foreach (var n in noParasect.Notes) Console.WriteLine($"   note {n.Level}: {n.Text}"); }
        // Meowth's helpers can have Pickup: said in the plan, with the move that doesn't miss
        var meow = new ShinyForge.Services.ThreeDS.SosPlanCaller { Species = (int)Species.Meowth, Form = 1, Level = 8, Moves = new[] { 10, 45, 44 }, Ability = 101 };
        var scy = Mon(Species.Scyther, 68, 404, 400, 206, 403);
        string? PickupNote(ShinyForge.Services.ThreeDS.SosPlanCaller c, params int[] m) => ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, scy, trevenant, Mon(Species.Smeargle, 101, m) }, c, new() { ImprisonSlot = 3, UltraGame = true }).Notes.FirstOrDefault(n => n.Text.Contains("Pickup")).Text;
        Check(PickupNote(meow, 286, 583, 585, 44)?.Contains("with Moonblast first") == true && PickupNote(meow, 286, 583, 0, 0)?.Contains("can miss") == true && PickupNote(geodude, 286, 583, 585, 44) == null,
              "SOS plan: Meowth's helpers can have Pickup - the plan warns and names the move that doesn't miss; Geodude's can't: " + PickupNote(meow, 286, 583, 585, 44));
        Check(okK, "SOS plan: no Damp Pokémon - Kartana False Swipes, Smeargle comes in for Imprison (it knows Self-Destruct), Explosion stays a warning");
        var lowGeodude = new ShinyForge.Services.ThreeDS.SosPlanCaller { Species = (int)Species.Geodude, Level = 20, Moves = ShinyForge.Services.ThreeDS.SosPlanner.WildMoves((int)Species.Geodude, 0, 20, false) };
        var low = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevenant, kartana }, lowGeodude, new());
        Check(low.Imprisoner == -1 && low.Threats.Count == 0 && low.Works, "SOS plan: a Lv 20 Geodude in battle knows no Self-Destruct - no Imprison needed");
        var spore = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, Mon(Species.Parasect, 27, 147, 206, 404, 141) }, geodude, new());
        Check(spore.Notes.Any(n => n.Level == 1 && n.Text.Contains("Effect Spore")) && spore.Notes.Any(n => n.Level == 1 && n.Text.Contains("Self-Destruct")),
              "SOS plan: an Effect Spore Parasect gets a warning (it can give the caller a status), and nothing stops Self-Destruct");
        // the user's Ultra Moon hunt (2026-12-20): Smeargle picked for Imprison and to knock out helpers, a Lv 8 Diglett
        var um4 = new[] { exeggutor, Mon(Species.Scyther, 68, 404, 400, 206, 403), trevenant, Mon(Species.Smeargle, 101, 286, 28, 232, 53) };
        var diglett = new ShinyForge.Services.ThreeDS.SosPlanCaller { Species = (int)Species.Diglett, Level = 8, Moves = ShinyForge.Services.ThreeDS.SosPlanner.WildMoves((int)Species.Diglett, 0, 8, true) };
        var dig = ShinyForge.Services.ThreeDS.SosPlanner.Build(um4, diglett, new ShinyForge.Services.ThreeDS.SosPlanChoices
            { KnockerSlot = 3, KnockerKoMoves = new[] { 2, 3 }, ImprisonSlot = 3, ImprisonKoMoves = new[] { 2, 3 }, UltraGame = true });
        foreach (var t in dig.Steps) Console.WriteLine("   step: " + t);
        Check(dig.Main == 1 && dig.Imprisoner == 3 && dig.SecondImprisons && dig.ImprisonKo.SequenceEqual(new[] { 2, 3 }) && dig.Works,
              "SOS plan: Smeargle picked for Imprison against a Diglett - it uses Imprison first, then Metal Claw and Flamethrower");
        // the same hunt's Lv 8 Meowth (Scratch, Growl, Bite): Imprison left it only Growl, it ran out and Struggled at chain 273
        {
            ShinyForge.Services.ThreeDS.SosAutoPlan Meowth(int[] smeargleMoves, bool pick, params int[] callerMoves) => ShinyForge.Services.ThreeDS.SosPlanner.Build(
                new[] { exeggutor, um4[1], trevenant, Mon(Species.Smeargle, 101, smeargleMoves) },
                new ShinyForge.Services.ThreeDS.SosPlanCaller { Species = (int)Species.Meowth, Form = 1, Level = 8, Moves = callerMoves },
                new ShinyForge.Services.ThreeDS.SosPlanChoices { KnockerSlot = 3, ImprisonSlot = pick ? 3 : -1, UltraGame = true });
            var all = Meowth(new[] { 286, 10, 45, 44 }, true, 10, 45, 44, 0);
            Check(!all.Works && all.Notes.Any(n => n.Level == 2 && n.Text.Contains("every move")), "SOS plan: Imprison picked that blocks all of the caller's moves is refused: " + all.Notes.FirstOrDefault(n => n.Level == 2).Text);
            var one = Meowth(new[] { 286, 10, 585, 44 }, true, 10, 45, 44, 0);
            Check(one.Works && one.SecondImprisons && one.Notes.Any(n => n.Level == 1 && n.Text.Contains("only Growl left")), "SOS plan: Imprison picked that leaves one move warns: " + one.Notes.FirstOrDefault(n => n.Text.Contains("Growl left")).Text);
            foreach (var m in new[] { new[] { 286, 10, 45, 44 }, new[] { 286, 10, 585, 44 } })
            {
                var auto = Meowth(m, false, 10, 45, 44, 0);
                Check(auto.Works && auto.Imprisoner == 3 && !auto.SecondImprisons && auto.ImprisonKo.Length > 0 && auto.Notes.Count(n => n.Text.Contains("Imprison isn't")) == 1, "SOS plan: on Auto, Smeargle comes in without Imprison: " + auto.Notes.First(n => n.Text.Contains("Imprison isn't")).Text);
            }
            var two = Meowth(new[] { 286, 10, 585, 53 }, true, 10, 45, 44, 0);
            Check(two.SecondImprisons && !two.Notes.Any(n => n.Text.Contains("Struggle") && !n.Text.Contains("Pickup")), "SOS plan: two moves left - Imprison is used, no Imprison warning");
            var tele = Meowth(new[] { 286, 100, 585, 53 }, false, 100, 45, 0, 0);
            Check(tele.SecondImprisons && tele.Notes.Any(n => n.Level == 1 && n.Text.Contains("only Growl left")), "SOS plan: a caller with Teleport still gets Imprison on Auto, with the warning");
        }
        var lostDamp = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevenant, kartana, parasect }, geodude,
            new ShinyForge.Services.ThreeDS.SosPlanChoices { ImprisonSlot = 1 });
        Check(lostDamp.Main == 4 && lostDamp.Imprisoner == 1 && lostDamp.SecondImprisons && lostDamp.Notes.Any(n => n.Level == 1 && n.Text.Contains("no longer stops Explosion")),
              "SOS plan: picking Smeargle for Imprison over a Damp Parasect warns that Explosion isn't stopped any more");
        // the plan edited: Trevenant (slot 3, no Imprison) picked to knock out helpers, Imprison off
        var trevKo = Mon(Species.Trevenant, 139, 285, 421, 452, 275);            // Skill Swap, Shadow Claw, Wood Hammer, Ingrain
        var picked = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevKo, kartana }, lowGeodude,
            new ShinyForge.Services.ThreeDS.SosPlanChoices { KnockerSlot = 2, UseImprison = false });
        bool okPick = picked.Main == 3 && picked.Imprisoner == 2 && !picked.SecondImprisons && picked.ImprisonKo.Length > 0 && picked.Works
                      && picked.Steps.Any(t => t.Contains("Trevenant (slot 3) comes in and stays in"));
        if (!okPick) { foreach (var t in picked.Steps) Console.WriteLine("   step: " + t); foreach (var n in picked.Notes) Console.WriteLine($"   note {n.Level}: {n.Text}"); }
        Check(okPick, "SOS plan edited: Trevenant picked to knock out helpers comes in at 1 HP (" + string.Join(", ", picked.ImprisonKo.Select(k => GameInfo.Strings.Move[trevKo.Moves[k]])) + ")");
        // Imprison needed for a Self-Destruct Geodude: the Imprison Pokémon has to stay in, so it knocks out helpers, not the pick
        var both = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevKo, kartana }, geodude,
            new ShinyForge.Services.ThreeDS.SosPlanChoices { KnockerSlot = 2 });
        Check(both.Imprisoner == 1 && both.SecondImprisons && both.Notes.Any(n => n.Level == 1 && n.Text.Contains("Trevenant doesn't knock out helpers")),
              "SOS plan edited: with Imprison in use, the Imprison Pokémon knocks out helpers and the pick gets a warning");
        var noMoves = ShinyForge.Services.ThreeDS.SosPlanner.Build(new[] { exeggutor, smeargle, trevKo, kartana }, lowGeodude,
            new ShinyForge.Services.ThreeDS.SosPlanChoices { KnockerSlot = 0, UseImprison = false, DoSetup = false });
        Check(noMoves.Notes.Any(n => n.Level == 2 && n.Text.Contains("Exeggutor (slot 1) has no move that can knock out a helper")) && !noMoves.Works,
              "SOS plan edited: a pick with no knock-out move is refused");
    }
}

// ShinyForge's emulator (RetroArch) for the Game Boy games: ROM / save checks, the save handed over and written back,
// progress recovered after ShinyForge closed first, the RetroAchievements settings. "emulatordl" also downloads RetroArch.
if (tests.Contains("emulator") || tests.Contains("emulatordl"))
{
    var em = Path.GetFullPath(Path.Combine(work, "emulator"));
    if (Directory.Exists(em)) Directory.Delete(em, true);
    Directory.CreateDirectory(em);
    byte[] Rom(string title)
    {
        var b = new byte[0x8000];
        var t = System.Text.Encoding.ASCII.GetBytes(title);
        Array.Copy(t, 0, b, 0x134, Math.Min(16, t.Length));
        return b;
    }
    var red = GameCatalog.Get("gb_red"); var blue = GameCatalog.Get("gb_blue"); var yellow = GameCatalog.Get("gb_yellow");
    var gold = GameCatalog.Get("gbc_gold"); var crystal = GameCatalog.Get("gbc_crystal");
    var redRom = Path.Combine(em, "roms", "Pokemon Red (USA).gb");
    Directory.CreateDirectory(Path.GetDirectoryName(redRom)!);
    File.WriteAllBytes(redRom, Rom("POKEMON RED"));
    File.WriteAllBytes(Path.Combine(em, "roms", "Pokemon Crystal.gbc"), Rom("PM_CRYSTAL\0BYTE"));
    File.WriteAllText(Path.Combine(em, "roms", "notes.gb"), "not a rom");
    Check(ShinyForge.Services.Emulator.RetroArchService.Supports(red) && ShinyForge.Services.Emulator.RetroArchService.Supports(crystal)
          && ShinyForge.Services.Emulator.RetroArchService.Supports(GameCatalog.Get("gba_emerald")) && ShinyForge.Services.Emulator.RetroArchService.Supports(GameCatalog.Get("nds_white2"))
          && !ShinyForge.Services.Emulator.RetroArchService.Supports(GameCatalog.Get("3ds_umoon")) && !ShinyForge.Services.Emulator.RetroArchService.Supports(GameCatalog.Get("sw_shield")),
          "emulator: the Game Boy, Game Boy Advance and DS games (not 3DS / Switch)");
    Check(ShinyForge.Services.Emulator.RetroArchService.CoreName(GameCatalog.Get("gba_ruby")) == "mgba" && ShinyForge.Services.Emulator.RetroArchService.CoreName(GameCatalog.Get("nds_platinum")) == "melondsds"
          && ShinyForge.Services.Emulator.RetroArchService.CoreName(crystal) == "gambatte", "emulator: cores - Gambatte, mGBA, melonDS DS");
    var rc = ShinyForge.Services.Emulator.RetroArchService.CheckRom(red, redRom);
    var rw = ShinyForge.Services.Emulator.RetroArchService.CheckRom(blue, redRom);
    var rn = ShinyForge.Services.Emulator.RetroArchService.CheckRom(red, Path.Combine(em, "roms", "notes.gb"));
    Check(rc.Ok && !rw.Ok && rw.Message.Contains("Pokémon Red") && !rn.Ok, $"emulator ROM check: Red ok, Red for Blue refused ({rw.Message}), junk refused ({rn.Message})");

    // the user's own saves (copies): a Red save (bare 32 KB) and a Crystal 3DS Virtual Console sav.dat (16 bytes more)
    var games = Path.Combine(devFiles, "ShinyForge Games");
    var redDat = Path.Combine(games, "Pokemon Red", "Save files", "sav.dat");
    var cryDat = Path.Combine(games, "Pokemon Crystal", "Save files", "sav.dat");
    if (File.Exists(redDat) && File.Exists(cryDat))
    {
        var redSave = Path.Combine(em, "saves", "red", "sav.dat"); Directory.CreateDirectory(Path.GetDirectoryName(redSave)!); File.Copy(redDat, redSave);
        var crySave = Path.Combine(em, "saves", "crystal", "sav.dat"); Directory.CreateDirectory(Path.GetDirectoryName(crySave)!); File.Copy(cryDat, crySave);
        var a = ShinyForge.Services.Emulator.RetroArchService.CheckSave(red, redSave);
        var b = ShinyForge.Services.Emulator.RetroArchService.CheckSave(blue, redSave);
        var c = ShinyForge.Services.Emulator.RetroArchService.CheckSave(yellow, redSave);
        var d = ShinyForge.Services.Emulator.RetroArchService.CheckSave(crystal, crySave);
        var e = ShinyForge.Services.Emulator.RetroArchService.CheckSave(gold, crySave);
        Check(a.Ok && b.Ok && !c.Ok && d.Ok && !e.Ok, $"emulator save check: Red save fits Red/Blue, not Yellow ({c.Message}); Crystal sav.dat fits Crystal ({d.Message}), not Gold ({e.Message})");
        var blank = Path.Combine(em, "blank.sav"); File.WriteAllBytes(blank, Enumerable.Repeat((byte)0xFF, 0x8000).ToArray());
        Check(ShinyForge.Services.Emulator.RetroArchService.CheckSave(gold, blank).Ok, "emulator: a blank save is a new game");

        // handed over as the bare 32 KB, written back keeping sav.dat's 16 extra bytes
        var srm = Path.Combine(em, "work", "Pokemon Crystal.srm");
        ShinyForge.Services.Emulator.RetroArchService.PrepareSrm(crySave, srm);
        Check(new FileInfo(srm).Length == 0x8000 && File.ReadAllBytes(srm).SequenceEqual(File.ReadAllBytes(crySave).Take(0x8000)), "emulator: the save handed over as the bare 32 KB");
        var tail = File.ReadAllBytes(crySave).Skip(0x8000).ToArray();
        var changed = File.ReadAllBytes(srm); changed[0x10] ^= 0x5A; File.WriteAllBytes(srm, changed);
        ShinyForge.Services.Emulator.RetroArchService.WriteBack(srm, crySave);
        var after = File.ReadAllBytes(crySave);
        Check(after.Length == 32784 && after.Take(0x8000).SequenceEqual(changed) && after.Skip(0x8000).SequenceEqual(tail),
            $"emulator: progress written back into sav.dat, its 16 extra bytes kept ({after.Length} bytes)");
        var plain = Path.Combine(em, "plain.sav"); File.WriteAllBytes(plain, File.ReadAllBytes(redDat));
        ShinyForge.Services.Emulator.RetroArchService.WriteBack(srm, plain);
        Check(new FileInfo(plain).Length == 0x8000, "emulator: a bare .sav stays 32 KB");

        // ShinyForge closed while the game was played: the progress goes into the same save next time, never into another
        var blueDat = Path.Combine(games, "Pokemon Blue", "Save files", "sav.dat");
        var srm2 = Path.Combine(em, "work", "Pokemon Red (USA).srm");
        ShinyForge.Services.Emulator.RetroArchService.PrepareSrm(redSave, srm2);
        ShinyForge.Services.Emulator.RetroArchService.MarkSynced(srm2, redSave);
        Check(ShinyForge.Services.Emulator.RetroArchService.RecoverUnsynced(red, srm2, redSave) == null, "emulator: nothing to recover when the save matches");
        if (File.Exists(blueDat) && ShinyForge.Services.Emulator.RetroArchService.CheckSave(red, blueDat).Save != null)
        {
            File.Copy(blueDat, srm2, true);   // "played on": the emulator's copy now holds other (readable) progress
            var other = Path.Combine(em, "other.sav"); File.Copy(redDat, other);
            Check(ShinyForge.Services.Emulator.RetroArchService.RecoverUnsynced(red, srm2, other) == null && File.ReadAllBytes(other).SequenceEqual(File.ReadAllBytes(redDat)),
                "emulator: unsynced progress never goes into a different save");
            var msg = ShinyForge.Services.Emulator.RetroArchService.RecoverUnsynced(red, srm2, redSave);
            Check(msg != null && File.ReadAllBytes(redSave).SequenceEqual(File.ReadAllBytes(blueDat)) &&
                  ShinyForge.Services.Emulator.RetroArchService.RecoverUnsynced(red, srm2, redSave) == null,
                "emulator: progress from a session ShinyForge didn't see end is copied into its save once");
        }
        else Console.WriteLine("   no second Gen 1 save with Pokémon - recovery check left out");

        // finding: the remembered folders first
        var s = AppSettings.Current;
        var keepR = s.EmuRomFolders.ToList(); var keepS = s.EmuSaveFolders.ToList();
        s.EmuRomFolders = new() { Path.Combine(em, "roms") }; s.EmuSaveFolders = new() { Path.Combine(em, "saves") };
        var roms = ShinyForge.Services.Emulator.RetroArchService.FindRoms(red);
        var saves = ShinyForge.Services.Emulator.RetroArchService.FindSaves(crystal, null);
        Check(roms.Any(r => r.Path.Equals(redRom, StringComparison.OrdinalIgnoreCase)) && ShinyForge.Services.Emulator.RetroArchService.FindRoms(blue).All(r => !r.Path.StartsWith(em)),
            $"emulator: Find my ROM finds the Red ROM in a remembered folder, and not for Blue ({roms.Count} Red ROM(s))");
        Check(saves.Any(x => x.Path.Equals(crySave, StringComparison.OrdinalIgnoreCase)), $"emulator: Find my save finds the Crystal sav.dat ({saves.Count} found)");
        var list = new List<string>();
        ShinyForge.Services.Emulator.RetroArchService.RememberFolder(list, @"C:\a\x.gb"); ShinyForge.Services.Emulator.RetroArchService.RememberFolder(list, @"C:\b\y.gb"); ShinyForge.Services.Emulator.RetroArchService.RememberFolder(list, @"C:\A\z.gb");
        Check(list.SequenceEqual(new[] { @"C:\A", @"C:\b" }), "emulator: remembered folders, newest first, no doubles");
        s.EmuRomFolders = keepR; s.EmuSaveFolders = keepS;
    }
    else Console.WriteLine("   the user's Red / Crystal saves aren't there - save checks left out");

    // RetroArch's settings: the save folder and the RetroAchievements sign-in (a token, never a password)
    var cfg = ShinyForge.Services.Emulator.RetroArchService.AppendConfig(@"C:\x\saves", @"C:\x\states", "Someone", "TOKEN123", hardcore: true);
    Check(cfg.Contains("cheevos_enable = \"true\"") && cfg.Contains("cheevos_username = \"Someone\"") && cfg.Contains("cheevos_token = \"TOKEN123\"") &&
          cfg.Contains("cheevos_hardcore_mode_enable = \"true\"") && cfg.Contains("cheevos_password = \"\"") && cfg.Contains("savefile_directory = \"C:\\x\\saves\"") &&
          cfg.Contains("sort_savefiles_enable = \"false\""), "emulator: RetroArch gets the save folder and the RetroAchievements token");
    Check(ShinyForge.Services.Emulator.RetroArchService.AppendConfig("a", "b", null, null, true).Contains("cheevos_enable = \"false\""), "emulator: no sign-in, achievements off");
    try
    {
        await ShinyForge.Services.Achievements.RetroAchievements.EmulatorLoginAsync("sfnotarealuser93817", "wrongpassword");
        Check(false, "RetroAchievements refuses a wrong sign-in");
    }
    catch (Exception ex) { Check(ex.Message.Contains("Invalid user", StringComparison.OrdinalIgnoreCase), $"RetroAchievements refuses a wrong sign-in with its reason ({ex.Message})"); }

    if (tests.Contains("emulatordl"))
    {
        Console.WriteLine("   downloading RetroArch + Gambatte (about 200 MB)...");
        var lastLine = "";
        await ShinyForge.Services.Emulator.RetroArchService.InstallAsync(crystal, t => { if (t.Contains("Unpacking") || t.EndsWith("0%)")) { if (t != lastLine) Console.WriteLine("   " + t); lastLine = t; } });
        Check(ShinyForge.Services.Emulator.RetroArchService.Installed(crystal), $"emulator: RetroArch and the core installed ({ShinyForge.Services.Emulator.RetroArchService.Exe})");
        var v = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ShinyForge.Services.Emulator.RetroArchService.Exe!, "--version") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var outText = v.StandardOutput.ReadToEnd() + v.StandardError.ReadToEnd();
        if (!v.WaitForExit(20000)) v.Kill();
        Console.WriteLine("   " + outText.Trim().Split('\n').FirstOrDefault());
        Check(outText.Contains("1.22"), "emulator: the installed RetroArch runs (--version)");
        Check(new FileInfo(ShinyForge.Services.Emulator.RetroArchService.CorePath(crystal)!).Length > 100_000, "emulator: the Gambatte core is there");
    }
    if (tests.Contains("emulatordl"))
    {
        // a tiny test cartridge (no game): MBC1 + 32 KB battery RAM; its code writes 16 bytes of 0x5A to the save RAM, then waits
        var rom = new byte[0x8000];
        byte[] logo = { 0xCE,0xED,0x66,0x66,0xCC,0x0D,0x00,0x0B,0x03,0x73,0x00,0x83,0x00,0x0C,0x00,0x0D,0x00,0x08,0x11,0x1F,0x88,0x89,0x00,0x0E,
                        0xDC,0xCC,0x6E,0xE6,0xDD,0xDD,0xD9,0x99,0xBB,0xBB,0x67,0x63,0x6E,0x0E,0xEC,0xCC,0xDD,0xDC,0x99,0x9F,0xBB,0xB9,0x33,0x3E };
        new byte[] { 0x00, 0xC3, 0x50, 0x01 }.CopyTo(rom, 0x100);
        logo.CopyTo(rom, 0x104);
        System.Text.Encoding.ASCII.GetBytes("SFTEST").CopyTo(rom, 0x134);
        rom[0x147] = 0x03; rom[0x148] = 0x00; rom[0x149] = 0x03;
        int x = 0; for (int i = 0x134; i <= 0x14C; i++) x = (x - rom[i] - 1) & 0xFF; rom[0x14D] = (byte)x;
        new byte[] { 0x3E, 0x0A, 0xEA, 0x00, 0x00, 0x21, 0x00, 0xA0, 0x3E, 0x5A, 0x06, 0x10, 0x22, 0x05, 0x20, 0xFC, 0x18, 0xFE }.CopyTo(rom, 0x150);
        var testRom = Path.Combine(em, "SF Test Cart.gb");
        File.WriteAllBytes(testRom, rom);
        var testSave = Path.Combine(em, "SF Test Cart.sav");
        File.WriteAllBytes(testSave, Enumerable.Repeat((byte)0xFF, 0x8000).ToArray());
        var red2 = GameCatalog.Get("gb_red");
        var (u, t) = (AppSettings.Current.RaEmuUser, AppSettings.Current.RaEmuToken);
        AppSettings.Current.RaEmuUser = ""; AppSettings.Current.RaEmuToken = "";
        var play = ShinyForge.Services.Emulator.RetroArchService.PlayAsync(red2, testRom, testSave, m => Console.WriteLine("   " + m));
        for (int i = 0; i < 40 && ShinyForge.Services.Emulator.RetroArchService.Running == null; i++) Thread.Sleep(250);
        Thread.Sleep(16000);   // the save is written every 10 s
        try { ShinyForge.Services.Emulator.RetroArchService.Running?.CloseMainWindow(); } catch { }
        if (!play.Wait(15000)) { try { ShinyForge.Services.Emulator.RetroArchService.Running?.Kill(); } catch { } play.Wait(10000); }
        AppSettings.Current.RaEmuUser = u; AppSettings.Current.RaEmuToken = t;
        var srmFile = Path.Combine(ShinyForge.Services.Emulator.RetroArchService.WorkDir, "gb_red", "saves", "SF Test Cart.srm");
        var srmBytes = File.Exists(srmFile) ? File.ReadAllBytes(srmFile) : Array.Empty<byte>();
        Console.WriteLine($"   result: {(play.IsCompleted ? play.Result.Message : "still running")}");
        Check(srmBytes.Length == 0x8000 && srmBytes.Take(16).All(b => b == 0x5A),
            $"emulator: RetroArch played the cartridge and wrote its save into ShinyForge's save folder ({srmBytes.Length} bytes, first byte 0x{(srmBytes.Length > 0 ? srmBytes[0] : 0):X2})");
        Check(play.IsCompleted && !play.Result.SaveChanged && File.ReadAllBytes(testSave).All(b => b == 0xFF),
            "emulator: a save that isn't a Pokémon save is never written over the user's save");
    }
    // ---- Gen 3-5: the user's own GBA / DS ROMs (headers only) and copies of the saves beside them
    var dsRoms = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "pokemon-ds-wide-all-switch", "switch", "pokemon-ds-wide", "roms");
    if (Directory.Exists(dsRoms))
    {

        var g3 = Path.Combine(em, "gen345"); Directory.CreateDirectory(g3);
        string Rom3(string n) => Path.Combine(dsRoms, n);
        string Sav3(string n) { var to = Path.Combine(g3, n); File.Copy(Path.Combine(dsRoms, n), to, true); return to; }
        var G = GameCatalog.Get;
        Check(ShinyForge.Services.Emulator.RetroArchService.CheckRom(G("gba_emerald"), Rom3("Pokemon Emerald (U).gba")).Ok
              && !ShinyForge.Services.Emulator.RetroArchService.CheckRom(G("gba_ruby"), Rom3("Pokemon Emerald (U).gba")).Ok
              && ShinyForge.Services.Emulator.RetroArchService.CheckRom(G("nds_black2"), Rom3("Pokemon Black Version 2.nds")).Ok
              && !ShinyForge.Services.Emulator.RetroArchService.CheckRom(G("nds_black"), Rom3("Pokemon Black Version 2.nds")).Ok
              && !ShinyForge.Services.Emulator.RetroArchService.CheckRom(G("nds_black"), Rom3("Pokemon Emerald (U).gba")).Ok,
              $"emulator Gen 3-5 ROM check: Emerald and Black 2 known, refused as Ruby / Black ({ShinyForge.Services.Emulator.RetroArchService.CheckRom(G("nds_black"), Rom3("Pokemon Black Version 2.nds")).Message})");
        foreach (var (save, ok, no) in new[] { ("Pokemon Emerald (U).sav", "gba_emerald", "gba_ruby"), ("Pokemon Fire Red.sav", "gba_leafgreen", "gba_emerald"),
                                               ("Pokemon Black.sav", "nds_white", "nds_black2"), ("Pokemon HeartGold.sav", "nds_soulsilver", "nds_platinum"),
                                               ("Pokemon Diamond.sav", "nds_pearl", "nds_heartgold") })
        {
            if (!File.Exists(Path.Combine(dsRoms, save))) continue;
            var f = Sav3(save);
            var a = ShinyForge.Services.Emulator.RetroArchService.CheckSave(G(ok), f);
            var b = ShinyForge.Services.Emulator.RetroArchService.CheckSave(G(no), f);
            Check(a.Ok && !b.Ok, $"emulator: {save} fits {G(ok).Title} ({a.Message}), not {G(no).Title} ({b.Message})");
        }
        // a DeSmuME .dsv (512 KB + 122-byte footer): handed over bare, written back with its footer kept
        var black = Sav3("Pokemon Black.sav");
        var dsv = Path.Combine(g3, "Pokemon Black.dsv");
        var footer = Enumerable.Range(0, 106).Select(i => (byte)(i * 7)).Concat(System.Text.Encoding.ASCII.GetBytes("|-DESMUME SAVE-|")).ToArray();
        File.WriteAllBytes(dsv, File.ReadAllBytes(black).Concat(footer).ToArray());
        Check(ShinyForge.Services.Emulator.RetroArchService.CheckSave(G("nds_black"), dsv).Ok, "emulator: a DeSmuME .dsv save is read");
        var srm3 = Path.Combine(g3, "work", "Pokemon Black.srm");
        ShinyForge.Services.Emulator.RetroArchService.PrepareSrm(dsv, srm3, 0x80000);
        var ch = File.ReadAllBytes(srm3); ch[0x100] ^= 0x33; File.WriteAllBytes(srm3, ch);
        ShinyForge.Services.Emulator.RetroArchService.WriteBack(srm3, dsv, 0x80000);
        var back = File.ReadAllBytes(dsv);
        Check(new FileInfo(srm3).Length == 0x80000 && back.Length == 0x80000 + 122 && back.Take(0x80000).SequenceEqual(ch) && back.Skip(0x80000).SequenceEqual(footer),
            "emulator: a DS save handed over as the bare 512 KB and written back with its .dsv footer kept");
        var s3 = AppSettings.Current; var keep3 = s3.EmuRomFolders.ToList();
        s3.EmuRomFolders = new() { dsRoms };
        var found = ShinyForge.Services.Emulator.RetroArchService.FindRoms(G("nds_heartgold"));
        var gr = Path.Combine(em, "gamesroot");
        GameFolders.EnsureAll(gr);
        Check(File.Exists(Path.Combine(gr, "Pokemon Black 2", GameFolders.RomAndSave, "README.txt")) && Directory.Exists(Path.Combine(gr, "Pokemon Crystal", GameFolders.RomAndSave))
              && !Directory.Exists(Path.Combine(gr, "Pokemon Scarlet", GameFolders.RomAndSave)), "emulator: Gen 1-5 game folders have a \"ROM and save\" folder (not Scarlet)");
        s3.EmuRomFolders = keep3;
        Check(found.Count >= 1 && found.All(x => x.GameId == "nds_heartgold"), $"emulator: Find my ROM finds the HeartGold ROM ({found.Count})");

        if (tests.Contains("emulatordl"))
        {
            // the real games, played through Play's own code with copies of the saves: the core loads the save, and a session
            // where the game isn't saved leaves the save as it was
            var (u3, t3) = (AppSettings.Current.RaEmuUser, AppSettings.Current.RaEmuToken);
            AppSettings.Current.RaEmuUser = ""; AppSettings.Current.RaEmuToken = "";
            foreach (var (id, romName, saveName) in new[] { ("gba_emerald", "Pokemon Emerald (U).gba", "Pokemon Emerald (U).sav"), ("nds_black", "Pokemon Black.nds", "Pokemon Black.sav") })
            {
                var game = G(id);
                await ShinyForge.Services.Emulator.RetroArchService.InstallAsync(game, _ => { });
                Check(ShinyForge.Services.Emulator.RetroArchService.Installed(game), $"emulator: the {ShinyForge.Services.Emulator.RetroArchService.CoreTitle(game)} core installed");
                var mine = Sav3(saveName);
                var before = File.ReadAllBytes(mine);
                var play = ShinyForge.Services.Emulator.RetroArchService.PlayAsync(game, Rom3(romName), mine, m => Console.WriteLine("   " + m));
                for (int i = 0; i < 40 && ShinyForge.Services.Emulator.RetroArchService.Running == null; i++) Thread.Sleep(250);
                Thread.Sleep(20000);
                try { ShinyForge.Services.Emulator.RetroArchService.Running?.CloseMainWindow(); } catch { }
                if (!play.Wait(20000)) { try { ShinyForge.Services.Emulator.RetroArchService.Running?.Kill(); } catch { } play.Wait(10000); }
                var srmX = Path.Combine(ShinyForge.Services.Emulator.RetroArchService.WorkDir, id, "saves", Path.GetFileNameWithoutExtension(romName) + ".srm");
                var got = File.Exists(srmX) ? File.ReadAllBytes(srmX) : Array.Empty<byte>();
                Console.WriteLine($"   result: {(play.IsCompleted ? play.Result.Message : "still running")}");
                Check(got.Length == before.Length && got.SequenceEqual(before), $"emulator: {game.Title} played with the user's save loaded and written out unchanged ({got.Length} bytes)");
                Check(play.IsCompleted && !play.Result.SaveChanged && File.ReadAllBytes(mine).SequenceEqual(before), $"emulator: {game.Title}'s save left as it was when the game wasn't saved");
            }
            AppSettings.Current.RaEmuUser = u3; AppSettings.Current.RaEmuToken = t3;
        }
    }
    else Console.WriteLine("   no GBA / DS ROMs in Downloads - Gen 3-5 checks left out");
}

if (tests.Contains("achlive"))
{
    // A 3DS game read live and merged with the PC save - only the read (nothing stored, no pop-ups). Needs SF_3DS_IP and SF_SAVE.
    var ip = Environment.GetEnvironmentVariable("SF_3DS_IP") ?? "";
    var savePath = Environment.GetEnvironmentVariable("SF_SAVE") ?? "";
    var game = GameCatalog.Get(Environment.GetEnvironmentVariable("SF_GAME") ?? "3ds_sun");
    var set = ShinyForge.Services.Achievements.AchievementSets.ForGame(game.Id)!;
    AppSettings.Current.ThreeDSIP = ip;
    AppSettings.Current.For(game.Id).SaveFilePath = savePath;
    var read = typeof(ShinyForge.Services.Achievements.AchievementTracker).GetMethod("ReadState", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
    var readArgs = new object?[] { game, set, true, null };
    var st = (ShinyForge.Services.Achievements.GameState?)read.Invoke(null, readArgs);
    var fromSave = ShinyForge.Services.Achievements.AchievementTracker.FromSave(set, PKHeX.Core.SaveUtil.TryGetSaveFile(savePath, out var sv) ? sv! : throw new Exception("save"), savePath);
    Console.WriteLine($"   source: {st?.Source}");
    Console.WriteLine($"   live+save: {st?.Mons.Count} Pokémon, {st?.Mons.Count(m => m.Pk.IsShiny)} shiny, dex {st?.Dex}, badges {st?.Badges}, money {st?.Money}");
    Console.WriteLine($"   save only: {fromSave.Mons.Count} Pokémon, {fromSave.Mons.Count(m => m.Pk.IsShiny)} shiny, dex {fromSave.Dex}");
    var newer = st == null ? new List<string>() : st.Mons.Select(m => (m.Pk.Species, m.Pk.Form)).Except(fromSave.Mons.Select(m => (m.Pk.Species, m.Pk.Form)))
        .Select(x => PKHeX.Core.GameInfo.Strings.Species[x.Species] + (x.Form > 0 ? $"-{x.Form}" : "")).ToList();
    Console.WriteLine($"   on the 3DS but not in the PC save: {(newer.Count == 0 ? "nothing" : string.Join(", ", newer))}");
    Console.WriteLine($"   Alolan Geodude (74-1): live {st?.Mons.Any(m => m.Pk.Species == 74 && m.Pk.Form == 1)}, save {fromSave.Mons.Any(m => m.Pk.Species == 74 && m.Pk.Form == 1)}");
    Check(st != null && st.Source.StartsWith("the live game on the 3DS"), "achievements: the running 3DS game is read live and merged with the save");
}

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures;

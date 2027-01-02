using System.Diagnostics;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.Emulator;

/// <summary>What must never get lost: backups, the emulator's progress, and a find of the Python hunter.</summary>
static class SafeKeepingTest
{
    /// <summary>A file's backups stay in one folder, folders from before 3.9.2 are merged, and the oldest one can be restored.</summary>
    public static void Backups(Action<bool, string> check, string work)
    {
        var s = AppSettings.Current;
        var (auto, keep) = (s.AutoBackups, s.BackupsToKeepSaves);
        (s.AutoBackups, s.BackupsToKeepSaves) = (true, 3);
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetFullPath(work), "backups " + Guid.NewGuid().ToString("N")[..6])).FullName;
        var file = Path.Combine(dir, "main.sav");
        List<BackupEntry> Mine() => BackupService.List().Where(e => e.Original.Equals(file, StringComparison.OrdinalIgnoreCase)).ToList();
        try
        {
            File.WriteAllText(file, "1");
            var first = BackupService.Backup(file, false)!;
            check(first != null && BackupService.Backup(file, false) == null, "a backup is made once, not again while nothing changed");
            var folder = Path.GetDirectoryName(first)!;
            check(folder.EndsWith("__" + BackupService.PathId(file)) && BackupService.PathId(file) == BackupService.PathId(file.ToUpperInvariant()),
                "the folder's name comes from the file's path, the same every time");

            // what ShinyForge 3.9.1 and older left behind: another folder each time it started
            for (var i = 0; i < 2; i++)
            {
                var old = Directory.CreateDirectory(Path.Combine(BackupService.Root, "Saves", $"{Path.GetFileName(dir)}_main.sav__OLD{i}")).FullName;
                File.WriteAllText(Path.Combine(old, "original.txt"), file);
                File.WriteAllText(Path.Combine(old, $"2026010{i + 1}-120000.sav"), "old " + i);
                File.SetCreationTime(Path.Combine(old, $"2026010{i + 1}-120000.sav"), new DateTime(2026, 1, i + 1, 12, 0, 0));
            }
            var stranger = Directory.CreateDirectory(Path.Combine(BackupService.Root, "Saves", "stranger__" + Path.GetFileName(dir)[^6..])).FullName;
            File.WriteAllText(Path.Combine(stranger, "original.txt"), file + ".other");
            File.WriteAllText(Path.Combine(stranger, "20260101-120000.sav"), "not ours");
            File.WriteAllText(file, "two");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(2));
            Thread.Sleep(1100);
            BackupService.Backup(file, false);
            var mine = Mine();
            check(mine.Count == 3 && mine.All(e => Path.GetDirectoryName(e.Copy) == folder) && mine.Select(e => File.ReadAllText(e.Copy)).SequenceEqual(new[] { "two", "1", "old 1" }),
                $"older folders of the same file are merged and the newest 3 are kept ({string.Join(", ", mine.Select(e => File.ReadAllText(e.Copy)))})");
            check(File.Exists(Path.Combine(stranger, "20260101-120000.sav")), "another file's backups aren't touched");
            Directory.Delete(stranger, true);

            // restoring the oldest: backing up the current file first may push exactly that one out
            File.WriteAllText(file, "three!");
            Thread.Sleep(1100);
            BackupService.Restore(Mine()[^1]);
            check(File.ReadAllText(file) == "old 1" && !File.Exists(file + ".restoring"), "the oldest backup can be restored");
            check(Mine().Any(e => File.ReadAllText(e.Copy) == "three!"), "what it replaced is in the backups");
        }
        finally
        {
            (s.AutoBackups, s.BackupsToKeepSaves) = (auto, keep);
            foreach (var d in Mine().Select(e => Path.GetDirectoryName(e.Copy)!).Distinct().ToList()) Directory.Delete(d, true);
            Directory.Delete(dir, true);
        }
    }

    /// <summary>An emulator session ShinyForge didn't see end, and a save that something else changed since: both are kept.</summary>
    public static void Emulator(Action<bool, string> check, string work, string devFiles)
    {
        var red = GameCatalog.Get("gb_red");
        var (redDat, blueDat) = (Path.Combine(devFiles, "ShinyForge Games", "Pokemon Red", "Save files", "sav.dat"), Path.Combine(devFiles, "ShinyForge Games", "Pokemon Blue", "Save files", "sav.dat"));
        if (!File.Exists(redDat) || !File.Exists(blueDat)) { Console.WriteLine("   no Red and Blue saves here - left out"); return; }
        var dir = Path.Combine(Path.GetFullPath(work), "emulator kept");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var (save, srm) = (Path.Combine(dir, "mine.sav"), Path.Combine(dir, "work", "Red.srm"));
        File.Copy(redDat, save);
        RetroArchService.PrepareSrm(save, srm);
        RetroArchService.MarkSynced(srm, save);
        File.Copy(blueDat, srm, true);                         // played on in the emulator ...
        var changed = File.ReadAllBytes(save); changed[^1] ^= 1;
        File.WriteAllBytes(save, changed);                     // ... and the save went on somewhere else
        var said = RetroArchService.RecoverUnsynced(red, srm, save);
        var beside = Directory.GetFiles(dir, "mine (emulator *).sav");
        check(said != null && File.ReadAllBytes(save).SequenceEqual(changed) && beside.Length == 1 &&
              File.ReadAllBytes(beside[0]).SequenceEqual(File.ReadAllBytes(blueDat).Take(0x8000)), "emulator: a save changed meanwhile is left alone, the emulator's progress is kept beside it");
        check(RetroArchService.RecoverUnsynced(red, srm, save) == null && File.ReadAllBytes(save).SequenceEqual(changed), "emulator: and it isn't copied over the save at the next Play");
        var (fresh, marked) = (Path.Combine(dir, "new.sav"), Enumerable.Repeat((byte)0xFF, 0x8000).ToArray());
        marked[0x1FFE] = marked[0x1FFF] = 0x5A;   // what Gold writes when it starts without a save
        File.WriteAllBytes(fresh, marked);
        check(RetroArchService.IsBlank(fresh) && RetroArchService.IsBlank(Path.Combine(dir, "none.sav")) && !RetroArchService.IsBlank(save),
              "emulator: a new game closed before its first save isn't called damaged, and a real save is never taken for an empty one");
    }

    /// <summary>The Python hunter: a find is held at once, and a log that Excel has open doesn't stop the hunt.</summary>
    public static void Hunter(Action<bool, string> check, string work)
    {
        var bot = Path.Combine(Path.GetFullPath(work), "hunter");
        if (Directory.Exists(bot)) Directory.Delete(bot, true);
        var from = AppContext.BaseDirectory;
        while (from != null && !Directory.Exists(Path.Combine(from, "PythonBot", "shinybot"))) from = Path.GetDirectoryName(from);
        if (from == null) { check(false, "the Python hunter's files weren't found"); return; }
        Directory.CreateDirectory(Path.Combine(bot, "shinybot"));
        foreach (var f in Directory.GetFiles(Path.Combine(from, "PythonBot", "shinybot"), "*.py")) File.Copy(f, Path.Combine(bot, "shinybot", Path.GetFileName(f)));
        File.WriteAllText(Path.Combine(bot, "stats.json"), "{\"encounters\": 12");   // cut off
        File.WriteAllText(Path.Combine(bot, "encounters.csv"), "encounter,time\n41,x\n");
        File.WriteAllText(Path.Combine(bot, "t.py"), """
            import sys
            from types import SimpleNamespace as N
            from shinybot import hunt, memhunt, extras, gen3, species
            s = hunt.load_stats()
            print("count", s["encounters"], s["unknown"], s["shinies"])
            hunt.save_stats(s); print("again", hunt.load_stats()["encounters"])
            print("mime", species.name(122), species.name(121), species.name(123))
            p = gen3.Pokemon(0, 0, 410, 30, 90, 90, dict.fromkeys(("Atk", "Def", "Spe", "SpA", "SpD"), 50), dict.fromkeys(("HP", "Atk", "Def", "Spe", "SpA", "SpD"), 9),
                             dict.fromkeys(("HP", "Atk", "Def", "Spe", "SpA", "SpD"), 0), "Hardy", 0, True)
            (hunt.ROOT / "encounters.csv").unlink()
            (hunt.ROOT / "encounters.csv").mkdir()          # can't be written, like a file Excel has open
            hunt.log_encounter_csv(1, "normal", p, ""); hunt.log_encounter_csv(2, "normal", p, "")
            (hunt.ROOT / "encounters.csv").rmdir()
            hunt.log_encounter_csv(3, "normal", p, "")
            print("rows", [l.split(",")[0] for l in open(hunt.ROOT / "encounters.csv", encoding="utf-8").read().splitlines()])
            # a shiny, and the connection drops during the auto-catch
            m = memhunt.MemoryHunter.__new__(memhunt.MemoryHunter)
            m.h = {"auto_catch": {"mode": "all", "ball_item": 1}}; m.cfg = {"controller": {"host": "x"}, "on_shiny": {"beep": False}}
            m.stats = s; m.session = 0; m.rules = {}; m.mode = "static"; m.options_mtime = None; m.last_pid = None; m.started = memhunt.datetime.now()
            def drop(): raise ConnectionError("gone")
            m.game = N(ball_pocket=drop)
            memhunt.save_screenshot = lambda *a: print("held first", extras.held_find())
            memhunt.ask_keep_hunting = lambda prompt, found="": print("asked", found) or False
            print("stop", m.judge(p)); print("keep", m.after_find(p)); print("held", extras.held_find())
            """);
        using var py = Process.Start(new ProcessStartInfo("python", "-X utf8 t.py") { WorkingDirectory = bot, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var err = py.StandardError.ReadToEndAsync();
        var o = py.StandardOutput.ReadToEnd().Replace("\r", "");
        if (!py.WaitForExit(60000) || py.ExitCode != 0) { check(false, "the hunter's test ended with an error: " + o + err.Result); return; }
        check(o.Contains("count 41 0 []") && o.Contains("again 41"), "a cut-off stats.json: the count goes on from the encounter log");
        check(o.Contains("mime Mr. Mime Starmie Scyther"), "Mr. Mime has its real name");
        check(o.Contains("rows ['encounter', '1', '2', '3']"), "encounters that couldn't be logged are added once the file can be written");
        check(o.Contains("held first SHINY Deoxys (PID 00000000)"), "a shiny is held before the screenshot and the messages");
        check(o.Contains("stop True") && o.Contains("asked SHINY Deoxys") && o.Contains("keep False") && o.Contains("held SHINY Deoxys"), "a connection lost during the auto-catch leaves the battle to the user, still held");
    }

    /// <summary>A Game Boy Pokémon is shiny in OpenHome exactly when its DVs make it shiny: every DV of two species.</summary>
    public static void GameBoyShiny(Action<bool, string> check)
    {
        foreach (var species in new ushort[] { 204, 92 })
        {
            int wrong = 0, shinies = 0;
            for (var dv = 0; dv <= 0xFFFF; dv++)
            {
                var pk = new PKHeX.Core.PK2 { Species = species, DV16 = (ushort)dv, TID16 = 12345, EXP = 1000, OriginalTrainerName = "GOLD" };
                var pid = ShinyForge.Services.OpenHome.OpenHomeFile.GameBoyPid(pk);
                var xor = pid >> 16 ^ pid & 0xFFFF ^ pk.TID16;
                if (pk.IsShiny) shinies++;
                if (pk.IsShiny ? xor >= 8 : xor < 16) wrong++;
            }
            check(wrong == 0 && shinies == 8, $"species {species}: {wrong} of 65,536 DVs got the wrong shininess ({shinies} shiny)");
        }
    }
}

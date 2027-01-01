using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;

/// <summary>Vivillon patterns (Scarlet / Violet) on copies of real saves: SV_SAVES=file;file, else the sample Violet save.</summary>
static class VivillonTest
{
    private static byte[] Raw(PKM pk) { var d = new byte[pk.SIZE_STORED]; pk.WriteDecryptedDataStored(d); return d; }

    public static void Run(Action<bool, string> check, string work, string devFiles)
    {
        for (var i = 0; i < 20; i++)
            check(File.Exists(VivillonForms.Picture(i)), $"picture of {VivillonForms.Names[i]}");
        var en = GameInfo.GetStrings("en");
        check(FormConverter.GetFormList((ushort)Species.Vivillon, en.types, en.forms, GameInfo.GenderSymbolASCII, EntityContext.Gen9).SequenceEqual(VivillonForms.Names), "pattern names are PKHeX's");
        check(GameCatalog.All.Where(VivillonForms.Supports).Select(g => g.Id).Order().SequenceEqual(new[] { "sw_scarlet", "sw_violet" }), "only Scarlet and Violet have it");

        var files = (Environment.GetEnvironmentVariable("SV_SAVES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (files.Length == 0) files = Directory.GetDirectories(devFiles, "PKHeX (*)").Select(d => Path.Combine(d, "violet", "OG Playthrough", "main")).Where(File.Exists).Take(1).ToArray();
        check(files.Length > 0, "a Scarlet / Violet save to test with");
        foreach (var source in files)
        {
            var dir = Directory.CreateDirectory(Path.Combine(work, "vivillon", Guid.NewGuid().ToString("N"))).FullName;
            var path = Path.Combine(dir, "main");
            File.Copy(source, path);
            File.WriteAllText(Path.Combine(dir, "poke_trade"), "x");
            var original = File.ReadAllBytes(path);
            var sav = VivillonForms.Read(path);
            var game = GameFolders.GameOf(sav.Version);
            var before = Enumerable.Range(0, sav.SlotCount).Select(i => sav.GetBoxSlotAtIndex(i)).ToArray();
            var free = VivillonForms.EmptySlots(sav);
            Console.WriteLine($"   {game.Title}: {free} empty slots, pattern {VivillonForms.Current(sav)?.ToString() ?? "none"}");

            var want = (byte)(VivillonForms.Current(sav) == 5 ? 6 : 5);
            var r = VivillonForms.SaveCopy(game, path, want, null);
            var back = VivillonForms.Read(r.Path);
            var changed = sav.Accessor.BlockInfo.Zip(back.Accessor.BlockInfo).Where(z => z.First.Type != z.Second.Type || !z.First.Data.SequenceEqual(z.Second.Data)).Count();
            check(VivillonForms.Current(back) == want && back.ChecksumsValid && changed is > 0 and <= 3, $"{game.Title}: pattern set, {changed} blocks changed, nothing else");
            check(File.Exists(Path.Combine(Path.GetDirectoryName(r.Path)!, "poke_trade")), $"{game.Title}: the backup's other files come along");
            check(!SaveService.FindSaves(GameFolders.For(game), game).Any(s => s.Path == r.Path), $"{game.Title}: the edited copy isn't used as the player's save");

            foreach (var full in new[] { false, true })
                foreach (var shiny in new[] { false, true })
                {
                    var n = VivillonForms.DexCount(full);
                    var what = $"{game.Title}: living dex, {(full ? "full line" : "Vivillon")}{(shiny ? ", shiny" : "")}";
                    bool Right(IReadOnlyList<PKM> l) => l.Count == n
                        && l.Take(n - 1).Select((p, i) => p.Species == (full ? 664 : 666) + i / 19 && p.Form == i % 19 && p.IsShiny == shiny && new LegalityAnalysis(p).Valid).All(x => x)
                        && l[^1] is PK9 { Species: 666, Form: 19, IsShiny: false, Tracker: 0 } gift && VivillonForms.LegalButTracker(gift);
                    if (free >= n)
                    {
                        var d = VivillonForms.SaveCopy(game, path, null, new(full, shiny));
                        var s = VivillonForms.Read(d.Path);
                        var slots = VivillonForms.FindRoom(sav, n)!;
                        check(Right(slots.Select(i => s.GetBoxSlotAtIndex(i)).ToList()) && s.ChecksumsValid && VivillonForms.Current(s) == VivillonForms.Current(sav), $"{what}: {d.Added} in {d.Boxes}, all legal");
                        check(Enumerable.Range(0, sav.SlotCount).Except(slots).All(i => Raw(before[i]).AsSpan().SequenceEqual(Raw(s.GetBoxSlotAtIndex(i)))), $"{what}: every other slot unchanged");
                    }
                    else
                    {
                        var refused = false;
                        try { VivillonForms.SaveCopy(game, path, null, new(full, shiny)); } catch (InvalidOperationException e) { refused = e.Message.Contains("empty box slots"); }
                        check(refused, $"{what}: refused, only {free} empty slots");
                    }
                    var folder = Directory.CreateDirectory(Path.Combine(dir, $"pk9 {full} {shiny}")).FullName;
                    VivillonForms.SaveFiles(path, new(full, shiny), folder);
                    var saved = Directory.GetFiles(folder, "*.pk9").Select(f => EntityFormat.GetFromBytes(File.ReadAllBytes(f), EntityContext.Gen9)!).OrderBy(p => p.Form == 19).ThenBy(p => p.Species).ThenBy(p => p.Form).ToList();
                    check(Right(saved), $"{what}: {saved.Count} .pk9 files");
                }
            check(File.ReadAllBytes(path).AsSpan().SequenceEqual(original), $"{game.Title}: the save itself is untouched");
        }
        var bad = false;
        var junk = Path.Combine(work, "vivillon", "junk");
        File.WriteAllBytes(junk, new byte[5000]);
        try { VivillonForms.Read(junk); } catch (InvalidDataException) { bad = true; }
        check(bad, "a file that isn't a Scarlet / Violet save is refused");
    }
}

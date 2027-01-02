using System.Buffers.Binary;
using BadEggFixer;
using PKHeX.Core;

// Checks the Bad Egg Fixer on real save files: pass folders and / or files. The files are only read; all damage is done in memory.
// "scan" first: only lists what is found. "2/6" first: only the second sixth of the files, so parts can run at the same time.
var scan = args.FirstOrDefault() == "scan";
var part = args.FirstOrDefault()?.Split('/') is [var x, var y] && int.TryParse(x, out var px) && int.TryParse(y, out var py) ? (px - 1, py) : (0, 1);
var files = args.Skip(scan || part.Item2 > 1 ? 1 : 0).SelectMany(a => Directory.Exists(a) ? Directory.EnumerateFiles(a, "*", SearchOption.AllDirectories) : [a])
    .Where((_, i) => i % part.Item2 == part.Item1);
int fails = 0, saves = 0;
var results = new SortedDictionary<string, int>();
foreach (var file in files)
{
    if (!SaveUtil.IsSizeValid(new FileInfo(file).Length) || SaveDoctor.Open(file) is not { } first) continue;
    var name = $"{first.Save.GetType().Name} ...{file[Math.Max(0, file.Length - 50)..]}";
    saves++;
    if (scan)
    {
        if (first.BadEggs.Count > 0 || first.LooksLikeRomHack) Console.WriteLine($"{name}: {first.Checked} Pokémon, hack={first.LooksLikeRomHack}");
        foreach (var g in first.BadEggs.GroupBy(e => (e.Reason, e.IsEmptySlot, e.Repair.Certainty, e.Repair.Note)))
            Console.WriteLine($"   {g.Count()}x {g.Key} at {string.Join("; ", g.Take(5).Select(e => e.Where))}");
    }
    if (!first.CanHaveBadEggs) continue;
    if (first.BadEggs.Count > 0) // a real case: everything must be fixed, and every healthy Pokémon must stay
    {
        try { var ok = SaveDoctor.Open(first.Apply(), file)!; Check(ok.BadEggs.Count == 0 && Same(first, ok, []), "real bad eggs fixed"); }
        catch (FixException e) { Check(false, e.Message); }
        if (scan) continue;
    }
    if (scan || first.Checked == 0) continue;
    foreach (var damage in Enum.GetValues<Damage>()) Try(damage);

    void Try(Damage damage)
    {
        var sav = SaveUtil.GetSaveFile(File.ReadAllBytes(file))!;
        var rng = new Random(saves * 100 + (int)damage);
        var places = new List<(bool Party, int Index)>();
        if (sav.HasParty) for (var i = 0; i < sav.PartyCount; i++) if (i == 1) places.Add((true, i));
        var full = Enumerable.Range(0, sav.SlotCount).Where(i => sav.GetBoxSlotAtIndex(i) is { Species: not 0 } p && p.ChecksumValid && !first.BadEggs.Any(e => e.BoxIndex == i)).ToArray();
        if (damage == Damage.EmptySlot) full = Enumerable.Range(0, sav.SlotCount).Where(i => !sav.IsPKMPresent(Raw(sav, false, i)) && !first.BadEggs.Any(e => e.BoxIndex == i)).ToArray();
        places.AddRange(full.OrderBy(_ => rng.Next()).Take(3).Select(i => (false, i)));
        if (damage == Damage.EmptySlot)
        {
            places.RemoveAll(p => p.Party);
            if (sav.Generation == 3) return;
            if (sav.HasParty && sav.PartyCount < 6 && !first.BadEggs.Any(e => e.PartySlot >= sav.PartyCount)) places.Add((true, sav.PartyCount)); // behind the last party member
        }
        var before = new Dictionary<(bool, int), PKM>();
        foreach (var p in places)
        {
            var raw = Raw(sav, p.Party, p.Index);
            before[p] = p.Party ? sav.GetPartySlotAtIndex(p.Index) : sav.GetBoxSlotAtIndex(p.Index);
            if (!Hurt(raw, before[p], damage, rng)) return;
            if (p.Party) sav.SetPartySlotRaw(raw, p.Index, false); else sav.SetBoxSlotRaw(raw, p.Index);
        }
        var bytes = sav.Write().ToArray();
        var d = SaveDoctor.Open(bytes, file)!;
        Check(d.BadEggs.Count == places.Count + (first.BadEggs.Count), $"{damage}: found {d.BadEggs.Count} of {places.Count}");
        foreach (var e in d.BadEggs)
        {
            var key = (e.PartySlot >= 0, Math.Max(e.PartySlot, e.BoxIndex));
            if (!before.TryGetValue(key, out var was)) continue;
            var got = e.Repair.Pokemon;
            var size = was.SIZE_STORED;
            var exact = got != null && got.Data[..size].SequenceEqual(was.Data[..size]);
            var verdict = e.IsEmptySlot ? "empty" : got == null ? "gone" : exact ? "exact" : "changed";
            var k = $"gen{was.Format} {damage,-12} {e.Repair.Certainty,-9} {verdict}";
            results[k] = results.GetValueOrDefault(k) + 1;
            Check(e.Repair.Certainty != Certainty.Confirmed || exact, $"{damage} {e.Where}: 'confirmed' but not the same Pokémon ({(Species)was.Species} -> {(Species)(got?.Species ?? 0)})");
        }
        foreach (var removeAll in new[] { false, true })
        {
            if (removeAll) foreach (var e in d.BadEggs) e.Fix = Fix.Remove;
            try
            {
                var fixedOne = SaveDoctor.Open(d.Apply(), file)!;
                Check(fixedOne.BadEggs.Count == 0, $"{damage}: {fixedOne.BadEggs.Count} left (remove={removeAll})");
                Check(Same(d, fixedOne, d.BadEggs), $"{damage}: another Pokémon changed (remove={removeAll})");
                if (d.Save is SAV7b) continue;
                foreach (var e in d.BadEggs.Where(e => e.BoxIndex >= 0 && e.Fix == Fix.Remove))
                    Check(fixedOne.Save.GetBoxSlotAtIndex(e.BoxIndex) is { Species: 0, Valid: true }, $"{damage}: removed slot isn't a clean empty one");
            }
            catch (FixException e) { Check(removeAll && e.Message.StartsWith("Removing"), $"{damage}: {e.Message}"); }
        }
    }

    void Check(bool ok, string what) { if (ok) return; fails++; Console.WriteLine($"FAIL {name}: {what}"); }
}
foreach (var r in results) Console.WriteLine($"{r.Key,-44} {r.Value}");
Console.WriteLine($"{saves} saves, {fails} failures");
return fails;

static byte[] Raw(SaveFile s, bool party, int i)
{
    var raw = new byte[party ? s.SIZE_PARTYSLOT : s.SIZE_BOXSLOT];
    if (party) s.GetPartySlotRaw(i, raw); else s.GetBoxSlotRaw(i, raw);
    return raw;
}

// every Pokémon that wasn't a Bad Egg is still there, byte for byte and in order (Let's Go: in any order, its storage closes the gaps)
static bool Same(SaveDoctor a, SaveDoctor b, IReadOnlyList<BadEgg> skip)
{
    var bad = skip.Concat(a.BadEggs).ToArray();
    var fixedPlaces = bad.Where(e => e.Fix == Fix.Restore).ToArray();
    return Healthy(a.Save, bad, false).SequenceEqual(Healthy(b.Save, a.Save is SAV7b ? [] : fixedPlaces, a.Save is SAV7b));
    List<string> Healthy(SaveFile s, BadEgg[] not, bool dropNew)
    {
        var l = new List<string>();
        if (s.HasParty) for (var i = 0; i < s.PartyCount; i++) if (!not.Any(e => e.PartySlot == i)) l.Add(Convert.ToHexString(Raw(s, true, i)));
        for (var i = 0; i < s.SlotCount; i++) if (!not.Any(e => e.BoxIndex == i) && s.IsPKMPresent(Raw(s, false, i))) l.Add(Convert.ToHexString(Raw(s, false, i)));
        if (s is not SAV7b) return l;
        if (dropNew) // the restored ones; a save can hold two identical Pokémon, so they're counted
        {
            var old = Healthy(a.Save, bad, false).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            l.RemoveAll(x => !old.TryGetValue(x, out var n) || (old[x] = n - 1) < 0);
        }
        l.Sort(StringComparer.Ordinal);
        return l;
    }
}

static bool Hurt(byte[] raw, PKM pk, Damage damage, Random rng)
{
    int sumAt = pk is PK3 ? 0x1C : 6, from = pk is PK3 ? 0x20 : 8, to = pk is PB7 ? 0xE8 : pk.SIZE_STORED;
    void Word(int at, Func<int, int> f) => BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(at), (ushort)f(BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(at))));
    switch (damage)
    {
        case Damage.Mark: if (pk is PK3) { raw[0x13] |= 1; } else raw[4] |= 4; return true;
        case Damage.Checksum: Word(sumAt, v => v ^ rng.Next(1, 0x10000)); return true;
        case Damage.IdLow: Word(0, v => v ^ rng.Next(1, 0x10000)); return pk.Format is 3 or > 5;
        case Damage.IdHigh: Word(2, v => v ^ rng.Next(1, 0x10000)); return pk.Format is 3 or > 5;
        case Damage.TrainerId: Word(4, v => v ^ rng.Next(1, 0x10000)); return pk is PK3;
        case Damage.OneByte: raw[rng.Next(from, to)] ^= (byte)rng.Next(1, 256); return true;
        case Damage.Garbage: rng.NextBytes(raw.AsSpan(0, to)); if (pk is PK3) raw[0x13] = 2; return true;
        case Damage.EmptySlot: Word(6, v => v ^ 0xFF); return pk.Format > 5; // Generation 4 and 5 use the checksum as the key
        case Damage.GameEgg: // Generation 3: what the game itself does when it finds a wrong checksum (here after one changed byte in the ID)
            if (pk is not PK3) return false;
            var s = raw[..80];
            PokeCrypto.Decrypt3(s);
            s[0x4B] |= 0x40; // the Egg bit
            PokeCrypto.Encrypt3(s);
            s.CopyTo(raw, 0);
            raw[0x13] |= 5;
            return !pk.IsEgg;
        default: throw new ArgumentOutOfRangeException(nameof(damage));
    }
}

internal enum Damage { Mark, Checksum, IdLow, IdHigh, TrainerId, OneByte, Garbage, EmptySlot, GameEgg }

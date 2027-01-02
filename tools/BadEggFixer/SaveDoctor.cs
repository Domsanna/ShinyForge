using PKHeX.Core;

namespace BadEggFixer;

public enum Fix { Restore, Remove, Leave }

/// <summary>A Bad Egg in the save and what can be done about it.</summary>
public sealed class BadEgg
{
    /// <summary>The place in the party (0-5), or -1 for a box.</summary>
    public required int PartySlot { get; init; }
    /// <summary>The place counted through all boxes, or -1 for the party.</summary>
    public required int BoxIndex { get; init; }
    public required string Where { get; init; }
    public required string Reason { get; init; }
    public required Repair Repair { get; init; }
    public Fix Fix { get; set; }
    public bool CanRestore => Repair.Pokemon != null;
    /// <summary>No Pokémon at all: an empty slot with a wrong checksum, a Bad Egg mark, or counted as a party member.</summary>
    public required bool IsEmptySlot { get; init; }
}

/// <summary>A fix that can't be done; the message is for the user.</summary>
public sealed class FixException(string message) : Exception(message);

/// <summary>An opened save file. The file itself is only read: <see cref="Apply"/> gives the bytes of the fixed one.</summary>
public sealed class SaveDoctor
{
    private readonly byte[] _original;
    private readonly string _path;
    public SaveFile Save { get; }
    public IReadOnlyList<BadEgg> BadEggs { get; private set; } = [];
    /// <summary>The Pokémon that were looked at, Bad Eggs included (but not the empty slots).</summary>
    public int Checked { get; private set; }

    /// <summary>Generation 1 and 2, Colosseum and XD store no checksum with a Pokémon, so they have no Bad Eggs.</summary>
    public bool CanHaveBadEggs => EggRepair.IsSupported(Save.BlankPKM);
    /// <summary>So much is "bad" that it's more likely a changed game (ROM hack) that stores Pokémon in its own way.</summary>
    public bool LooksLikeRomHack => Checked >= 6 && BadEggs.Count(e => !e.IsEmptySlot) * 2 > Checked;
    public bool IsUnchangedOnDisk => File.Exists(_path) && File.ReadAllBytes(_path).AsSpan().SequenceEqual(_original);

    private SaveDoctor(string path, byte[] original, SaveFile save) => (_path, _original, Save) = (path, original, save);

    /// <summary>Opens and checks a save file. Null when PKHeX doesn't know the file.</summary>
    public static SaveDoctor? Open(string path)
    {
        var info = new FileInfo(path);
        return info.Length is 0 or > 64 << 20 ? null : Open(File.ReadAllBytes(path), path);
    }

    public static SaveDoctor? Open(byte[] bytes, string path)
    {
        if (Load(bytes, path) is not { } sav) return null;
        var d = new SaveDoctor(path, bytes, sav);
        d.Scan();
        return d;
    }

    private static SaveFile? Load(byte[] bytes, string path) =>
        SaveUtil.TryGetSaveFile((byte[])bytes.Clone(), out var sav, path) ? sav : null;

    // ------------------------------------------------------------ finding them

    private void Scan()
    {
        if (!CanHaveBadEggs) return;
        var found = new List<BadEgg>();
        var sav = Save;
        if (sav.HasParty)
            for (var i = 0; i < Math.Min(sav.PartyCount, 6); i++)
                Look(PartyBytes(sav, i), i, -1, $"Party, slot {i + 1}");
        if (sav.HasParty) // the empty places behind the last party member: the game shows a Bad Egg there too when one isn't clean
            for (var i = sav.PartyCount; i < 6; i++)
                if (PartyBytes(sav, i) is var raw && raw.AsSpan().ContainsAnyExcept((byte)0) && !HasData(sav, raw)) Look(raw, i, -1, $"Party, slot {i + 1}");
        if (sav.HasBox)
            for (var i = 0; i < sav.SlotCount; i++)
            {
                if (sav is SAV4Ranch && sav.IsBoxSlotLocked(i)) continue; // past the end of the list
                int box = i / sav.BoxSlotCount, slot = i % sav.BoxSlotCount;
                var where = $"{BoxName(sav, box)}, slot {slot + 1}";
                var party = sav is SAV7b lgpe ? lgpe.Storage.PokeListInfoParty(i) : -1;
                Look(BoxBytes(sav, i), -1, i, party >= 0 ? $"Party, slot {party + 1}" : where);
            }
        BadEggs = found;

        void Look(byte[] raw, int party, int box, string where)
        {
            var pk = EggRepair.Read(sav, raw);
            var empty = !HasData(sav, raw);
            var why = empty && sav is SAV4BR or SAV4Ranch ? null : EggRepair.WhyBad(pk); // their empty slots have no checksum
            if (empty && why == null && party >= 0 && party < sav.PartyCount) why = "The party counts a Pokémon here";
            if (!empty && (why != null || pk.Species != 0)) Checked++;
            if (why == null) return;
            var repair = empty ? new Repair(Certainty.None, null, "There's no Pokémon in it, so nothing is lost.") : EggRepair.Find(raw, sav);
            found.Add(new BadEgg
            {
                PartySlot = party, BoxIndex = box, Where = where, Reason = why, Repair = repair, IsEmptySlot = empty,
                Fix = repair.Pokemon != null ? Fix.Restore : Fix.Remove,
            });
        }
    }

    /// <summary>
    /// There's (something of) a Pokémon in the slot. Generation 3: PKHeX takes a Bad Egg for an empty slot, so every slot that isn't
    /// all zeros counts.
    /// </summary>
    private static bool HasData(SaveFile sav, byte[] raw) =>
        sav.BlankPKM is PK3 ? raw.AsSpan().ContainsAnyExcept((byte)0) : sav.IsPKMPresent(raw);

    private static string BoxName(SaveFile sav, int box)
    {
        var name = sav is IBoxDetailName n ? n.GetBoxName(box).Trim() : "";
        return name.Length == 0 || name.Equals($"Box {box + 1}", StringComparison.OrdinalIgnoreCase) || name.Equals($"Box{box + 1}", StringComparison.OrdinalIgnoreCase)
            ? $"Box {box + 1}" : $"Box {box + 1} ({name})";
    }

    // The Pokémon's own bytes of a slot. Some games keep a few more bytes per slot, which stay as they are.
    private static int BoxLength(SaveFile sav) => sav.SIZE_BOXSLOT >= sav.SIZE_PARTY ? sav.SIZE_PARTY : sav.SIZE_STORED;

    private static byte[] BoxBytes(SaveFile sav, int index)
    {
        var raw = new byte[sav.SIZE_BOXSLOT];
        sav.GetBoxSlotRaw(index, raw);
        return raw[..BoxLength(sav)];
    }

    private static byte[] PartyBytes(SaveFile sav, int index)
    {
        var raw = new byte[sav.SIZE_PARTYSLOT];
        sav.GetPartySlotRaw(index, raw);
        return raw[..sav.SIZE_PARTY];
    }

    // ------------------------------------------------------------ fixing them

    /// <summary>The bytes of the fixed save file. It's opened and checked again before it's handed out.</summary>
    public byte[] Apply()
    {
        var sav = Load(_original, _path)!;
        CheckParty(sav);

        foreach (var egg in BadEggs.Where(e => e.Fix == Fix.Restore)) Restore(sav, egg);
        // from the last one to the first: the ones behind a removed party member move up
        foreach (var egg in BadEggs.Where(e => e.Fix == Fix.Remove && e.PartySlot >= 0).OrderByDescending(e => e.PartySlot)) RemoveFromParty(sav, egg.PartySlot);
        foreach (var egg in BadEggs.Where(e => e.Fix == Fix.Remove && e.BoxIndex >= 0)) Empty(sav, egg.BoxIndex);
        if (sav is SAV7b lgpe) lgpe.FixStoragePreWrite(); // its storage is a list without gaps

        var bytes = sav.Write().ToArray();
        var again = Open(bytes, _path);
        var left = BadEggs.Count(e => e.Fix == Fix.Leave);
        if (again == null || bytes.Length != _original.Length || !again.Save.ChecksumsValid || again.BadEggs.Count != left
            || again.Checked != Checked - BadEggs.Count(e => e.Fix == Fix.Remove && !e.IsEmptySlot))
            throw new FixException("The fixed save didn't pass the check, so nothing was saved. Your file is unchanged.");
        return bytes;
    }

    /// <summary>A game can't continue without a Pokémon that can walk with the player.</summary>
    private void CheckParty(SaveFile sav)
    {
        var bad = BadEggs.Where(e => PartyPlace(sav, e) >= 0 && PartyPlace(sav, e) < sav.PartyCount).ToDictionary(e => PartyPlace(sav, e));
        if (!bad.Values.Any(e => e.Fix == Fix.Remove)) return;
        for (var i = 0; i < Math.Min(sav.PartyCount, 6); i++)
        {
            var pk = bad.TryGetValue(i, out var egg) ? egg.Fix == Fix.Restore ? egg.Repair.Pokemon : null : sav.GetPartySlotAtIndex(i);
            if (pk is { IsEgg: false, Species: not 0 }) return;
        }
        throw new FixException("Removing these would leave the party without a Pokémon, and the game can't continue like that.\n\n" +
            "Take a healthy Pokémon out of a box in the game, save there and open the save here again. Or choose \"Leave it\" for the party.");
    }

    private static int PartyPlace(SaveFile sav, BadEgg e) => e.PartySlot >= 0 ? e.PartySlot : sav is SAV7b b ? b.Storage.PokeListInfoParty(e.BoxIndex) : -1;

    private static void Restore(SaveFile sav, BadEgg egg)
    {
        var pk = egg.Repair.Pokemon!.Clone();
        if (PartyPlace(sav, egg) >= 0) pk.ResetPartyStats(); // HP and stats, from its level
        pk.RefreshChecksum();
        if (egg.PartySlot >= 0)
        {
            var slot = new byte[sav.SIZE_PARTYSLOT];
            sav.GetPartySlotRaw(egg.PartySlot, slot);
            Put(slot, sav.SIZE_PARTY);
            sav.SetPartySlotRaw(slot, egg.PartySlot, updatePartyCount: false);
        }
        else
        {
            var slot = new byte[sav.SIZE_BOXSLOT];
            sav.GetBoxSlotRaw(egg.BoxIndex, slot);
            Put(slot, BoxLength(sav));
            sav.SetBoxSlotRaw(slot, egg.BoxIndex);
        }

        void Put(byte[] slot, int length)
        {
            var data = pk.Data[..length].ToArray();
            EggRepair.Encrypt(pk, data);
            data.CopyTo(slot, 0);
        }
    }

    /// <summary>
    /// An empty slot as the game writes it. PKHeX's own blank Pokémon has a wrong checksum in the Switch games: written as it is, it
    /// shows up as a Bad Egg.
    /// </summary>
    private static PKM Blank(SaveFile sav)
    {
        var blank = sav.BlankPKM;
        blank.RefreshChecksum();
        return blank;
    }

    private static void RemoveFromParty(SaveFile sav, int index)
    {
        var last = index;
        if (index < sav.PartyCount)
        {
            sav.DeletePartySlot(index); // the ones behind it move up
            last = sav.PartyCount;
        }
        var slot = new byte[sav.SIZE_PARTYSLOT];
        sav.GetPartySlotRaw(last, slot);
        var blank = Blank(sav);
        var data = new byte[sav.SIZE_PARTY];
        if (blank is not PK3) // all zeros there
        {
            blank.Data[..Math.Min(blank.Data.Length, data.Length)].CopyTo(data);
            EggRepair.Encrypt(blank, data);
        }
        data.CopyTo(slot, 0);
        sav.SetPartySlotRaw(slot, last, updatePartyCount: false);
    }

    private static void Empty(SaveFile sav, int index)
    {
        if (sav is SAV7b b)
        {
            var party = b.Storage.PokeListInfoParty(index);
            if (party >= 0) b.Storage.ClearPartySlot(party);
            if (b.Storage.StarterIndex == index) b.Storage.RemoveStarter();
        }
        // a battle team must not point at an empty slot
        switch (sav)
        {
            case SAV7 s: Forget(s.BoxLayout.TeamSlots); break;
            case SAV8BS s: Forget(s.BoxLayout.TeamSlots); break;
            case SAV8SWSH s: if (Forget(s.TeamIndexes.TeamSlots)) s.TeamIndexes.SaveBattleTeams(); break;
            case SAV9SV s: if (Forget(s.TeamIndexes.TeamSlots)) s.TeamIndexes.SaveBattleTeams(); break;
            case SAV9ZA s: if (Forget(s.TeamIndexes.TeamSlots)) s.TeamIndexes.SaveBattleTeams(); break;
        }
        if (sav.BlankPKM is PK3) sav.SetBoxSlotRaw(new byte[sav.SIZE_BOXSLOT], index);
        else sav.SetBoxSlotAtIndex(Blank(sav), index, EntityImportSettings.Verbatim);

        bool Forget(int[] slots)
        {
            var any = false;
            for (var i = 0; i < slots.Length; i++)
                if (slots[i] == index) { slots[i] = -1; any = true; }
            return any;
        }
    }
}

file static class LetsGo
{
    /// <summary>Let's Go keeps the party in the boxes: the party place of a box slot, or -1.</summary>
    public static int PokeListInfoParty(this PokeListHeader storage, int index)
    {
        for (var i = 0; i < storage.PartyCount; i++)
            if (storage.Data.Length >= i * 2 + 2 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(storage.Data[(i * 2)..]) == index) return i;
        return -1;
    }
}

using PKHeX.Core;

namespace RocsPcFixer;

/// <summary>
/// The small corrections, one problem each. They're tried in this order, and one is kept only when PKHeX then finds fewer
/// problems than before - so a Pokémon only gets the corrections it needs. None of them touches PID, IVs or the trainer ID.
/// </summary>
internal static class Repairs
{
    private const string Handler = "RoC"; // the trainer who moved this collection up from game to game
    private const char WrongDash = '－', LongVowel = 'ー';

    private sealed record Step(string Name, Action<PKM, LegalityAnalysis> Apply, bool FirstOfTwo = false);

    /// <summary>Names with the long-vowel mark the old transfers wrote as a full-width minus.</summary>
    public static string FixDash(string s) => s.Replace(WrongDash, LongVowel);

    // FirstOfTwo: kept even when the count doesn't drop yet, because it lets PKHeX recognise the event, and the next steps then finish it
    private static readonly Step[] Steps =
    [
        new("Fixed Japanese long-vowel dash in names", (p, _) =>
        {
            if (p.Format < 4) return;
            if (p.OriginalTrainerName.Contains(WrongDash)) { var s = FixDash(p.OriginalTrainerName); p.OriginalTrainerTrash.Clear(); p.OriginalTrainerName = s; }
            if (p.Nickname.Contains(WrongDash)) { var s = FixDash(p.Nickname); p.NicknameTrash.Clear(); p.Nickname = s; }
        }, FirstOfTwo: true),
        new("Restored event contest stats", (p, _) =>
        {
            if (p.Species != (int)Species.Milotic || p is not IContestStats c) return;
            var card = EncounterEvent.MGDB_G4.FirstOrDefault(x => x.Species == p.Species && x.TID16 == p.TID16 && x.SID16 == p.SID16);
            if (card?.Gift.PK is IContestStatsReadOnly stats && c.IsContestBelow(stats)) stats.CopyContestStatsTo(c);
        }, FirstOfTwo: true),
        new("Reset PP to legal values", (p, _) => p.HealPP()),
        new("Set missing Fateful Encounter flag", (p, la) => { if (la.HasResult(LegalityCheckResultCode.FatefulMissing)) p.FatefulEncounter = true; }),
        new("Fixed ribbons", (p, la) => RibbonApplicator.FixInvalidRibbons(new RibbonVerifierArguments(p, la.EncounterMatch, la.Info.EvoChainsAllGens))),
        new("Set transfer handler", (p, _) => SetHandler(p)),
        new("Fixed handler gender", (p, _) => { if (p.Format >= 6 && p.HandlingTrainerGender > 1) p.HandlingTrainerGender = 0; }),
        new("Fixed handler language", (p, _) => { if (p is IHandlerLanguage { HandlingTrainerLanguage: 0 } h) h.HandlingTrainerLanguage = (byte)LanguageID.English; }),
        new("Fixed handler memory", (p, _) =>
        {
            if (p is PK8 k) k.SetTradeMemoryHT8();
            else if (p is PK7 k7) k7.SetTradeMemoryHT6(true);
            else if (p is PK6 { HandlingTrainerMemory: not 0 } k6) k6.SetTradeMemoryHT6(false);
        }),
        new("Cleared invalid memories", (p, la) => { if (p is IMemoryOT m && la.EncounterMatch.Generation != p.Format) m.ClearMemoriesOT(); }),
        new("Set hatch/OT memory", (p, _) => { if (p is PK6 k) { if (k.WasEgg) k.SetHatchMemory6(); else k.SetRandomMemory6(); } }),
        new("Fixed ball data", (p, _) =>
        {
            if (p is not PK4 { BallHGSS: not 0 } k) return;
            var ball = k.BallDPPt;
            k.BallHGSS = 0;
            if (k.HGSS) k.BallHGSS = ball;
        }),
        new("Fixed ball data", (p, _) => { if (p is PK4 k) k.BallHGSS = 0; }),
        new("Corrected ability slot to match PID", (p, _) => { if (p.Format is >= 3 and <= 5 && p.AbilityNumber != 4) p.RefreshAbility((int)((p.Format == 5 ? p.PID >> 16 : p.PID) & 1)); }),
        new("Refreshed ability", (p, _) => p.RefreshAbility(p.AbilityNumber >> 1)),
        new("Swapped ability slot", (p, _) => p.RefreshAbility(p.AbilityNumber == 1 ? 1 : 0)),
        new("Corrected gender to match PID", (p, la) =>
        {
            if (p.Format < 8 && la.EncounterMatch.Generation is >= 3 and <= 5)
                p.Gender = EntityGender.GetFromPID(p.Species, p.Format >= 6 ? p.EncryptionConstant : p.PID);
        }),
        new("Restored species name", (p, la) => { if (!p.IsNicknamed) p.SetDefaultNickname(la); }),
        new("Marked nickname flag", (p, _) => p.IsNicknamed = true),
        new("Fixed Pokérus", (p, _) => { if (p.PokerusStrain > 0) p.PokerusDays = 0; }),
        new("Fixed met level", (p, _) => { if (p is PK5 { WasEgg: true, Gen5: true }) p.MetLevel = 1; }),
        new("Fixed level", (p, _) => { if (p.CurrentLevel < p.MetLevel) p.CurrentLevel = p.MetLevel; }),
        new("Fixed size values", (p, _) => { if (p is PB7 b) b.ResetCalculatedValues(); }),
        new("Cleared bad egg date", (p, _) => { if (!p.WasEgg) p.EggMetDate = null; }),
        new("Fixed encounter type", (p, la) => { if (p is IGroundTile g && la.EncounterMatch is IGroundTypeTile e) g.GroundTile = e.GroundTile.GetIndex(); }),
        new("Removed unreleased held item", (p, la) => { if (la.HasResult(LegalityCheckResultCode.ItemUnreleased)) p.HeldItem = 0; }),
        new("Fixed Pokérus", (p, _) => { p.PokerusStrain = 0; p.PokerusDays = 0; }),
        new("Fixed form/held item mismatch", (p, _) => { if (p.Species == (int)Species.Giratina) { p.Form = 0; p.HeldItem = 0; p.RefreshAbility(0); } }),
        new("Fixed contest sheen", (p, _) => { if (p is IContestStats c) c.ContestSheen = 0; }),
        new("Added EXP to match EVs", (p, _) => { if (p.CurrentLevel < 100) p.EXP += 1; }),
        new("Added EXP to match EVs", (p, _) => { if (p.CurrentLevel < 100) p.EXP += 10; }),
        new("Lowered EVs to legal cap", (p, _) =>
        {
            Span<int> evs = stackalloc int[6];
            p.GetEVs(evs);
            for (var i = 0; i < 6; i++) evs[i] = Math.Min(evs[i], 100);
            p.SetEVs(evs);
        }),
        new("Fixed game version", (p, la) => { if (la.EncounterMatch is PCD g) p.Version = g.Version; }),
        new("Fixed event date", (p, la) => { if (la.EncounterMatch is PGF && p.MetDate is { } d) p.MetDate = d.AddDays(1); }),
        new("Fixed event date", (p, la) => { if (la.EncounterMatch is PGF && p.MetDate is { } d) p.MetDate = d.AddDays(7); }),
        new("Fixed console region", (p, _) => { if (p is IRegionOrigin r) { r.ConsoleRegion = 1; r.Country = 49; r.Region = 49; } }),
        new("Cleared bad egg date", (p, _) => p.EggMetDate = null),
        new("Removed false Fateful Encounter flag", (p, _) => p.FatefulEncounter = false),
        new("Removed false Fateful Encounter flag", (p, _) => { p.FatefulEncounter = false; TryGroundTiles(p); }),
        new("Fixed encounter type", (p, _) => TryGroundTiles(p)),
        new("Restored met location", (p, _) =>
        {
            if (p.MetLocation != 0 || p.Format != 5 || p.IsEgg) return;
            for (ushort i = 1; i < 160; i++) { p.MetLocation = i; if (new LegalityAnalysis(p).Valid) return; }
        }),
        new("Moved the gift location of an egg to the right field", (p, _) =>
        {
            // an unhatched gift egg has where it was given as its egg location, and no met location yet
            if (p is not PK5 { IsEgg: true, EggLocation: 0, MetLocation: > 60000 }) return;
            p.EggLocation = p.MetLocation; p.MetLocation = 0;
            p.EggMetDate = p.MetDate; p.MetDate = null;
        }),
        new("Fixed egg data", (p, _) => { if (p.IsEgg) p.OriginalTrainerFriendship = p.PersonalInfo.HatchCycles; }),
        new("Closed gaps in move list", (p, la) => { if (la.Info.Moves.Any(m => !m.Valid)) p.FixMoves(); }),
        new("Removed invalid move", (p, la) =>
        {
            for (var i = 0; i < 4; i++) if (!la.Info.Moves[i].Valid && p.GetMove(i) != 0) p.SetMove(i, 0);
            p.FixMoves();
        }),
        new(OneMove, (p, _) => RemoveMove(p, 0)), new(OneMove, (p, _) => RemoveMove(p, 1)),
        new(OneMove, (p, _) => RemoveMove(p, 2)), new(OneMove, (p, _) => RemoveMove(p, 3)),
        new("Replaced invalid moveset", (p, la) =>
        {
            if (la.Info.Moves.All(m => m.Valid)) return;
            Span<ushort> moves = stackalloc ushort[4];
            la.GetSuggestedCurrentMoves(moves);
            p.SetMoves(moves);
            p.HealPP();
        }),
        new("Fixed relearn moves", (p, la) =>
        {
            if (la.Info.Relearn.All(m => m.Valid)) return;
            Span<ushort> moves = stackalloc ushort[4];
            la.GetSuggestedRelearnMoves(moves);
            p.SetRelearnMoves(moves);
        }),
    ];

    private const string OneMove = "Removed one incompatible move";

    private static void RemoveMove(PKM p, int slot)
    {
        if (p.MoveCount < 2) return;
        p.SetMove(slot, 0);
        p.FixMoves();
    }

    private static void TryGroundTiles(PKM p)
    {
        if (p is not IGroundTile g) return;
        var was = g.GroundTile;
        for (var i = 0; i < 25; i++) { g.GroundTile = (GroundTileType)i; if (new LegalityAnalysis(p).Valid) return; }
        g.GroundTile = was;
    }

    private static void SetHandler(PKM p)
    {
        if (p is not (PK6 or PK7) || p.CurrentHandler == 1) return;
        if (p.IsUntraded)
        {
            p.HandlingTrainerName = Handler;
            p.HandlingTrainerGender = 0;
            if (p is PK6 six) RecentTrainerCache.SetFirstCountryRegion(six);
        }
        p.CurrentHandler = 1;
        if (p.HandlingTrainerFriendship == 0) p.HandlingTrainerFriendship = p.PersonalInfo.BaseFriendship;
        if (p is PK6 { HandlingTrainerMemory: 0 } k6) k6.SetTradeMemoryHT6(false);
        else if (p is PK7 { HandlingTrainerMemory: 0 } k7) k7.SetTradeMemoryHT6(true);
    }

    /// <summary>How many problems PKHeX finds (0 = legal).</summary>
    public static int Problems(PKM pk, out LegalityAnalysis la)
    {
        la = new LegalityAnalysis(pk);
        return la.Valid ? 0 : 1 + la.Results.Count(r => !r.Valid) + la.Info.Moves.Count(m => !m.Valid) + la.Info.Relearn.Count(m => !m.Valid);
    }

    public static PKM Run(PKM original, List<string> used, out LegalityAnalysis la)
    {
        var current = original.Clone();
        var count = Problems(current, out la);
        foreach (var step in Steps)
        {
            if (count == 0) break;
            var next = current.Clone();
            try
            {
                step.Apply(next, la);
                next.RefreshChecksum();
                if (next.Data.SequenceEqual(current.Data)) continue;
                var left = Problems(next, out var checkedAgain);
                if (left >= count && !(step.FirstOfTwo && left <= count + 1)) continue;
                (current, count, la) = (next, left, checkedAgain);
                used.Add(step.Name);
            }
            catch (Exception) { /* a step that doesn't fit this Pokémon at all: the copy it worked on is dropped */ }
        }
        return current;
    }

    /// <summary>Whether the repair cost moves - then doing the transfer over from the original is better, when there is one.</summary>
    public static bool LostMoves(List<string> used) => used.Any(u => u.StartsWith("Removed") || u.StartsWith("Replaced"));
}

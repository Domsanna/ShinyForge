using System.Collections.Concurrent;
using PKHeX.Core;

namespace RocsPcFixer;

internal enum Status { Legal, Fixed, Rebuilt, Tracker, Unfixed }

/// <summary>One Pokémon file: what it was, what was wrong, and what came out.</summary>
internal sealed class Entry
{
    public required string Path { get; init; }
    public required byte[] Original { get; init; }
    public byte[]? Result { get; set; }
    public Status Status { get; set; } = Status.Legal;
    public string Species { get; init; } = "";
    public ushort SpeciesId { get; init; }
    public string Format { get; init; } = "";
    public bool Shiny { get; init; }
    public string Problem { get; init; } = "";
    public string Changes { get; set; } = "";
    public string Remaining { get; set; } = "";
    public bool TrackerOnly { get; init; }
    /// <summary>The real event this file matches - used to rebuild a bad copy of the same event.</summary>
    public (ushort Species, ushort TID, string OT, IEncounterable Encounter)? Event { get; init; }

    public string Folder => Path[..2];
    public string FileName => Path[(Path.LastIndexOf('/') + 1)..];
    public string Stem => System.IO.Path.GetFileNameWithoutExtension(FileName);
    public bool IsGameBoy => Fixer.IsGameBoyFile(Path);
    public bool Changed => Result != null;
}

/// <summary>Checks a RoCs-PC collection and works out a legal version of what isn't legal. Writes nothing.</summary>
internal sealed class Fixer(string root, bool rebuild, Action<string, int, int> progress)
{
    public const string RebuiltNote = "Rebuilt from the real encounter: new PID/IVs, same species, trainer name/ID, nature and shininess";

    // The folders of Pokémon moved up from an older game. The same file name in an earlier folder is the Pokémon before its transfer.
    private static readonly string[] Transferred = ["13", "18", "23", "28"];

    private readonly Dictionary<(ushort, ushort, string), IEncounterable> _events = [];
    private readonly Dictionary<string, PKM?> _rebuilt = [];
    private ILookup<string, Entry> _byName = null!;

    public int Unreadable { get; private set; }

    public static void Prepare()
    {
        EncounterEvent.RefreshMGDB();
        EntityConverter.RetainMetDateTransfer45 = true;
        RecentTrainerCache.SetRecentTrainer(new SimpleTrainerInfo(GameVersion.UM) { OT = "RoC", Gender = 0, Language = (int)LanguageID.English, ConsoleRegion = 1, Country = 49, Region = 49 });
    }

    public List<Entry> Run(CancellationToken stop)
    {
        var files = Collection.Files(root);
        var entries = new Entry?[files.Count];
        var done = 0;
        void Check(int i)
        {
            entries[i] = CheckFile(files[i]);
            progress("Checking", Interlocked.Increment(ref done), files.Count);
        }
        bool GameBoy(int i) => IsGameBoyFile(files[i]);
        // the Game Boy ones switch a setting that PKHeX keeps for the whole program, so they're done one at a time, first
        foreach (var i in Enumerable.Range(0, files.Count).Where(GameBoy)) { stop.ThrowIfCancellationRequested(); Check(i); }
        Parallel.For(0, files.Count, new ParallelOptions { CancellationToken = stop }, i => { if (!GameBoy(i)) Check(i); });

        var all = entries.OfType<Entry>().ToList();
        Unreadable = files.Count - all.Count;
        _byName = all.ToLookup(e => e.Stem);
        foreach (var e in all) if (e.Event is { } ev) _events.TryAdd((ev.Species, ev.TID, ev.OT), ev.Encounter);

        var bad = all.Where(e => e.Status != Status.Legal).ToList();
        var todo = bad.Where(e => !e.TrackerOnly).ToList();
        foreach (var e in bad.Where(e => e.TrackerOnly)) { e.Status = Status.Tracker; e.Remaining = e.Problem; }
        done = 0;
        void Repair(Entry e)
        {
            RepairFile(e);
            progress("Repairing", Interlocked.Increment(ref done), todo.Count);
        }
        ParseSettings.AllowEraCartGB = true;
        foreach (var e in todo.Where(e => e.IsGameBoy)) { stop.ThrowIfCancellationRequested(); Repair(e); }
        ParseSettings.AllowEraCartGB = false;
        Parallel.ForEach(todo.Where(e => !e.IsGameBoy), new ParallelOptions { CancellationToken = stop }, Repair);

        // One at a time and in order: the same Pokémon in the Gen IV, V, VI and VII folders is rebuilt once, and stays the same Pokémon in all of them
        var hard = todo.Where(e => e.Status == Status.Unfixed).ToList();
        done = 0;
        foreach (var e in hard)
        {
            stop.ThrowIfCancellationRequested();
            if (rebuild) RebuildFile(e);
            progress("Rebuilding", ++done, hard.Count);
        }
        return all;
    }

    public static bool IsGameBoyFile(string path) =>
        path.EndsWith(".pk1", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".pk2", StringComparison.OrdinalIgnoreCase);

    private Entry? CheckFile(string rel)
    {
        byte[] data;
        PKM? pk;
        try { data = File.ReadAllBytes(Collection.FullPath(root, rel)); pk = Collection.Read(data, rel); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        if (pk is null) return null;

        var la = new LegalityAnalysis(pk);
        if (!la.Valid && IsGameBoyFile(rel))
        {
            // legal in either the original cartridges or the 3DS Virtual Console is legal
            ParseSettings.AllowEraCartGB = true;
            var cart = new LegalityAnalysis(pk);
            ParseSettings.AllowEraCartGB = false;
            if (cart.Valid) la = cart;
        }
        var shown = Collection.ReadStrayHeader(data, pk) ?? pk;
        var enc = la.EncounterMatch;
        var isEvent = rel.Contains("Events/") && (enc is EncounterGift3 or EncounterGift3Colo or EncounterGift3JPN || enc is PCD && la.Valid);
        return new Entry
        {
            Path = rel, Original = data, SpeciesId = shown.Species,
            Species = SpeciesName.GetSpeciesName(shown.Species, (int)LanguageID.English), Format = shown.GetType().Name, Shiny = shown.IsShiny,
            Status = la.Valid ? Status.Legal : Status.Unfixed,
            Problem = la.Valid ? "" : Lines(la),
            TrackerOnly = !la.Valid && la.Info.Moves.All(m => m.Valid) && la.Info.Relearn.All(m => m.Valid)
                          && la.Results.Where(r => !r.Valid).All(r => r.Result == LegalityCheckResultCode.TransferTrackerMissing),
            Event = isEvent ? (pk.Species, pk.TID16, Repairs.FixDash(pk.OriginalTrainerName), enc) : null,
        };
    }

    private static string Lines(LegalityAnalysis la) =>
        string.Join(" | ", la.Report("en").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    private static PKM Load(Entry e, List<string>? used = null)
    {
        var pk = Collection.Read(e.Original, e.Path)!;
        if (Collection.ReadStrayHeader(e.Original, pk) is not { } better) return pk;
        used?.Add("Cleared bad header flag that made the file unreadable");
        return better;
    }

    private void RepairFile(Entry e)
    {
        var used = new List<string>();
        var pk = Load(e, used);
        if (IsOddEgg(pk)) { e.Remaining = e.Problem; return; } // the normal repair would take its Dizzy Punch away: see RebuildFile
        var fixedPk = Repairs.Run(pk, used, out var la);
        if (!la.Valid || Repairs.LostMoves(used))
        {
            var again = new List<string>();
            if (RedoTransfer(e, pk, again) is { } redone) { fixedPk = redone; used = again; la = new LegalityAnalysis(redone); }
        }
        if (la.Valid && Accept(e, fixedPk)) { e.Status = Status.Fixed; e.Changes = string.Join("; ", used.Distinct()); }
        else e.Remaining = Lines(la);
    }

    /// <summary>The last word: the bytes that will be written, read back as a file, must be legal and the same Pokémon.</summary>
    private static bool Accept(Entry e, PKM pk)
    {
        var bytes = Collection.Write(pk, e.Original.Length);
        if (Collection.Read(bytes, e.Path) is not { } back || back.Species != e.SpeciesId || back.IsShiny != e.Shiny || back.GetType() != pk.GetType()) return false;
        if (!new LegalityAnalysis(back).Valid) return false;
        e.Result = bytes;
        return true;
    }

    // ---- a transfer done over from the Pokémon it was made from

    private PKM? RedoTransfer(Entry e, PKM target, List<string> used)
    {
        if (!Transferred.Contains(e.Folder)) return null;
        var sources = _byName[e.Stem].Where(x => x != e && x.SpeciesId == e.SpeciesId && string.CompareOrdinal(x.Folder, e.Folder) < 0)
            .OrderBy(x => x.Problem.Length > 0).ThenByDescending(x => x.Folder);
        foreach (var source in sources)
        {
            var from = Load(source);
            if (from.Format <= 2 || from.PID != target.PID || IVs(from) != IVs(target)) continue;
            if (source.Problem.Length > 0) { from = Repairs.Run(from, [], out var ok); if (!ok.Valid) continue; }
            foreach (var keep in new[] { true, false })
            {
                var c = EntityConverter.ConvertToType(from, target.GetType(), out _);
                if (c is null) continue;
                if (ReferenceEquals(c, from)) c = from.Clone();
                if (keep) { KeepTransferDetails(c, target); c.HeldItem = target.HeldItem; }
                c.RefreshChecksum();
                var more = new List<string>();
                c = Repairs.Run(c, more, out var la);
                if (!la.Valid) continue;
                used.Add("Redid the transfer from the legal original");
                used.AddRange(more);
                return c;
            }
        }
        return null;
    }

    private static void KeepTransferDetails(PKM c, PKM target)
    {
        if (target.MetDate != null && c.Format >= 4) c.MetDate = target.MetDate;
        if (target.Format < 6) return;
        c.HandlingTrainerName = target.HandlingTrainerName;
        c.HandlingTrainerGender = target.HandlingTrainerGender;
        if (c is IRegionOrigin a && target is IRegionOrigin b) { a.ConsoleRegion = b.ConsoleRegion; a.Country = b.Country; a.Region = b.Region; }
        if (c is IGeoTrack g && target is IGeoTrack h) { g.Geo1_Country = h.Geo1_Country; g.Geo1_Region = h.Geo1_Region; }
    }

    private static (int, int, int, int, int, int) IVs(PKM p) => (p.IV_HP, p.IV_ATK, p.IV_DEF, p.IV_SPE, p.IV_SPA, p.IV_SPD);

    // ---- Pokémon whose PID and IVs can't exist together

    private static bool IsOddEgg(PKM pk) => pk is PK2 { IsEgg: true } && pk.HasMove((int)Move.DizzyPunch);

    private void RebuildFile(Entry e)
    {
        var pk = Load(e);
        if (IsOddEgg(pk))
        {
            ParseSettings.AllowEraCartGB = true;
            var egg = OddEgg(pk);
            if (egg != null && Accept(e, egg)) { e.Status = Status.Rebuilt; e.Changes = "Set the stats and EXP of a real shiny Odd Egg (it keeps Dizzy Punch)"; e.Remaining = ""; }
            ParseSettings.AllowEraCartGB = false;
            return;
        }
        if (e.IsGameBoy) return;
        var key = $"{pk.EncryptionConstant:X8}|{IVs(pk)}|{pk.ID32}|{Repairs.FixDash(pk.OriginalTrainerName)}|{pk.Species}";
        if (!_rebuilt.TryGetValue(key, out var made)) _rebuilt[key] = made = Rebuild(e, pk);
        if (made is null) return;
        foreach (var keepItem in new[] { true, false })
        {
            var c = pk.GetType() == made.GetType() ? made.Clone() : EntityConverter.ConvertToType(made, pk.GetType(), out _);
            if (c is null) return;
            KeepTransferDetails(c, pk);
            if (keepItem) c.HeldItem = pk.HeldItem;
            c.RefreshChecksum();
            c = Repairs.Run(c, [], out var la);
            if (!la.Valid || !Accept(e, c)) continue;
            e.Status = Status.Rebuilt; e.Changes = RebuiltNote; e.Remaining = "";
            return;
        }
    }

    private static PKM? OddEgg(PKM pk)
    {
        foreach (var dropLeer in new[] { false, true })
        {
            var c = pk.Clone();
            c.IV_ATK = 2; // Crystal's shiny Odd Eggs all have these
            c.EXP = 125;
            if (dropLeer)
            {
                for (var i = 0; i < 4; i++) if (c.GetMove(i) == (int)Move.Leer) c.SetMove(i, 0);
                c.FixMoves();
            }
            c.HealPP();
            if (new LegalityAnalysis(c).Valid) return c;
        }
        return null;
    }

    private PKM? Rebuild(Entry e, PKM t)
    {
        const int tries = 400;
        var ot = Repairs.FixDash(t.OriginalTrainerName);
        var enc = (IEncounterable)new LegalityAnalysis(t).EncounterMatch;
        if (_events.TryGetValue((t.Species, t.TID16, ot), out var known)) enc = known;
        // an event Pokémon that only matches an ordinary encounter isn't turned into an ordinary Pokémon
        else if (e.Path.Contains("Events/") && !IsGift(enc) && enc is not EncounterStatic3) return null;
        if (enc is EncounterInvalid || enc is not IEncounterConvertible maker || enc.Generation > 5) return null;

        var trainer = new SimpleTrainerInfo(t.Version)
        {
            OT = ot, TID16 = t.TID16, SID16 = t.SID16, Gender = t.OriginalTrainerGender, Language = t.Language,
            Generation = enc.Generation, Context = enc.Context,
        };
        Span<int> evs = stackalloc int[6];
        Span<ushort> moves = stackalloc ushort[4];
        t.GetEVs(evs);
        t.GetMoves(moves);
        for (var i = 0; i < tries; i++)
        {
            var wanted = new EncounterCriteria
            {
                Nature = t.Nature, Gender = t.Gender < 2 ? (Gender)t.Gender : Gender.Random, Shiny = t.IsShiny ? Shiny.Always : Shiny.Never,
                Ability = i < 20 && t.Format <= 5 ? t.AbilityNumber == 1 ? AbilityPermission.OnlyFirst : AbilityPermission.OnlySecond : AbilityPermission.Any12,
            };
            PKM p;
            try { p = maker.ConvertToPKM(trainer, wanted); }
            catch (Exception) { continue; }
            if (p.Nature != t.Nature || p.IsShiny != t.IsShiny || t.Gender < 2 && p.Gender != t.Gender) continue;
            if (p.OriginalTrainerName != ot || p.TID16 != t.TID16 || i < tries / 2 && p.OriginalTrainerGender != t.OriginalTrainerGender) continue;
            if (p.Species != t.Species)
            {
                p.Species = t.Species;
                p.RefreshAbility(p.AbilityNumber >> 1);
                if (!t.IsNicknamed) p.SetDefaultNickname();
            }
            if (t.IsNicknamed) p.SetNickname(Repairs.FixDash(t.Nickname));
            if (t.CurrentLevel > p.CurrentLevel) p.EXP = t.EXP;
            p.SetEVs(evs);

            var ownMoves = p.Clone();
            if (t.MoveCount > 0)
            {
                p.SetMoves(moves);
                p.HealPP();
            }
            var sameBall = p.Clone();
            sameBall.Ball = t.Ball;
            foreach (var option in new[] { sameBall, p, ownMoves })
            {
                option.RefreshChecksum();
                var made = Repairs.Run(option, [], out var la);
                if (la.Valid && (!IsGift(enc) || la.EncounterMatch.GetType() == enc.GetType())) return made;
            }
        }
        return null;
    }

    private static bool IsGift(IEncounterable enc) => enc is EncounterGift3 or EncounterGift3Colo or EncounterGift3JPN or PCD;
}

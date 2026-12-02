using System.Collections.Concurrent;
using PKHeX.Core;

namespace ShinyForge.Services.Achievements;

/// <summary>
/// What one game version really offers, from PKHeX's encounter data: wild, static, gift, trade and egg encounters (and
/// everything they evolve into). Mystery Gift events don't count - they're long gone. A shiny counts only when at least
/// one way to get the Pokémon isn't shiny-locked.
/// </summary>
public sealed class EncounterObtainable : Obtainable
{
    private readonly Dictionary<(ushort, byte), bool> _map = new(); // (species, form) → shiny possible

    public override IReadOnlyCollection<(ushort Species, byte Form)> All => _map.Keys;
    public override bool Has(ushort species, byte form, bool shiny) => _map.TryGetValue((species, form), out var s) && (!shiny || s);

    public static EncounterObtainable For(AchievementSet set, GameVersion version)
    {
        var o = new EncounterObtainable { Set = set, Version = version };
        var pt = Achievements.Personal(set);
        // (species, form) → (caught / received without breeding: any, shiny possible) and (hatched: any, shiny possible)
        var direct = new ConcurrentDictionary<(ushort, byte), bool>();
        var eggs = new ConcurrentDictionary<(ushort, byte), bool>();
        var list = new List<(ushort, byte)>();
        for (ushort sp = 1; sp <= pt.MaxSpeciesID; sp++)
        {
            var forms = Math.Max((byte)1, pt.GetFormEntry(sp, 0).FormCount);
            for (byte f = 0; f < forms; f++)
                if (pt.IsPresentInGame(sp, f)) list.Add((sp, f));
        }
        static bool ShinyOk(IEncounterable e) => e.Shiny is not Shiny.Never && (e.Shiny is not Shiny.FixedValue || e.IsShiny);
        Parallel.ForEach(list, x =>
        {
            try
            {
                var blank = EntityBlank.GetBlank(set.Context);
                blank.Species = x.Item1;
                blank.Form = x.Item2;
                // female-only (Salazzle) and genderless species are only generated with their own gender
                var pi = pt.GetFormEntry(x.Item1, x.Item2);
                blank.Gender = (byte)(pi.Genderless ? 2 : pi.OnlyFemale ? 1 : 0);
                var encs = EncounterMovesetGenerator.GenerateEncounters(blank, ReadOnlyMemory<ushort>.Empty, version)
                    .Where(e => e is not MysteryGift).ToList();
                // bred Eggs (EncounterEgg*) need a parent; a gift Egg (Riley's Riolu) is received like any gift
                static bool Bred(IEncounterable e) => e.IsEgg && e.GetType().Name.StartsWith("EncounterEgg");
                var wild = encs.Where(e => !Bred(e)).ToList();
                var egg = encs.Where(Bred).ToList();
                if (wild.Count > 0) direct[x] = wild.Any(ShinyOk);
                if (egg.Count > 0) eggs[x] = egg.Any(ShinyOk);
            }
            catch { /* a form PKHeX can't generate isn't obtainable */ }
        });
        // an Egg needs a parent: only species whose family can be caught (or received) in this version can be bred
        var tree = EvolutionTree.GetEvolutionTree(set.Context);
        var parents = direct.Keys.Select(k => tree.GetBaseSpeciesForm(k.Item1, k.Item2).Item1).ToHashSet();
        var found = new Dictionary<(ushort, byte), bool>(direct);
        foreach (var (k, shiny) in eggs)
        {
            if (!parents.Contains(tree.GetBaseSpeciesForm(k.Item1, k.Item2).Item1)) continue;
            found[k] = found.GetValueOrDefault(k) || shiny;
        }
        foreach (var kv in found) o._map[kv.Key] = kv.Value;
        return o;
    }

    /// <summary>Every problem of every achievement of a set (empty = all of them can be done in every version).</summary>
    public static List<string> Problems(AchievementSet set, Action<string>? log = null)
    {
        var problems = new List<string>();
        foreach (var v in set.Versions)
        {
            var started = DateTime.Now;
            var o = For(set, v);
            log?.Invoke($"   {set.Id} {v}: {o.All.Select(x => x.Species).Distinct().Count()} species / {o.All.Count} forms obtainable ({(DateTime.Now - started).TotalSeconds:0.0} s)");
            foreach (var a in set.List)
                foreach (var p in a.Req.Check(o))
                    problems.Add($"{set.Id}/{a.Id} \"{a.Name}\" ({v}): {p}");
        }
        return problems;
    }
}

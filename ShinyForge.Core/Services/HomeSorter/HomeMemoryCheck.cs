using System.Text;

namespace ShinyForge.Services.HomeSorter;

/// <summary>What the remembered boxes say about the sort, without touching the console.</summary>
public sealed class MemoryCheck
{
    public string Text { get; init; } = "";
    /// <summary>Nothing has to move (the planned sort needs no swaps).</summary>
    public bool AlreadySorted { get; init; }
    public int Swaps { get; init; }
    /// <summary>Living dex spots no remembered Pokémon can fill.</summary>
    public int Missing { get; init; }
    /// <summary>Open spots that Pokémon in HOME's other boxes can fill.</summary>
    public int FillableFromOtherBoxes { get; init; }
}

/// <summary>
/// Answers "is it already sorted, how many swaps are left, what's missing and where is it?" in a second, from the boxes
/// ShinyForge remembers (every read and every swap updates them). The console isn't touched; a real run checks every box
/// again (the fast re-scan only reads what changed).
/// </summary>
public static class HomeMemoryCheck
{
    /// <summary>Used for time estimates until a run has measured this console.</summary>
    private const double DefaultSecondsPerSwap = 12, DefaultSecondsPerSummary = 1.6, SecondsPerGlance = 8; // measured live: going to the box + one look

    public static MemoryCheck Run(HomeSorterOptions o, Action<string>? progress = null)
    {
        var memory = HomeSorterRunner.LoadCatalog();
        if (memory == null || memory.Slots.Count == 0)
            return new MemoryCheck { Text = "ShinyForge doesn't remember any boxes yet. Run the sorter once (a Dry Run is enough): it reads the boxes and remembers them, and from then on this check answers in a second." };

        List<DexEntry>? layout = null;
        if (o.Mode == SortMode.LivingDex)
        {
            var path = DexTemplates.PathFor(o);
            if (path == null || !File.Exists(path)) return new MemoryCheck { Text = "The living dex template wasn't found (Pokémon Automation's Resources folder)." };
            layout = DexTemplates.Layout(DexTemplates.Load(path), o);
        }
        var problems = HomeSorterRunner.Check(o, layout).Where(p => !p.StartsWith("No text reader")).ToList();
        if (problems.Count > 0) return new MemoryCheck { Text = "Fix these settings first:\n• " + string.Join("\n• ", problems) };

        var boxes = o.Mode == SortMode.BoxSorter
            ? Enumerable.Range(o.SortStartBox - 1, o.BoxCount).ToList()
            : Enumerable.Range(o.LivingDexStartBox - 1, (layout!.Count + Slot.PerBox - 1) / Slot.PerBox)
                .Concat(Enumerable.Range(o.RejectBoxStart - 1, o.RejectBoxEnd - o.RejectBoxStart + 1)).Distinct().ToList();
        bool Known(int box) => Enumerable.Range(box * Slot.PerBox, Slot.PerBox).All(memory.Slots.ContainsKey);
        var unknown = boxes.Where(b => !Known(b)).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"From the boxes ShinyForge remembers (last updated {memory.Read:g}; anything you changed in HOME since then is found by the next run):");
        if (unknown.Count > 0)
            sb.AppendLine($"⚠ {unknown.Count} of the {boxes.Count} boxes in the range were never read ({Ranges(unknown)}) - they count as empty here.");

        var slots = new Dictionary<int, HomeMon?>();
        foreach (var b in boxes)
            for (var i = b * Slot.PerBox; i < (b + 1) * Slot.PerBox; i++) slots[i] = memory.Slots.GetValueOrDefault(i);
        var unread = slots.Values.Count(m => m is { Unread: true });

        int swaps, missingCount = 0, fillable = 0;
        bool sorted;
        if (o.Mode == SortMode.BoxSorter)
        {
            var plan = HomeSortPlanner.PlanBoxSort(slots, o, boxes[0] * Slot.PerBox);
            swaps = plan.Steps.Count;
            sorted = swaps == 0;
            sb.AppendLine(sorted
                ? $"✔ Boxes {boxes[0] + 1}-{boxes[^1] + 1} are already sorted by your rules - nothing needs to move ({plan.Pokemon:N0} Pokémon)."
                : $"Boxes {boxes[0] + 1}-{boxes[^1] + 1}: {plan.Pokemon:N0} Pokémon, {swaps:N0} swap(s) to sort them.");
        }
        else
        {
            // what a run plans first (dex + reject boxes + box 1), then with every other remembered box searched too
            var box1 = Enumerable.Range(0, Slot.PerBox).Where(i => memory.Slots.GetValueOrDefault(i) != null).ToList();
            var first = new Dictionary<int, HomeMon?>(slots);
            foreach (var i in box1) first[i] = memory.Slots[i];
            var start = (o.LivingDexStartBox - 1) * Slot.PerBox;
            var plan = HomeSortPlanner.PlanLivingDex(first, layout!, o, start, box1);
            sorted = plan.Steps.Count == 0;
            var spots = layout!.Count(e => !e.IsEmpty);
            var filled = spots - plan.Unfilled;
            sb.AppendLine(sorted
                ? $"✔ Your living dex is already sorted: {filled:N0} of {spots:N0} spots hold the right Pokémon and nothing needs to move."
                : $"Living dex: {filled:N0} of {spots:N0} spots can be filled from the dex boxes, reject boxes and box 1 - {plan.Steps.Count:N0} swap(s).");
            swaps = plan.Steps.Count;

            if (plan.Unfilled > 0)
            {
                // every other remembered box: which open spots they can fill
                var outside = memory.Slots.Where(kv => kv.Value != null && !slots.ContainsKey(kv.Key) && kv.Key >= Slot.PerBox).Select(kv => kv.Key).ToList();
                var all = new Dictionary<int, HomeMon?>(first);
                foreach (var i in outside) all[i] = memory.Slots[i];
                var full = HomeSortPlanner.PlanLivingDex(all, layout!, o, start, box1.Concat(outside).ToList());
                fillable = plan.Unfilled - full.Unfilled;
                if (fillable > 0)
                {
                    var whereIs = new Dictionary<HomeMon, int>(ReferenceEqualityComparer.Instance); // the same Pokémon object, not an equal one
                    foreach (var (at0, m0) in all) if (m0 != null) whereIs[m0] = at0;
                    var examples = plan.MissingEntries.Where(i => !full.MissingEntries.Contains(i)).Take(8)
                        .Select(i => full.Target.GetValueOrDefault(start + i) is { } m && whereIs.TryGetValue(m, out var at)
                            ? $"{HomeMissing.Name(layout![i], o)} (in {Slot.FromIndex(at)})" : HomeMissing.Name(layout![i], o)).ToList();
                    sb.AppendLine($"{(sorted ? "But " : "")}{fillable:N0} open spot(s) can be filled from Pokémon in HOME's other boxes - e.g. {string.Join(", ", examples)}{(fillable > examples.Count ? ", ..." : "")}. " +
                                  $"A run with \"Search all boxes\" moves them in ({full.Steps.Count:N0} swap(s) in all).");
                    swaps = full.Steps.Count;
                }
                missingCount = full.Unfilled;
                if (missingCount > 0)
                {
                    progress?.Invoke("Looking through your game saves for the missing Pokémon...");
                    var missing = full.MissingEntries.Select(i => (i, layout![i])).ToList();
                    var saves = HomeMissing.KnownSaves(progress);
                    var hits = HomeMissing.SearchSaves(missing, o, saves);
                    var homeAll = Enumerable.Range(0, HomeSortPlanner.Boxes).All(Known);
                    sb.AppendLine();
                    sb.Append(HomeMissing.Report(missing, o, homeAll, hits, saves.Count, memory.Slots));
                }
                else sb.AppendLine("Every spot can be filled - nothing is missing.");
            }
            else if (sorted) sb.AppendLine("Every spot is filled - your living dex is complete!");
        }
        if (unread > 0) sb.AppendLine($"{unread} Pokémon couldn't be read last time; a run tries them again.");

        // how long a run would take now: a quick look at each box (only changed slots read) + the swaps
        var perSwap = o.SecondsPerSwap > 0 ? o.SecondsPerSwap : DefaultSecondsPerSwap;
        var perSummary = o.SecondsPerSummary > 0 ? o.SecondsPerSummary : DefaultSecondsPerSummary;
        var unknownMons = unknown.Count * 15; // a guess for boxes never read: half full
        var seconds = boxes.Count * SecondsPerGlance + unknownMons * perSummary + swaps * perSwap;
        if (!sorted || fillable > 0)
            sb.AppendLine($"\nA run now: {Duration(seconds)} ({boxes.Count} box(es) looked over{(o.QuickRescan ? "" : " - turn on the fast re-scan to skip unchanged boxes")}, " +
                          $"{swaps:N0} swap(s){(o.SecondsPerSwap > 0 ? "" : ", estimated until a run measures your console")}).");
        return new MemoryCheck { Text = sb.ToString().TrimEnd(), AlreadySorted = sorted, Swaps = swaps, Missing = missingCount, FillableFromOtherBoxes = fillable };
    }

    public static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"about {(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"about {(int)Math.Ceiling(t.TotalMinutes)} min" : "under a minute";
    }

    /// <summary>"2-5, 9, 12-14" (1-based) from 0-based boxes.</summary>
    private static string Ranges(List<int> boxes)
    {
        var parts = new List<string>();
        var sorted = boxes.OrderBy(b => b).ToList();
        for (var i = 0; i < sorted.Count;)
        {
            var j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1) j++;
            parts.Add(i == j ? $"{sorted[i] + 1}" : $"{sorted[i] + 1}-{sorted[j] + 1}");
            i = j + 1;
        }
        return string.Join(", ", parts.Take(12)) + (parts.Count > 12 ? ", ..." : "");
    }
}

using ShinyForge.Core;
using Btn = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services.HomeSorter;

/// <summary>
/// The HOME sorter's fast re-scan. Opening a summary takes over a second per Pokémon (a full HOME took about 3½ hours to
/// read); one look at a box takes a few seconds (8 s measured live, against ~2 minutes to read a full box). A box that looks exactly as when it was last read (the same slots taken,
/// every icon the same) comes from memory, a box with a few changed slots has only those read, and anything else is read
/// in full. Every swap still checks the Pokémon on screen before it moves.
/// </summary>
public sealed partial class HomeSorterRunner
{
    /// <summary>More changed slots than this: the whole box is read (R through the summaries is quicker than one by one).</summary>
    private const int MaxSingleReads = 4;

    private double _summarySeconds;
    private int _summaries;
    /// <summary>Boxes taken from memory / read in full / slots read one by one, in this run.</summary>
    public int BoxesRecalled { get; private set; }
    public int BoxesRead { get; private set; }
    public int SlotsReread { get; private set; }

    /// <summary>Reads a box, or takes it from memory when it hasn't changed since it was last read.</summary>
    private List<(int, HomeMon?)> ReadOrRecall(int box, HomeCatalog? memory)
    {
        if (_o.QuickRescan && memory != null)
        {
            try
            {
                if (Glance(box, memory) is { } same) return same;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _log($"  box {box + 1}: the quick look didn't work ({e.Message}) - reading the box.");
                ExitMenus();
                _cursor = (-1, -1, -1);
            }
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var read = ReadBox(box).ToList();
        var n = read.Count(r => r.Item2 != null);
        if (n >= 5) { _summarySeconds += clock.Elapsed.TotalSeconds; _summaries += n; }
        BoxesRead++;
        return read;
    }

    /// <summary>
    /// One look at the box: null when it has to be read in full (never read before, or too much changed), else its
    /// Pokémon - from memory, with the few changed slots read again.
    /// </summary>
    private List<(int, HomeMon?)>? Glance(int box, HomeCatalog memory)
    {
        var first = box * Slot.PerBox;
        var known = new HomeMon?[Slot.PerBox];
        for (var s = 0; s < Slot.PerBox; s++)
        {
            if (!memory.Slots.TryGetValue(first + s, out var m)) return null; // this box was never read
            known[s] = m;
        }
        // remembered from before icon prints were kept: nothing to compare with
        if (known.Any(m => m != null) && known.All(m => m == null || m.IconPrint.Length == 0)) return null;

        GoToBox(box);
        GoToSlot(0, 0);
        var f = Frame() ?? throw Fail("No picture from the capture card.");
        var occupied = HomeVision.OccupiedSlots(f);
        Press(Btn.Up); // the cursor on the box name: no name tag or arrow covers an icon
        var icons = Frame() ?? f;
        _cursor = (box, -1, -1);

        var changed = new List<int>();
        for (var s = 0; s < Slot.PerBox; s++)
        {
            var m = known[s];
            if (!occupied[s]) { if (m != null) changed.Add(s); continue; } // left the box: nothing to read
            if (m == null || m.Unread || m.IconPrint.Length == 0 ||
                !HomeVision.IconsMatch(Convert.FromBase64String(m.IconPrint), HomeVision.IconPrint(icons, s)))
                changed.Add(s);
        }
        var toRead = changed.Where(s => occupied[s]).ToList();
        if (toRead.Count > MaxSingleReads)
        {
            _log($"Box {box + 1}: {toRead.Count} slots changed since it was last read - reading the whole box.");
            return null;
        }

        var result = new List<(int, HomeMon?)>();
        for (var s = 0; s < Slot.PerBox; s++)
            if (!toRead.Contains(s)) result.Add((first + s, occupied[s] ? known[s] : null));
        foreach (var s in toRead)
        {
            _ct.ThrowIfCancellationRequested();
            if (ReadOneSummary(box, s, icons) is not { } mon) return null; // couldn't: read the whole box the careful way
            result.Add((first + s, mon));
            SlotsReread++;
        }
        var count = occupied.Count(x => x);
        _log(changed.Count == 0
            ? $"Box {box + 1}: unchanged since it was last read ({count} Pokémon) - taken from memory, no summaries opened."
            : $"Box {box + 1}: {changed.Count} slot(s) changed since it was last read - only those were read{(toRead.Count < changed.Count ? $" ({changed.Count - toRead.Count} now empty)" : "")}; the other {count - toRead.Count} come from memory.");
        BoxesRecalled++;
        return result.OrderBy(r => r.Item1).ToList();
    }

    /// <summary>Opens one Pokémon's summary (checked: it must show the Pokémon the box shows there), reads it, closes it.</summary>
    private HomeMon? ReadOneSummary(int box, int slotInBox, RgbImage icons)
    {
        if (!OpenSummaryAt(slotInBox)) return null;
        HomeMon? mon = null;
        for (var tries = 0; tries < 3 && mon == null; tries++)
            if (Frame() is { } shot) mon = HomeVision.ReadSummary(shot, _o.HomeLanguage, _o.OtNameLanguage);
        Press(Btn.B, 400);
        var back = Need(HomeVision.IsBoxView, "The box view (after the summary)");
        if (HomeVision.ReadBoxCounter(back) is { } after && after.Box != box) { _cursor = (after.Box, -1, -1); return null; }
        _cursor = HomeVision.FindCursor(back) is { } c ? (box, c.Row, c.Col) : (box, -1, -1);
        if (mon == null) return null;
        IdentifyForm(mon, icons, slotInBox);
        mon.IconPrint = Convert.ToBase64String(HomeVision.IconPrint(icons, slotInBox));
        mon.Excluded = _o.IsExcluded(mon);
        _log($"  {Slot.FromIndex(box * Slot.PerBox + slotInBox)}: {mon}" + (mon.Details.Length > 0 ? $"\n      {mon.Details}" : ""));
        return mon;
    }
}

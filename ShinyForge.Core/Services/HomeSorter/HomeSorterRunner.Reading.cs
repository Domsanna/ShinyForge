using System.Text.Json;
using ShinyForge.Core;
using Btn = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services.HomeSorter;

/// <summary>The HOME sorter: reading the Pokémon in a box.</summary>
public sealed partial class HomeSorterRunner
{
    /// <summary>
    /// Reads a box. Every Pokémon is read - two that look exactly alike are still two Pokémon. HOME leaves the cursor on the
    /// last Pokémon shown, so if it isn't on the box's last Pokémon afterwards a press got lost: the box is read again, slower.
    /// </summary>
    private IEnumerable<(int, HomeMon?)> ReadBox(int box)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var (result, ok) = ReadBoxOnce(box, slow: attempt > 0);
            if (ok) return result;
            _log(attempt < 2 ? $"  box {box + 1}: the cursor didn't end on the last Pokémon - a press was lost; reading the box again, slower."
                             : $"  box {box + 1}: still not sure every Pokémon was read once - its Pokémon stay where they are this time.");
            if (attempt == 2)
                return result.Select(r => (r.Item1, r.Item2 == null ? null : new HomeMon { Unread = true, Species = "(unsure)" })).ToList();
        }
        return Array.Empty<(int, HomeMon?)>();
    }

    private (List<(int, HomeMon?)> Result, bool Ok) ReadBoxOnce(int box, bool slow)
    {
        GoToBox(box);
        GoToSlot(0, 0);
        var f = Frame() ?? throw Fail("No picture from the capture card.");
        var occupied = HomeVision.OccupiedSlots(f);
        var result = new List<(int, HomeMon?)>();
        for (var i = 0; i < Slot.PerBox; i++) if (!occupied[i]) result.Add((box * Slot.PerBox + i, null));
        var mons = Enumerable.Range(0, Slot.PerBox).Where(i => occupied[i]).ToList();
        _log($"Box {box + 1}: {mons.Count} Pokémon, {Slot.PerBox - mons.Count} empty.");
        if (mons.Count == 0) return (result, true);

        // the box icons tell forms apart (HOME's summary doesn't): take them with the cursor on the box name, so no name
        // tag or arrow covers the grid
        Press(Btn.Up);
        var icons = Frame() ?? f;
        _cursor = (box, -1, -1);

        if (!OpenSummaryAt(mons[0])) throw Fail($"The summary of box {box + 1}'s first Pokémon didn't open.");
        byte[]? whole = null, neighbours = null;
        for (var k = 0; k < mons.Count; k++)
        {
            var moved = true;
            if (k > 0)
            {
                Press(Btn.R, slow ? 700 : 300);
                moved = WaitNext(whole, neighbours);
            }
            HomeMon? mon = null;
            for (var tries = 0; tries < 3 && mon == null; tries++)
            {
                var shot = Frame();
                if (shot == null) continue;
                mon = HomeVision.ReadSummary(shot, _o.HomeLanguage, _o.OtNameLanguage);
                if (Environment.GetEnvironmentVariable("SHINYFORGE_HOME_SHOTS") == "1" && _cam.LastJpeg() is { } jpg)
                    File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(OutputDir, "shots")).FullName, $"box{box + 1}-slot{mons[k] + 1}.jpg"), jpg);
                whole = HomeVision.Fingerprint(shot, SummaryWhole);
                neighbours = HomeVision.SummaryNeighbours(shot);
            }
            if (mon == null)
            {
                // don't stop a long run for one Pokémon: it stays where it is and is never moved
                var shot = Fail($"The summary of box {box + 1} slot {mons[k] + 1} couldn't be read").Message;
                _log($"  {Slot.FromIndex(box * Slot.PerBox + mons[k])}: couldn't be read - it stays where it is ({shot}).");
                Unreadable++;
                mon = new HomeMon { Unread = true, Species = "(unread)" };
            }
            else
            {
                IdentifyForm(mon, icons, mons[k]);
                mon.IconPrint = Convert.ToBase64String(HomeVision.IconPrint(icons, mons[k])); // the next run's fast re-scan
            }
            // two Pokémon that look alike are still two: only when every detail (stats, nature, ability, moves, ID) is the same
            // as the last one could it be the same summary again - the end-of-box check settles that
            var prevMon = result.LastOrDefault(r => r.Item2 != null).Item2;
            if (!moved && prevMon != null && !mon.Unread && prevMon.Identity == mon.Identity)
                _log("  (this summary shows exactly the same Pokémon as the last one, down to its stats and moves - a lost R or a perfect twin; the end-of-box check decides)");
            mon.Excluded = _o.IsExcluded(mon);
            _log($"  {Slot.FromIndex(box * Slot.PerBox + mons[k])}: {mon}{(mon.Excluded ? mon.Unread ? "  [unread: stays put]" : mon.FromGo && _o.ExcludeGo ? "  [excluded: Pokémon GO]" : "  [excluded by markings]" : "")}" +
                 (mon.Details.Length > 0 ? $"\n      {mon.Details}" : ""));
            result.Add((box * Slot.PerBox + mons[k], mon));
        }
        Press(Btn.B, 400);
        var back = Need(HomeVision.IsBoxView, "The box view (after the summaries)");
        // the summaries can run on into the next boxes (HOME's R doesn't stop at the box's end): the box must be the same
        if (HomeVision.ReadBoxCounter(back) is { } after && after.Box != box)
        {
            _log($"  the summaries ran on to box {after.Box + 1} - reading box {box + 1} again.");
            _cursor = (after.Box, -1, -1);
            return (result, false);
        }
        // HOME leaves the cursor on the last Pokémon shown: it must be the box's last Pokémon, else a press got lost
        var c = HomeVision.FindCursor(back);
        _cursor = c is { } cc ? (box, cc.Row, cc.Col) : (box, -1, -1);
        if (c == null) return (result, true); // can't tell - nothing pointed at a problem while reading
        var last = mons[^1];
        var ok = c.Value.Row * Slot.Cols + c.Value.Col == last;
        if (ok) _log($"  checked: the cursor ended on the box's last Pokémon (row {c.Value.Row + 1}, column {c.Value.Col + 1}) - all {mons.Count} read.");
        return (result, ok);
    }

    /// <summary>
    /// Which form the Pokémon is, from its icon in the box view, against Pokémon Automation's HOME sprites of its species.
    /// Only a clear win counts as sure; a look-alike that's too close stays "unsure" and won't fill a slot for a particular form.
    /// </summary>
    private static void IdentifyForm(HomeMon mon, RgbImage boxPicture, int slotInBox)
    {
        // the G-Max icon test can be fooled by pink colours: only species that can Gigantamax keep it
        var forms = HomeVision.References.FormsOf(HomeVision.References.SpeciesSlug(mon.Dex));
        if (mon.Gigantamax && forms.Count > 0 && !forms.Any(f => f.Contains("-gmax"))) mon.Gigantamax = false;
        if (HomeVision.References.Form(HomeVision.SlotIcon(boxPicture, slotInBox / Slot.Cols, slotInBox % Slot.Cols), mon.Dex, mon.Shiny, mon.Gender) is not { } f) return;
        mon.Form = f.Slug.EndsWith("-shiny") ? f.Slug[..^6] : f.Slug;
        mon.FormSure = f.Margin >= 6;
    }

    /// <summary>The stats, moves and OT part of the summary: differs between two Pokémon even of the same species.</summary>
    private static readonly HomeVision.Box SummaryWhole = new(0.02, 0.2, 0.96, 0.55);

    /// <summary>
    /// After R on a summary: waits until it shows the next Pokémon (its stats/moves/OT, or the previous/next icons at the top,
    /// changed) and has stopped sliding. False = nothing changed (an identical twin, or a lost press - the end-of-box check
    /// tells which).
    /// </summary>
    private bool WaitNext(byte[]? whole, byte[]? neighbours)
    {
        byte[]? a = null;
        var changed = whole == null;
        var until = DateTime.UtcNow.AddSeconds(6); // some summaries slide in slowly
        while (DateTime.UtcNow < until)
        {
            if (Frame() is not { } f) continue;
            var w = HomeVision.Fingerprint(f, SummaryWhole);
            if (!changed && (HomeVision.Difference(whole!, w) > 3 || neighbours != null && HomeVision.CounterChanged(neighbours, HomeVision.SummaryNeighbours(f))))
                changed = true;
            if (changed && a != null && HomeVision.Difference(a, w) < 1.5) return true;
            a = w;
            Thread.Sleep(60);
        }
        return changed;
    }

    /// <summary>
    /// A → (menu) → Down → A = "Check Summary" on the given slot. When the menu isn't ready the Down moves the cursor
    /// instead (Pokémon Automation's failure, and how a summary once opened on the wrong Pokémon), so before every try the
    /// cursor is put back on the slot, ShinyForge waits up to 3 s for the summary, and the summary must show the Pokémon
    /// the box view showed there. Anything else: back out with B (never moves or releases anything) and try again.
    /// </summary>
    private bool OpenSummaryAt(int slotInBox)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            GoToSlot(slotInBox / Slot.Cols, slotInBox % Slot.Cols);
            var expect = Frame() is { } fv ? HomeVision.BarSpecies(fv) : "";
            var wait = _o.GameDelayMs + 300 + 300 * attempt;
            Press(Btn.A, wait);
            Press(Btn.Down, wait);
            Press(Btn.A, 200);
            RgbImage? sum = null;
            var until = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < until && sum == null)
            {
                if (Frame() is { } f && HomeVision.IsSummary(f)) sum = f;
                else Thread.Sleep(120);
            }
            if (sum != null)
            {
                var seen = HomeVision.SummarySpecies(sum);
                if (expect.Length == 0 || seen.Length == 0 || SameName(seen, expect)) return true;
                _log($"  the summary shows {seen}, but the slot holds {expect} - backing out and trying again.");
            }
            else _log($"  the summary didn't open (try {attempt + 1}) - backing out.");
            for (var i = 0; i < 6; i++)
            {
                Press(Btn.B, 350);
                if (Frame() is { } f && HomeVision.IsBoxView(f) && !HomeVision.IsSummary(f)) break;
            }
            _cursor = (_cursor.Box, -1, -1); // a lost Down may have moved it: look again
        }
        return false;
    }
}

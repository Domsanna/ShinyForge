using System.Text.Json;
using ShinyForge.Core;
using Btn = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services.HomeSorter;

/// <summary>The HOME sorter: moving Pokémon between slots.</summary>
public sealed partial class HomeSorterRunner
{
    /// <summary>
    /// Y on a Pokémon, Y on the destination: HOME swaps them (or moves into an empty slot). The press always starts on the
    /// slot that holds a Pokémon. With "check every move" the info bar must then show the Pokémon that was supposed to land.
    /// </summary>
    private void DoSwap(SwapStep step, Dictionary<int, HomeMon?> slots)
    {
        var (from, to) = slots.GetValueOrDefault(step.From) != null ? (step.From, step.To) : (step.To, step.From);
        var moving = slots.GetValueOrDefault(from);
        if (moving == null) return; // both empty - nothing to do
        if (moving.Excluded && _o.Marked == MarkedBehaviour.StayPut) throw new InvalidOperationException("Refusing to move a marked Pokémon.");
        GoTo(from);
        if (_o.VerifyMoves) CheckBar(moving, Slot.FromIndex(from), "before the swap");
        Press(Btn.Y, _o.GameDelayMs + 240);
        GoTo(to);
        // the info bar only says WHICH Pokémon is under the cursor, not WHERE: a misread cursor while carrying once dropped
        // Pokémon in the wrong slots and the check still passed. The glove must be on the target slot before it's dropped.
        var target = Slot.FromIndex(to);
        var glove = GloveAt();
        if (glove is { } g && (g.Row != target.Row || g.Col != target.Col))
        {
            _log($"  the carried Pokémon is at row {g.Row + 1}, column {g.Col + 1}, not row {target.Row + 1}, column {target.Col + 1} - moving it again.");
            _cursor = (_cursor.Box, g.Row, g.Col);
            GoToSlot(target.Row, target.Col);
            glove = GloveAt();
            if (glove is { } g2 && (g2.Row != target.Row || g2.Col != target.Col))
                throw Fail($"The carried Pokémon couldn't be brought to {target} (it's at row {g2.Row + 1}, column {g2.Col + 1}).");
        }
        Press(Btn.Y, _o.GameDelayMs + 240);
        if (glove == null && Frame() is { } fd && HomeVision.FindCursor(fd) is { Mode: "normal" } at && (at.Row != target.Row || at.Col != target.Col))
            throw Fail($"{moving.Species} was put down at row {at.Row + 1}, column {at.Col + 1} instead of {target}. Stopped so nothing gets mixed up - " +
                       "read the boxes again (start over) before the next run.");
        (slots[from], slots[to]) = (slots.GetValueOrDefault(to), moving);
        if (_o.VerifyMoves) CheckBar(moving, Slot.FromIndex(to), "after the swap");
    }

    private void CheckBar(HomeMon expected, Slot where, string when)
    {
        if (expected.Species.Length == 0) return;
        string seen = "";
        for (var i = 0; i < 3; i++)
        {
            if (Frame(i * 150) is { } f) seen = HomeVision.BarSpecies(f);
            if (SameName(seen, expected.Species)) return;
        }
        throw Fail($"At {where} ({when}) HOME shows \"{seen}\", expected {expected.Species}. Stopped so nothing gets mixed up - " +
                   "the boxes as ShinyForge last knew them are saved; read the boxes again before the next run.");
    }

    /// <summary>Same species name, allowing two misread letters (the info bar is small).</summary>
    private static bool SameName(string a, string b)
    {
        a = new string(a.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        b = new string(b.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        if (a.Length == 0 || b.Length == 0) return false;
        if (a.Contains(b) || b.Contains(a)) return true;
        return TextDistance.Between(a, b) <= 2;
    }
}

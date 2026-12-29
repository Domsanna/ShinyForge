using ShinyForge.Services;

namespace ShinyForge.EncounterBot;

/// <summary>
/// Sees whether a Sword / Shield raid waits for a choice (Fight, Pokémon, Bag, Run), and says which move to pick. On a real Switch
/// (2026-12-29) pressing only A used the first move all the time, also while Polteageist's Cursed Body had disabled it.
/// </summary>
public static class RaidMenu
{
    // the four white bars bottom right (the selected one is black), as parts of the screen
    private static readonly double[] Bars = { .607, .717, .827, .938 }, Gaps = { .661, .772, .883 };

    /// <summary>The selected entry (0 = Fight), or null when the menu isn't on the picture.</summary>
    public static int? Selected(RgbImage img)
    {
        double Part(double y, Func<int, int, int, bool> test)
        {
            var hits = 0;
            for (var row = -2; row <= 2; row++)
                for (var i = 0; i < 30; i++)
                {
                    var at = ((int)(img.Height * (y + row * .004)) * img.Width + (int)(img.Width * (.825 + .085 * i / 29))) * 3;
                    if (test(img.Pixels[at], img.Pixels[at + 1], img.Pixels[at + 2])) hits++;
                }
            return hits / 150.0;
        }
        static bool White(int r, int g, int b) => r > 215 && g > 215 && b > 215;
        static bool Black(int r, int g, int b) => r < 60 && g < 60 && b < 60;
        if (Gaps.Any(y => Part(y, White) > .3)) return null;
        int? selected = null;
        for (var i = 0; i < Bars.Length; i++)
        {
            if (Part(Bars[i], White) > .4) continue;
            if (selected != null || Part(Bars[i], Black) < .5) return null;
            selected = i;
        }
        return selected;
    }

    /// <summary>
    /// How far to move the cursor on the list of moves for the n-th choice (below 0 = up). It isn't known for sure whether the game
    /// starts at the last move or at the first, or whether the list goes round: the first four choices are four different moves either
    /// way (with a list that goes round), and when one is refused (disabled, no PP), the next choices reach another one.
    /// </summary>
    public static int Steps(int choice) => choice % 8 < 4 ? choice % 4 : -(choice % 4);
}

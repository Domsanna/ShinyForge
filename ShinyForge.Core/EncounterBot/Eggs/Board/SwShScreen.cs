namespace ShinyForge.EncounterBot;

/// <summary>What Sword / Shield (or the Switch itself) shows.</summary>
public enum SwShPlace { Unknown, Overworld, XMenu, Party, Boxes, Bag, Save, HomeMenu, Settings, DatePage, DateDialog }

/// <summary>A list that popped up: its lines and which one is selected.</summary>
public sealed record SwShPopup(IReadOnlyList<string> Lines, int At);

/// <summary>The party list: the names from the top ("" = nobody) and the selected one.</summary>
public sealed record SwShParty(IReadOnlyList<string> Names, int At) { public int Count => Names.Count(n => n.Length > 0); }

/// <summary>Where the PC's arrow is.</summary>
public readonly record struct SwShCursor(SwShSpot Spot, int Index);
public enum SwShSpot { None, Slot, Party, BoxName, PartyTitle, Below }

/// <summary>The PC's boxes. Icons: 30 slots, null = empty; only right while the arrow isn't on one and nothing is carried.</summary>
public sealed record SwShBoxes(string Name, SwShCursor Cursor, bool Moves, bool Carrying, IReadOnlyList<SwShIcon?> Icons);

/// <summary>The Bag: the pouch, the selected item, and the seven lines on the screen with the place of the selected one.</summary>
public sealed record SwShBag(string Pouch, string Item, IReadOnlyList<string> Lines, int At);

/// <summary>The page Date and Time: whether the clock is set over the internet, the selected line and the line with the time.</summary>
public sealed record SwitchDatePage(bool? Synchronized, string Selected);

/// <summary>What the bot sees of the Switch. Every call looks anew, after the last button did its work.</summary>
public interface ISwShEyes
{
    SwShPlace Where();
    /// <summary>The X menu's ten names, two rows of five, and which one is selected.</summary>
    SwShPopup Menu();
    SwShParty Party();
    /// <summary>The small menu of a Pokémon or an item, or null when none is open.</summary>
    SwShPopup? Popup(SwShPlace on);
    /// <summary>The message at the bottom right, "" = none.</summary>
    string Message();
    /// <summary>The boxes; without <paramref name="all"/> only what's quick to read (the arrow).</summary>
    SwShBoxes Boxes(bool all);
    /// <summary>The party's names at the left of the boxes, "" = nobody.</summary>
    IReadOnlyList<string> BoxParty();
    /// <summary>The name over the arrow ("Milcery"), "" = an empty slot.</summary>
    string BoxedName(int slot);
    /// <summary>Whether the panel at the right shows a shiny, null = the panel is closed.</summary>
    bool? PanelShiny();
    SwShBag Bag();
    /// <summary>The time of day on the Save screen, null = not read.</summary>
    TimeSpan? SaveTime();
    /// <summary>The selected round icon's name on the HOME Menu, "" = a game is selected.</summary>
    string HomeIcon();
    /// <summary>System Settings: the framed line at the left, or at the right once the right side is entered.</summary>
    (string Left, string Right) Settings();
    SwitchDatePage DatePage();
    /// <summary>The date and time in the dialog that changes them, null = couldn't be read.</summary>
    DateTime? DateDialog(out SwitchDateOrder order);
}

/// <summary>The order of the fields in the date dialog: it depends on the console's region.</summary>
public enum SwitchDateOrder { MonthDayYear, DayMonthYear, YearMonthDay }

/// <summary>The buttons and the left stick.</summary>
public interface ISwShPad
{
    /// <summary>Presses a button and waits.</summary>
    void Press(SwitchButton button, int waitMs, int holdMs = 100);
    /// <summary>The left stick round and round.</summary>
    void Spin(bool clockwise, int ms);
}

/// <summary>
/// A box icon in small: 17 x 17 cells of colour where the Pokémon is. Icons are drawn pixel by pixel and don't move, so the same
/// Pokémon always looks the same. A shiny one's icon is the plain one's.
/// </summary>
public sealed class SwShIcon
{
    public const int Size = 17;
    /// <summary>R, G, B per cell, or -1 three times where the slot shows through.</summary>
    public short[] Cells { get; set; } = Array.Empty<short>();

    /// <summary>0 = the same; two different Pokémon are far over <see cref="Same"/>.</summary>
    public double Difference(SwShIcon other)
    {
        double sum = 0; var n = 0;
        for (var i = 0; i < Cells.Length && i < other.Cells.Length; i += 3)
        {
            var (a, b) = (Cells[i] >= 0, other.Cells[i] >= 0);
            if (!a && !b) continue;
            n++;
            sum += a != b ? 90 : (Math.Abs(Cells[i] - other.Cells[i]) + Math.Abs(Cells[i + 1] - other.Cells[i + 1]) + Math.Abs(Cells[i + 2] - other.Cells[i + 2])) / 3.0;
        }
        return n == 0 ? 0 : sum / n;
    }

    public const double Same = 10;
    public bool Is(SwShIcon other) => Difference(other) < Same;
}

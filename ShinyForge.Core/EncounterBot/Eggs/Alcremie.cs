using PKHeX.Core;

namespace ShinyForge.EncounterBot;

/// <summary>One of Alcremie's nine creams: what its number is, and how the player has to spin for it.</summary>
public sealed record AlcremieCream(string Name, bool Clockwise, int SpinMs, int Hour, int Minute, string When)
{
    /// <summary>Whether it's this cream's time of day now, well clear of the limits (day from 6 AM, dusk 7 to 8 PM, then night).</summary>
    public bool IsTime(DateTime now) => now.TimeOfDay.TotalHours is var h && Hour switch { 12 => h is >= 6.5 and < 18.5, 0 => h is >= 20.5 or < 5.5, _ => h is >= 19.1 and < 19.8 };
}

/// <summary>
/// Alcremie's 63 forms in the order of Serebii's "Alternate Forms": cream by cream, seven sweets each. The game numbers the creams
/// (form) and the sweets (form argument) the same way.
/// </summary>
public static class AlcremieForms
{
    // "quick" is under 5 seconds, "long" over 5, Rainbow Swirl over 10 between 7 and 8 PM: the times stay well clear of the limits
    private const int Quick = 3000, Long = 7500, Longest = 12500;

    public static readonly AlcremieCream[] Creams =
    {
        new("Vanilla Cream", true, Quick, 12, 0, "day"), new("Ruby Cream", false, Quick, 12, 0, "day"),
        new("Matcha Cream", true, Quick, 0, 0, "night"), new("Mint Cream", false, Long, 0, 0, "night"),
        new("Lemon Cream", true, Long, 0, 0, "night"), new("Salted Cream", false, Quick, 0, 0, "night"),
        new("Ruby Swirl", false, Long, 12, 0, "day"), new("Caramel Swirl", true, Long, 12, 0, "day"),
        new("Rainbow Swirl", false, Longest, 19, 30, "7:30 PM"),
    };

    public static readonly string[] Sweets = { "Strawberry Sweet", "Berry Sweet", "Love Sweet", "Star Sweet", "Clover Sweet", "Flower Sweet", "Ribbon Sweet" };

    /// <summary>The sweets' item numbers, by name, so that they can't be mixed up.</summary>
    private static readonly int[] Items = Sweets.Select(s => Array.IndexOf(GameInfo.GetStrings("en").itemlist, s)).ToArray();

    public static int Count => Creams.Length * Sweets.Length;
    public static AlcremieCream Cream(int form) => Creams[form / Sweets.Length];
    public static int Item(int form) => Items[form % Sweets.Length] is > 0 and var i ? i : throw new InvalidOperationException("Unknown sweet: " + Sweets[form % Sweets.Length]);
    public static bool IsSweet(int item) => item > 0 && Items.Contains(item);
    public static string Name(int form) => $"{Cream(form).Name}, {Sweets[form % Sweets.Length]}";

    /// <summary>Which of the 63 an Alcremie is, or -1.</summary>
    public static int Of(PKM? pk) =>
        pk is { Species: (ushort)Species.Alcremie } and IFormArgument a && pk.Form < Creams.Length && a.FormArgument < Sweets.Length ? pk.Form * Sweets.Length + (int)a.FormArgument : -1;
}

/// <summary>What evolving Milcery needs from a game besides the eggs (Sword / Shield only).</summary>
public interface IAlcremieGame
{
    /// <summary>The Alcremie forms bot's settings; null = this is the egg bot.</summary>
    AlcremieSettings? Forms { get; }
    /// <summary>Gives a Pokémon in a box an item, straight in the game's memory; the boxes must be closed. Throws when the slot holds something else.</summary>
    Task GiveInBox(int box, int slot, PKM expected, int item, CancellationToken token);
    /// <summary>The Bag's pouches in the order of its tabs, each with its items and how many, as the game lists them. Pouches whose items can't be held are empty.</summary>
    List<(int Item, int Count)>[] ReadBag();
    /// <summary>Sets the console's clock to this local time. False when it doesn't take it.</summary>
    Task<bool> SetClock(DateTime local, CancellationToken token);
}

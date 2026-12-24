using System.ComponentModel;

namespace ShinyForge.EncounterBot;

/// <summary>The egg box program's choices.</summary>
public sealed class EggBoxSettings : IBotStateSettings
{
    bool IBotStateSettings.ScreenOff => false;
    private const string Collecting = nameof(Collecting);
    public override string ToString() => "Egg box settings";

    [Category(Collecting), Description("Stop after this many eggs. 0 = go on until every box is full. Try 5 or 10 first.")]
    public int MaxEggs { get; set; }

    [Category(Collecting), Description("How often A is pressed while collecting, in presses per second (1 to 8). Lower it if presses get lost.")]
    public int PressesPerSecond { get; set; } = 8;

    [Category(Collecting), Description("Save in the game once the eggs are collected.")]
    public bool SaveTheGame { get; set; } = true;
}

/// <summary>Which Milcery the Alcremie forms bot may evolve.</summary>
public enum MilceryChoice { Any, Shiny_only, Plain_only }

/// <summary>Where the sweets come from.</summary>
public enum SweetSource { From_the_Bag, In_the_game_memory }

/// <summary>How the right time of day for a cream comes about.</summary>
public enum TimeChange { Over_WiFi, Wait_for_real_time }

/// <summary>The Alcremie forms bot's choices.</summary>
public sealed class AlcremieSettings : IBotStateSettings
{
    bool IBotStateSettings.ScreenOff => false;
    private const string Forms = nameof(Forms), Time = nameof(Time);
    public override string ToString() => "Alcremie settings";

    [Category(Forms), Description("Which Milcery in your boxes are evolved. Any = plain or shiny, the shiny ones first. Shiny only = plain ones are left alone. Plain only = shiny ones are left alone.")]
    public MilceryChoice Milcery { get; set; } = MilceryChoice.Any;

    [Category(Forms), Description("How many of the 63 forms to make, from the first in Serebii's order. Needs that many Milcery. Try 1 the first time: forms that are finished " +
                                  "already are recognized the next time.")]
    public int HowManyForms { get; set; } = 63;

    [Category(Forms), Description("From the Bag = the bot opens your Bag, finds the right sweet and gives it to the Milcery. You need 9 of each of the seven sweets for all 63 forms. " +
                                  "In the game memory = the sweets are put on without the Bag, so you don't need any.")]
    public SweetSource Sweets { get; set; } = SweetSource.From_the_Bag;

    [Category(Time), Description("Over WiFi = sets the Switch's clock to day, night or 7:30 PM right before each spin, and back at the end (modded Switch, with Synchronize Clock " +
                                 "via Internet on). Wait for real time = leaves the clock alone and makes each form when its time comes, which takes about a day.")]
    public TimeChange TimeOfDay { get; set; } = TimeChange.Over_WiFi;
}

/// <summary>The Alcremie forms bot for a Switch that isn't hacked: a controller board and a capture card.</summary>
public sealed class AlcremieBoardSettings
{
    private const string Bot = "Alcremie forms (ESP32 board)", Hardware = "Board and capture card";
    public override string ToString() => "Alcremie forms (ESP32 board) settings";

    [Category(Bot), Description("How many forms to make, from the first in the list (1 to 63). Each needs one Milcery and one sweet. Try 1 first.")]
    public int HowManyForms { get; set; } = 63;

    [Category(Bot), Description("The form to start with. 0 = go on where the last run stopped.")]
    public int StartWithForm { get; set; }

    [Category(Bot), Description("Which Milcery are evolved.")]
    public MilceryChoice Milcery { get; set; }

    [Category(Hardware), Description("The board's port, such as COM7. Empty = find it.")]
    public string ComPort { get; set; } = "";

    [Category(Hardware), Description("The capture card that shows this Switch. Empty = the Switch 1 card from ShinyForge's settings.")]
    public string CaptureCard { get; set; } = "";

    [Category(Hardware), Description("Extra time in milliseconds after each button. Raise it if presses get lost or the picture is late.")]
    public int ExtraWait { get; set; }
}

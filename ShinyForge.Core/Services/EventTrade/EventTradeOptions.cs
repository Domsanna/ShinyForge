namespace ShinyForge.Services.EventTrade;

/// <summary>The event trade bot's choices, saved in settings.json.</summary>
public sealed class EventTradeOptions
{
    /// <summary>PKHeX GameVersion name of the game to trade in ("VL", "SW", ...).</summary>
    public string Game { get; set; } = "";
    /// <summary>The regions whose events (plus the worldwide ones) are given out; empty = every region.</summary>
    public List<EventRegion> Regions { get; set; } = new();
    public bool ShinyOnly { get; set; }
    /// <summary>The events to give out (EventEntry.Key); empty = every event the filters allow.</summary>
    public List<string> Events { get; set; } = new();
    /// <summary>The Link Trade code (8 digits) people enter; blank = a new random code for every trade.</summary>
    public string LinkCode { get; set; } = "";
    /// <summary>How long to wait for someone to join (seconds).</summary>
    public int WaitSeconds { get; set; } = 60;
    /// <summary>0 = run until stopped.</summary>
    public int MaxTrades { get; set; }
    /// <summary>Give the events out in a random order instead of one after the other.</summary>
    public bool RandomOrder { get; set; }
    /// <summary>Keep the Pokémon people send in return (as files in the Received folder).</summary>
    public bool KeepReceived { get; set; } = true;
    /// <summary>Open the Received Pokémon window with each Pokémon's details (where it goes in HOME) as it arrives.</summary>
    public bool ShowReceivedDetails { get; set; } = true;
    /// <summary>Trainer for cards without a fixed OT when the game's own trainer can't be read.</summary>
    public string FallbackOT { get; set; } = "ShinyForge";
    /// <summary>
    /// Trade online through this Switch's sys-botbase instead of local wireless. Off (default) = local wireless through the
    /// ESP32 board with pokeldn: nothing goes online and no console runs a bot.
    /// </summary>
    public bool Online { get; set; }
    /// <summary>Let's Go's link code for local trades: three Pokémon pictures (pokeldn names, comma-separated).</summary>
    public string LgpeCode { get; set; } = "pikachu,pikachu,pikachu";
    /// <summary>Give away random Pokémon from a RoCs-PC collection (the game's folders) instead of event Pokémon.</summary>
    public bool Giveaway { get; set; }
    /// <summary>The RoCs-PC folder; blank = look for one.</summary>
    public string GiveawayFolder { get; set; } = "";
    /// <summary>
    /// Touch trade: after each trade, trade again and offer the player's Pokémon back (a trade evolution comes back evolved). The
    /// player chooses: trade again (offering the bot's Pokémon back) to get theirs back, or leave and keep what the bot gave.
    /// </summary>
    public bool TouchTrade { get; set; }
    /// <summary>
    /// Pokédex trade: one of every species the game has (from the RoCs-PC folder) to one player, each traded back for the next;
    /// the player's own Pokémon (their first trade's) goes back only after the last species. Overrides touch trades and the limit.
    /// </summary>
    public bool DexTrade { get; set; }
    /// <summary>Pokédex trade: one of every form and gender the RoCs-PC folder has, instead of one per species.</summary>
    public bool DexForms { get; set; }
    /// <summary>
    /// Chosen Pokémon: give only the Pokémon the user picked from the game's list (<see cref="Picked"/>), in National Dex order,
    /// instead of events, random giveaways or the whole Pokédex.
    /// </summary>
    public bool Pick { get; set; }
    /// <summary>The chosen Pokémon per game (GameVersion name -> GiveawayCatalog keys: species-form-gender-shiny).</summary>
    public Dictionary<string, List<string>> Picked { get; set; } = new();

    /// <summary>The chosen Pokémon of one game (a live list: changing it changes the options).</summary>
    public List<string> PickedFor(PKHeX.Core.GameVersion v)
    {
        if (!Picked.TryGetValue(v.ToString(), out var list)) Picked[v.ToString()] = list = new();
        return list;
    }

    /// <summary>
    /// Chosen Pokémon, Pokédex style: each one is traded back for the next and the player's own Pokémon comes back at the end.
    /// Off = the player keeps each one (one trade per chosen Pokémon, like giveaways).
    /// </summary>
    public bool PickTradeBack { get; set; }

    /// <summary>The Pokédex-style run: the whole Pokédex, or the chosen Pokémon traded back one for the next.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool DexStyle => DexTrade || (Pick && PickTradeBack);
    /// <summary>The user read the local wireless notes.</summary>
    public bool LocalNoteAccepted { get; set; }
    /// <summary>The user read the online / ban warning.</summary>
    public bool WarningAccepted { get; set; }
}

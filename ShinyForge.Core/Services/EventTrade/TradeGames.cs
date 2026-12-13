using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// Which games the event trade bot can trade in, and how. Two ways:
/// - Local wireless (offline) through the ESP32 board with pokeldn (Decryptu, AGPL-3.0): the board plays the trade partner, so
///   no console runs a bot and nothing goes online - ShinyForge hands pokeldn's trade host the legal event files.
/// - Online through a Switch with sys-botbase: needs the game's RAM layout for the exact game update - these come from
///   SysBot.NET (kwsch, AGPL-3.0; offsets are facts, the routines are re-implemented here) and only fit that update.
/// </summary>
public static class TradeGames
{
    /// <param name="Board">local wireless through the ESP32 board (pokeldn's trade host)</param>
    /// <param name="Online">online through this Switch's sys-botbase, on game update <paramref name="GameVersion"/></param>
    /// <param name="Link">the Pokémon inspector reads the other 3DS's offer through ShinyForge Link on the bot 3DS (in person)</param>
    public sealed record Support(bool Board, bool Online, string Note, string? GameVersion = null, bool Link = false)
    {
        public bool CanTrade => Board || Online;
        public bool CanInspect => CanTrade || Link;
    }

    public static Support For(GameVersion v) => v switch
    {
        GameVersion.SW or GameVersion.SH => new(true, true, "Local wireless: Y-Comm, Link Trade, local communication. Online: Y-Comm Link Trade on game update 1.3.2.", "1.3.2"),
        GameVersion.BD or GameVersion.SP => new(true, true, "Local wireless: Union Room (Pokémon Center 2F). Online: Global Room on game update 1.3.0.", "1.3.0"),
        GameVersion.PLA => new(true, true, "Local wireless: the trade NPC in Jubilife Village, local trade. Online: Simona on game update 1.1.1.", "1.1.1"),
        GameVersion.SL or GameVersion.VL => new(true, true, "Local wireless: Poké Portal, Link Trade, offline. Online: Poké Portal on game update 4.0.0.", "4.0.0"),
        GameVersion.ZA => new(true, true, "Local wireless: X, Link Play, Link Trade, Nearby Players. Online: Link Play on game update 2.0.2.", "2.0.2"),
        GameVersion.GP or GameVersion.GE => new(true, false, "Local wireless only: X, Communicate, Local Communication, Trade (link code Pikachu, Pikachu, Pikachu)."),
        GameVersion.X or GameVersion.Y or GameVersion.OR or GameVersion.AS or GameVersion.SN or GameVersion.MN or GameVersion.US or GameVersion.UM =>
            new(false, false, "Pokémon inspector: reads the Pokémon in your boxes and party from the game running on your 3DS through ShinyForge Link (one 3DS, no trade). " +
                              "The trade bot can't trade 3DS games (Nintendo Network closed in April 2024, and the board speaks Switch local wireless only) - the events can still be saved as files.", Link: true),
        GameVersion.D or GameVersion.P or GameVersion.Pt or GameVersion.HG or GameVersion.SS or GameVersion.B or GameVersion.W or GameVersion.B2 or GameVersion.W2 =>
            new(false, false, "DS games can't be traded by the bot (Nintendo Wi-Fi Connection closed in 2014) - the events can still be saved as files."),
        _ => new(false, false, "This game has no event distributions ShinyForge can trade."),
    };

    /// <summary>The title IDs of a game version on the Switch (every region uses the same ID for these games).</summary>
    public static string[] TitleIds(GameVersion v) => v switch
    {
        GameVersion.SW => new[] { "0100ABF008968000" },
        GameVersion.SH => new[] { "01008DB008C2C000" },
        GameVersion.BD => new[] { "0100000011D90000" },
        GameVersion.SP => new[] { "010018E011D92000" },
        GameVersion.PLA => new[] { "01001F5010DFA000" },
        GameVersion.SL => new[] { "0100A3D008C5C000" },
        GameVersion.VL => new[] { "01008F6008C5E000" },
        GameVersion.ZA => new[] { "0100F43008C44000" },
        _ => Array.Empty<string>(),
    };

    /// <summary>Games that have events in PKHeX's database (for the bot window's game list), newest first.</summary>
    public static readonly GameVersion[] EventGames =
    {
        GameVersion.ZA, GameVersion.SL, GameVersion.VL, GameVersion.PLA, GameVersion.BD, GameVersion.SP, GameVersion.SW, GameVersion.SH,
        GameVersion.GP, GameVersion.GE, GameVersion.US, GameVersion.UM, GameVersion.SN, GameVersion.MN, GameVersion.OR, GameVersion.AS,
        GameVersion.X, GameVersion.Y, GameVersion.B2, GameVersion.W2, GameVersion.B, GameVersion.W, GameVersion.HG, GameVersion.SS,
        GameVersion.Pt, GameVersion.D, GameVersion.P,
    };

    public static string Name(GameVersion v) => v switch
    {
        GameVersion.SW => "Sword", GameVersion.SH => "Shield", GameVersion.BD => "Brilliant Diamond", GameVersion.SP => "Shining Pearl",
        GameVersion.PLA => "Legends: Arceus", GameVersion.SL => "Scarlet", GameVersion.VL => "Violet", GameVersion.ZA => "Legends: Z-A",
        GameVersion.GP => "Let's Go, Pikachu!", GameVersion.GE => "Let's Go, Eevee!", GameVersion.US => "Ultra Sun", GameVersion.UM => "Ultra Moon",
        GameVersion.SN => "Sun", GameVersion.MN => "Moon", GameVersion.OR => "Omega Ruby", GameVersion.AS => "Alpha Sapphire",
        GameVersion.X => "X", GameVersion.Y => "Y", GameVersion.B2 => "Black 2", GameVersion.W2 => "White 2", GameVersion.B => "Black",
        GameVersion.W => "White", GameVersion.HG => "HeartGold", GameVersion.SS => "SoulSilver", GameVersion.Pt => "Platinum",
        GameVersion.D => "Diamond", GameVersion.P => "Pearl", _ => v.ToString(),
    };

    /// <summary>The ShinyForge game page for a version (GameCatalog id), if there is one.</summary>
    public static GameVersion? FromGameId(string gameId) =>
        Core.GameCatalog.All.FirstOrDefault(g => g.Id == gameId)?.Versions.FirstOrDefault(v => EventGames.Contains(v)) is { } v && v != 0 ? v : null;
}

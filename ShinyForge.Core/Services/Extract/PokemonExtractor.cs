using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.Emulator;
using ShinyForge.Services.EventTrade;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.Services.Extract;

/// <summary>Every Pokémon read from the open game, and what the user should know about the read.</summary>
public sealed record ExtractResult(List<BoxSlot> Pokemon, List<string> Notes);

/// <summary>Where the open game is read from.</summary>
public enum ExtractWay
{
    /// <summary>A Switch with custom firmware running sys-botbase.</summary>
    Switch,
    /// <summary>A 3DS game on a 3DS with custom firmware (ShinyForge Link).</summary>
    ThreeDS,
    /// <summary>A Game Boy game on the 3DS Virtual Console (ShinyForge Link or Rosalina's debugger).</summary>
    VirtualConsole,
    /// <summary>ShinyForge's emulator (the Play tab) on this computer.</summary>
    Emulator,
}

/// <summary>
/// Reads the whole party and every box of the game that's open now, so all of it can be saved in the game's Inspected Pokémon
/// folder at once (<see cref="PokemonInspector.SaveNew"/>). Needs a console with custom firmware - other consoles only show a
/// Pokémon by trade, which is what the Pokémon inspector does. Never writes to the game.
/// </summary>
public static class PokemonExtractor
{
    internal const string PartyNotFound = "⚠ Your party wasn't found in the game's memory, so only the boxes were read. Put your party Pokémon in a box and read again to save them too.";

    /// <summary>The ways a game can be read, the usual one first.</summary>
    public static IReadOnlyList<ExtractWay> Ways(Game game)
    {
        if (game.AutomationOnly) return Array.Empty<ExtractWay>();
        var ways = new List<ExtractWay>();
        if (game.IsSwitch) ways.Add(ExtractWay.Switch);
        else if (game.Platform == Platform.N3DS) ways.Add(ExtractWay.ThreeDS);
        else
        {
            if (Games3DS.All.Any(g => g.Gb != null && g.ShinyForgeId == game.Id)) ways.Add(ExtractWay.VirtualConsole);
            if (RetroArchService.Supports(game)) ways.Add(ExtractWay.Emulator);
        }
        return ways;
    }

    public static string Name(ExtractWay way) => way switch
    {
        ExtractWay.Switch => "Switch with custom firmware",
        ExtractWay.ThreeDS => "3DS with custom firmware",
        ExtractWay.VirtualConsole => "3DS Virtual Console (custom firmware)",
        _ => "ShinyForge's emulator (Play tab)",
    };

    /// <summary>What must be open and connected before reading.</summary>
    public static string Steps(Game game, ExtractWay way) => way switch
    {
        ExtractWay.Switch =>
            $"1. The Switch must be hacked: Atmosphère with sys-botbase running, on the same network as this computer (or by USB).\n" +
            $"2. Open Pokémon {game.Title}" + (SwitchBoxes.NeededUpdate(game) is { } v ? $" (update {v})" : "") + " and load your save, past the title screen.\n" +
            "3. Stop any hunt or bot that's using the Switch.",
        ExtractWay.ThreeDS =>
            "1. The 3DS must be hacked: Luma3DS with ShinyForge Link running, on the same network as this computer.\n" +
            $"2. Open Pokémon {game.Title} and load your save, past the title screen.",
        ExtractWay.VirtualConsole =>
            "1. The 3DS must be hacked: Luma3DS with ShinyForge Link (or Rosalina's debugger) running, on the same network as this computer.\n" +
            $"2. Open the English Virtual Console version of Pokémon {game.Title}, choose CONTINUE, and save once in the game.\n" +
            "3. The first read searches the 3DS's memory, which can take several minutes. Leave the game open.",
        _ =>
            $"1. Start Pokémon {game.Title} from its Play tab (no hacked console needed).\n" +
            "2. Save in the game, then wait 10 seconds: the emulator writes the save to disk that often. Pokémon caught since the last save aren't in it.",
    };

    /// <summary>Where extracting doesn't work for this game, in one line (the window's warning).</summary>
    public static string WontWork(Game game) => Ways(game).Any(w => w != ExtractWay.Emulator)
        ? CanTradeInspect(game)
            ? "Won't work on a console that isn't hacked: use Trade inspection"
            : "Won't work on a console that isn't hacked"
        : "Won't work on a console, hacked or not: use the Play tab";

    /// <summary>What someone without a hacked console can do for this game.</summary>
    public static string NotHacked(Game game)
    {
        if (CanTradeInspect(game))
            return $"Console not hacked? Extract Pokémon won't work for Pokémon {game.Title} then. Use Trade inspection instead: it shows and saves the Pokémon you pick, one at a time, over local wireless (needs the ESP32 board).";
        return game.Platform switch
        {
            Platform.Switch => $"Console not hacked? Pokémon {game.Title} can't be read then: trade inspection doesn't support it either.",
            Platform.N3DS => $"3DS not hacked? Extract Pokémon won't work for Pokémon {game.Title} then. Trade inspection can read the Pokémon you offer in a Link Trade, but the other 3DS in the trade must be a hacked one.",
            _ when Ways(game).Contains(ExtractWay.VirtualConsole) => "3DS not hacked? Play the game in ShinyForge's emulator (Play tab) instead. Trade inspection doesn't support Game Boy games.",
            _ => $"Pokémon {game.Title} can't be read from a console, even a hacked one, and trade inspection doesn't support it. It's read from ShinyForge's emulator (Play tab) instead.",
        };
    }

    /// <summary>The Pokémon inspector can look at this game's Pokémon by trade on a console that isn't hacked.</summary>
    public static bool CanTradeInspect(Game game) => TradeGames.FromGameId(game.Id) is { } v && TradeGames.For(v).Board;

    /// <summary>Whether the trade inspection window has something for this game (a 3DS game needs a second, hacked 3DS).</summary>
    public static bool HasTradeInspection(Game game) => TradeGames.FromGameId(game.Id) is { } v && TradeGames.For(v).CanInspect;

    /// <summary>
    /// Every Pokémon in the open game's party and boxes. Throws with a message for the user when the console doesn't answer,
    /// another game is open, or no save is loaded; nothing is saved here.
    /// </summary>
    public static Task<ExtractResult> ReadAsync(Game game, ExtractWay way, string host, int port, Action<string>? say, CancellationToken ct) => Task.Run(() =>
    {
        var r = way switch
        {
            ExtractWay.Switch => SwitchBoxes.Read(game, host, port, say, ct),
            ExtractWay.ThreeDS => ThreeDS(game, host, say),
            ExtractWay.VirtualConsole => VirtualConsoleBoxes.Read(game, host, say, ct),
            _ => FromEmulator(game),
        };
        if (r.Pokemon.Count == 0)
            throw new InvalidOperationException($"No Pokémon were found in Pokémon {game.Title}. Is your save loaded (past the title screen)?");
        AppPaths.Log($"Extract: {game.Title} ({way}): {r.Pokemon.Count(p => p.InParty)} in the party, {r.Pokemon.Count(p => !p.InParty)} in the boxes." +
                     string.Concat(r.Notes.Select(n => " " + n)));
        return r;
    }, ct);

    private static ExtractResult ThreeDS(Game game, string host, Action<string>? say)
    {
        using var mem = PokemonInspector.Connect3DS(game.Versions[0], host, out var g);
        say?.Invoke("Reading your party and boxes...");
        var list = Boxes3DS.Read(mem, g, Boxes3DS.Find(mem, g, say));
        return new(list, list.Any(p => p.InParty) ? new() : new() { PartyNotFound });
    }

    private static ExtractResult FromEmulator(Game game)
    {
        if (RetroArchService.Playing is not { } now)
            throw new InvalidOperationException($"Pokémon {game.Title} isn't open in ShinyForge's emulator. Start it from the Play tab first." +
                                                (RetroArchService.IsPlaying() ? " (An emulator from before ShinyForge was restarted is still open: close it, then press Play again.)" : ""));
        if (now.GameId != game.Id)
            throw new InvalidOperationException($"Pokémon {GameCatalog.Get(now.GameId).Title} is open in the emulator, not Pokémon {game.Title}.");
        return FromSave(game, now.Srm);
    }

    /// <summary>The party and boxes of the emulator's save (read again if the emulator is writing it right now).</summary>
    internal static ExtractResult FromSave(Game game, string file)
    {
        SaveCheck check = new(file, false, "");
        for (var i = 0; i < 4; i++)
        {
            try { check = RetroArchService.CheckSave(game, file); }
            catch (IOException e) { check = new(file, false, e.Message); }
            if (check.Save != null) break;
            Thread.Sleep(400);
        }
        if (check.Save is not { } sav) throw new InvalidOperationException(check.Ok ? "The game hasn't been saved yet. Save in the game, wait 10 seconds and try again." : check.Message);
        var list = SaveService.Party(sav).Select((p, i) => new BoxSlot(-1, i, p)).ToList();
        list.AddRange(SaveService.Boxes(sav).Select(b => new BoxSlot(b.Item1, b.Item2, b.Item3)));
        return new(list, new() { "Read from the game's last save. Pokémon caught since then aren't included." });
    }
}

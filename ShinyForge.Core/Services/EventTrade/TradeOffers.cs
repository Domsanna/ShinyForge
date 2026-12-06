using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>What the bot offers in one trade.</summary>
/// <param name="Name">species (★ when shiny), for the status line</param>
/// <param name="Label">the full description, for the log and the trade log</param>
/// <param name="FileName">a name for the offer file the board's trade host reads</param>
public sealed record TradeOffer(string Name, string Label, string FileName, PKM Pk);

/// <summary>
/// The Pokémon the bot gives out, one per trade: PKHeX's event cards (in order or shuffled, each generated once and only when
/// legal) or giveaways picked at random from a RoCs-PC collection. An offer that wasn't traded goes back to the front.
/// </summary>
internal sealed class OfferQueue
{
    private readonly Func<TradeOffer?> _make;
    private readonly Stack<TradeOffer> _back = new();

    private OfferQueue(Func<TradeOffer?> make) => _make = make;

    public TradeOffer Next() => _back.Count > 0 ? _back.Pop() : _make() ?? throw new InvalidOperationException("Nothing left to give out.");

    /// <summary>Puts an offer that wasn't traded back in front (several: last first).</summary>
    public void PutBack(TradeOffer o) => _back.Push(o);

    /// <summary>The queue the options ask for, its Pokémon made for <paramref name="trainer"/> where they have no OT of their own.</summary>
    public static OfferQueue Create(EventTradeOptions o, GameVersion v, ITrainerInfo trainer, Action<string> say) =>
        o.Pick ? Chosen(o, v, say) : o.Giveaway ? Giveaways(o, v, say) : Events(o, v, trainer, say);

    private static OfferQueue Events(EventTradeOptions o, GameVersion v, ITrainerInfo trainer, Action<string> say)
    {
        var events = EventTradeRunner.Selected(o, v);
        if (events.Count == 0) throw new InvalidOperationException("No events match your choices - pick other regions or events.");
        var order = o.RandomOrder ? events.OrderBy(_ => Random.Shared.Next()).ToList() : events.ToList();
        var filter = EventTradeRunner.Filter(o);
        var made = new Dictionary<string, PKM>();
        var next = 0;
        return new OfferQueue(() =>
        {
            while (order.Count > 0)
            {
                var e = order[next % order.Count];
                if (!made.TryGetValue(e.Key, out var pk))
                {
                    pk = EventCatalog.Generate(e, v, trainer, EventCatalog.LanguageFor(e, filter), out var problem)!;
                    if (pk == null)
                    {
                        say($"Skipped {e}: PKHeX says it isn't legal ({problem}).");
                        order.Remove(e);
                        continue;
                    }
                    made[e.Key] = pk;
                }
                next++;
                var star = e.Shiny ? " ★" : "";
                return new TradeOffer($"{e.SpeciesName}{star}", $"{e}", $"{e.CardID:0000} {e.SpeciesName}{(e.Shiny ? " shiny" : "")}", pk.Clone());
            }
            throw new InvalidOperationException("None of the chosen events could be made legal.");
        });
    }

    private static OfferQueue Giveaways(EventTradeOptions o, GameVersion v, Action<string> say)
    {
        var gameId = EventTrade.Giveaways.GameIdOf(v) ?? throw new InvalidOperationException($"No ShinyForge page for Pokémon {TradeGames.Name(v)}.");
        var root = EventTrade.Giveaways.FindRoot(o.GiveawayFolder)
                   ?? throw new InvalidOperationException("Choose your RoCs-PC folder for the giveaway Pokémon (the folder with \"38 - Gen IX - SV Collection\" and the others).");
        var files = EventTrade.Giveaways.Files(root, gameId);
        if (files.Count == 0)
            throw new InvalidOperationException($"The RoCs-PC folder has no Pokémon for {TradeGames.Name(v)} (looked in: {string.Join(", ", EventTrade.Giveaways.FolderNames(gameId))}).");
        say($"Giveaways: a random Pokémon from {files.Count} RoCs-PC files for {TradeGames.Name(v)} ({string.Join(", ", EventTrade.Giveaways.Folders(root, gameId).Select(Path.GetFileName))}).");
        return new OfferQueue(() =>
        {
            var g = EventTrade.Giveaways.Pick(files, v, Random.Shared, s => say("Skipped giveaway " + s))
                    ?? throw new InvalidOperationException("No legal giveaway found in 60 tries - check the RoCs-PC folder.");
            var name = Path.GetFileNameWithoutExtension(g.File);
            return new TradeOffer(g.Name, $"Giveaway {g.Name} Lv. {g.Pk.CurrentLevel} ({name})", "giveaway " + name, g.Pk);
        });
    }

    /// <summary>The chosen Pokémon, one per trade in National Dex order (the player keeps each), starting over after the last.</summary>
    private static OfferQueue Chosen(EventTradeOptions o, GameVersion v, Action<string> say)
    {
        var gameId = EventTrade.Giveaways.GameIdOf(v) ?? throw new InvalidOperationException($"No ShinyForge page for Pokémon {TradeGames.Name(v)}.");
        var root = EventTrade.Giveaways.FindRoot(o.GiveawayFolder)
                   ?? throw new InvalidOperationException("Choose your RoCs-PC folder for the chosen Pokémon (the folder with \"38 - Gen IX - SV Collection\" and the others).");
        if (o.PickedFor(v).Count == 0) throw new InvalidOperationException("No Pokémon chosen - tick the ones to trade in the list.");
        var list = GiveawayCatalog.Load(GiveawayCatalog.Chosen(GiveawayCatalog.For(root, gameId, v), o.PickedFor(v)), v, s => say($"Skipped {s} (no legal file)."));
        if (list.Count == 0) throw new InvalidOperationException("None of the chosen Pokémon has a legal file in the RoCs-PC folder.");
        say($"Chosen Pokémon: {list.Count} for {TradeGames.Name(v)} - one per trade, the player keeps each: {string.Join(", ", list.Take(12).Select(g => g.Name))}{(list.Count > 12 ? ", ..." : "")}.");
        var next = 0;
        return new OfferQueue(() =>
        {
            var g = list[next++ % list.Count];
            var name = Path.GetFileNameWithoutExtension(g.File);
            return new TradeOffer(g.Name, $"Chosen {g.Name} Lv. {g.Pk.CurrentLevel} ({name})", "chosen " + name, g.Pk.Clone());
        });
    }
}

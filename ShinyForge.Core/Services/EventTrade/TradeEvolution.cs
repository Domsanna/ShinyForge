using PKHeX.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>What a trade does to one Pokémon in one game, from PKHeX's evolution data.</summary>
/// <param name="ByTrade">the species evolves by trade in this game (plain trade, holding an item, or Karrablast/Shelmet)</param>
/// <param name="OnBot">it evolves when the bot receives it: the bot is a real game (sys-botbase) and every condition is met</param>
/// <param name="OnPlayer">sent back unevolved, it evolves on the player's console when it arrives</param>
public sealed record TradeEvolutionInfo(bool ByTrade, ushort Species, byte Form, ushort IntoSpecies, byte IntoForm, bool OnBot, bool OnPlayer, string Why)
{
    public string Name => SpeciesName(Species);
    public string IntoName => SpeciesName(IntoSpecies);
    internal static string SpeciesName(ushort s) => s < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[s] : $"#{s}";
}

/// <summary>
/// Trade evolutions for the touch-trade bot. A Pokémon the player trades in comes back in the next trade; whether it is evolved
/// by then depends on who received it: a real game on the bot's side (sys-botbase) evolves it in its own trade animation, while
/// the ESP32 board (pokeldn) is no game, so the Pokémon goes back exactly as it came and evolves on the player's screen instead.
/// </summary>
public static class TradeEvolution
{
    public const ushort Everstone = 229;
    private const ushort Karrablast = 588, Shelmet = 616;

    /// <param name="botIsGame">the bot's side of the trade is a real game that evolves what it receives (sys-botbase)</param>
    /// <param name="botOffered">the species the bot gave in that trade (Karrablast and Shelmet only evolve traded for each other)</param>
    public static TradeEvolutionInfo Check(PKM pk, GameVersion game, bool botIsGame, ushort botOffered = 0)
    {
        var name = TradeEvolutionInfo.SpeciesName(pk.Species);
        TradeEvolutionInfo No(string why) => new(false, pk.Species, pk.Form, 0, 0, false, false, why);
        if (pk.Species == 0) return No("an empty slot");
        if (pk.IsEgg) return No("an Egg doesn't evolve");
        EvolutionMethod[] methods;
        try { methods = EvolutionTree.GetEvolutionTree(game.Context).Forward.GetForward(pk.Species, pk.Form).ToArray(); }
        catch { return No($"PKHeX has no evolution data for {name} in this game"); }
        var trade = methods.Where(m => m.Method is EvolutionType.Trade or EvolutionType.TradeHeldItem or EvolutionType.TradeShelmetKarrablast).ToList();
        if (trade.Count == 0) return No($"{name} doesn't evolve by trade in this game");

        // the method this Pokémon can use: one whose held item it carries first
        var m = trade.FirstOrDefault(x => x.Method != EvolutionType.TradeHeldItem || pk.HeldItem == x.Argument);
        var itemMissing = m.Species == 0;
        if (itemMissing) m = trade[0];
        var into = m.Species;
        var form = m.GetDestinationForm(pk.Form);
        var intoName = TradeEvolutionInfo.SpeciesName(into);
        if (pk.HeldItem == Everstone)
            return new(true, pk.Species, pk.Form, into, form, false, false, $"{name} holds an Everstone, so it won't evolve into {intoName} on either side");
        if (itemMissing)
        {
            var item = ItemName(m.Argument);
            return new(true, pk.Species, pk.Form, into, form, false, false, $"{name} only evolves into {intoName} when traded holding {item} - it isn't holding it");
        }
        if (m.Method == EvolutionType.TradeShelmetKarrablast)
        {
            var partner = pk.Species == Karrablast ? Shelmet : Karrablast;
            var partnerName = TradeEvolutionInfo.SpeciesName(partner);
            var onBot = botIsGame && botOffered == partner;
            return new(true, pk.Species, pk.Form, into, form, onBot, false,
                onBot ? $"{name} was traded for {partnerName}, so it evolves into {intoName} on the bot's side"
                      : $"{name} only evolves into {intoName} when traded for {partnerName} - offer {partnerName} in the trade back to evolve it");
        }
        var held = m.Method == EvolutionType.TradeHeldItem ? $" (holding {ItemName(m.Argument)})" : "";
        return new(true, pk.Species, pk.Form, into, form, botIsGame, true,
            botIsGame ? $"{name}{held} evolves into {intoName} on the bot's side, then goes back evolved"
                      : $"{name}{held} goes back as it came and evolves into {intoName} on the player's screen");
    }

    private static string ItemName(ushort item) => item < GameInfo.Strings.itemlist.Length ? GameInfo.Strings.itemlist[item] : $"item {item}";
}

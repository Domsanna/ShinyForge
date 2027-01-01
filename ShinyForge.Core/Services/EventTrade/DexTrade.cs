using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// The Pokédex trade: the player trades the Pokémon in their box 1 slot 1, then gets one of every species the game has (one legal
/// file per species from the game's RoCs-PC folders, in National Dex order) - each received Pokémon is traded back for the next,
/// registering every species in their Pokédex. Only after the last species does the player's own Pokémon go back. Progress is
/// kept per game, so a run that stops continues where it was.
/// </summary>
public static class DexTrade
{
    /// <summary>One legal Pokémon per species, from the game's RoCs-PC folders, in National Dex order.</summary>
    /// <remarks>The Collection folder comes first; a non-shiny, base-form file is preferred over shinies and other forms.</remarks>
    public static List<Giveaway> Plan(string root, string gameId, GameVersion v, Action<string>? skipped = null)
    {
        var folders = Giveaways.Folders(root, gameId);
        var files = Giveaways.Files(root, gameId);
        int Rank(string f)
        {
            var folder = folders.FindIndex(d => f.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            return Math.Max(0, folder) * 10 + (f.Contains('★') ? 2 : 0);
        }
        var plan = new Dictionary<ushort, Giveaway>();
        // the file name starts with the dex number ("0025 - Pikachu", "037-01 - Vulpix" for a form) - sorted before loading
        foreach (var f in files.OrderBy(DexNumber).ThenBy(f => IsBaseForm(f) ? 0 : 1).ThenBy(Rank).ThenBy(f => Path.GetFileName(f).Length))
        {
            var number = DexNumber(f);
            if (number is > 0 and < ushort.MaxValue && plan.ContainsKey((ushort)number)) continue;
            if (Giveaways.Load(f, v, out var why) is not { } pk) { skipped?.Invoke($"{Path.GetFileName(f)}: {why}"); continue; }
            plan.TryAdd(pk.Species, new Giveaway(pk, f));
        }
        return plan.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
    }

    /// <summary>
    /// Every form and gender the game's RoCs-PC folders have, one legal Pokémon each, in National Dex order (form, then gender);
    /// a non-shiny file is preferred, a shiny one is used when it's the only legal one.
    /// </summary>
    public static List<Giveaway> PlanForms(string root, string gameId, GameVersion v, Action<string>? skipped = null)
    {
        var groups = GiveawayCatalog.For(root, gameId, v)
            .Where(e => !e.OneFile && !e.Egg) // the kind's own entry has those files too; an Egg registers nothing
            .GroupBy(e => (e.Species, e.Form, e.Gender))
            .Select(g => g.OrderBy(e => e.Shiny).ToList());
        var plan = new List<Giveaway>();
        foreach (var kinds in groups)
        {
            var got = GiveawayCatalog.Load(kinds, v).FirstOrDefault();
            if (got != null) plan.Add(got);
            else skipped?.Invoke($"{kinds[0].Label}: no legal file");
        }
        return plan;
    }

    /// <summary>What a Pokédex-style run gives, by the options: the whole Pokédex (with or without forms) or the chosen Pokémon.</summary>
    /// <param name="key">names the list, so a run under way isn't carried on with another one</param>
    public static List<Giveaway> PlanFor(EventTradeOptions o, string root, string gameId, GameVersion v, out string key, Action<string>? skipped = null)
    {
        if (o.Pick)
        {
            var chosen = GiveawayCatalog.Chosen(GiveawayCatalog.For(root, gameId, v), o.PickedFor(v));
            key = "picked:" + string.Join(",", chosen.Select(e => e.Key));
            return GiveawayCatalog.Load(chosen, v, skipped);
        }
        key = o.DexForms ? KeyForms : KeySpecies;
        return o.DexForms ? PlanForms(root, gameId, v, skipped) : Plan(root, gameId, v, skipped);
    }

    public const string KeySpecies = "dex", KeyForms = "dex-forms";

    /// <summary>A plan key as people read it.</summary>
    public static string Describe(string? key) => key switch
    {
        null or KeySpecies => "the whole Pokédex (one per species)",
        KeyForms => "the whole Pokédex with every form and gender",
        _ when key.StartsWith("picked:") => $"{key[7..].Split(',', StringSplitOptions.RemoveEmptyEntries).Length} chosen Pokémon",
        _ => key,
    };

    private static int DexNumber(string file)
    {
        var name = Path.GetFileName(file);
        var digits = new string(name.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : int.MaxValue;
    }

    private static bool IsBaseForm(string file) => !Path.GetFileName(file).Split(' ')[0].Contains('-');

    /// <summary>The run's folder: "Pokédex trade" in the game's folder (GameFolders).</summary>
    public static string Folder(GameVersion v) => GameFolders.Sub(v, GameFolders.DexTrade);

    /// <summary>Where a run stands: the next species to give and the player's own Pokémon (owed back at the end).</summary>
    public sealed class Progress
    {
        /// <summary>How many of the plan's Pokémon were given.</summary>
        public int Given { get; set; }
        /// <summary>The player's own Pokémon (the first trade's), as a file - null before the first trade.</summary>
        public string? PlayerFile { get; set; }
        /// <summary>The player's Pokémon went back: the run is over.</summary>
        public bool Returned { get; set; }
        /// <summary>Which list the run gives (<see cref="PlanFor"/>'s key); null = a run from before there was a choice (the whole Pokédex).</summary>
        public string? PlanKey { get; set; }

        /// <summary>The run under way gives another list than <paramref name="key"/>.</summary>
        public bool OtherPlan(string key) => Given > 0 && (PlanKey ?? KeySpecies) != key;

        private static string PathOf(GameVersion v) => System.IO.Path.Combine(Folder(v), "progress.json");

        public static Progress Load(GameVersion v)
        {
            // a finished run (the player's Pokémon went back) starts over for the next player
            try { return JsonSerializer.Deserialize<Progress>(File.ReadAllText(PathOf(v))) is { Returned: false } p ? p : new(); }
            catch { return new(); }
        }

        public void Save(GameVersion v) => SafeFile.WriteAllText(PathOf(v), JsonSerializer.Serialize(this));

        /// <summary>Starts over for a new player (the old player's file stays in the folder).</summary>
        public static void Reset(GameVersion v) { try { File.Delete(PathOf(v)); } catch { } }

        /// <summary>
        /// Records a finished trade: the Pokémon that arrived (<paramref name="received"/>, the first one is the player's own and is
        /// kept) and moves on. Returns the next Pokémon to offer: the next species, then the player's own, then null (done).
        /// </summary>
        public PKM? Traded(GameVersion v, IReadOnlyList<Giveaway> plan, PKM? received, string? receivedFile, bool gaveTheirs)
        {
            if (gaveTheirs) Returned = true;
            else
            {
                // the first trade's Pokémon is the player's own: kept byte for byte (the file the board wrote, else as PKHeX reads it)
                if (Given == 0 && PlayerFile == null && (received != null || receivedFile != null))
                {
                    var name = received == null ? "Pokemon" : TradeEvolutionInfo.SpeciesName(received.Species);
                    var ext = received?.Extension ?? System.IO.Path.GetExtension(receivedFile!).TrimStart('.');
                    PlayerFile = System.IO.Path.Combine(Folder(v), string.Concat($"player {DateTime.Now:yyyyMMdd-HHmmss} {name}.{ext}".Split(System.IO.Path.GetInvalidFileNameChars())));
                    if (receivedFile != null && File.Exists(receivedFile)) File.Copy(receivedFile, PlayerFile, true);
                    else File.WriteAllBytes(PlayerFile, Bytes.PlainParty(received!));
                }
                Given++;
            }
            Save(v);
            return Next(plan);
        }

        /// <summary>What goes out next: the next species, the player's own Pokémon once every species was given, or null when done.</summary>
        public PKM? Next(IReadOnlyList<Giveaway> plan) =>
            Returned ? null
            : Given < plan.Count ? plan[Given].Pk.Clone()
            : PlayerPokemon();

        public bool GivingTheirs(IReadOnlyList<Giveaway> plan) => !Returned && Given >= plan.Count;

        public PKM? PlayerPokemon()
        {
            if (PlayerFile == null || !File.Exists(PlayerFile)) return null;
            return ReceivedPokemon.Read(PlayerFile);
        }
    }
}

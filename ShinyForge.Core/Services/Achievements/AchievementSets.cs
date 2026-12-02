using PKHeX.Core;
using S = PKHeX.Core.Species;
using T = PKHeX.Core.MoveType;

namespace ShinyForge.Services.Achievements;

/// <summary>
/// ShinyForge's own achievement sets: every Pokémon game RetroAchievements doesn't cover (3DS, Switch, and FireRed /
/// LeafGreen on the Switch). Every achievement is checked automatically, and the self-test (SelfTest achievements) proves
/// each one can be done in every version of its set with PKHeX's encounter data (no shiny-locked or event-only Pokémon).
/// </summary>
public static partial class AchievementSets
{
    private static List<AchievementSet>? _all;
    public static IReadOnlyList<AchievementSet> All => _all ??= Build();

    /// <summary>The set of a ShinyForge game (null: the game uses RetroAchievements).</summary>
    public static AchievementSet? ForGame(string gameId) => All.FirstOrDefault(s => s.GameIds.Contains(gameId));

    private static List<AchievementSet> Build() => new()
    {
        FireRedLeafGreen(), XY(), ORAS(), SunMoon(), UltraSunMoon(), LetsGo(), SwordShield(), BDSP(), Arceus(), ScarletViolet(), ZA(),
    };

    // ------------------------------------------------------------------ helpers
    private sealed class Maker(AchievementSet set)
    {
        public AchievementSet Set => set;
        private void Add(string id, Tier t, string name, string desc, Req r) =>
            set.List.Add(new Achievement { Id = id, Name = name, Description = desc, Tier = t, Req = r, SetId = set.Id });
        public void B(string id, string name, string desc, Req r) => Add(id, Tier.Bronze, name, desc, r);
        public void S(string id, string name, string desc, Req r) => Add(id, Tier.Silver, name, desc, r);
        public void G(string id, string name, string desc, Req r) => Add(id, Tier.Gold, name, desc, r);
        public void P(string id, string name, string desc, Req r) => Add(id, Tier.Platinum, name, desc, r);
        /// <summary>The last one: earn every other achievement of the game.</summary>
        public AchievementSet Done(string name)
        {
            P("complete", name, $"Earn every other {set.Title} achievement.", new EveryOther());
            return set;
        }
    }

    private static F Sp(params S[] x) => F.Of(x);
    private static F ShinyOf(params S[] x) => new() { Species = x.Select(s => (ushort)s).ToArray(), Shiny = true };
    private static readonly F Caught = new() { OwnOT = true };
    private static readonly F AnyShiny = new() { Shiny = true };
    private static Own Have(params S[] x) => new(F.Of(x));
    private static Own CatchN(int n) => new(Caught, n);
    private static Own SpeciesN(int n) => new(F.Any, n, distinct: true);
    private static Own Shinies(int n) => new(AnyShiny, n);
    private static Own Level(int lv) => new(new F { MinLevel = lv });
    private static OwnEach Each(params S[] x) => new(x.Select(s => F.Of(s)).ToArray());
    private static Func<PKM, int> ByForm => pk => pk.Form;
    private static Func<PKM, int> ByBall => pk => pk.Ball;

    // ================================================================== FireRed / LeafGreen (Switch)
    private static AchievementSet FireRedLeafGreen()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "frlg_switch", Title = "FireRed & LeafGreen (Switch)", GameIds = new[] { "sw_frlg_fr", "sw_frlg_lg" },
            Versions = new[] { GameVersion.FR, GameVersion.LG }, Context = EntityContext.Gen3, ChampionRibbon = "RibbonChampionG3", HasHunter = true,
        });
        m.B("first_catch", "Pallet Town Prodigy", "Catch your first Pokémon.", CatchN(1));
        m.B("full_party", "Full House", "Have six Pokémon in your party.", new Team(F.Any, 6));
        m.B("species10", "Field Notes", "Own 10 different species.", SpeciesN(10));
        m.B("catch25", "Ball Thrower", "Catch 25 Pokémon.", CatchN(25));
        m.B("lv30", "Growing Pains", "Raise a Pokémon to level 30.", Level(30));
        m.B("forest", "Forest Spark", "Catch a Pikachu - Viridian Forest is the place.", new Own(new F { Species = new[] { (ushort)S.Pikachu }, OwnOT = true }));
        m.B("bugs", "Bug Catcher's Pride", "Own a Butterfree and a Beedrill.", Each(S.Butterfree, S.Beedrill));
        m.B("magikarp", "Buyer's Remorse", "Own a Magikarp (yes, the one the salesman sells counts).", Have(S.Magikarp));
        m.B("fossil", "Back from the Dead", "Own a Pokémon revived from a fossil.", new Own(new F { Fossil = true }));
        m.B("eevee", "Celadon Surprise", "Own Eevee or one of its first-generation evolutions.", Have(S.Eevee, S.Vaporeon, S.Jolteon, S.Flareon));
        m.B("lapras", "Silph's Gratitude", "Own a Lapras.", Have(S.Lapras));
        m.B("snorlax", "Rude Awakening", "Own a Snorlax.", Have(S.Snorlax));
        m.B("dojo", "Dojo Prize", "Own Hitmonlee or Hitmonchan.", Have(S.Hitmonlee, S.Hitmonchan));
        m.B("safari", "Safari Regular", "Own a Pokémon caught in a Safari Ball.", new Own(new F { Ball = Ball.Safari }));
        m.B("nickname", "Name Rater's Favourite", "Own a Pokémon with a nickname.", new Own(new F { Nicknamed = true }));
        m.B("hunt100", "Warming Up", "Let ShinyForge's hunter log 100 encounters.", new Hunt(100));
        m.B("ditto", "Copycat", "Own a Ditto.", Have(S.Ditto));
        m.S("species50", "Kanto Researcher", "Own 50 different species.", SpeciesN(50));
        m.S("catch100", "Hundred Club", "Catch 100 Pokémon.", CatchN(100));
        m.S("lv50", "Seasoned Trainer", "Raise a Pokémon to level 50.", Level(50));
        m.S("champion", "Hall of Famer", "Enter the Hall of Fame.", new Champion());
        m.S("hipster", "The Hipster", "Enter the Hall of Fame without your starter (or its evolutions) on the team.", new ChampionWith(new F { NotStarter = true }, 1));
        m.S("shiny1", "First Sparkle", "Own a shiny Pokémon.", Shinies(1));
        m.S("hunt1000", "Grinding Gears", "Let ShinyForge's hunter log 1,000 encounters.", new Hunt(1000));
        m.S("friend", "Inseparable", "Max out a Pokémon's friendship.", new Own(new F { MaxFriendship = true }));
        m.S("oops", "Oops.", "Own a Magikarp, Sunkern or Caterpie caught in a Master Ball.", new Own(new F { Species = new[] { (ushort)S.Magikarp, (ushort)S.Sunkern, (ushort)S.Caterpie }, Ball = Ball.Master }));
        m.S("balls", "Ball Collector", "Own Pokémon caught in 6 different kinds of Poké Ball.", new OwnBy(F.Any, 6, ByBall));
        m.S("iv2", "Good Genes", "Own a Pokémon with two perfect IVs.", new Own(new F { PerfectIvs = 2 }));
        m.S("gyarados", "Patience Pays Off", "Own a Gyarados.", Have(S.Gyarados));
        m.G("species100", "Dex Devotee", "Own 100 different species.", SpeciesN(100));
        m.G("birds", "Legendary Wings", "Own Articuno, Zapdos and Moltres.", Each(S.Articuno, S.Zapdos, S.Moltres));
        m.G("mewtwo", "Cerulean Cave Conqueror", "Own Mewtwo.", Have(S.Mewtwo));
        m.G("deoxys", "Visitor from Space", "Own Deoxys.", Have(S.Deoxys));
        m.G("dogs", "Roaming Legend", "Own Raikou, Entei or Suicune - the one that roams Kanto.", Have(S.Raikou, S.Entei, S.Suicune));
        m.G("lv100", "Max Level", "Raise a Pokémon to level 100.", Level(100));
        m.G("hunt_shiny", "Robot Luck", "Have ShinyForge's hunter find a shiny.", new Hunt(1, shinies: true));
        m.G("hunt10000", "Ten Thousand Tries", "Let ShinyForge's hunter log 10,000 encounters.", new Hunt(10000));
        m.G("unown", "Tanoby Scholar", "Own 10 different Unown.", new OwnBy(Sp(S.Unown), 10, ByForm));
        m.G("power_ball", "Power Ball", "Own a shiny Voltorb or Electrode.", new Own(ShinyOf(S.Voltorb, S.Electrode)));
        m.G("horseshoe", "Lucky Horseshoe", "Own a shiny Ponyta or Rapidash.", new Own(ShinyOf(S.Ponyta, S.Rapidash)));
        m.G("lady_luck", "Lady Luck", "Own a shiny female Pokémon of the Human-Like egg group.", new Own(new F { Shiny = true, Gender = 1, EggGroup = 8 }));
        m.G("top_rattata", "Top Percentage", "Own a level 100 Rattata with maxed-out EVs.", new Own(new F { Species = new[] { (ushort)S.Rattata }, MinLevel = 100, MaxEvs = true }));
        m.G("legends5", "Legend Collector", "Own 5 different legendary Pokémon.", new Own(new F { Legendary = true }, 5, distinct: true));
        m.G("splash", "Splash Zone", "Enter the Hall of Fame with a team of at least three Pokémon that all share one type.", new ChampionMonotype(3));
        m.G("shiny5", "Shiny Shelf", "Own 5 shiny Pokémon.", Shinies(5));
        m.P("solo_starter", "I Have the Best One Already", "Enter the Hall of Fame with only your starter Pokémon.", new ChampionWith(new F { Starter = true }, 1, 1));
        m.P("ultimate_hipster", "The Ultimate Hipster", "Enter the Hall of Fame with a team where no Pokémon has a base stat total over 300.", new ChampionWith(new F { MaxBst = 300 }, 1));
        m.P("team100", "Elite Six", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Genetic Jackpot", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("hunt50000", "The Long Haul", "Let ShinyForge's hunter log 50,000 encounters.", new Hunt(50000));
        m.P("species140", "Almost There", "Own 140 different species.", SpeciesN(140));
        m.P("unown_all", "Ruins Translated", "Own all 28 forms of Unown.", new OwnBy(Sp(S.Unown), 28, ByForm));
        return m.Done("Kanto Master");
    }

    // ================================================================== X / Y
    private static AchievementSet XY()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "xy", Title = "X & Y", GameIds = new[] { "3ds_x", "3ds_y" }, Versions = new[] { GameVersion.X, GameVersion.Y },
            Context = EntityContext.Gen6, ChampionRibbon = "RibbonChampionKalos", HasBadges = true, HasHunter = true,
        });
        m.B("first_catch", "Vaniville Debut", "Catch your first Pokémon.", CatchN(1));
        m.B("badge1", "Santalune Victory", "Earn your first Gym Badge.", new Badges(1));
        m.B("kanto_gift", "Sycamore's Gift", "Own a Kanto starter (or its evolution).", Have(S.Bulbasaur, S.Ivysaur, S.Venusaur, S.Charmander, S.Charmeleon, S.Charizard, S.Squirtle, S.Wartortle, S.Blastoise));
        m.B("lucario", "Aura Apprentice", "Own a Lucario.", Have(S.Lucario));
        m.B("fairy", "Fairy Tale", "Own a Fairy-type Pokémon.", new Own(new F { Types = new[] { T.Fairy } }));
        m.B("vivillon", "Patterned Wings", "Own a Vivillon.", Have(S.Vivillon));
        m.B("horde", "Horde Breaker", "Own 5 Pokémon of the same species.", new SameSpecies(F.Any, 5));
        m.B("species25", "Kalos Tourist", "Own 25 different species.", SpeciesN(25));
        m.B("catch30", "Net Caster", "Catch 30 Pokémon.", CatchN(30));
        m.B("lv35", "Prism Tower Ready", "Raise a Pokémon to level 35.", Level(35));
        m.B("rhyhorn", "Rhyhorn Racer", "Own a Rhyhorn.", Have(S.Rhyhorn));
        m.B("money", "Café Regular", "Have ₽100,000.", new Money(100_000));
        m.B("hunt100", "Bot Boot-Up", "Let ShinyForge's 3DS hunter log 100 encounters.", new Hunt(100));
        m.B("furfrou", "Friseur Furfrou", "Own a Furfrou with a trim.", new Own(new F { Species = new[] { (ushort)S.Furfrou }, Extra = pk => pk.Form != 0 }));
        m.S("badge4", "Halfway Hero", "Earn 4 Gym Badges.", new Badges(4));
        m.S("species100", "Kalos Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("flabebe", "Florist", "Own Flabébé, Floette or Florges in 3 different colours.", new OwnBy(Sp(S.Flabébé, S.Floette, S.Florges), 3, ByForm));
        m.S("training", "Super Trained", "Own a Pokémon with the Training Ribbon.", new Own(new F { Ribbon = "RibbonTraining" }));
        m.S("amie", "Amie Sweetheart", "Own a Pokémon with the Best Friends Ribbon.", new Own(new F { Ribbon = "RibbonBestFriends" }));
        m.S("hidden", "Friend Safari Find", "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.S("shiny1", "Kalos Sparkle", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", "Victory Road Veteran", "Raise a Pokémon to level 60.", Level(60));
        m.S("eevee", "Eeveelution Trio", "Own three different evolutions of Eevee.", new Own(Sp(S.Vaporeon, S.Jolteon, S.Flareon, S.Espeon, S.Umbreon, S.Leafeon, S.Glaceon, S.Sylveon), 3, distinct: true));
        m.S("hunt1000", "Resetting Routine", "Let ShinyForge's 3DS hunter log 1,000 encounters.", new Hunt(1000));
        m.S("catch150", "Pokéball Shower", "Catch 150 Pokémon.", CatchN(150));
        m.S("luxury", "Luxury Living", "Own a Pokémon caught in a Luxury Ball.", new Own(new F { Ball = Ball.Luxury }));
        m.G("badge8", "Kalos Gym Sweep", "Earn all 8 Gym Badges.", new Badges(8));
        m.G("champion", "Kalos Champion", "Enter the Kalos Hall of Fame.", new Champion());
        m.G("box_legend", "Life and Destruction", "Own Xerneas or Yveltal.", Have(S.Xerneas, S.Yveltal));
        m.G("zygarde", "Order Keeper", "Own Zygarde.", Have(S.Zygarde));
        m.G("mewtwo", "Unknown Dungeon", "Own Mewtwo.", Have(S.Mewtwo));
        m.G("bird", "Roaming Bird", "Own Articuno, Zapdos or Moltres.", Have(S.Articuno, S.Zapdos, S.Moltres));
        m.G("skillful", "Maison Regular", "Own a Pokémon with the Skillful Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerSkillful" }));
        m.G("lv100", "Kalos Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Gleaming Ten", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species250", "Central Kalos and Beyond", "Own 250 different species.", SpeciesN(250));
        m.G("lucky_seven", "Lucky Seven", "Own a shiny Squirtle.", new Own(ShinyOf(S.Squirtle)));
        m.G("hunt_shiny", "Machine Made Miracle", "Have ShinyForge's 3DS hunter find a shiny.", new Hunt(1, shinies: true));
        m.G("ev", "Super Training Graduate", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("money1m", "Lumiose Millionaire", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("fairy_champ", "Fairy Godparent", "Enter the Hall of Fame with a team of only Fairy types.", new ChampionWith(new F { Types = new[] { T.Fairy } }, 3));
        m.G("fossils", "Glittering Cave Digger", "Own Tyrunt or Amaura (or their evolutions).", Have(S.Tyrunt, S.Tyrantrum, S.Amaura, S.Aurorus));
        m.P("expert", "Maison Master", "Own a Pokémon with the Expert Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerExpert" }));
        m.P("shiny25", "Starlight Collection", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Kalos Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Perfect Kalosian", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("species400", "National Treasure", "Own 400 different species.", SpeciesN(400));
        m.P("hunt20000", "Twenty Thousand Leagues", "Let ShinyForge's 3DS hunter log 20,000 encounters.", new Hunt(20000));
        m.P("purist", "The Purist", "Enter the Hall of Fame with a team of only original-151 Pokémon.", new ChampionWith(new F { Gens = new[] { 1 } }, 3));
        return m.Done("Kalos Master");
    }

    // ================================================================== Omega Ruby / Alpha Sapphire
    private static AchievementSet ORAS()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "oras", Title = "Omega Ruby & Alpha Sapphire", GameIds = new[] { "3ds_or", "3ds_as" }, Versions = new[] { GameVersion.OR, GameVersion.AS },
            Context = EntityContext.Gen6, ChampionRibbon = "RibbonChampionG6Hoenn", HasBadges = true, HasHunter = true,
        });
        m.B("first_catch", "Littleroot Rookie", "Catch your first Pokémon.", CatchN(1));
        m.B("badge1", "Rustboro Rock Breaker", "Earn your first Gym Badge.", new Badges(1));
        m.B("hoenn_starter", "Birch's Rescue", "Own a fully evolved Hoenn starter.", Have(S.Sceptile, S.Blaziken, S.Swampert));
        m.B("zigzag", "Zigzag Zealot", "Own a Zigzagoon or Linoone.", Have(S.Zigzagoon, S.Linoone));
        m.B("wingull", "Seaside Sentinel", "Own a Wingull or Pelipper.", Have(S.Wingull, S.Pelipper));
        m.B("species25", "Hoenn Tourist", "Own 25 different species.", SpeciesN(25));
        m.B("catch30", "Route 101 Regular", "Catch 30 Pokémon.", CatchN(30));
        m.B("dive", "Deep Diver", "Own a Pokémon caught in a Dive Ball.", new Own(new F { Ball = Ball.Dive }));
        m.B("water", "Hoenn Has Too Much Water", "Own 10 different Water-type species.", new Own(new F { Types = new[] { T.Water } }, 10, distinct: true));
        m.B("lv30", "Mauville Hopeful", "Raise a Pokémon to level 30.", Level(30));
        m.B("hidden", "DexNav Discovery", "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.B("hunt100", "Hoenn Bot Patrol", "Let ShinyForge's 3DS hunter log 100 encounters.", new Hunt(100));
        m.B("money", "Slateport Shopper", "Have ₽100,000.", new Money(100_000));
        m.S("badge4", "Heatwave Hero", "Earn 4 Gym Badges.", new Badges(4));
        m.S("species100", "Hoenn Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("milotic", "Ugly Duckling", "Own a Milotic.", Have(S.Milotic));
        m.S("spinda", "Polka-Dot Party", "Own 5 Spinda with different spot patterns.", new OwnBy(Sp(S.Spinda), 5, pk => (int)pk.EncryptionConstant));
        m.S("cool", "Cool Customer", "Own a Pokémon with the Coolness Master Ribbon.", new Own(new F { Ribbon = "RibbonMasterCoolness" }));
        m.S("beauty", "Show Stopper", "Own a Pokémon with the Beauty Master Ribbon.", new Own(new F { Ribbon = "RibbonMasterBeauty" }));
        m.S("shiny1", "Hoenn Sparkle", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", "Sootopolis Sage", "Raise a Pokémon to level 60.", Level(60));
        m.S("eon", "Soaring Eon", "Own Latias or Latios.", Have(S.Latias, S.Latios));
        m.S("hunt1000", "Thousand Tide Turns", "Let ShinyForge's 3DS hunter log 1,000 encounters.", new Hunt(1000));
        m.S("wailord", "Whale of a Time", "Own a Wailord.", Have(S.Wailord));
        m.S("catch150", "Safari Sweeper", "Catch 150 Pokémon.", CatchN(150));
        m.G("badge8", "Hoenn Gym Sweep", "Earn all 8 Gym Badges.", new Badges(8));
        m.G("champion", "Hoenn Champion", "Enter the Hoenn Hall of Fame.", new Champion());
        m.G("primal", "Primal Reversion", "Own Groudon or Kyogre.", Have(S.Groudon, S.Kyogre));
        m.G("rayquaza", "Sky Pillar Summit", "Own Rayquaza.", Have(S.Rayquaza));
        m.G("deoxys", "Delta Episode", "Own Deoxys.", Have(S.Deoxys));
        m.G("regis", "Ancient Titans", "Own Regirock, Regice and Registeel.", Each(S.Regirock, S.Regice, S.Registeel));
        m.G("contest_star", "Contest Superstar", "Own a Pokémon with the Contest Star Ribbon (all five Master Ranks).", new Own(new F { Ribbon = "RibbonContestStar" }));
        m.G("lv100", "Hoenn Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Mirage Glimmers", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species200", "Hoenn Completionist", "Own 200 different species.", SpeciesN(200));
        m.G("hunt_shiny", "Steel and Sparkles", "Have ShinyForge's 3DS hunter find a shiny.", new Hunt(1, shinies: true));
        m.G("legends8", "Legend Gatherer", "Own 8 different legendary Pokémon.", new Own(new F { Legendary = true }, 8, distinct: true));
        m.G("skillful", "Battle Resort Regular", "Own a Pokémon with the Skillful Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerSkillful" }));
        m.G("money1m", "Devon Investor", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("dragon_champ", "Draconid Descendant", "Enter the Hall of Fame with a team of only Dragon types.", new ChampionWith(new F { Types = new[] { T.Dragon } }, 3));
        m.G("ev", "Hoenn Hard Trainer", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.P("expert", "Battle Maison Legend", "Own a Pokémon with the Expert Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerExpert" }));
        m.P("shiny25", "Starfall Hoard", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Hoenn Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Flawless Hoenner", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("legends20", "Mirage Master", "Own 20 different legendary Pokémon.", new Own(new F { Legendary = true }, 20, distinct: true));
        m.P("species400", "Pokémon Professor", "Own 400 different species.", SpeciesN(400));
        m.P("hunt20000", "Hoenn Marathon", "Let ShinyForge's 3DS hunter log 20,000 encounters.", new Hunt(20000));
        m.P("bst_champ", "Underdog Story", "Enter the Hall of Fame with a team where no Pokémon has a base stat total over 400.", new ChampionWith(new F { MaxBst = 400 }, 3));
        return m.Done("Hoenn Master");
    }

    // ================================================================== Sun / Moon
    private static AchievementSet SunMoon()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "sm", Title = "Sun & Moon", GameIds = new[] { "3ds_sun", "3ds_moon" }, Versions = new[] { GameVersion.SN, GameVersion.MN },
            Context = EntityContext.Gen7, ChampionRibbon = "RibbonChampionAlola", HasHunter = true,
        });
        m.B("first_catch", "Iki Town Welcome", "Catch your first Pokémon.", CatchN(1));
        m.B("alola_starter", "Kukui's Pick", "Own Rowlet, Litten or Popplio (or an evolution).", Have(S.Rowlet, S.Dartrix, S.Decidueye, S.Litten, S.Torracat, S.Incineroar, S.Popplio, S.Brionne, S.Primarina));
        m.B("alolan", "Alolan Welcome", "Own an Alolan-form Pokémon.", new Own(new F { Regional = true }));
        m.B("pikipek", "Woodpecker Watch", "Own a Pikipek, Trumbeak or Toucannon.", Have(S.Pikipek, S.Trumbeak, S.Toucannon));
        m.B("rockruff", "Puppy Love", "Own a Rockruff or Lycanroc.", Have(S.Rockruff, S.Lycanroc));
        m.B("species25", "Melemele Tourist", "Own 25 different species.", SpeciesN(25));
        m.B("catch30", "Island Explorer", "Catch 30 Pokémon.", CatchN(30));
        m.B("mimikyu", "Disguised Friend", "Own a Mimikyu.", Have(S.Mimikyu));
        m.B("lv30", "Trial Taker", "Raise a Pokémon to level 30.", Level(30));
        m.B("quick", "Quick Draw", "Own a Pokémon caught in a Quick Ball.", new Own(new F { Ball = Ball.Quick }));
        m.B("money", "Malasada Fund", "Have ₽100,000.", new Money(100_000));
        m.B("hunt100", "Alolan Autopilot", "Let ShinyForge's 3DS hunter log 100 encounters.", new Hunt(100));
        m.B("type_null", "Beast Killer", "Own Type: Null or Silvally.", Have(S.TypeNull, S.Silvally));
        m.S("species100", "Alola Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("oricorio", "Dance Card", "Own Oricorio in 2 different styles.", new OwnBy(Sp(S.Oricorio), 2, ByForm));
        m.S("new_darwin_lite", "Regional Remix", "Own 5 different Alolan-form species.", new Own(new F { Regional = true }, 5, distinct: true));
        m.S("shiny1", "Alolan Sunbeam", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", "Kahuna Contender", "Raise a Pokémon to level 60.", Level(60));
        m.S("cosmog", "Nebby's Keeper", "Own Cosmog, Cosmoem, Solgaleo or Lunala.", Have(S.Cosmog, S.Cosmoem, S.Solgaleo, S.Lunala));
        m.S("tapu1", "Island Guardian", "Own a Tapu.", Have(S.TapuKoko, S.TapuLele, S.TapuBulu, S.TapuFini));
        m.S("hunt1000", "Thousand Island Hops", "Let ShinyForge's 3DS hunter log 1,000 encounters.", new Hunt(1000));
        m.S("catch150", "Poké Pelago Packed", "Catch 150 Pokémon.", CatchN(150));
        m.S("ub", "Beast Spotter", "Own an Ultra Beast.", new Own(new F { UltraBeast = true }));
        m.S("hidden", "SOS Signal", "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.G("champion", "First Alola Champion", "Become the first Champion of Alola (Hall of Fame).", new Champion());
        m.G("tapus", "Guardian Deities", "Own Tapu Koko, Tapu Lele, Tapu Bulu and Tapu Fini.", Each(S.TapuKoko, S.TapuLele, S.TapuBulu, S.TapuFini));
        m.G("beast_ball", "Beast Tamer", "Own an Ultra Beast caught in a Beast Ball.", new Own(new F { UltraBeast = true, Ball = Ball.Beast }));
        m.G("zygarde", "Cell Collector", "Own Zygarde.", Have(S.Zygarde));
        m.G("battle_tree", "Battle Tree Climber", "Own a Pokémon with the Battle Tree Great Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeGreat" }));
        m.G("lv100", "Alolan Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Ten Suns", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species250", "Alola Completionist", "Own 250 different species.", SpeciesN(250));
        m.G("new_darwin", "The New Darwin", "Have a party of six regional variants (or their evolved forms).", new Team(new F { Regional = true }, 6));
        m.G("hunt_shiny", "Silicon Shine", "Have ShinyForge's 3DS hunter find a shiny.", new Hunt(1, shinies: true));
        m.G("oricorio_all", "All Four Styles", "Own Oricorio in all four styles.", new OwnBy(Sp(S.Oricorio), 4, ByForm));
        m.G("money1m", "Hano Grand Resort", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", "Alolan Iron Will", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("ghost_champ", "Haunted Hall", "Enter the Hall of Fame with a team of only Ghost types.", new ChampionWith(new F { Types = new[] { T.Ghost } }, 3));
        m.G("top_rattata", "Rattata Royalty", "Own a level 100 Rattata (any form) with maxed-out EVs.", new Own(new F { Species = new[] { (ushort)S.Rattata }, MinLevel = 100, MaxEvs = true }));
        m.P("battle_tree_master", "Battle Tree Master", "Own a Pokémon with the Battle Tree Master Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeMaster" }));
        m.P("ubs", "Ultra Expedition", "Own 5 different Ultra Beasts.", new Own(new F { UltraBeast = true }, 5, distinct: true));
        m.P("shiny25", "Sunshine Vault", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Alolan Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Flawless Islander", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("hunt20000", "Long Alolan Night", "Let ShinyForge's 3DS hunter log 20,000 encounters.", new Hunt(20000));
        m.B("species50", "Alola Sightseer", "Own 50 different species.", SpeciesN(50));
        m.B("hours10", "Island Vacation", "Play for 10 hours.", new Hours(10));
        m.S("hours50", "Alolan Resident", "Play for 50 hours.", new Hours(50));
        m.S("catch300", "Pelago Overflow", "Catch 300 Pokémon.", CatchN(300));
        m.S("salazzle", "Salazzle Society", "Own a Salazzle.", Have(S.Salazzle));
        m.G("shiny_regional", "Alolan Aurora", "Own a shiny regional-form Pokémon.", new Own(new F { Regional = true, Shiny = true }));
        m.P("champion_trio", "Trio Triumph", "Enter the Hall of Fame with exactly three Pokémon.", new ChampionWith(F.Any, 3, 3));
        return m.Done("Alola Master");
    }

    // ================================================================== Ultra Sun / Ultra Moon
    private static AchievementSet UltraSunMoon()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "usum", Title = "Ultra Sun & Ultra Moon", GameIds = new[] { "3ds_usun", "3ds_umoon" }, Versions = new[] { GameVersion.US, GameVersion.UM },
            Context = EntityContext.Gen7, ChampionRibbon = "RibbonChampionAlola", HasHunter = true,
        });
        m.B("first_catch", "Hau'oli Hello", "Catch your first Pokémon.", CatchN(1));
        m.B("grubbin", "Bug Battery", "Own a Grubbin, Charjabug or Vikavolt.", Have(S.Grubbin, S.Charjabug, S.Vikavolt));
        m.B("yungoos", "Mongoose Patrol", "Own a Yungoos or Gumshoos.", Have(S.Yungoos, S.Gumshoos));
        m.B("species25", "Akala Tourist", "Own 25 different species.", SpeciesN(25));
        m.B("catch30", "Ultra Recon Recruit", "Catch 30 Pokémon.", CatchN(30));
        m.B("lv30", "Grand Trial Ready", "Raise a Pokémon to level 30.", Level(30));
        m.B("pikachu", "Surfing Pikachu", "Own a Pikachu or Raichu.", Have(S.Pikachu, S.Raichu));
        m.B("dusk", "Dusk Ball Diver", "Own a Pokémon caught in a Dusk Ball.", new Own(new F { Ball = Ball.Dusk }));
        m.B("mareanie", "Spiky Situation", "Own a Mareanie or Toxapex.", Have(S.Mareanie, S.Toxapex));
        m.B("money", "Festival Plaza Funds", "Have ₽100,000.", new Money(100_000));
        m.B("hunt100", "Ultra Bot Online", "Let ShinyForge's 3DS hunter log 100 encounters.", new Hunt(100));
        m.B("dragon", "Jangmo-o Jamboree", "Own a Jangmo-o, Hakamo-o or Kommo-o.", Have(S.Jangmoo, S.Hakamoo, S.Kommoo));
        m.S("species100", "Ultra Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("lycanroc", "Howl at the Dusk", "Own Lycanroc in its Dusk Form.", new Own(new F { Species = new[] { (ushort)S.Lycanroc }, Form = 2 }));
        m.S("shiny1", "Ultra Glint", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", "Ultra Recon Squad", "Raise a Pokémon to level 60.", Level(60));
        m.S("legend1", "Ultra Space Visitor", "Own a legendary Pokémon.", new Own(new F { Legendary = true }));
        m.S("necrozma", "Prism Hunter", "Own Necrozma.", Have(S.Necrozma));
        m.S("hunt1000", "Wormhole Warp-Up", "Let ShinyForge's 3DS hunter log 1,000 encounters.", new Hunt(1000));
        m.S("catch150", "Ultra Collector", "Catch 150 Pokémon.", CatchN(150));
        m.S("royale", "Battle Royal Dome", "Own a Pokémon with the Battle Royal Master Ribbon.", new Own(new F { Ribbon = "RibbonBattleRoyale" }));
        m.S("totem", "Totem Sized", "Own a Totem-sized Pokémon.", new Own(new F { Extra = pk => FormInfo.IsTotemForm(pk.Species, pk.Form) }));
        m.S("hidden", "Island Scan Secret", "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.G("champion", "Alola's Defender", "Enter the Alola Hall of Fame.", new Champion());
        m.G("legend10", "Ultra Wormhole Regular", "Own 10 different legendary Pokémon.", new Own(new F { Legendary = true }, 10, distinct: true));
        m.G("ub_beast", "Ultra Beast Ranger", "Own 3 different Ultra Beasts caught in Beast Balls.", new Own(new F { UltraBeast = true, Ball = Ball.Beast }, 3, distinct: true));
        m.G("lv100", "Ultra Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Ultra Ten", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", "Ultra Completionist", "Own 300 different species.", SpeciesN(300));
        m.G("hunt_shiny", "Circuit-Board Sparkle", "Have ShinyForge's 3DS hunter find a shiny.", new Hunt(1, shinies: true));
        m.G("battle_tree", "Super Tree Climber", "Own a Pokémon with the Battle Tree Great Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeGreat" }));
        m.G("money1m", "Ultra Rich", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", "Ultra Iron Will", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("electric_champ", "Short Circuit", "Enter the Hall of Fame with a team of only Electric types.", new ChampionWith(new F { Types = new[] { T.Electric } }, 3));
        m.G("starters", "Starter Pack", "Own 6 different starter species.", new Own(new F { Starter = true }, 6, distinct: true));
        m.G("minior", "Meteor Shower", "Own Minior in 3 different colours.", new OwnBy(Sp(S.Minior), 3, ByForm));
        m.P("battle_tree_master", "Ultra Tree Master", "Own a Pokémon with the Battle Tree Master Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeMaster" }));
        m.P("legend30", "Rainbow Rocket Raider", "Own 30 different legendary Pokémon.", new Own(new F { Legendary = true }, 30, distinct: true));
        m.P("shiny25", "Ultra Vault", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Ultra Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Ultra Flawless", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("hunt20000", "Ultra Endurance", "Let ShinyForge's 3DS hunter log 20,000 encounters.", new Hunt(20000));
        m.P("species400", "Ultra Professor", "Own 400 different species.", SpeciesN(400));
        m.B("species50", "Ultra Sightseer", "Own 50 different species.", SpeciesN(50));
        m.B("hours10", "Ultra Vacation", "Play for 10 hours.", new Hours(10));
        m.S("hours50", "Ultra Resident", "Play for 50 hours.", new Hours(50));
        m.S("catch300", "Ultra Overflow", "Catch 300 Pokémon.", CatchN(300));
        m.S("poipole", "Poison Pin Pal", "Own a Poipole or Naganadel.", Have(S.Poipole, S.Naganadel));
        m.G("fusion", "Prism Fusion", "Own Dusk Mane or Dawn Wings Necrozma.", new Own(new F { Species = new[] { (ushort)S.Necrozma }, Extra = pk => pk.Form is 1 or 2 }));
        m.G("totem5", "Totem Collection", "Own 5 Totem-sized Pokémon.", new Own(new F { Extra = pk => FormInfo.IsTotemForm(pk.Species, pk.Form) }, 5));
        m.G("shiny_regional", "Ultra Aurora", "Own a shiny regional-form Pokémon.", new Own(new F { Regional = true, Shiny = true }));
        m.P("lv100_bst", "Little Giants", "Enter the Hall of Fame with a team where no Pokémon has a base stat total over 350.", new ChampionWith(new F { MaxBst = 350 }, 3));
        return m.Done("Ultra Master");
    }
}

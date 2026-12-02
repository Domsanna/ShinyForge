using PKHeX.Core;
using S = PKHeX.Core.Species;
using T = PKHeX.Core.MoveType;

namespace ShinyForge.Services.Achievements;

/// <summary>
/// ShinyForge's own achievement sets: every Pokémon game RetroAchievements doesn't cover (3DS, Switch, and FireRed /
/// LeafGreen on the Switch). Every game has its own set - paired versions (X and Y, Sword and Shield...) don't share one:
/// each has its own names and its own version-exclusive Pokémon, legendaries and story beats. Every achievement is checked
/// automatically, and the self-test (SelfTest achievements) proves each one can be done in its game with PKHeX's encounter
/// data (no shiny-locked or event-only Pokémon).
/// </summary>
public static partial class AchievementSets
{
    private static List<AchievementSet>? _all;
    public static IReadOnlyList<AchievementSet> All => _all ??= Build();

    /// <summary>The set of a ShinyForge game (null: the game uses RetroAchievements).</summary>
    public static AchievementSet? ForGame(string gameId) => All.FirstOrDefault(s => s.GameIds.Contains(gameId));

    /// <summary>
    /// The shared set a game's achievements were kept under before every version got its own (2.1.2 and older), so
    /// achievements already earned keep their date and don't pop up again. Null: the set was never shared.
    /// </summary>
    public static string? LegacyId(string setId) => setId switch
    {
        "fr_switch" or "lg_switch" => "frlg_switch",
        "x" or "y" => "xy",
        "or" or "as" => "oras",
        "sun" or "moon" => "sm",
        "us" or "um" => "usum",
        "lgp" or "lge" => "lgpe",
        "sword" or "shield" => "swsh",
        "bd" or "sp" => "bdsp",
        "scarlet" or "violet" => "sv",
        _ => null,
    };

    private static List<AchievementSet> Build() => new()
    {
        FireRedLeafGreen(true), FireRedLeafGreen(false), XY(true), XY(false), ORAS(true), ORAS(false),
        SunMoon(true), SunMoon(false), UltraSunMoon(true), UltraSunMoon(false), LetsGo(true), LetsGo(false),
        SwordShield(true), SwordShield(false), BDSP(true), BDSP(false), Arceus(), ScarletViolet(true), ScarletViolet(false), ZA(),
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
    private static Own Form(S sp, int form) => new(new F { Species = new[] { (ushort)sp }, Form = form });
    private static Func<PKM, int> ByForm => pk => pk.Form;
    private static Func<PKM, int> ByBall => pk => pk.Ball;

    // ================================================================== FireRed / LeafGreen (Switch)
    private static AchievementSet FireRedLeafGreen(bool fr)
    {
        string N(string a, string b) => fr ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("fr_switch", "lg_switch"), Title = N("FireRed (Switch)", "LeafGreen (Switch)"), GameIds = new[] { N("sw_frlg_fr", "sw_frlg_lg") },
            Versions = new[] { fr ? GameVersion.FR : GameVersion.LG }, Context = EntityContext.Gen3, ChampionRibbon = "RibbonChampionG3", HasHunter = true,
        });
        m.B("first_catch", N("Pallet Town Prodigy", "Pallet Town Prospect"), "Catch your first Pokémon.", CatchN(1));
        m.B("full_party", N("Full House", "Packed Party"), "Have six Pokémon in your party.", new Team(F.Any, 6));
        m.B("species10", N("Field Notes", "Leafy Logbook"), "Own 10 different species.", SpeciesN(10));
        m.B("catch25", N("Ball Thrower", "Ball Lobber"), "Catch 25 Pokémon.", CatchN(25));
        m.B("lv30", N("Growing Pains", "Growth Spurt"), "Raise a Pokémon to level 30.", Level(30));
        m.B("forest", N("Forest Spark", "Viridian Static"), "Catch a Pikachu - Viridian Forest is the place.", new Own(new F { Species = new[] { (ushort)S.Pikachu }, OwnOT = true }));
        m.B("bugs", N("Bug Catcher's Pride", "Bug Catcher's Boast"), "Own a Butterfree and a Beedrill.", Each(S.Butterfree, S.Beedrill));
        m.B("magikarp", N("Buyer's Remorse", "Sold a Splash"), "Own a Magikarp (yes, the one the salesman sells counts).", Have(S.Magikarp));
        m.B("fossil", N("Back from the Dead", "Amber Awakening"), "Own a Pokémon revived from a fossil.", new Own(new F { Fossil = true }));
        m.B("eevee", N("Celadon Surprise", "Celadon Rooftop Gift"), "Own Eevee or one of its first-generation evolutions.", Have(S.Eevee, S.Vaporeon, S.Jolteon, S.Flareon));
        m.B("lapras", N("Silph's Gratitude", "Silph's Thank-You"), "Own a Lapras.", Have(S.Lapras));
        m.B("snorlax", N("Rude Awakening", "Poké Flute Wake-Up"), "Own a Snorlax.", Have(S.Snorlax));
        m.B("dojo", N("Dojo Prize", "Karate King's Reward"), "Own Hitmonlee or Hitmonchan.", Have(S.Hitmonlee, S.Hitmonchan));
        m.B("safari", N("Safari Regular", "Safari Wanderer"), "Own a Pokémon caught in a Safari Ball.", new Own(new F { Ball = Ball.Safari }));
        m.B("nickname", N("Name Rater's Favourite", "Name Rater's Pick"), "Own a Pokémon with a nickname.", new Own(new F { Nicknamed = true }));
        m.B("hunt100", N("Warming Up", "Stretching Out"), $"Let ShinyForge's hunter log 100 encounters in {m.Set.Title}.", new Hunt(100));
        m.B("ditto", N("Copycat", "Transform Trick"), "Own a Ditto.", Have(S.Ditto));
        if (fr)
        {
            m.B("ekans", "Snake in the Grass", "Own an Ekans or Arbok - only FireRed has them.", Have(S.Ekans, S.Arbok));
            m.S("growlithe", "Legendary Pup", "Own a Growlithe or Arcanine - a FireRed exclusive.", Have(S.Growlithe, S.Arcanine));
            m.S("scyther", "Safari Blades", "Own a Scyther from the Safari Zone - a FireRed exclusive.", Have(S.Scyther, S.Scizor));
            m.S("electabuzz", "Power Plant Spark", "Own an Electabuzz - a FireRed exclusive.", Have(S.Electabuzz));
            m.G("fr_exclusives", "Burning Exclusives", "Own Arbok, Arcanine, Cloyster, Scyther and Electabuzz - FireRed's own Pokémon.", Each(S.Arbok, S.Arcanine, S.Cloyster, S.Scyther, S.Electabuzz));
            m.G("charizard", "Blaze of Glory", "Own a shiny Charmander, Charmeleon or Charizard.", new Own(ShinyOf(S.Charmander, S.Charmeleon, S.Charizard)));
        }
        else
        {
            m.B("sandshrew", "Desert Digger", "Own a Sandshrew or Sandslash - only LeafGreen has them.", Have(S.Sandshrew, S.Sandslash));
            m.S("vulpix", "Nine Tails", "Own a Vulpix or Ninetales - a LeafGreen exclusive.", Have(S.Vulpix, S.Ninetales));
            m.S("pinsir", "Safari Pincers", "Own a Pinsir from the Safari Zone - a LeafGreen exclusive.", Have(S.Pinsir));
            m.S("magmar", "Cinnabar Flame", "Own a Magmar - a LeafGreen exclusive.", Have(S.Magmar));
            m.G("lg_exclusives", "Evergreen Exclusives", "Own Sandslash, Ninetales, Starmie, Pinsir and Magmar - LeafGreen's own Pokémon.", Each(S.Sandslash, S.Ninetales, S.Starmie, S.Pinsir, S.Magmar));
            m.G("venusaur", "In Full Bloom", "Own a shiny Bulbasaur, Ivysaur or Venusaur.", new Own(ShinyOf(S.Bulbasaur, S.Ivysaur, S.Venusaur)));
        }
        m.S("species50", N("Kanto Researcher", "Kanto Field Agent"), "Own 50 different species.", SpeciesN(50));
        m.S("catch100", N("Hundred Club", "Century Catcher"), "Catch 100 Pokémon.", CatchN(100));
        m.S("lv50", N("Seasoned Trainer", "Battle-Hardened"), "Raise a Pokémon to level 50.", Level(50));
        m.S("champion", N("Hall of Famer", "Indigo Inductee"), "Enter the Hall of Fame.", new Champion());
        m.S("hipster", N("The Hipster", "Off the Beaten Path"), "Enter the Hall of Fame without your starter (or its evolutions) on the team.", new ChampionWith(new F { NotStarter = true }, 1));
        m.S("shiny1", N("First Sparkle", "First Glimmer"), "Own a shiny Pokémon.", Shinies(1));
        m.S("hunt1000", N("Grinding Gears", "Turning Leaves"), $"Let ShinyForge's hunter log 1,000 encounters in {m.Set.Title}.", new Hunt(1000));
        m.S("friend", N("Inseparable", "Kindred Spirits"), "Max out a Pokémon's friendship.", new Own(new F { MaxFriendship = true }));
        m.S("oops", N("Oops.", "Whoops."), "Own a Magikarp, Sunkern or Caterpie caught in a Master Ball.", new Own(new F { Species = new[] { (ushort)S.Magikarp, (ushort)S.Sunkern, (ushort)S.Caterpie }, Ball = Ball.Master }));
        m.S("balls", N("Ball Collector", "Ball Connoisseur"), "Own Pokémon caught in 6 different kinds of Poké Ball.", new OwnBy(F.Any, 6, ByBall));
        m.S("iv2", N("Good Genes", "Fine Pedigree"), "Own a Pokémon with two perfect IVs.", new Own(new F { PerfectIvs = 2 }));
        m.S("gyarados", N("Patience Pays Off", "Splash No More"), "Own a Gyarados.", Have(S.Gyarados));
        m.G("species100", N("Dex Devotee", "Dex Disciple"), "Own 100 different species.", SpeciesN(100));
        m.G("birds", N("Legendary Wings", "Three Winged Legends"), "Own Articuno, Zapdos and Moltres.", Each(S.Articuno, S.Zapdos, S.Moltres));
        m.G("mewtwo", N("Cerulean Cave Conqueror", "Unknown Dungeon Victor"), "Own Mewtwo.", Have(S.Mewtwo));
        m.G("deoxys", N("Visitor from Space", "Birth Island Meteor"), "Own Deoxys.", Have(S.Deoxys));
        m.G("dogs", N("Roaming Legend", "Wandering Beast"), "Own Raikou, Entei or Suicune - the one that roams Kanto.", Have(S.Raikou, S.Entei, S.Suicune));
        m.G("lv100", N("Max Level", "Level Cap Reached"), "Raise a Pokémon to level 100.", Level(100));
        m.G("hunt_shiny", N("Robot Luck", "Silicon Clover"), $"Have ShinyForge's hunter find a shiny in {m.Set.Title}.", new Hunt(1, shinies: true));
        m.G("hunt10000", N("Ten Thousand Tries", "Ten Thousand Leaves"), $"Let ShinyForge's hunter log 10,000 encounters in {m.Set.Title}.", new Hunt(10000));
        m.G("unown", N("Tanoby Scholar", "Tanoby Linguist"), "Own 10 different Unown.", new OwnBy(Sp(S.Unown), 10, ByForm));
        m.G("power_ball", N("Power Ball", "Live Wire"), "Own a shiny Voltorb or Electrode.", new Own(ShinyOf(S.Voltorb, S.Electrode)));
        m.G("horseshoe", N("Lucky Horseshoe", "Golden Mane"), "Own a shiny Ponyta or Rapidash.", new Own(ShinyOf(S.Ponyta, S.Rapidash)));
        m.G("lady_luck", N("Lady Luck", "Fortune's Favourite"), "Own a shiny female Pokémon of the Human-Like egg group.", new Own(new F { Shiny = true, Gender = 1, EggGroup = 8 }));
        m.G("top_rattata", N("Top Percentage", "Top-Tier Rattata"), "Own a level 100 Rattata with maxed-out EVs.", new Own(new F { Species = new[] { (ushort)S.Rattata }, MinLevel = 100, MaxEvs = true }));
        m.G("legends5", N("Legend Collector", "Legend Keeper"), "Own 5 different legendary Pokémon.", new Own(new F { Legendary = true }, 5, distinct: true));
        m.G("splash", N("Monotype Master", "Single-Type Specialist"), "Enter the Hall of Fame with a team of at least three Pokémon that all share one type.", new ChampionMonotype(3));
        m.G("shiny5", N("Shiny Shelf", "Shiny Showcase"), "Own 5 shiny Pokémon.", Shinies(5));
        if (fr) m.G("fire_champ", "Trial by Fire", "Enter the Hall of Fame with a team of only Fire types.", new ChampionWith(new F { Types = new[] { T.Fire } }, 3));
        else m.G("grass_champ", "Grassroots Champion", "Enter the Hall of Fame with a team of only Grass types.", new ChampionWith(new F { Types = new[] { T.Grass } }, 3));
        m.P("solo_starter", N("I Have the Best One Already", "One Partner Is Enough"), "Enter the Hall of Fame with only your starter Pokémon.", new ChampionWith(new F { Starter = true }, 1, 1));
        m.P("ultimate_hipster", N("The Ultimate Hipster", "Weaklings United"), "Enter the Hall of Fame with a team where no Pokémon has a base stat total over 300.", new ChampionWith(new F { MaxBst = 300 }, 1));
        m.P("team100", N("Elite Six", "Six at the Summit"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Genetic Jackpot", "Flawless Bloodline"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("hunt50000", N("The Long Haul", "The Endless Meadow"), $"Let ShinyForge's hunter log 50,000 encounters in {m.Set.Title}.", new Hunt(50000));
        m.P("species140", N("Almost There", "So Close Now"), "Own 140 different species.", SpeciesN(140));
        m.P("unown_all", N("Ruins Translated", "Every Glyph Read"), "Own all 28 forms of Unown.", new OwnBy(Sp(S.Unown), 28, ByForm));
        return m.Done(N("FireRed Master", "LeafGreen Master"));
    }

    // ================================================================== X / Y
    private static AchievementSet XY(bool x)
    {
        string N(string a, string b) => x ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("x", "y"), Title = N("Pokémon X", "Pokémon Y"), GameIds = new[] { N("3ds_x", "3ds_y") }, Versions = new[] { x ? GameVersion.X : GameVersion.Y },
            Context = EntityContext.Gen6, ChampionRibbon = "RibbonChampionKalos", HasBadges = true, HasHunter = true,
        });
        m.B("first_catch", N("Vaniville Debut", "Vaniville Daybreak"), "Catch your first Pokémon.", CatchN(1));
        m.B("badge1", N("Santalune Victory", "Viola's Snapshot"), "Earn your first Gym Badge.", new Badges(1));
        m.B("kanto_gift", N("Sycamore's Gift", "The Professor's Present"), "Own a Kanto starter (or its evolution).", Have(S.Bulbasaur, S.Ivysaur, S.Venusaur, S.Charmander, S.Charmeleon, S.Charizard, S.Squirtle, S.Wartortle, S.Blastoise));
        m.B("lucario", N("Aura Apprentice", "Tower of Mastery Pupil"), "Own a Lucario.", Have(S.Lucario));
        m.B("fairy", N("Fairy Tale", "Pixie Dust"), "Own a Fairy-type Pokémon.", new Own(new F { Types = new[] { T.Fairy } }));
        m.B("vivillon", N("Patterned Wings", "Painted Wings"), "Own a Vivillon.", Have(S.Vivillon));
        m.B("horde", N("Horde Breaker", "Horde Herder"), "Own 5 Pokémon of the same species.", new SameSpecies(F.Any, 5));
        m.B("species25", N("Kalos Tourist", "Kalos Day-Tripper"), "Own 25 different species.", SpeciesN(25));
        m.B("catch30", N("Net Caster", "Ball Tosser"), "Catch 30 Pokémon.", CatchN(30));
        m.B("lv35", N("Prism Tower Ready", "Lumiose Contender"), "Raise a Pokémon to level 35.", Level(35));
        m.B("rhyhorn", N("Rhyhorn Racer", "Rhyhorn Rider"), "Own a Rhyhorn.", Have(S.Rhyhorn));
        m.B("money", N("Café Regular", "Boutique Browser"), "Have ₽100,000.", new Money(100_000));
        m.B("hunt100", N("Bot Boot-Up", "Bot Power-On"), $"Let ShinyForge's 3DS hunter log 100 encounters in {m.Set.Title}.", new Hunt(100));
        m.B("furfrou", N("Friseur Furfrou", "Fresh Trim"), "Own a Furfrou with a trim.", new Own(new F { Species = new[] { (ushort)S.Furfrou }, Extra = pk => pk.Form != 0 }));
        if (x)
        {
            m.B("clauncher", "Pistol Shrimp", "Own a Clauncher or Clawitzer - only X has them.", Have(S.Clauncher, S.Clawitzer));
            m.B("staryu", "Star Struck", "Own a Staryu or Starmie - an X exclusive.", Have(S.Staryu, S.Starmie));
            m.S("aron", "Iron Armour", "Own an Aron, Lairon or Aggron - an X exclusive.", Have(S.Aron, S.Lairon, S.Aggron));
            m.S("houndour", "Hounds of Kalos", "Own a Houndour or Houndoom - an X exclusive.", Have(S.Houndour, S.Houndoom));
            m.G("x_exclusives", "Exclusively X", "Own Clawitzer, Starmie, Aggron and Houndoom - X's own Pokémon.", Each(S.Clawitzer, S.Starmie, S.Aggron, S.Houndoom));
            m.G("box_legend", "Life Everlasting", "Own Xerneas.", Have(S.Xerneas));
        }
        else
        {
            m.B("skrelp", "Kelp Lurker", "Own a Skrelp or Dragalge - only Y has them.", Have(S.Skrelp, S.Dragalge));
            m.B("shellder", "Clam Up", "Own a Shellder or Cloyster.", Have(S.Shellder, S.Cloyster));
            m.S("larvitar", "Rock Bottom", "Own a Tyranitar.", Have(S.Tyranitar));
            m.S("electrike", "Lightning Hounds", "Own a Manectric.", Have(S.Manectric));
            m.G("y_exclusives", "Y Marks the Spot", "Own Cloyster, Tyranitar, Manectric and Dragalge.", Each(S.Cloyster, S.Tyranitar, S.Manectric, S.Dragalge));
            m.G("box_legend", "Destruction Incarnate", "Own Yveltal.", Have(S.Yveltal));
        }
        m.S("badge4", N("Halfway Hero", "Shalour Showdown"), "Earn 4 Gym Badges.", new Badges(4));
        m.S("species100", N("Kalos Researcher", "Kalos Field Scholar"), "Own 100 different species.", SpeciesN(100));
        m.S("flabebe", N("Florist", "Flower Arranger"), "Own Flabébé, Floette or Florges in 3 different colours.", new OwnBy(Sp(S.Flabébé, S.Floette, S.Florges), 3, ByForm));
        m.S("training", N("Super Trained", "Training Montage"), "Own a Pokémon with the Training Ribbon.", new Own(new F { Ribbon = "RibbonTraining" }));
        m.S("amie", N("Amie Sweetheart", "Amie Admirer"), "Own a Pokémon with the Best Friends Ribbon.", new Own(new F { Ribbon = "RibbonBestFriends" }));
        m.S("hidden", N("Friend Safari Find", "Hidden Talent"), "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.S("shiny1", N("Kalos Sparkle", "Kalos Twinkle"), "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", N("Victory Road Veteran", "Victory Road Survivor"), "Raise a Pokémon to level 60.", Level(60));
        m.S("eevee", N("Eeveelution Trio", "Three Paths of Eevee"), "Own three different evolutions of Eevee.", new Own(Sp(S.Vaporeon, S.Jolteon, S.Flareon, S.Espeon, S.Umbreon, S.Leafeon, S.Glaceon, S.Sylveon), 3, distinct: true));
        m.S("hunt1000", N("Resetting Routine", "Reset Ritual"), $"Let ShinyForge's 3DS hunter log 1,000 encounters in {m.Set.Title}.", new Hunt(1000));
        m.S("catch150", N("Pokéball Shower", "Pokéball Downpour"), "Catch 150 Pokémon.", CatchN(150));
        m.S("luxury", N("Luxury Living", "Lap of Luxury"), "Own a Pokémon caught in a Luxury Ball.", new Own(new F { Ball = Ball.Luxury }));
        m.G("badge8", N("Kalos Gym Sweep", "Snowbelle Summit"), "Earn all 8 Gym Badges.", new Badges(8));
        m.G("champion", N("Kalos Champion", "Diantha Dethroned"), "Enter the Kalos Hall of Fame.", new Champion());
        m.G("zygarde", N("Order Keeper", "Terminus Guardian"), "Own Zygarde.", Have(S.Zygarde));
        m.G("mewtwo", N("Unknown Dungeon", "Genetic Legend"), "Own Mewtwo.", Have(S.Mewtwo));
        m.G("bird", N("Roaming Bird", "Bird on the Wing"), "Own Articuno, Zapdos or Moltres.", Have(S.Articuno, S.Zapdos, S.Moltres));
        m.G("skillful", N("Maison Regular", "Maison Contender"), "Own a Pokémon with the Skillful Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerSkillful" }));
        m.G("lv100", N("Kalos Centurion", "Kalos Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Gleaming Ten", "Ten Bright Stars"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species250", N("Central Kalos and Beyond", "Three Kalos Dexes Deep"), "Own 250 different species.", SpeciesN(250));
        m.G("lucky_seven", N("Lucky Seven", "Shiny Shell"), "Own a shiny Squirtle.", new Own(ShinyOf(S.Squirtle)));
        m.G("hunt_shiny", N("Machine Made Miracle", "Automated Aurora"), $"Have ShinyForge's 3DS hunter find a shiny in {m.Set.Title}.", new Hunt(1, shinies: true));
        m.G("ev", N("Super Training Graduate", "Punching Bag Pro"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("money1m", N("Lumiose Millionaire", "Restaurant Le Wow Regular"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("fairy_champ", N("Fairy Godparent", "Fairy Court"), "Enter the Hall of Fame with a team of only Fairy types.", new ChampionWith(new F { Types = new[] { T.Fairy } }, 3));
        m.G("fossils", N("Glittering Cave Digger", "Ambrette Revival"), "Own Tyrunt or Amaura (or their evolutions).", Have(S.Tyrunt, S.Tyrantrum, S.Amaura, S.Aurorus));
        if (x) m.G("shiny_x", "Blue Flame", "Own a shiny Charmander, Charmeleon or Charizard.", new Own(ShinyOf(S.Charmander, S.Charmeleon, S.Charizard)));
        else m.G("shiny_y", "Red Wings", "Own a shiny Electrike or Manectric.", new Own(ShinyOf(S.Electrike, S.Manectric)));
        m.P("expert", N("Maison Master", "Maison Legend"), "Own a Pokémon with the Expert Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerExpert" }));
        m.P("shiny25", N("Starlight Collection", "Starlit Kalos"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Kalos Elite", "Kalos Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Perfect Kalosian", "Flawless Kalosian"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("species400", N("National Treasure", "National Archive"), "Own 400 different species.", SpeciesN(400));
        m.P("hunt20000", N("Twenty Thousand Leagues", "Twenty Thousand Resets"), $"Let ShinyForge's 3DS hunter log 20,000 encounters in {m.Set.Title}.", new Hunt(20000));
        m.P("purist", N("The Purist", "Old-School Kalos"), "Enter the Hall of Fame with a team of only original-151 Pokémon.", new ChampionWith(new F { Gens = new[] { 1 } }, 3));
        return m.Done(N("Master of X", "Master of Y"));
    }

    // ================================================================== Omega Ruby / Alpha Sapphire
    private static AchievementSet ORAS(bool or)
    {
        string N(string a, string b) => or ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("or", "as"), Title = N("Omega Ruby", "Alpha Sapphire"), GameIds = new[] { N("3ds_or", "3ds_as") }, Versions = new[] { or ? GameVersion.OR : GameVersion.AS },
            Context = EntityContext.Gen6, ChampionRibbon = "RibbonChampionG6Hoenn", HasBadges = true, HasHunter = true,
        });
        m.B("first_catch", N("Littleroot Rookie", "Littleroot Newcomer"), "Catch your first Pokémon.", CatchN(1));
        m.B("badge1", N("Rustboro Rock Breaker", "Stone Badge Bearer"), "Earn your first Gym Badge.", new Badges(1));
        m.B("hoenn_starter", N("Birch's Rescue", "Saved by the Bag"), "Own a fully evolved Hoenn starter.", Have(S.Sceptile, S.Blaziken, S.Swampert));
        m.B("zigzag", N("Zigzag Zealot", "Zigzag Runner"), "Own a Zigzagoon or Linoone.", Have(S.Zigzagoon, S.Linoone));
        m.B("wingull", N("Seaside Sentinel", "Gull Watcher"), "Own a Wingull or Pelipper.", Have(S.Wingull, S.Pelipper));
        m.B("species25", N("Hoenn Tourist", "Hoenn Holidaymaker"), "Own 25 different species.", SpeciesN(25));
        m.B("catch30", N("Route 101 Regular", "Route 102 Regular"), "Catch 30 Pokémon.", CatchN(30));
        m.B("dive", N("Deep Diver", "Seafloor Scout"), "Own a Pokémon caught in a Dive Ball.", new Own(new F { Ball = Ball.Dive }));
        m.B("water", N("Hoenn Has Too Much Water", "Ocean Explorer"), "Own 10 different Water-type species.", new Own(new F { Types = new[] { T.Water } }, 10, distinct: true));
        m.B("lv30", N("Mauville Hopeful", "Mauville Challenger"), "Raise a Pokémon to level 30.", Level(30));
        m.B("hidden", N("DexNav Discovery", "DexNav Detective"), "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.B("hunt100", N("Hoenn Bot Patrol", "Hoenn Bot Watch"), $"Let ShinyForge's 3DS hunter log 100 encounters in {m.Set.Title}.", new Hunt(100));
        m.B("money", N("Slateport Shopper", "Slateport Bargain Hunter"), "Have ₽100,000.", new Money(100_000));
        if (or)
        {
            m.B("seedot", "Acorn Mischief", "Own a Seedot, Nuzleaf or Shiftry - only Omega Ruby has them.", Have(S.Seedot, S.Nuzleaf, S.Shiftry));
            m.S("zangoose", "Feud Fighter", "Own a Zangoose - an Omega Ruby exclusive.", Have(S.Zangoose));
            m.S("solrock", "Sun Stone", "Own a Solrock - an Omega Ruby exclusive.", Have(S.Solrock));
            m.S("eon", "Latios Takes Flight", "Own Latios.", Have(S.Latios));
            m.G("mirage_legends", "Omega Rifts", "Own Palkia, Reshiram and Tornadus - the Mirage Spot legends only Omega Ruby has.", Each(S.Palkia, S.Reshiram, S.Tornadus));
            m.G("box_legend", "Continent Maker", "Own Groudon.", Have(S.Groudon));
            m.G("rainbow", "Rainbow Wing", "Own Ho-Oh from a Mirage Spot.", Have(S.HoOh));
            m.G("or_exclusives", "Magma's Haul", "Own Shiftry, Zangoose, Solrock and Mawile - Omega Ruby's own Pokémon.", Each(S.Shiftry, S.Zangoose, S.Solrock, S.Mawile));
        }
        else
        {
            m.B("lotad", "Lily Pad Dancer", "Own a Lotad, Lombre or Ludicolo - only Alpha Sapphire has them.", Have(S.Lotad, S.Lombre, S.Ludicolo));
            m.S("seviper", "Fang and Blade", "Own a Seviper - an Alpha Sapphire exclusive.", Have(S.Seviper));
            m.S("lunatone", "Moon Stone", "Own a Lunatone - an Alpha Sapphire exclusive.", Have(S.Lunatone));
            m.S("eon", "Latias Takes Flight", "Own Latias.", Have(S.Latias));
            m.G("mirage_legends", "Alpha Rifts", "Own Dialga, Zekrom and Thundurus - the Mirage Spot legends only Alpha Sapphire has.", Each(S.Dialga, S.Zekrom, S.Thundurus));
            m.G("box_legend", "Sea Basin Maker", "Own Kyogre.", Have(S.Kyogre));
            m.G("silver_wing", "Silver Wing", "Own Lugia from a Mirage Spot.", Have(S.Lugia));
            m.G("as_exclusives", "Aqua's Haul", "Own Ludicolo, Seviper, Lunatone and Sableye - Alpha Sapphire's own Pokémon.", Each(S.Ludicolo, S.Seviper, S.Lunatone, S.Sableye));
        }
        m.S("badge4", N("Heatwave Hero", "Lavaridge Victor"), "Earn 4 Gym Badges.", new Badges(4));
        m.S("species100", N("Hoenn Researcher", "Hoenn Naturalist"), "Own 100 different species.", SpeciesN(100));
        m.S("milotic", N("Ugly Duckling", "Prettiest Pokémon"), "Own a Milotic.", Have(S.Milotic));
        m.S("spinda", N("Polka-Dot Party", "Spot the Difference"), "Own 5 Spinda with different spot patterns.", new OwnBy(Sp(S.Spinda), 5, pk => (int)pk.EncryptionConstant));
        m.S("cool", N("Cool Customer", "Too Cool"), "Own a Pokémon with the Coolness Master Ribbon.", new Own(new F { Ribbon = "RibbonMasterCoolness" }));
        m.S("beauty", N("Show Stopper", "Showstopping Beauty"), "Own a Pokémon with the Beauty Master Ribbon.", new Own(new F { Ribbon = "RibbonMasterBeauty" }));
        m.S("shiny1", N("Hoenn Sparkle", "Hoenn Shimmer"), "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", N("Sootopolis Sage", "Sootopolis Scholar"), "Raise a Pokémon to level 60.", Level(60));
        m.S("hunt1000", N("Thousand Tide Turns", "Thousand Ember Steps"), $"Let ShinyForge's 3DS hunter log 1,000 encounters in {m.Set.Title}.", new Hunt(1000));
        m.S("wailord", N("Whale of a Time", "Biggest Catch"), "Own a Wailord.", Have(S.Wailord));
        m.S("catch150", N("Safari Sweeper", "Safari Sprinter"), "Catch 150 Pokémon.", CatchN(150));
        m.G("badge8", N("Hoenn Gym Sweep", "Sootopolis Rain"), "Earn all 8 Gym Badges.", new Badges(8));
        m.G("champion", N("Hoenn Champion", "Steven Surpassed"), "Enter the Hoenn Hall of Fame.", new Champion());
        m.G("rayquaza", N("Sky Pillar Summit", "Sky High Dragon"), "Own Rayquaza.", Have(S.Rayquaza));
        m.G("deoxys", N("Delta Episode", "Meteor Falls Again"), "Own Deoxys.", Have(S.Deoxys));
        m.G("regis", N("Ancient Titans", "Sealed Chamber Trio"), "Own Regirock, Regice and Registeel.", Each(S.Regirock, S.Regice, S.Registeel));
        m.G("contest_star", N("Contest Superstar", "Spectacular Star"), "Own a Pokémon with the Contest Star Ribbon (all five Master Ranks).", new Own(new F { Ribbon = "RibbonContestStar" }));
        m.G("lv100", N("Hoenn Centurion", "Hoenn Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Mirage Glimmers", "Mirage Glints"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species200", N("Hoenn Completionist", "Hoenn Cataloguer"), "Own 200 different species.", SpeciesN(200));
        m.G("hunt_shiny", N("Steel and Sparkles", "Circuits and Sparkles"), $"Have ShinyForge's 3DS hunter find a shiny in {m.Set.Title}.", new Hunt(1, shinies: true));
        m.G("legends8", N("Legend Gatherer", "Legend Seeker"), "Own 8 different legendary Pokémon.", new Own(new F { Legendary = true }, 8, distinct: true));
        m.G("skillful", N("Battle Resort Regular", "Battle Resort Resident"), "Own a Pokémon with the Skillful Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerSkillful" }));
        m.G("money1m", N("Devon Investor", "Devon Shareholder"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", N("Hoenn Hard Trainer", "Hoenn Iron Discipline"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        if (or) m.G("fire_champ", "Magma Eruption", "Enter the Hall of Fame with a team of only Fire or Ground types.", new ChampionWith(new F { Types = new[] { T.Fire, T.Ground } }, 3));
        else m.G("water_champ", "Aqua Tidal Wave", "Enter the Hall of Fame with a team of only Water types.", new ChampionWith(new F { Types = new[] { T.Water } }, 3));
        m.P("expert", N("Battle Maison Legend", "Battle Maison Icon"), "Own a Pokémon with the Expert Battler Ribbon.", new Own(new F { Ribbon = "RibbonBattlerExpert" }));
        m.P("shiny25", N("Starfall Hoard", "Starfall Treasury"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Hoenn Elite", "Hoenn Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Flawless Hoenner", "Pristine Hoenner"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("legends20", N("Mirage Master", "Mirage Sovereign"), "Own 20 different legendary Pokémon.", new Own(new F { Legendary = true }, 20, distinct: true));
        m.P("species400", N("Hoenn Professor", "Hoenn Archivist"), "Own 400 different species.", SpeciesN(400));
        m.P("hunt20000", N("Hoenn Marathon", "Hoenn Ultramarathon"), $"Let ShinyForge's 3DS hunter log 20,000 encounters in {m.Set.Title}.", new Hunt(20000));
        m.P("bst_champ", N("Underdog Story", "Against All Odds"), "Enter the Hall of Fame with a team where no Pokémon has a base stat total over 400.", new ChampionWith(new F { MaxBst = 400 }, 3));
        return m.Done(N("Omega Ruby Master", "Alpha Sapphire Master"));
    }

    // ================================================================== Sun / Moon
    private static AchievementSet SunMoon(bool sun)
    {
        string N(string a, string b) => sun ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("sun", "moon"), Title = N("Pokémon Sun", "Pokémon Moon"), GameIds = new[] { N("3ds_sun", "3ds_moon") }, Versions = new[] { sun ? GameVersion.SN : GameVersion.MN },
            Context = EntityContext.Gen7, ChampionRibbon = "RibbonChampionAlola", HasHunter = true,
        });
        m.B("first_catch", N("Iki Town Welcome", "Iki Town Greeting"), "Catch your first Pokémon.", CatchN(1));
        m.B("alola_starter", N("Kukui's Pick", "Kukui's Choice"), "Own Rowlet, Litten or Popplio (or an evolution).", Have(S.Rowlet, S.Dartrix, S.Decidueye, S.Litten, S.Torracat, S.Incineroar, S.Popplio, S.Brionne, S.Primarina));
        m.B("alolan", N("Alolan Welcome", "Alolan Hospitality"), "Own an Alolan-form Pokémon.", new Own(new F { Regional = true }));
        m.B("pikipek", N("Woodpecker Watch", "Beak Patrol"), "Own a Pikipek, Trumbeak or Toucannon.", Have(S.Pikipek, S.Trumbeak, S.Toucannon));
        m.B("rockruff", N("Puppy Love", "Good Boy"), "Own a Rockruff or Lycanroc.", Have(S.Rockruff, S.Lycanroc));
        m.B("species25", N("Melemele Tourist", "Melemele Visitor"), "Own 25 different species.", SpeciesN(25));
        m.B("catch30", N("Island Explorer", "Island Wanderer"), "Catch 30 Pokémon.", CatchN(30));
        m.B("mimikyu", N("Disguised Friend", "Under the Rag"), "Own a Mimikyu.", Have(S.Mimikyu));
        m.B("lv30", N("Trial Taker", "Trial Challenger"), "Raise a Pokémon to level 30.", Level(30));
        m.B("quick", N("Quick Draw", "First Strike Ball"), "Own a Pokémon caught in a Quick Ball.", new Own(new F { Ball = Ball.Quick }));
        m.B("money", N("Malasada Fund", "Malasada Savings"), "Have ₽100,000.", new Money(100_000));
        m.B("hunt100", N("Alolan Autopilot", "Alolan Night Shift"), $"Let ShinyForge's 3DS hunter log 100 encounters in {m.Set.Title}.", new Hunt(100));
        m.B("type_null", N("Beast Killer", "Beast Breaker"), "Own Type: Null or Silvally.", Have(S.TypeNull, S.Silvally));
        m.B("species50", N("Alola Sightseer", "Alola Stargazer"), "Own 50 different species.", SpeciesN(50));
        m.B("hours10", N("Island Vacation", "Island Getaway"), "Play for 10 hours.", new Hours(10));
        if (sun)
        {
            m.B("passimian", "Teamwork Toss", "Own a Passimian - only Sun has it.", Have(S.Passimian));
            m.S("turtonator", "Shell Trap", "Own a Turtonator - a Sun exclusive.", Have(S.Turtonator));
            m.S("vulpix", "Snowy Vulpix", "Own an Alolan Vulpix or Ninetales - a Sun exclusive.", new Own(new F { Species = new[] { (ushort)S.Vulpix, (ushort)S.Ninetales }, Form = 1 }));
            m.S("rufflet", "Valiant Eagle", "Own a Rufflet or Braviary - a Sun exclusive.", Have(S.Rufflet, S.Braviary));
            m.S("midday", "High Noon", "Own Lycanroc in its Midday Form.", Form(S.Lycanroc, 0));
            m.G("box_legend", "Lion of the Sunne", "Own Solgaleo.", Have(S.Solgaleo));
            m.G("ub_sun", "Muscle and Blade", "Own Buzzwole and Kartana - Sun's Ultra Beasts.", Each(S.Buzzwole, S.Kartana));
        }
        else
        {
            m.B("oranguru", "Sage Advice", "Own an Oranguru - only Moon has it.", Have(S.Oranguru));
            m.S("drampa", "Grandpa Dragon", "Own a Drampa - a Moon exclusive.", Have(S.Drampa));
            m.S("sandshrew", "Snowy Sandshrew", "Own an Alolan Sandshrew or Sandslash - a Moon exclusive.", new Own(new F { Species = new[] { (ushort)S.Sandshrew, (ushort)S.Sandslash }, Form = 1 }));
            m.S("vullaby", "Diapered Vulture", "Own a Vullaby or Mandibuzz - a Moon exclusive.", Have(S.Vullaby, S.Mandibuzz));
            m.S("midnight", "Moonlit Howl", "Own Lycanroc in its Midnight Form.", Form(S.Lycanroc, 1));
            m.G("box_legend", "Bat of the Moone", "Own Lunala.", Have(S.Lunala));
            m.G("ub_moon", "Beauty and Bamboo", "Own Pheromosa and Celesteela - Moon's Ultra Beasts.", Each(S.Pheromosa, S.Celesteela));
        }
        m.S("species100", N("Alola Researcher", "Alola Field Notes"), "Own 100 different species.", SpeciesN(100));
        m.S("oricorio", N("Dance Card", "Two Left Feet"), "Own Oricorio in 2 different styles.", new OwnBy(Sp(S.Oricorio), 2, ByForm));
        m.S("new_darwin_lite", N("Regional Remix", "Island Variants"), "Own 5 different Alolan-form species.", new Own(new F { Regional = true }, 5, distinct: true));
        m.S("shiny1", N("Alolan Sunbeam", "Alolan Moonbeam"), "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", N("Kahuna Contender", "Kahuna Challenger"), "Raise a Pokémon to level 60.", Level(60));
        m.S("cosmog", N("Nebby's Keeper", "Nebby's Guardian"), "Own Cosmog, Cosmoem, Solgaleo or Lunala.", Have(S.Cosmog, S.Cosmoem, S.Solgaleo, S.Lunala));
        m.S("tapu1", N("Island Guardian", "Island Protector"), "Own a Tapu.", Have(S.TapuKoko, S.TapuLele, S.TapuBulu, S.TapuFini));
        m.S("hunt1000", N("Thousand Island Hops", "Thousand Starry Nights"), $"Let ShinyForge's 3DS hunter log 1,000 encounters in {m.Set.Title}.", new Hunt(1000));
        m.S("catch150", N("Poké Pelago Packed", "Poké Pelago Full"), "Catch 150 Pokémon.", CatchN(150));
        m.S("ub", N("Beast Spotter", "Beast Sighting"), "Own an Ultra Beast.", new Own(new F { UltraBeast = true }));
        m.S("hidden", N("SOS Signal", "Distress Call"), "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.S("hours50", N("Alolan Resident", "Alolan Local"), "Play for 50 hours.", new Hours(50));
        m.S("catch300", N("Pelago Overflow", "Pelago Flood"), "Catch 300 Pokémon.", CatchN(300));
        m.S("salazzle", N("Salazzle Society", "Toxic Royalty"), "Own a Salazzle.", Have(S.Salazzle));
        m.G("champion", N("First Alola Champion", "Alola's First Champion"), "Become the first Champion of Alola (Hall of Fame).", new Champion());
        m.G("tapus", N("Guardian Deities", "Four Island Spirits"), "Own Tapu Koko, Tapu Lele, Tapu Bulu and Tapu Fini.", Each(S.TapuKoko, S.TapuLele, S.TapuBulu, S.TapuFini));
        m.G("beast_ball", N("Beast Tamer", "Beast Wrangler"), "Own an Ultra Beast caught in a Beast Ball.", new Own(new F { UltraBeast = true, Ball = Ball.Beast }));
        m.G("zygarde", N("Cell Collector", "Core Collector"), "Own Zygarde.", Have(S.Zygarde));
        m.G("battle_tree", N("Battle Tree Climber", "Battle Tree Scaler"), "Own a Pokémon with the Battle Tree Great Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeGreat" }));
        m.G("lv100", N("Alolan Centurion", "Alolan Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Ten Suns", "Ten Moons"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species250", N("Alola Completionist", "Alola Cataloguer"), "Own 250 different species.", SpeciesN(250));
        m.G("new_darwin", N("The New Darwin", "Island Evolution"), "Have a party of six regional variants (or their evolved forms).", new Team(new F { Regional = true }, 6));
        m.G("hunt_shiny", N("Silicon Shine", "Silicon Moonglow"), $"Have ShinyForge's 3DS hunter find a shiny in {m.Set.Title}.", new Hunt(1, shinies: true));
        m.G("oricorio_all", N("All Four Styles", "Full Dance Card"), "Own Oricorio in all four styles.", new OwnBy(Sp(S.Oricorio), 4, ByForm));
        m.G("money1m", N("Hano Grand Resort", "Hano Grand Suite"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", N("Alolan Iron Will", "Alolan Steel Nerve"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("shiny_mimikyu", N("Shiny Disguise", "Golden Rag"), "Own a shiny Mimikyu.", new Own(ShinyOf(S.Mimikyu)));
        m.G("shiny_regional", N("Alolan Aurora", "Alolan Eclipse"), "Own a shiny regional-form Pokémon.", new Own(new F { Regional = true, Shiny = true }));
        if (sun) m.G("fire_champ", "Solar Flare", "Enter the Hall of Fame with a team of only Fire types.", new ChampionWith(new F { Types = new[] { T.Fire } }, 3));
        else m.G("ghost_champ", "Haunted Hall", "Enter the Hall of Fame with a team of only Ghost types.", new ChampionWith(new F { Types = new[] { T.Ghost } }, 3));
        m.P("battle_tree_master", N("Battle Tree Master", "Battle Tree Legend"), "Own a Pokémon with the Battle Tree Master Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeMaster" }));
        m.P("ubs", N("Ultra Expedition", "Ultra Survey"), "Own 5 different Ultra Beasts.", new Own(new F { UltraBeast = true }, 5, distinct: true));
        m.P("shiny25", N("Sunshine Vault", "Moonlight Vault"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Alolan Elite", "Alolan Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Flawless Islander", "Pristine Islander"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("hunt20000", N("Long Alolan Day", "Long Alolan Night"), $"Let ShinyForge's 3DS hunter log 20,000 encounters in {m.Set.Title}.", new Hunt(20000));
        m.P("champion_trio", N("Trio Triumph", "Three's Company"), "Enter the Hall of Fame with exactly three Pokémon.", new ChampionWith(F.Any, 3, 3));
        return m.Done(N("Master of the Sun", "Master of the Moon"));
    }

    // ================================================================== Ultra Sun / Ultra Moon
    private static AchievementSet UltraSunMoon(bool us)
    {
        string N(string a, string b) => us ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("us", "um"), Title = N("Ultra Sun", "Ultra Moon"), GameIds = new[] { N("3ds_usun", "3ds_umoon") }, Versions = new[] { us ? GameVersion.US : GameVersion.UM },
            Context = EntityContext.Gen7, ChampionRibbon = "RibbonChampionAlola", HasHunter = true,
        });
        m.B("first_catch", N("Hau'oli Hello", "Hau'oli Aloha"), "Catch your first Pokémon.", CatchN(1));
        m.B("grubbin", N("Bug Battery", "Charged Larva"), "Own a Grubbin, Charjabug or Vikavolt.", Have(S.Grubbin, S.Charjabug, S.Vikavolt));
        m.B("yungoos", N("Mongoose Patrol", "Mongoose Stakeout"), "Own a Yungoos or Gumshoos.", Have(S.Yungoos, S.Gumshoos));
        m.B("species25", N("Akala Tourist", "Akala Visitor"), "Own 25 different species.", SpeciesN(25));
        m.B("catch30", N("Ultra Recon Recruit", "Ultra Recon Cadet"), "Catch 30 Pokémon.", CatchN(30));
        m.B("lv30", N("Grand Trial Ready", "Grand Trial Prepared"), "Raise a Pokémon to level 30.", Level(30));
        m.B("pikachu", N("Surfing Pikachu", "Pikachu Valley"), "Own a Pikachu or Raichu.", Have(S.Pikachu, S.Raichu));
        m.B("dusk", N("Dusk Ball Diver", "Twilight Catch"), "Own a Pokémon caught in a Dusk Ball.", new Own(new F { Ball = Ball.Dusk }));
        m.B("mareanie", N("Spiky Situation", "Reef Raider"), "Own a Mareanie or Toxapex.", Have(S.Mareanie, S.Toxapex));
        m.B("money", N("Festival Plaza Funds", "Festival Plaza Coins"), "Have ₽100,000.", new Money(100_000));
        m.B("hunt100", N("Ultra Bot Online", "Ultra Bot Awake"), $"Let ShinyForge's 3DS hunter log 100 encounters in {m.Set.Title}.", new Hunt(100));
        m.B("dragon", N("Jangmo-o Jamboree", "Scale Clatter"), "Own a Jangmo-o, Hakamo-o or Kommo-o.", Have(S.Jangmoo, S.Hakamoo, S.Kommoo));
        m.B("species50", N("Ultra Sightseer", "Ultra Stargazer"), "Own 50 different species.", SpeciesN(50));
        m.B("hours10", N("Ultra Vacation", "Ultra Getaway"), "Play for 10 hours.", new Hours(10));
        if (us)
        {
            m.B("passimian", "Ball Game", "Own a Passimian - only Ultra Sun has it.", Have(S.Passimian));
            m.S("turtonator", "Blast Shell", "Own a Turtonator - an Ultra Sun exclusive.", Have(S.Turtonator));
            m.S("blacephalon", "Fireworks Head", "Own Blacephalon - Ultra Sun's own Ultra Beast.", Have(S.Blacephalon));
            m.G("box_legend", "Radiant Sun Beast", "Own Solgaleo.", Have(S.Solgaleo));
            m.G("fusion", "Dusk Mane", "Own Dusk Mane Necrozma.", Form(S.Necrozma, 1));
            m.G("ub_us", "Sun Beasts", "Own Buzzwole, Kartana and Blacephalon - Ultra Sun's Ultra Beasts.", Each(S.Buzzwole, S.Kartana, S.Blacephalon));
            m.G("wormhole", "Sunlit Wormholes", "Own Ho-Oh, Groudon, Dialga, Reshiram and Xerneas - Ultra Sun's Ultra Wormhole legends.", Each(S.HoOh, S.Groudon, S.Dialga, S.Reshiram, S.Xerneas));
        }
        else
        {
            m.B("oranguru", "Wise Primate", "Own an Oranguru - only Ultra Moon has it.", Have(S.Oranguru));
            m.S("drampa", "Old Dragon", "Own a Drampa - an Ultra Moon exclusive.", Have(S.Drampa));
            m.S("stakataka", "Rampart Beast", "Own Stakataka - Ultra Moon's own Ultra Beast.", Have(S.Stakataka));
            m.G("box_legend", "Radiant Moon Beast", "Own Lunala.", Have(S.Lunala));
            m.G("fusion", "Dawn Wings", "Own Dawn Wings Necrozma.", Form(S.Necrozma, 2));
            m.G("ub_um", "Moon Beasts", "Own Pheromosa, Celesteela and Stakataka - Ultra Moon's Ultra Beasts.", Each(S.Pheromosa, S.Celesteela, S.Stakataka));
            m.G("wormhole", "Moonlit Wormholes", "Own Lugia, Kyogre, Palkia, Zekrom and Yveltal - Ultra Moon's Ultra Wormhole legends.", Each(S.Lugia, S.Kyogre, S.Palkia, S.Zekrom, S.Yveltal));
        }
        m.S("species100", N("Ultra Researcher", "Ultra Naturalist"), "Own 100 different species.", SpeciesN(100));
        m.S("lycanroc", N("Howl at the Dusk", "Dusk Form Found"), "Own Lycanroc in its Dusk Form.", Form(S.Lycanroc, 2));
        m.S("shiny1", N("Ultra Glint", "Ultra Gleam"), "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", N("Ultra Recon Squad", "Ultra Recon Elite"), "Raise a Pokémon to level 60.", Level(60));
        m.S("legend1", N("Ultra Space Visitor", "Ultra Space Traveller"), "Own a legendary Pokémon.", new Own(new F { Legendary = true }));
        m.S("necrozma", N("Prism Hunter", "Prism Chaser"), "Own Necrozma.", Have(S.Necrozma));
        m.S("hunt1000", N("Wormhole Warp-Up", "Wormhole Warm-Up"), $"Let ShinyForge's 3DS hunter log 1,000 encounters in {m.Set.Title}.", new Hunt(1000));
        m.S("catch150", N("Ultra Collector", "Ultra Gatherer"), "Catch 150 Pokémon.", CatchN(150));
        m.S("royale", N("Battle Royal Dome", "Royal Rumble"), "Own a Pokémon with the Battle Royal Master Ribbon.", new Own(new F { Ribbon = "RibbonBattleRoyale" }));
        m.S("totem", N("Totem Sized", "Totem Titan"), "Own a Totem-sized Pokémon.", new Own(new F { Extra = pk => FormInfo.IsTotemForm(pk.Species, pk.Form) }));
        m.S("hidden", N("Island Scan Secret", "Island Scan Surprise"), "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.S("hours50", N("Ultra Resident", "Ultra Local"), "Play for 50 hours.", new Hours(50));
        m.S("catch300", N("Ultra Overflow", "Ultra Flood"), "Catch 300 Pokémon.", CatchN(300));
        m.S("poipole", N("Poison Pin Pal", "Pin-Sized Beast"), "Own a Poipole or Naganadel.", Have(S.Poipole, S.Naganadel));
        m.G("champion", N("Alola's Defender", "Alola's Guardian"), "Enter the Alola Hall of Fame.", new Champion());
        m.G("legend10", N("Ultra Wormhole Regular", "Ultra Wormhole Veteran"), "Own 10 different legendary Pokémon.", new Own(new F { Legendary = true }, 10, distinct: true));
        m.G("ub_beast", N("Ultra Beast Ranger", "Ultra Beast Warden"), "Own 3 different Ultra Beasts caught in Beast Balls.", new Own(new F { UltraBeast = true, Ball = Ball.Beast }, 3, distinct: true));
        m.G("lv100", N("Ultra Centurion", "Ultra Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Ultra Ten", "Ultra Decade"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", N("Ultra Completionist", "Ultra Cataloguer"), "Own 300 different species.", SpeciesN(300));
        m.G("hunt_shiny", N("Circuit-Board Sparkle", "Circuit-Board Glow"), $"Have ShinyForge's 3DS hunter find a shiny in {m.Set.Title}.", new Hunt(1, shinies: true));
        m.G("battle_tree", N("Super Tree Climber", "Super Tree Scaler"), "Own a Pokémon with the Battle Tree Great Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeGreat" }));
        m.G("money1m", N("Ultra Rich", "Ultra Wealthy"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", N("Ultra Iron Will", "Ultra Steel Nerve"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("starters", N("Starter Pack", "Starter Kit"), "Own 6 different starter species.", new Own(new F { Starter = true }, 6, distinct: true));
        m.G("minior", N("Meteor Shower", "Falling Stars"), "Own Minior in 3 different colours.", new OwnBy(Sp(S.Minior), 3, ByForm));
        m.G("totem5", N("Totem Collection", "Totem Gallery"), "Own 5 Totem-sized Pokémon.", new Own(new F { Extra = pk => FormInfo.IsTotemForm(pk.Species, pk.Form) }, 5));
        m.G("shiny_regional", N("Ultra Aurora", "Ultra Eclipse"), "Own a shiny regional-form Pokémon.", new Own(new F { Regional = true, Shiny = true }));
        if (us) m.G("electric_champ", "Short Circuit", "Enter the Hall of Fame with a team of only Electric types.", new ChampionWith(new F { Types = new[] { T.Electric } }, 3));
        else m.G("dark_champ", "Lights Out", "Enter the Hall of Fame with a team of only Dark types.", new ChampionWith(new F { Types = new[] { T.Dark } }, 3));
        m.P("battle_tree_master", N("Ultra Tree Master", "Ultra Tree Legend"), "Own a Pokémon with the Battle Tree Master Ribbon.", new Own(new F { Ribbon = "RibbonBattleTreeMaster" }));
        m.P("legend30", N("Rainbow Rocket Raider", "Rainbow Rocket Breaker"), "Own 30 different legendary Pokémon.", new Own(new F { Legendary = true }, 30, distinct: true));
        m.P("shiny25", N("Ultra Vault", "Ultra Treasury"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Ultra Elite", "Ultra Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Ultra Flawless", "Ultra Pristine"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("hunt20000", N("Ultra Endurance", "Ultra Stamina"), $"Let ShinyForge's 3DS hunter log 20,000 encounters in {m.Set.Title}.", new Hunt(20000));
        m.P("species400", N("Ultra Professor", "Ultra Archivist"), "Own 400 different species.", SpeciesN(400));
        m.P("lv100_bst", N("Little Giants", "Small but Mighty"), "Enter the Hall of Fame with a team where no Pokémon has a base stat total over 350.", new ChampionWith(new F { MaxBst = 350 }, 3));
        return m.Done(N("Ultra Sun Master", "Ultra Moon Master"));
    }
}

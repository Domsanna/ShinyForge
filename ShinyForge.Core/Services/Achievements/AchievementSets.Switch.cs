using PKHeX.Core;
using S = PKHeX.Core.Species;
using T = PKHeX.Core.MoveType;

namespace ShinyForge.Services.Achievements;

public static partial class AchievementSets
{
    // ================================================================== Let's Go, Pikachu! / Eevee!
    private static AchievementSet LetsGo()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "lgpe", Title = "Let's Go, Pikachu! & Eevee!", GameIds = new[] { "sw_lgp", "sw_lge" }, Versions = new[] { GameVersion.GP, GameVersion.GE },
            Context = EntityContext.Gen7b,
        });
        m.B("first_catch", "Let's Go!", "Catch your first Pokémon.", CatchN(1));
        m.B("species10", "Pallet Pals", "Own 10 different species.", SpeciesN(10));
        m.B("catch50", "Combo Starter", "Catch 50 Pokémon.", CatchN(50));
        m.B("nickname", "Nickname Notary", "Own a Pokémon with a nickname.", new Own(new F { Nicknamed = true }));
        m.B("bulbasaur", "Cerulean Gift", "Own a Bulbasaur (or its evolutions).", Have(S.Bulbasaur, S.Ivysaur, S.Venusaur));
        m.B("charmander", "Route 24 Flame", "Own a Charmander (or its evolutions).", Have(S.Charmander, S.Charmeleon, S.Charizard));
        m.B("squirtle", "Squad Leader", "Own a Squirtle (or its evolutions).", Have(S.Squirtle, S.Wartortle, S.Blastoise));
        m.B("fossil", "Cinnabar Lab Revival", "Own a fossil Pokémon.", new Own(new F { Fossil = true }));
        m.B("premier", "Premier Treatment", "Own a Pokémon caught in a Premier Ball.", new Own(new F { Ball = Ball.Premier }));
        m.B("lv30", "Partner Power", "Raise a Pokémon to level 30.", Level(30));
        m.B("money", "Celadon Department Store", "Have ₽100,000.", new Money(100_000));
        m.B("hours10", "Weekend in Kanto", "Play for 10 hours.", new Hours(10));
        m.B("same20", "Combo Chain", "Own 20 Pokémon of the same species.", new SameSpecies(F.Any, 20));
        m.S("species75", "Professor Oak's Helper", "Own 75 different species.", SpeciesN(75));
        m.S("catch300", "Catch Combo King", "Catch 300 Pokémon.", CatchN(300));
        m.S("lv50", "Kanto Veteran", "Raise a Pokémon to level 50.", Level(50));
        m.S("snorlax", "Snorlax Is Blocking the Way", "Own a Snorlax.", Have(S.Snorlax));
        m.S("lapras", "Lapras Lift", "Own a Lapras.", Have(S.Lapras));
        m.S("shiny1", "Let's Glow!", "Own a shiny Pokémon.", Shinies(1));
        m.S("alolan3", "Alolan Exchange", "Own 3 different Alolan-form Pokémon.", new Own(new F { Regional = true }, 3, distinct: true));
        m.S("av", "Candy Crusher", "Own a Pokémon with all its Awakening Values maxed out.", new Own(new F { MaxAvs = true }));
        m.S("friend", "Best Buds", "Max out a Pokémon's friendship.", new Own(new F { MaxFriendship = true }));
        m.S("eevee3", "Eevee's Three Paths", "Own Vaporeon, Jolteon and Flareon.", Each(S.Vaporeon, S.Jolteon, S.Flareon));
        m.S("money1m", "Game Corner Fortune", "Have ₽1,000,000.", new Money(1_000_000));
        m.S("hours50", "Kanto Resident", "Play for 50 hours.", new Hours(50));
        m.S("dragon", "Dragon Dancer", "Own a Dragonite.", Have(S.Dragonite));
        m.G("species130", "Kanto Catalogue", "Own 130 different species.", SpeciesN(130));
        m.B("pikachu5", "Pika Pals", "Own 5 Pikachu.", new Own(Sp(S.Pikachu), 5));
        m.B("ponyta", "Galloping Kanto", "Own a Ponyta or Rapidash.", Have(S.Ponyta, S.Rapidash));
        m.S("ditto", "Copy That", "Own a Ditto.", Have(S.Ditto));
        m.S("gyarados", "Splash to Smash", "Own a Gyarados.", Have(S.Gyarados));
        m.G("birds", "Three Birds, One Trainer", "Own Articuno, Zapdos and Moltres.", Each(S.Articuno, S.Zapdos, S.Moltres));
        m.G("mewtwo", "Psychic Showdown", "Own Mewtwo.", Have(S.Mewtwo));
        m.G("pikachu85", "Following in His Footsteps", "Raise a Pikachu to level 85.", new Own(new F { Species = new[] { (ushort)S.Pikachu }, MinLevel = 85 }));
        m.G("lucky_star", "Lucky Star", "Own a shiny Staryu or Starmie.", new Own(ShinyOf(S.Staryu, S.Starmie)));
        m.G("shiny10", "Glittering Kanto", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("lv100", "Kanto Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("jumbo", "Larger than Life", "Own a Pokémon of the biggest possible size.", new Own(new F { Jumbo = true }));
        m.G("mini", "Pocket-Sized", "Own a Pokémon of the smallest possible size.", new Own(new F { Mini = true }));
        m.G("alolan_all", "Alolan Expedition", "Own 8 different Alolan-form Pokémon.", new Own(new F { Regional = true }, 8, distinct: true));
        m.G("shiny_master", "Master Ball Moment", "Own a shiny Pokémon caught in a Master Ball.", new Own(new F { Shiny = true, Ball = Ball.Master }));
        m.G("shiny_dragonite", "Dragon Glow", "Own a shiny Dratini, Dragonair or Dragonite.", new Own(ShinyOf(S.Dratini, S.Dragonair, S.Dragonite)));
        m.G("hours150", "Kanto Lifer", "Play for 150 hours.", new Hours(150));
        m.G("shiny_eevee", "Shiny Fluff", "Own a shiny Eevee, Vaporeon, Jolteon or Flareon.", new Own(ShinyOf(S.Eevee, S.Vaporeon, S.Jolteon, S.Flareon)));
        m.G("legends", "Kanto Legend Keeper", "Own Articuno, Zapdos, Moltres and Mewtwo, all caught by you.", new OwnEach(
            new F { Species = new[] { (ushort)S.Articuno }, OwnOT = true }, new F { Species = new[] { (ushort)S.Zapdos }, OwnOT = true },
            new F { Species = new[] { (ushort)S.Moltres }, OwnOT = true }, new F { Species = new[] { (ushort)S.Mewtwo }, OwnOT = true }));
        m.P("shiny30", "Combo Shine Collector", "Own 30 shiny Pokémon.", Shinies(30));
        m.P("team100", "Master Trainer Material", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("av_team", "Sweet Tooth Squad", "Have a party of six Pokémon with every Awakening Value maxed out.", new Team(new F { MaxAvs = true }, 6));
        m.P("shiny_birds", "Bird Brilliance", "Own a shiny Articuno, Zapdos or Moltres.", new Own(ShinyOf(S.Articuno, S.Zapdos, S.Moltres)));
        m.P("iv6", "Flawless Kantonian", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("same100", "Clone Army", "Own 100 Pokémon of the same species.", new SameSpecies(F.Any, 100));
        m.P("shiny_species50", "Shiny Kanto", "Own shiny Pokémon of 50 different species.", new Own(AnyShiny, 50, distinct: true));
        return m.Done("Let's Go Master");
    }

    // ================================================================== Sword / Shield
    private static AchievementSet SwordShield()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "swsh", Title = "Sword & Shield", GameIds = new[] { "sw_sword", "sw_shield" }, Versions = new[] { GameVersion.SW, GameVersion.SH },
            Context = EntityContext.Gen8, ChampionRibbon = "RibbonChampionGalar", HasBadges = true,
        });
        m.B("first_catch", "Postwick Beginnings", "Catch your first Pokémon.", CatchN(1));
        m.B("badge1", "Turffield Triumph", "Earn your first Gym Badge.", new Badges(1));
        m.B("wooloo", "Wool Gathering", "Own 5 Wooloo or Dubwool.", new Own(Sp(S.Wooloo, S.Dubwool), 5));
        m.B("galar_starter", "Hop's Rival", "Own Grookey, Scorbunny or Sobble (or an evolution).", Have(S.Grookey, S.Thwackey, S.Rillaboom, S.Scorbunny, S.Raboot, S.Cinderace, S.Sobble, S.Drizzile, S.Inteleon));
        m.B("mark", "Marked for Greatness", "Own a Pokémon with a mark.", new Own(new F { AnyMark = true }));
        m.B("species25", "Wild Area Wanderer", "Own 25 different species.", SpeciesN(25));
        m.B("catch50", "Camper", "Catch 50 Pokémon.", CatchN(50));
        m.B("galarian", "Galarian Getaway", "Own a Galarian-form Pokémon.", new Own(new F { Regional = true }));
        m.B("lv30", "Motostoke Contender", "Raise a Pokémon to level 30.", Level(30));
        m.B("corviknight", "Flying Taxi", "Own a Corviknight.", Have(S.Corviknight));
        m.B("money", "Wyndon Window Shopper", "Have ₽100,000.", new Money(100_000));
        m.B("dream", "Dream Catcher", "Own a Pokémon caught in a Dream Ball.", new Own(new F { Ball = Ball.Dream }));
        m.S("badge4", "Stow-on-Side Survivor", "Earn 4 Gym Badges.", new Badges(4));
        m.S("species100", "Galar Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("gmax", "Gigantic!", "Own a Pokémon with the Gigantamax Factor.", new Own(new F { Gmax = true }));
        m.S("dynamax", "Max Candy Fan", "Own a Pokémon at Dynamax Level 10.", new Own(new F { MaxDynamax = true }));
        m.S("toxtricity", "Amped or Low Key", "Own Toxtricity in both forms.", new OwnBy(Sp(S.Toxtricity), 2, ByForm));
        m.S("sirfetchd", "Leek Legend", "Own a Sirfetch'd.", Have(S.Sirfetchd));
        m.S("shiny1", "Galarian Glimmer", "Own a shiny Pokémon.", Shinies(1));
        m.S("marks5", "Mark Collector", "Own Pokémon with 5 different marks.", new Marks(5));
        m.S("curry", "Curry Connoisseur", "Own a Pokémon with the Curry Mark.", new Own(new F { Ribbon = "RibbonMarkCurry" }));
        m.S("fishing", "Reel Deal", "Own a Pokémon with the Fishing Mark.", new Own(new F { Ribbon = "RibbonMarkFishing" }));
        m.S("lv60", "Hammerlocke Hero", "Raise a Pokémon to level 60.", Level(60));
        m.S("galarian4", "Galarian Gallery", "Own 4 different Galarian-form Pokémon.", new Own(new F { Regional = true }, 4, distinct: true));
        m.S("catch200", "Raid Den Regular", "Catch 200 Pokémon.", CatchN(200));
        m.G("badge8", "Galar Gym Challenge", "Earn all 8 Gym Badges.", new Badges(8));
        m.G("champion", "Undisputed Champion", "Defeat Leon and enter the Hall of Fame.", new Champion());
        m.G("box_legend", "Hero of Many Battles", "Own Zacian or Zamazenta.", Have(S.Zacian, S.Zamazenta));
        m.G("eternatus", "Darkest Day", "Own Eternatus.", Have(S.Eternatus));
        m.G("tower", "Battle Tower Master", "Own a Pokémon with the Tower Master Ribbon.", new Own(new F { Ribbon = "RibbonTowerMaster" }));
        m.G("gmax10", "Gigantamax Gallery", "Own 10 different Gigantamax-capable species.", new Own(new F { Gmax = true }, 10, distinct: true));
        m.G("rare_mark", "Rare Find", "Own a Pokémon with the Rare Mark.", new Own(new F { Ribbon = "RibbonMarkRare" }));
        m.G("square", "Square Deal", "Own a square shiny.", new Own(new F { Square = true }));
        m.G("masuda", "Masuda's Method", "Own a shiny Pokémon you hatched from an Egg.", new Own(new F { Shiny = true, Hatched = true, OwnOT = true }));
        m.G("alcremie", "Sweet Spinner", "Own Alcremie in 5 different cream flavours.", new OwnBy(Sp(S.Alcremie), 5, ByForm));
        m.G("lv100", "Galar Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Ten Stars of Galar", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", "Galar Completionist", "Own 300 different species.", SpeciesN(300));
        m.G("marks15", "Mark Museum", "Own Pokémon with 15 different marks.", new Marks(15));
        m.G("money1m", "Rose Tower Fortune", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", "Galar Grit", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.P("alcremie_all", "Every Sweet Swirl", "Own Alcremie in all 9 cream flavours.", new OwnBy(Sp(S.Alcremie), 9, ByForm));
        m.P("marks30", "Marked Legacy", "Own Pokémon with 30 different marks.", new Marks(30));
        m.P("shiny25", "Galar Starlight", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Galar Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Flawless Galarian", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("gmax_team", "Gigantamax Squad", "Have a party of six Pokémon with the Gigantamax Factor.", new Team(new F { Gmax = true }, 6));
        m.P("shiny_marked", "Marked Sparkle", "Own a shiny Pokémon with a mark.", new Own(new F { Shiny = true, AnyMark = true }));
        m.P("galar_mono", "One-Type Wonder", "Enter the Hall of Fame with a team of six Pokémon that all share one type.", new ChampionMonotype(6));
        return m.Done("Galar Master");
    }

    // ================================================================== Brilliant Diamond / Shining Pearl
    private static AchievementSet BDSP()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "bdsp", Title = "Brilliant Diamond & Shining Pearl", GameIds = new[] { "sw_bd", "sw_sp" }, Versions = new[] { GameVersion.BD, GameVersion.SP },
            Context = EntityContext.Gen8b, ChampionRibbon = "RibbonChampionSinnoh",
        });
        m.B("first_catch", "Twinleaf Trailblazer", "Catch your first Pokémon.", CatchN(1));
        m.B("sinnoh_starter", "Rowan's Briefcase", "Own Turtwig, Chimchar or Piplup (or an evolution).", Have(S.Turtwig, S.Grotle, S.Torterra, S.Chimchar, S.Monferno, S.Infernape, S.Piplup, S.Prinplup, S.Empoleon));
        m.B("bidoof", "Bidoof Appreciation Society", "Own a Bidoof or Bibarel.", Have(S.Bidoof, S.Bibarel));
        m.B("species25", "Sinnoh Tourist", "Own 25 different species.", SpeciesN(25));
        m.B("catch50", "Underground Explorer", "Catch 50 Pokémon.", CatchN(50));
        m.B("lv30", "Veilstone Vanguard", "Raise a Pokémon to level 30.", Level(30));
        m.B("shellos", "Sea Slug Spotter", "Own Shellos or Gastrodon.", Have(S.Shellos, S.Gastrodon));
        m.B("burmy", "Cloak Room", "Own a Burmy.", Have(S.Burmy));
        m.B("luxury", "Living Large", "Own a Pokémon caught in a Luxury Ball.", new Own(new F { Ball = Ball.Luxury }));
        m.B("money", "Jubilife Savings", "Have ₽100,000.", new Money(100_000));
        m.B("hours10", "A Weekend in Sinnoh", "Play for 10 hours.", new Hours(10));
        m.B("fossil", "Fossil Digger", "Own a Pokémon revived from a fossil.", new Own(new F { Fossil = true }));
        m.S("species100", "Sinnoh Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("shellos_both", "Both Seas", "Own Shellos or Gastrodon in both forms.", new OwnBy(Sp(S.Shellos, S.Gastrodon), 2, ByForm));
        m.S("burmy3", "Three Cloaks", "Own Burmy or Wormadam in all 3 cloaks.", new OwnBy(Sp(S.Burmy, S.Wormadam), 3, ByForm));
        m.S("spiritomb", "Odd Keystone", "Own a Spiritomb.", Have(S.Spiritomb));
        m.S("lake", "Lake Guardian", "Own Uxie, Mesprit or Azelf.", Have(S.Uxie, S.Mesprit, S.Azelf));
        m.S("shiny1", "Sinnoh Sparkle", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", "Snowpoint Survivor", "Raise a Pokémon to level 60.", Level(60));
        m.S("hours50", "Sinnoh Resident", "Play for 50 hours.", new Hours(50));
        m.S("catch200", "Grand Underground Regular", "Catch 200 Pokémon.", CatchN(200));
        m.S("friend", "Amity Square", "Max out a Pokémon's friendship.", new Own(new F { MaxFriendship = true }));
        m.S("hidden", "Hideaway Hidden Ability", "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.G("champion", "Sinnoh Champion", "Defeat Cynthia and enter the Hall of Fame.", new Champion());
        m.G("creation", "Spear Pillar", "Own Dialga or Palkia.", Have(S.Dialga, S.Palkia));
        m.G("lakes", "Lake Trio", "Own Uxie, Mesprit and Azelf.", Each(S.Uxie, S.Mesprit, S.Azelf));
        m.G("giratina", "Turnback Cave", "Own Giratina.", Have(S.Giratina));
        m.G("unown", "Solaceon Scholar", "Own 10 different Unown.", new OwnBy(Sp(S.Unown), 10, ByForm));
        m.G("cynthia", "Celestica Cultural Appropriation", "Have a party of Spiritomb, Lucario, Roserade, Togekiss, Garchomp and either Milotic or Arcanine.",
            new TeamHas(Sp(S.Spiritomb), Sp(S.Lucario), Sp(S.Roserade), Sp(S.Togekiss), Sp(S.Garchomp), Sp(S.Milotic, S.Arcanine)));
        m.G("damned", "Legion of the Damned", "Have a party that includes Giratina, Flareon and Kabutops.", new TeamHas(Sp(S.Giratina), Sp(S.Flareon), Sp(S.Kabutops)));
        m.G("lv100", "Sinnoh Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Ten Shining Pearls", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", "National Dex Hunter", "Own 300 different species.", SpeciesN(300));
        m.G("ramanas", "Ramanas Park", "Own 10 different legendary Pokémon.", new Own(new F { Legendary = true }, 10, distinct: true));
        m.G("money1m", "Pastoria Patron", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", "Sinnoh Iron Will", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("steel_champ", "Steel Resolve", "Enter the Hall of Fame with a team of only Steel types.", new ChampionWith(new F { Types = new[] { T.Steel } }, 3));
        m.G("hours150", "Sinnoh Lifer", "Play for 150 hours.", new Hours(150));
        m.P("gods", "Champion of the Gods", "Have a party that includes Arceus, Pidgeot and Omastar.", new TeamHas(Sp(S.Arceus), Sp(S.Pidgeot), Sp(S.Omastar)));
        m.P("unown_all", "Unown Linguist", "Own all 28 forms of Unown.", new OwnBy(Sp(S.Unown), 28, ByForm));
        m.P("species440", "Sinnoh's National Dex", "Own 440 different species.", SpeciesN(440));
        m.B("species50", "Sinnoh Sightseer", "Own 50 different species.", SpeciesN(50));
        m.B("pachirisu", "Squirrel Spotter", "Own a Pachirisu.", Have(S.Pachirisu));
        m.S("catch500", "Grand Underground Glutton", "Catch 500 Pokémon.", CatchN(500));
        m.G("rotom", "Appliance Overload", "Own Rotom in all 6 forms.", new OwnBy(Sp(S.Rotom), 6, ByForm));
        m.G("shiny_starter", "Starter Sparkle", "Own a shiny Sinnoh starter (or its evolution).", new Own(ShinyOf(S.Turtwig, S.Grotle, S.Torterra, S.Chimchar, S.Monferno, S.Infernape, S.Piplup, S.Prinplup, S.Empoleon)));
        m.P("shiny25", "Diamond Dust", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Sinnoh Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Flawless Sinnohan", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("legends20", "Legend Archive", "Own 20 different legendary Pokémon.", new Own(new F { Legendary = true }, 20, distinct: true));
        m.P("shiny_spiritomb", "Haunting Glow", "Own a shiny Spiritomb.", new Own(ShinyOf(S.Spiritomb)));
        return m.Done("Sinnoh Master");
    }

    // ================================================================== Legends: Arceus
    private static AchievementSet Arceus()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "pla", Title = "Legends: Arceus", GameIds = new[] { "sw_pla" }, Versions = new[] { GameVersion.PLA }, Context = EntityContext.Gen8a,
        });
        m.B("first_catch", "Galaxy Recruit", "Catch your first Pokémon.", CatchN(1));
        m.B("hisui_starter", "Laventon's Choice", "Own Rowlet, Cyndaquil or Oshawott (or an evolution).", Have(S.Rowlet, S.Dartrix, S.Decidueye, S.Cyndaquil, S.Quilava, S.Typhlosion, S.Oshawott, S.Dewott, S.Samurott));
        m.B("species25", "Obsidian Fieldlands", "Own 25 different species.", SpeciesN(25));
        m.B("catch50", "Survey Corps", "Catch 50 Pokémon.", CatchN(50));
        m.B("alpha1", "Red Eyes", "Own an alpha Pokémon.", new Own(new F { Alpha = true }));
        m.B("hisuian", "Hisuian Heritage", "Own a Hisuian-form Pokémon.", new Own(new F { Regional = true }));
        m.B("bidoof", "Bidoof Bonanza", "Own 10 Bidoof.", new Own(Sp(S.Bidoof), 10));
        m.B("feather", "Feather Weight", "Own a Pokémon caught in a Feather Ball.", new Own(new F { Ball = Ball.LAFeather }));
        m.B("heavy", "Heavy Hitter", "Own a Pokémon caught in a Heavy Ball.", new Own(new F { Ball = Ball.LAHeavy }));
        m.B("lv25", "Jubilife Rising", "Raise a Pokémon to level 25.", Level(25));
        m.B("money", "Jubilife Village Savings", "Have ₽100,000.", new Money(100_000));
        m.B("eevee", "Eevee Effect", "Own an Eevee.", Have(S.Eevee));
        m.B("pachirisu", "Pachirisu Pals", "Own a Pachirisu.", Have(S.Pachirisu));
        m.S("species100", "Crimson Mirelands", "Own 100 different species.", SpeciesN(100));
        m.S("alpha10", "Alpha Hunter", "Own 10 alpha Pokémon.", new Own(new F { Alpha = true }, 10));
        m.S("hisuian5", "Hisuian Gallery", "Own 5 different Hisuian-form species.", new Own(new F { Regional = true }, 5, distinct: true));
        m.S("kleavor", "Axe to Grind", "Own a Kleavor.", Have(S.Kleavor));
        m.S("ursaluna", "Peat Block Detective", "Own an Ursaluna.", Have(S.Ursaluna));
        m.S("wyrdeer", "Antler Ascension", "Own a Wyrdeer.", Have(S.Wyrdeer));
        m.S("basculegion", "Spirit of the River", "Own a Basculegion.", Have(S.Basculegion));
        m.S("shiny1", "Hisuian Shimmer", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv50", "Coronet Highlands", "Raise a Pokémon to level 50.", Level(50));
        m.S("jet", "Jet Setter", "Own a Pokémon caught in a Jet Ball.", new Own(new F { Ball = Ball.LAJet }));
        m.S("gigaton", "Gigaton Grit", "Own a Pokémon caught in a Gigaton Ball.", new Own(new F { Ball = Ball.LAGigaton }));
        m.S("catch300", "Galaxy Expedition Team", "Catch 300 Pokémon.", CatchN(300));
        m.S("lake", "Lakefront Legend", "Own Uxie, Mesprit or Azelf.", Have(S.Uxie, S.Mesprit, S.Azelf));
        m.G("origin", "Order Restored", "Own Origin Forme Dialga or Palkia.", new OwnEach(new F { Species = new[] { (ushort)S.Dialga, (ushort)S.Palkia }, Form = 1 }));
        m.G("lakes", "Three Lakes", "Own Uxie, Mesprit and Azelf.", Each(S.Uxie, S.Mesprit, S.Azelf));
        m.G("forces", "Forces of Nature", "Own Tornadus, Thundurus, Landorus and Enamorus.", Each(S.Tornadus, S.Thundurus, S.Landorus, S.Enamorus));
        m.G("alpha50", "Alpha Legion", "Own 50 alpha Pokémon.", new Own(new F { Alpha = true }, 50));
        m.G("species200", "Hisui Researcher", "Own 200 different species.", SpeciesN(200));
        m.G("spiritomb", "Wisp Whisperer", "Own a Spiritomb.", Have(S.Spiritomb));
        m.G("shiny10", "Hisuian Constellation", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("lv100", "Hisuian Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("jumbo", "Hisui-Sized", "Own a Pokémon of the largest possible size.", new Own(new F { Jumbo = true }));
        m.G("mini", "Teeny Tiny Hisui", "Own a Pokémon of the smallest possible size.", new Own(new F { Mini = true }));
        m.G("hisuian_all", "New Old World", "Own 12 different Hisuian-form species (or their evolutions).", new Own(new F { Regional = true }, 12, distinct: true));
        m.G("giratina", "Distortion", "Own Giratina.", Have(S.Giratina));
        m.G("heatran", "Volcanic Vigil", "Own Heatran.", Have(S.Heatran));
        m.G("money1m", "Merchant of Hisui", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("alpha_dex", "Alpha Variety", "Own alpha Pokémon of 25 different species.", new Own(new F { Alpha = true }, 25, distinct: true));
        m.P("arceus", "The Original One", "Own Arceus.", Have(S.Arceus));
        m.P("shiny_alpha", "Shiny Alpha", "Own a shiny alpha Pokémon.", new Own(new F { Alpha = true, Shiny = true }));
        m.P("species242", "Perfect Pokédex", "Own 242 different species.", SpeciesN(242));
        m.P("shiny25", "Hisui Starlight", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Galaxy Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("alpha_team", "Pack of Alphas", "Have a party of six alpha Pokémon.", new Team(new F { Alpha = true }, 6));
        m.P("iv6", "Flawless Hisuian", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("shiny_alpha5", "Crimson Constellation", "Own 5 shiny alpha Pokémon.", new Own(new F { Alpha = true, Shiny = true }, 5));
        return m.Done("Hisui Master");
    }

    // ================================================================== Scarlet / Violet
    private static AchievementSet ScarletViolet()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "sv", Title = "Scarlet & Violet", GameIds = new[] { "sw_scarlet", "sw_violet" }, Versions = new[] { GameVersion.SL, GameVersion.VL },
            Context = EntityContext.Gen9, ChampionRibbon = "RibbonChampionPaldea",
        });
        m.B("first_catch", "Cabo Poco Kickoff", "Catch your first Pokémon.", CatchN(1));
        m.B("paldea_starter", "Nemona's Rival", "Own Sprigatito, Fuecoco or Quaxly (or an evolution).", Have(S.Sprigatito, S.Floragato, S.Meowscarada, S.Fuecoco, S.Crocalor, S.Skeledirge, S.Quaxly, S.Quaxwell, S.Quaquaval));
        m.B("lechonk", "Pork Chop", "Own a Lechonk.", Have(S.Lechonk));
        m.B("species25", "Paldea Tourist", "Own 25 different species.", SpeciesN(25));
        m.B("catch50", "Ball Juggler", "Catch 50 Pokémon.", CatchN(50));
        m.B("tera", "Terastal Debut", "Own a Pokémon whose Tera Type differs from its own types.", new Own(new F { Extra = pk => pk is ITeraType t && Achievements.Personal(SvSet!).GetFormEntry(pk.Species, pk.Form) is var p && (byte)t.TeraType != p.Type1 && (byte)t.TeraType != p.Type2 && (byte)t.TeraType < 18 }));
        m.B("mark", "Marked Paldean", "Own a Pokémon with a mark.", new Own(new F { AnyMark = true }));
        m.B("lv30", "Treasure Hunt Underway", "Raise a Pokémon to level 30.", Level(30));
        m.B("smoliv", "Olive Branch", "Own a Smoliv, Dolliv or Arboliva.", Have(S.Smoliv, S.Dolliv, S.Arboliva));
        m.B("money", "Mesagoza Shopper", "Have ₽100,000.", new Money(100_000));
        m.B("pawmi", "Paw Patrol", "Own a Pawmi, Pawmo or Pawmot.", Have(S.Pawmi, S.Pawmo, S.Pawmot));
        m.B("tandemaus", "Family of Three", "Own a Maushold.", Have(S.Maushold));
        m.S("species100", "Paldea Researcher", "Own 100 different species.", SpeciesN(100));
        m.S("titan", "Path of Legends", "Own a Pokémon with the Titan Mark.", new Own(new F { Ribbon = "RibbonMarkTitan" }));
        m.S("dawn", "Early Riser", "Own a Pokémon with the Dawn Mark (caught at dawn).", new Own(new F { Ribbon = "RibbonMarkDawn" }));
        m.S("tera6", "Kaleidoscope", "Own Pokémon with 6 different Tera Types.", new OwnBy(F.Any, 6, pk => pk is ITeraType t ? (int)t.TeraType : -1));
        m.S("shiny1", "Paldean Sparkle", "Own a shiny Pokémon.", Shinies(1));
        m.S("paradox", "Out of Time", "Own a Paradox Pokémon.", new Own(new F { Paradox = true }));
        m.S("lv60", "Area Zero Ready", "Raise a Pokémon to level 60.", Level(60));
        m.S("catch200", "Outbreak Opportunist", "Catch 200 Pokémon.", CatchN(200));
        m.S("tauros", "Bull Market", "Own Paldean Tauros in 2 different breeds.", new OwnBy(new F { Species = new[] { (ushort)S.Tauros }, Extra = pk => pk.Form != 0 }, 2, ByForm));
        m.S("marks5", "Paldean Marks", "Own Pokémon with 5 different marks.", new Marks(5));
        m.S("hatched", "Picnic Basket Baby", "Own a Pokémon you hatched from an Egg.", new Own(new F { Hatched = true, OwnOT = true }));
        m.G("champion", "Champion Assessment", "Pass the Champion Assessment (Paldea Hall of Fame).", new Champion());
        m.G("box_legend", "Ride Legend", "Own Koraidon or Miraidon.", Have(S.Koraidon, S.Miraidon));
        m.G("ruinous", "Treasures of Ruin", "Own Wo-Chien, Chien-Pao, Ting-Lu and Chi-Yu.", Each(S.WoChien, S.ChienPao, S.TingLu, S.ChiYu));
        m.G("gholdengo", "999 Coins", "Own a Gholdengo.", Have(S.Gholdengo));
        m.G("tera18", "Every Colour of Crystal", "Own Pokémon with all 18 standard Tera Types.", new OwnBy(new F { Extra = pk => pk is ITeraType t && (byte)t.TeraType < 18 }, 18, pk => (int)((ITeraType)pk).TeraType));
        m.G("jumbo", "Jumbo Jackpot", "Own a Pokémon with the Jumbo Mark.", new Own(new F { Ribbon = "RibbonMarkJumbo" }));
        m.G("mini", "Mini Marvel", "Own a Pokémon with the Mini Mark.", new Own(new F { Ribbon = "RibbonMarkMini" }));
        m.G("lv100", "Paldean Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "Ten Paldean Stars", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", "Paldea Completionist", "Own 300 different species.", SpeciesN(300));
        m.G("paradox6", "Paradox Party", "Own 6 different Paradox Pokémon.", new Own(new F { Paradox = true }, 6, distinct: true));
        m.G("shiny_hatched", "Egg-cellent Luck", "Own a shiny Pokémon you hatched from an Egg.", new Own(new F { Shiny = true, Hatched = true, OwnOT = true }));
        m.G("money1m", "Paldean Tycoon", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", "Academy Valedictorian", "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("bug_champ", "Bug Bonanza", "Pass the Champion Assessment with a team of only Bug types.", new ChampionWith(new F { Types = new[] { T.Bug } }, 3));
        m.G("no_legends", "Commoner's Crown", "Pass the Champion Assessment with a full team of six and no legendary, mythical or Paradox Pokémon.", new ChampionWith(new F { NotSpecial = true }, 6));
        m.P("spiritomb108", "Malevolence Squared", "Own 108 Spiritomb.", new Own(Sp(S.Spiritomb), 108));
        m.P("all_starters", "I Choose ALL OF YOU", "Have a party of six different starter species (The Indigo Disk brings back the starters of every region).", new Team(new F { Starter = true }, 6, distinct: true));
        m.P("shiny25", "Paldean Starlight", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Paldean Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Flawless Paldean", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("shiny_paradox", "Shiny from Another Time", "Own a shiny Paradox Pokémon.", new Own(new F { Paradox = true, Shiny = true }));
        m.P("paradox_all", "Time Paradox", "Own 14 different Paradox Pokémon.", new Own(new F { Paradox = true }, 14, distinct: true));
        m.P("species400", "Paldea Professor", "Own 400 different species (The Teal Mask and The Indigo Disk help).", SpeciesN(400));
        m.B("species50", "Paldea Sightseer", "Own 50 different species.", SpeciesN(50));
        m.B("hours10", "Picnic Weekend", "Play for 10 hours.", new Hours(10));
        m.S("hours50", "Paldea Resident", "Play for 50 hours.", new Hours(50));
        m.S("gimmighoul", "Coin Chaser", "Own a Gimmighoul.", Have(S.Gimmighoul));
        return m.Done("Paldea Master");
    }

    private static AchievementSet? SvSet => All.FirstOrDefault(s => s.Id == "sv");

    // ================================================================== Legends: Z-A
    private static AchievementSet ZA()
    {
        var m = new Maker(new AchievementSet
        {
            Id = "za", Title = "Legends: Z-A", GameIds = new[] { "sw_za" }, Versions = new[] { GameVersion.ZA }, Context = EntityContext.Gen9a,
        });
        m.B("first_catch", "Lumiose Newcomer", "Catch your first Pokémon.", CatchN(1));
        m.B("za_starter", "Hotel Z Partner", "Own Chikorita, Tepig or Totodile (or an evolution).", Have(S.Chikorita, S.Bayleef, S.Meganium, S.Tepig, S.Pignite, S.Emboar, S.Totodile, S.Croconaw, S.Feraligatr));
        m.B("species25", "Wild Zone Wanderer", "Own 25 different species.", SpeciesN(25));
        m.B("catch50", "City Catcher", "Catch 50 Pokémon.", CatchN(50));
        m.B("alpha1", "Alpha in the City", "Own an alpha Pokémon.", new Own(new F { Alpha = true }));
        m.B("pichu", "Rooftop Runner", "Own a Pichu, Pikachu or Raichu.", Have(S.Pichu, S.Pikachu, S.Raichu));
        m.B("fletchling", "Tiny Robin", "Own a Fletchling, Fletchinder or Talonflame.", Have(S.Fletchling, S.Fletchinder, S.Talonflame));
        m.B("mega_capable", "Mega Potential", "Own a Pokémon that can Mega Evolve.", new Own(new F { MegaCapable = true }));
        m.B("lv25", "Z-A Royale Rookie", "Raise a Pokémon to level 25.", Level(25));
        m.B("money", "Café Hopper", "Have ₽100,000.", new Money(100_000));
        m.B("gastly", "Things That Go Bump", "Own a Gastly, Haunter or Gengar.", Have(S.Gastly, S.Haunter, S.Gengar));
        m.B("magikarp", "Fountain Fishing", "Own 5 Magikarp.", new Own(Sp(S.Magikarp), 5));
        m.S("species75", "Lumiose Researcher", "Own 75 different species.", SpeciesN(75));
        m.S("alpha10", "Alpha Wrangler", "Own 10 alpha Pokémon.", new Own(new F { Alpha = true }, 10));
        m.S("mega5", "Mega Line-Up", "Own 5 different species that can Mega Evolve.", new Own(new F { MegaCapable = true }, 5, distinct: true));
        m.S("flabebe", "Flower Shop", "Own Flabébé, Floette or Florges in 3 different colours.", new OwnBy(Sp(S.Flabébé, S.Floette, S.Florges), 3, ByForm));
        m.S("lucario", "Mega Aura", "Own a Lucario.", Have(S.Lucario));
        m.S("absol", "Disaster Foretold", "Own an Absol.", Have(S.Absol));
        m.S("shiny1", "Prism Glimmer", "Own a shiny Pokémon.", Shinies(1));
        m.S("lv50", "Royale Ranked", "Raise a Pokémon to level 50.", Level(50));
        m.S("catch200", "Wild Zone Regular", "Catch 200 Pokémon.", CatchN(200));
        m.S("pumpkaboo", "Pumpkin Patch", "Own Pumpkaboo or Gourgeist in 2 different sizes.", new OwnBy(Sp(S.Pumpkaboo, S.Gourgeist), 2, ByForm));
        m.S("honedge", "Sword in the Stone", "Own an Aegislash.", Have(S.Aegislash));
        m.S("eevee3", "Eevee Ensemble", "Own 3 different evolutions of Eevee.", new Own(Sp(S.Vaporeon, S.Jolteon, S.Flareon, S.Espeon, S.Umbreon, S.Leafeon, S.Glaceon, S.Sylveon), 3, distinct: true));
        m.G("zygarde", "Order of Lumiose", "Own Zygarde.", Have(S.Zygarde));
        m.G("alpha30", "Alpha Assembly", "Own 30 alpha Pokémon.", new Own(new F { Alpha = true }, 30));
        m.G("mega15", "Mega Collection", "Own 15 different species that can Mega Evolve.", new Own(new F { MegaCapable = true }, 15, distinct: true));
        m.G("eevee8", "All Eight Paths", "Own every evolution of Eevee.", Each(S.Vaporeon, S.Jolteon, S.Flareon, S.Espeon, S.Umbreon, S.Leafeon, S.Glaceon, S.Sylveon));
        m.G("flabebe5", "Full Bouquet", "Own Flabébé, Floette or Florges in all 5 colours.", new OwnBy(Sp(S.Flabébé, S.Floette, S.Florges), 5, ByForm));
        m.G("pumpkaboo4", "Every Size Fits", "Own Pumpkaboo or Gourgeist in all 4 sizes.", new OwnBy(Sp(S.Pumpkaboo, S.Gourgeist), 4, ByForm));
        m.G("lv100", "Lumiose Centurion", "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", "City Lights", "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species175", "Lumiose Completionist", "Own 175 different species.", SpeciesN(175));
        m.G("money1m", "Lumiose Real Estate", "Have ₽1,000,000.", new Money(1_000_000));
        m.G("dragon", "Dragon of the Boulevard", "Own a Garchomp or Dragonite.", Have(S.Garchomp, S.Dragonite));
        m.G("alpha_species", "Alpha Catalogue", "Own alpha Pokémon of 20 different species.", new Own(new F { Alpha = true }, 20, distinct: true));
        m.S("starter_final", "Fully Grown Partner", "Own Meganium, Emboar or Feraligatr.", Have(S.Meganium, S.Emboar, S.Feraligatr));
        m.G("jumbo", "Lumiose-Sized", "Own a Pokémon of the largest possible size.", new Own(new F { Jumbo = true }));
        m.G("mini", "Pocket Lumiose", "Own a Pokémon of the smallest possible size.", new Own(new F { Mini = true }));
        m.P("shiny_alpha", "Alpha Supernova", "Own a shiny alpha Pokémon.", new Own(new F { Alpha = true, Shiny = true }));
        m.P("mega_team", "Mega Squad", "Have a party of six different species that can Mega Evolve.", new Team(new F { MegaCapable = true }, 6, distinct: true));
        m.P("shiny25", "Lumiose Starlight", "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", "Royale Elite", "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", "Flawless Lumiosian", "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("alpha_team", "Alpha Pride", "Have a party of six alpha Pokémon.", new Team(new F { Alpha = true }, 6));
        m.P("species225", "Lumiose Professor", "Own 225 different species.", SpeciesN(225));
        m.B("species50", "Lumiose Sightseer", "Own 50 different species.", SpeciesN(50));
        m.B("hours10", "Lumiose Weekend", "Play for 10 hours.", new Hours(10));
        m.S("hours50", "Lumiose Resident", "Play for 50 hours.", new Hours(50));
        m.S("hawlucha", "Rooftop Luchador", "Own a Hawlucha.", Have(S.Hawlucha));
        m.P("shiny_megas", "Mega Sparkle", "Own shiny Pokémon of 5 different species that can Mega Evolve.", new Own(new F { MegaCapable = true, Shiny = true }, 5, distinct: true));
        return m.Done("Lumiose Master");
    }
}

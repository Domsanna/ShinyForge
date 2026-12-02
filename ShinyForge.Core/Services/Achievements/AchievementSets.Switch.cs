using PKHeX.Core;
using S = PKHeX.Core.Species;
using T = PKHeX.Core.MoveType;

namespace ShinyForge.Services.Achievements;

public static partial class AchievementSets
{
    private static F Regional(params S[] x) => new() { Species = x.Select(s => (ushort)s).ToArray(), Regional = true };
    /// <summary>Galarian Darumaka / Darmanitan (Darmanitan's Galarian forms are 2 and 3; form 1 is Unova's Zen Mode).</summary>
    private static F GalarZen => new() { Species = new[] { (ushort)S.Darumaka, (ushort)S.Darmanitan }, Regional = true, Extra = pk => pk.Species != (ushort)S.Darmanitan || pk.Form >= 2 };

    // ================================================================== Let's Go, Pikachu! / Let's Go, Eevee!
    private static AchievementSet LetsGo(bool p)
    {
        string N(string a, string b) => p ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("lgp", "lge"), Title = N("Let's Go, Pikachu!", "Let's Go, Eevee!"), GameIds = new[] { N("sw_lgp", "sw_lge") },
            Versions = new[] { p ? GameVersion.GP : GameVersion.GE }, Context = EntityContext.Gen7b,
        });
        m.B("first_catch", N("Let's Go!", "Let's Roll!"), "Catch your first Pokémon.", CatchN(1));
        m.B("species10", N("Pallet Pals", "Pallet Playmates"), "Own 10 different species.", SpeciesN(10));
        m.B("catch50", N("Combo Starter", "Combo Opener"), "Catch 50 Pokémon.", CatchN(50));
        m.B("nickname", N("Nickname Notary", "Nickname Registrar"), "Own a Pokémon with a nickname.", new Own(new F { Nicknamed = true }));
        m.B("bulbasaur", N("Cerulean Gift", "Cerulean House Guest"), "Own a Bulbasaur (or its evolutions).", Have(S.Bulbasaur, S.Ivysaur, S.Venusaur));
        m.B("charmander", N("Route 24 Flame", "Route 24 Ember"), "Own a Charmander (or its evolutions).", Have(S.Charmander, S.Charmeleon, S.Charizard));
        m.B("squirtle", N("Squad Leader", "Squirtle Squad Recruit"), "Own a Squirtle (or its evolutions).", Have(S.Squirtle, S.Wartortle, S.Blastoise));
        m.B("fossil", N("Cinnabar Lab Revival", "Cinnabar Lab Reunion"), "Own a fossil Pokémon.", new Own(new F { Fossil = true }));
        m.B("premier", N("Premier Treatment", "Premier Service"), "Own a Pokémon caught in a Premier Ball.", new Own(new F { Ball = Ball.Premier }));
        m.B("lv30", N("Partner Power", "Partner Pep"), "Raise a Pokémon to level 30.", Level(30));
        m.B("money", N("Celadon Department Store", "Celadon Shopping Spree"), "Have ₽100,000.", new Money(100_000));
        m.B("hours10", N("Weekend in Kanto", "Kanto Long Weekend"), "Play for 10 hours.", new Hours(10));
        m.B("same20", N("Combo Chain", "Combo Streak"), "Own 20 Pokémon of the same species.", new SameSpecies(F.Any, 20));
        m.B("ponyta", N("Galloping Kanto", "Kanto Gallop"), "Own a Ponyta or Rapidash.", Have(S.Ponyta, S.Rapidash));
        if (p)
        {
            m.B("pikachu5", "Pika Pals", "Own 5 Pikachu.", new Own(Sp(S.Pikachu), 5));
            m.B("oddish", "Weed Whacker", "Own an Oddish, Gloom or Vileplume - only Let's Go, Pikachu! has them.", Have(S.Oddish, S.Gloom, S.Vileplume));
            m.B("mankey", "Monkey Business", "Own a Mankey or Primeape - a Let's Go, Pikachu! exclusive.", Have(S.Mankey, S.Primeape));
            m.S("growlithe", "Fire Department", "Own a Growlithe - a Let's Go, Pikachu! exclusive.", Have(S.Growlithe));
            m.S("scyther", "Safari Blade", "Own a Scyther - a Let's Go, Pikachu! exclusive.", Have(S.Scyther));
            m.S("alolan_grimer", "Technicolour Sludge", "Own an Alolan Grimer or Muk - only Let's Go, Pikachu! has them.", new Own(Regional(S.Grimer, S.Muk)));
            m.G("p_exclusives", "Pikachu's Picks", "Own Vileplume, Primeape, Growlithe, Muk, Sandslash and Scyther - Let's Go, Pikachu!'s own Pokémon.",
                Each(S.Vileplume, S.Primeape, S.Growlithe, S.Muk, S.Sandslash, S.Scyther));
            m.G("pikachu85", "Following in His Footsteps", "Raise a Pikachu to level 85.", new Own(new F { Species = new[] { (ushort)S.Pikachu }, MinLevel = 85 }));
            m.G("shiny_pika", "Thunder Sparkle", "Own a shiny Pikachu or Raichu.", new Own(ShinyOf(S.Pikachu, S.Raichu)));
        }
        else
        {
            m.B("eevee5", "Fluff Pile", "Own 5 Eevee.", new Own(Sp(S.Eevee), 5));
            m.B("bellsprout", "Bell Ringer", "Own a Bellsprout, Weepinbell or Victreebel - only Let's Go, Eevee! has them.", Have(S.Bellsprout, S.Weepinbell, S.Victreebel));
            m.B("meowth", "Pay Day", "Own a Meowth - a Let's Go, Eevee! exclusive.", Have(S.Meowth));
            m.S("vulpix", "Six Tails", "Own a Vulpix or Ninetales - a Let's Go, Eevee! exclusive.", Have(S.Vulpix, S.Ninetales));
            m.S("pinsir", "Pincer Grip", "Own a Pinsir - a Let's Go, Eevee! exclusive.", Have(S.Pinsir));
            m.S("alolan_meowth", "Alolan Aristocat", "Own an Alolan Meowth or Persian - only Let's Go, Eevee! has them.", new Own(Regional(S.Meowth, S.Persian)));
            m.G("e_exclusives", "Eevee's Picks", "Own Victreebel, Meowth, Ninetales, Weezing, Arbok and Pinsir - Let's Go, Eevee!'s own Pokémon.",
                Each(S.Victreebel, S.Meowth, S.Ninetales, S.Weezing, S.Arbok, S.Pinsir));
            m.G("eevee85", "Fluffy Footsteps", "Raise an Eevee to level 85.", new Own(new F { Species = new[] { (ushort)S.Eevee }, MinLevel = 85 }));
            m.G("shiny_vulpix", "Fox Fire Sparkle", "Own a shiny Vulpix or Ninetales.", new Own(ShinyOf(S.Vulpix, S.Ninetales)));
        }
        m.S("species75", N("Professor Oak's Helper", "Professor Oak's Assistant"), "Own 75 different species.", SpeciesN(75));
        m.S("catch300", N("Catch Combo King", "Catch Combo Queen"), "Catch 300 Pokémon.", CatchN(300));
        m.S("lv50", N("Kanto Veteran", "Kanto Regular"), "Raise a Pokémon to level 50.", Level(50));
        m.S("snorlax", N("Snorlax Is Blocking the Way", "Snorlax Is Still Asleep"), "Own a Snorlax.", Have(S.Snorlax));
        m.S("lapras", N("Lapras Lift", "Lapras Ferry"), "Own a Lapras.", Have(S.Lapras));
        m.S("shiny1", N("Let's Glow!", "Let's Shine!"), "Own a shiny Pokémon.", Shinies(1));
        m.S("alolan3", N("Alolan Exchange", "Alolan Trade-Off"), "Own 3 different Alolan-form Pokémon.", new Own(new F { Regional = true }, 3, distinct: true));
        m.S("av", N("Candy Crusher", "Candy Cruncher"), "Own a Pokémon with all its Awakening Values maxed out.", new Own(new F { MaxAvs = true }));
        m.S("friend", N("Best Buds", "Best Pals"), "Max out a Pokémon's friendship.", new Own(new F { MaxFriendship = true }));
        m.S("eevee3", N("Eevee's Three Paths", "Three Fluffy Futures"), "Own Vaporeon, Jolteon and Flareon.", Each(S.Vaporeon, S.Jolteon, S.Flareon));
        m.S("money1m", N("Game Corner Fortune", "Game Corner Jackpot"), "Have ₽1,000,000.", new Money(1_000_000));
        m.S("hours50", N("Kanto Resident", "Kanto Local"), "Play for 50 hours.", new Hours(50));
        m.S("dragon", N("Dragon Dancer", "Dragon Rider"), "Own a Dragonite.", Have(S.Dragonite));
        m.S("ditto", N("Copy That", "Carbon Copy"), "Own a Ditto.", Have(S.Ditto));
        m.S("gyarados", N("Splash to Smash", "From Splash to Rage"), "Own a Gyarados.", Have(S.Gyarados));
        m.G("species130", N("Kanto Catalogue", "Kanto Compendium"), "Own 130 different species.", SpeciesN(130));
        m.G("birds", N("Three Birds, One Trainer", "Feathered Trio"), "Own Articuno, Zapdos and Moltres.", Each(S.Articuno, S.Zapdos, S.Moltres));
        m.G("mewtwo", N("Psychic Showdown", "Cerulean Cave Clash"), "Own Mewtwo.", Have(S.Mewtwo));
        m.G("lucky_star", N("Lucky Star", "Wishing Star"), "Own a shiny Staryu or Starmie.", new Own(ShinyOf(S.Staryu, S.Starmie)));
        m.G("shiny10", N("Glittering Kanto", "Kanto Glitterati"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("lv100", N("Kanto Centurion", "Kanto Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("jumbo", N("Larger than Life", "Supersized"), "Own a Pokémon of the biggest possible size.", new Own(new F { Jumbo = true }));
        m.G("mini", N("Pocket-Sized", "Fun-Sized"), "Own a Pokémon of the smallest possible size.", new Own(new F { Mini = true }));
        m.G("alolan_all", N("Alolan Expedition", "Alolan Odyssey"), "Own 8 different Alolan-form Pokémon.", new Own(new F { Regional = true }, 8, distinct: true));
        m.G("shiny_master", N("Master Ball Moment", "Master Ball Miracle"), "Own a shiny Pokémon caught in a Master Ball.", new Own(new F { Shiny = true, Ball = Ball.Master }));
        m.G("shiny_dragonite", N("Dragon Glow", "Dragon Gleam"), "Own a shiny Dratini, Dragonair or Dragonite.", new Own(ShinyOf(S.Dratini, S.Dragonair, S.Dragonite)));
        m.G("hours150", N("Kanto Lifer", "Kanto Lifetime"), "Play for 150 hours.", new Hours(150));
        m.G("shiny_eevee", N("Shiny Fluff", "Glimmering Fluff"), "Own a shiny Eevee, Vaporeon, Jolteon or Flareon.", new Own(ShinyOf(S.Eevee, S.Vaporeon, S.Jolteon, S.Flareon)));
        m.G("legends", N("Kanto Legend Keeper", "Kanto Legend Warden"), "Own Articuno, Zapdos, Moltres and Mewtwo, all caught by you.", new OwnEach(
            new F { Species = new[] { (ushort)S.Articuno }, OwnOT = true }, new F { Species = new[] { (ushort)S.Zapdos }, OwnOT = true },
            new F { Species = new[] { (ushort)S.Moltres }, OwnOT = true }, new F { Species = new[] { (ushort)S.Mewtwo }, OwnOT = true }));
        m.P("shiny30", N("Combo Shine Collector", "Combo Shine Hoarder"), "Own 30 shiny Pokémon.", Shinies(30));
        m.P("team100", N("Master Trainer Material", "Master Trainer Calibre"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("av_team", N("Sweet Tooth Squad", "Candy Crew"), "Have a party of six Pokémon with every Awakening Value maxed out.", new Team(new F { MaxAvs = true }, 6));
        m.P("shiny_birds", N("Bird Brilliance", "Brilliant Plumage"), "Own a shiny Articuno, Zapdos or Moltres.", new Own(ShinyOf(S.Articuno, S.Zapdos, S.Moltres)));
        m.P("iv6", N("Flawless Kantonian", "Pristine Kantonian"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("same100", N("Clone Army", "Copy-Paste Platoon"), "Own 100 Pokémon of the same species.", new SameSpecies(F.Any, 100));
        m.P("shiny_species50", N("Shiny Kanto", "Kanto in Colour"), "Own shiny Pokémon of 50 different species.", new Own(AnyShiny, 50, distinct: true));
        return m.Done(N("Let's Go, Pikachu! Master", "Let's Go, Eevee! Master"));
    }

    // ================================================================== Sword / Shield
    private static AchievementSet SwordShield(bool sw)
    {
        string N(string a, string b) => sw ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("sword", "shield"), Title = N("Pokémon Sword", "Pokémon Shield"), GameIds = new[] { N("sw_sword", "sw_shield") },
            Versions = new[] { sw ? GameVersion.SW : GameVersion.SH }, Context = EntityContext.Gen8, ChampionRibbon = "RibbonChampionGalar", HasBadges = true,
        });
        m.B("first_catch", N("Postwick Beginnings", "Postwick Origins"), "Catch your first Pokémon.", CatchN(1));
        m.B("badge1", N("Turffield Triumph", "Milo Mowed Down"), "Earn your first Gym Badge.", new Badges(1));
        m.B("wooloo", N("Wool Gathering", "Woolly Flock"), "Own 5 Wooloo or Dubwool.", new Own(Sp(S.Wooloo, S.Dubwool), 5));
        m.B("galar_starter", N("Hop's Rival", "Leon's Gift"), "Own Grookey, Scorbunny or Sobble (or an evolution).", Have(S.Grookey, S.Thwackey, S.Rillaboom, S.Scorbunny, S.Raboot, S.Cinderace, S.Sobble, S.Drizzile, S.Inteleon));
        m.B("mark", N("Marked for Greatness", "Marked Out"), "Own a Pokémon with a mark.", new Own(new F { AnyMark = true }));
        m.B("species25", N("Wild Area Wanderer", "Wild Area Rambler"), "Own 25 different species.", SpeciesN(25));
        m.B("catch50", N("Camper", "Tent Pitcher"), "Catch 50 Pokémon.", CatchN(50));
        m.B("galarian", N("Galarian Getaway", "Galarian Break"), "Own a Galarian-form Pokémon.", new Own(new F { Regional = true }));
        m.B("lv30", N("Motostoke Contender", "Motostoke Hopeful"), "Raise a Pokémon to level 30.", Level(30));
        m.B("corviknight", N("Flying Taxi", "Corvi Cab"), "Own a Corviknight.", Have(S.Corviknight));
        m.B("money", N("Wyndon Window Shopper", "Wyndon Browser"), "Have ₽100,000.", new Money(100_000));
        m.B("dream", N("Dream Catcher", "Sweet Dreams"), "Own a Pokémon caught in a Dream Ball.", new Own(new F { Ball = Ball.Dream }));
        if (sw)
        {
            m.B("farfetchd", "Leek Squire", "Own a Galarian Farfetch'd or Sirfetch'd - a Sword version exclusive.", new Own(Regional(S.Farfetchd, S.Sirfetchd)));
            m.B("rufflet", "Eagle Eyed", "Own a Rufflet or Braviary - a Sword version exclusive.", Have(S.Rufflet, S.Braviary));
            m.S("darmanitan", "Zen Snowball", "Own a Galarian Darumaka or Darmanitan - a Sword version exclusive.", new Own(GalarZen));
            m.S("deino", "Three Heads Are Better", "Own a Deino, Zweilous or Hydreigon - a Sword version exclusive.", Have(S.Deino, S.Zweilous, S.Hydreigon));
            m.S("jangmoo", "Scale Rattle", "Own a Jangmo-o, Hakamo-o or Kommo-o - a Sword version exclusive.", Have(S.Jangmoo, S.Hakamoo, S.Kommoo));
            m.G("box_legend", "Crowned Sword", "Own Zacian.", Have(S.Zacian));
            m.G("sw_exclusives", "Sword's Arsenal", "Own Sirfetch'd, Galarian Darmanitan, Hydreigon, Kommo-o and Braviary - Sword's own Pokémon.",
                new OwnEach(Sp(S.Sirfetchd), GalarZen.With(f => new F { Species = new[] { (ushort)S.Darmanitan }, Regional = true, Extra = f.Extra }), Sp(S.Hydreigon), Sp(S.Kommoo), Sp(S.Braviary)));
            m.G("type_champ", "Bea's Disciple", "Enter the Hall of Fame with a team of only Fighting types.", new ChampionWith(new F { Types = new[] { T.Fighting } }, 3));
        }
        else
        {
            m.B("ponyta", "Unicorn Sighting", "Own a Galarian Ponyta or Rapidash - a Shield version exclusive.", new Own(Regional(S.Ponyta, S.Rapidash)));
            m.B("vullaby", "Bone Collector", "Own a Vullaby or Mandibuzz - a Shield version exclusive.", Have(S.Vullaby, S.Mandibuzz));
            m.S("cursola", "Coral Curse", "Own a Galarian Corsola or Cursola - a Shield version exclusive.", new Own(Regional(S.Corsola, S.Cursola)));
            m.S("larvitar", "Mountain Mover", "Own a Larvitar, Pupitar or Tyranitar - a Shield version exclusive.", Have(S.Larvitar, S.Pupitar, S.Tyranitar));
            m.S("goomy", "Slime Time", "Own a Goomy, Sliggoo or Goodra - a Shield version exclusive.", Have(S.Goomy, S.Sliggoo, S.Goodra));
            m.G("box_legend", "Crowned Shield", "Own Zamazenta.", Have(S.Zamazenta));
            m.G("sh_exclusives", "Shield's Bulwark", "Own Galarian Rapidash, Cursola, Tyranitar, Goodra and Mandibuzz - Shield's own Pokémon.",
                new OwnEach(Regional(S.Rapidash), Sp(S.Cursola), Sp(S.Tyranitar), Sp(S.Goodra), Sp(S.Mandibuzz)));
            m.G("type_champ", "Allister's Apprentice", "Enter the Hall of Fame with a team of only Ghost types.", new ChampionWith(new F { Types = new[] { T.Ghost } }, 3));
        }
        m.S("badge4", N("Stow-on-Side Survivor", "Stow-on-Side Standout"), "Earn 4 Gym Badges.", new Badges(4));
        m.S("species100", N("Galar Researcher", "Galar Naturalist"), "Own 100 different species.", SpeciesN(100));
        m.S("gmax", N("Gigantic!", "Colossal!"), "Own a Pokémon with the Gigantamax Factor.", new Own(new F { Gmax = true }));
        m.S("dynamax", N("Max Candy Fan", "Max Soup Sipper"), "Own a Pokémon at Dynamax Level 10.", new Own(new F { MaxDynamax = true }));
        m.S("toxtricity", N("Amped or Low Key", "Both Keys"), "Own Toxtricity in both forms.", new OwnBy(Sp(S.Toxtricity), 2, ByForm));
        m.S("shiny1", N("Galarian Glimmer", "Galarian Gleam"), "Own a shiny Pokémon.", Shinies(1));
        m.S("marks5", N("Mark Collector", "Mark Gatherer"), "Own Pokémon with 5 different marks.", new Marks(5));
        m.S("curry", N("Curry Connoisseur", "Curry Critic"), "Own a Pokémon with the Curry Mark.", new Own(new F { Ribbon = "RibbonMarkCurry" }));
        m.S("fishing", N("Reel Deal", "Hooked"), "Own a Pokémon with the Fishing Mark.", new Own(new F { Ribbon = "RibbonMarkFishing" }));
        m.S("lv60", N("Hammerlocke Hero", "Hammerlocke Hopeful"), "Raise a Pokémon to level 60.", Level(60));
        m.S("galarian4", N("Galarian Gallery", "Galarian Exhibit"), "Own 4 different Galarian-form Pokémon.", new Own(new F { Regional = true }, 4, distinct: true));
        m.S("catch200", N("Raid Den Regular", "Raid Den Resident"), "Catch 200 Pokémon.", CatchN(200));
        m.G("badge8", N("Galar Gym Challenge", "Galar Gym Gauntlet"), "Earn all 8 Gym Badges.", new Badges(8));
        m.G("champion", N("Undisputed Champion", "Leon Toppled"), "Defeat Leon and enter the Hall of Fame.", new Champion());
        m.G("eternatus", N("Darkest Day", "Darkest Night"), "Own Eternatus.", Have(S.Eternatus));
        m.G("tower", N("Battle Tower Master", "Battle Tower Ace"), "Own a Pokémon with the Tower Master Ribbon.", new Own(new F { Ribbon = "RibbonTowerMaster" }));
        m.G("gmax10", N("Gigantamax Gallery", "Gigantamax Museum"), "Own 10 different Gigantamax-capable species.", new Own(new F { Gmax = true }, 10, distinct: true));
        m.G("rare_mark", N("Rare Find", "Rarity"), "Own a Pokémon with the Rare Mark.", new Own(new F { Ribbon = "RibbonMarkRare" }));
        m.G("square", N("Square Deal", "Squared Away"), "Own a square shiny.", new Own(new F { Square = true }));
        m.G("masuda", N("Masuda's Method", "International Hatch"), "Own a shiny Pokémon you hatched from an Egg.", new Own(new F { Shiny = true, Hatched = true, OwnOT = true }));
        m.G("alcremie", N("Sweet Spinner", "Cream Twirler"), "Own Alcremie in 5 different cream flavours.", new OwnBy(Sp(S.Alcremie), 5, ByForm));
        m.G("lv100", N("Galar Centurion", "Galar Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Ten Stars of Galar", "Ten Shields of Light"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", N("Galar Completionist", "Galar Cataloguer"), "Own 300 different species.", SpeciesN(300));
        m.G("marks15", N("Mark Museum", "Mark Archive"), "Own Pokémon with 15 different marks.", new Marks(15));
        m.G("money1m", N("Rose Tower Fortune", "Rose Tower Riches"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", N("Galar Grit", "Galar Guts"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.P("alcremie_all", N("Every Sweet Swirl", "Full Dessert Menu"), "Own Alcremie in all 9 cream flavours.", new OwnBy(Sp(S.Alcremie), 9, ByForm));
        m.P("marks30", N("Marked Legacy", "Marked History"), "Own Pokémon with 30 different marks.", new Marks(30));
        m.P("shiny25", N("Galar Starlight", "Galar Moonlight"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Galar Elite", "Galar Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Flawless Galarian", "Pristine Galarian"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("gmax_team", N("Gigantamax Squad", "Gigantamax Wall"), "Have a party of six Pokémon with the Gigantamax Factor.", new Team(new F { Gmax = true }, 6));
        m.P("shiny_marked", N("Marked Sparkle", "Marked Shimmer"), "Own a shiny Pokémon with a mark.", new Own(new F { Shiny = true, AnyMark = true }));
        m.P("galar_mono", N("One-Type Wonder", "Single-Minded Champion"), "Enter the Hall of Fame with a team of six Pokémon that all share one type.", new ChampionMonotype(6));
        return m.Done(N("Sword Master", "Shield Master"));
    }

    // ================================================================== Brilliant Diamond / Shining Pearl
    private static AchievementSet BDSP(bool bd)
    {
        string N(string a, string b) => bd ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("bd", "sp"), Title = N("Brilliant Diamond", "Shining Pearl"), GameIds = new[] { N("sw_bd", "sw_sp") },
            Versions = new[] { bd ? GameVersion.BD : GameVersion.SP }, Context = EntityContext.Gen8b, ChampionRibbon = "RibbonChampionSinnoh",
        });
        m.B("first_catch", N("Twinleaf Trailblazer", "Twinleaf Trekker"), "Catch your first Pokémon.", CatchN(1));
        m.B("sinnoh_starter", N("Rowan's Briefcase", "Lake Verity Rescue"), "Own Turtwig, Chimchar or Piplup (or an evolution).", Have(S.Turtwig, S.Grotle, S.Torterra, S.Chimchar, S.Monferno, S.Infernape, S.Piplup, S.Prinplup, S.Empoleon));
        m.B("bidoof", N("Bidoof Appreciation Society", "Bidoof Fan Club"), "Own a Bidoof or Bibarel.", Have(S.Bidoof, S.Bibarel));
        m.B("species25", N("Sinnoh Tourist", "Sinnoh Visitor"), "Own 25 different species.", SpeciesN(25));
        m.B("species50", N("Sinnoh Sightseer", "Sinnoh Stargazer"), "Own 50 different species.", SpeciesN(50));
        m.B("catch50", N("Underground Explorer", "Underground Spelunker"), "Catch 50 Pokémon.", CatchN(50));
        m.B("lv30", N("Veilstone Vanguard", "Veilstone Victor"), "Raise a Pokémon to level 30.", Level(30));
        m.B("shellos", N("Sea Slug Spotter", "Sea Slug Seeker"), "Own Shellos or Gastrodon.", Have(S.Shellos, S.Gastrodon));
        m.B("burmy", N("Cloak Room", "Cloak and Dagger"), "Own a Burmy.", Have(S.Burmy));
        m.B("luxury", N("Living Large", "Pearl of Luxury"), "Own a Pokémon caught in a Luxury Ball.", new Own(new F { Ball = Ball.Luxury }));
        m.B("money", N("Jubilife Savings", "Jubilife Nest Egg"), "Have ₽100,000.", new Money(100_000));
        m.B("hours10", N("A Weekend in Sinnoh", "Sinnoh Long Weekend"), "Play for 10 hours.", new Hours(10));
        m.B("fossil", N("Fossil Digger", "Fossil Finder"), "Own a Pokémon revived from a fossil.", new Own(new F { Fossil = true }));
        m.B("pachirisu", N("Squirrel Spotter", "Squirrel Watcher"), "Own a Pachirisu.", Have(S.Pachirisu));
        if (bd)
        {
            m.B("stunky", "Skunk Works", "Own a Stunky or Skuntank - only Brilliant Diamond has them.", Have(S.Stunky, S.Skuntank));
            m.B("murkrow", "Murder of Crows", "Own a Murkrow or Honchkrow - a Brilliant Diamond exclusive.", Have(S.Murkrow, S.Honchkrow));
            m.S("larvitar", "Pupa to Tyrant", "Own a Larvitar, Pupitar or Tyranitar - a Brilliant Diamond exclusive.", Have(S.Larvitar, S.Pupitar, S.Tyranitar));
            m.S("gligar", "Fang Scorpion", "Own a Gligar or Gliscor - a Brilliant Diamond exclusive.", Have(S.Gligar, S.Gliscor));
            m.G("box_legend", "Temporal Diamond", "Own Dialga.", Have(S.Dialga));
            m.G("bd_exclusives", "Diamond Cut", "Own Skuntank, Honchkrow, Tyranitar, Gliscor and Scizor - Brilliant Diamond's own Pokémon.", Each(S.Skuntank, S.Honchkrow, S.Tyranitar, S.Gliscor, S.Scizor));
            m.G("beasts", "Burned Tower Trio", "Own Raikou, Entei and Suicune - Ramanas Park's beasts are Brilliant Diamond's.", Each(S.Raikou, S.Entei, S.Suicune));
            m.G("hooh", "Rainbow Feather", "Own Ho-Oh - Ramanas Park's Ho-Oh is Brilliant Diamond's.", Have(S.HoOh));
            m.G("type_champ", "Steel Resolve", "Enter the Hall of Fame with a team of only Steel types.", new ChampionWith(new F { Types = new[] { T.Steel } }, 3));
        }
        else
        {
            m.B("glameow", "Cat Burglar", "Own a Glameow or Purugly - only Shining Pearl has them.", Have(S.Glameow, S.Purugly));
            m.B("misdreavus", "Wailing Wisp", "Own a Misdreavus or Mismagius - a Shining Pearl exclusive.", Have(S.Misdreavus, S.Mismagius));
            m.S("bagon", "Dream of Flight", "Own a Bagon, Shelgon or Salamence - a Shining Pearl exclusive.", Have(S.Bagon, S.Shelgon, S.Salamence));
            m.S("spheal", "Ball Roll", "Own a Spheal, Sealeo or Walrein.", Have(S.Spheal, S.Sealeo, S.Walrein));
            m.G("box_legend", "Spatial Pearl", "Own Palkia.", Have(S.Palkia));
            m.G("sp_exclusives", "Pearl Polish", "Own Purugly, Mismagius, Salamence and Ursaring - Shining Pearl's own Pokémon.", Each(S.Purugly, S.Mismagius, S.Salamence, S.Ursaring));
            m.G("birds", "Legendary Birds of Ramanas", "Own Articuno, Zapdos and Moltres - Ramanas Park's birds are Shining Pearl's.", Each(S.Articuno, S.Zapdos, S.Moltres));
            m.G("lugia", "Silver Feather", "Own Lugia - Ramanas Park's Lugia is Shining Pearl's.", Have(S.Lugia));
            m.G("type_champ", "Tidal Resolve", "Enter the Hall of Fame with a team of only Water types.", new ChampionWith(new F { Types = new[] { T.Water } }, 3));
        }
        m.S("species100", N("Sinnoh Researcher", "Sinnoh Naturalist"), "Own 100 different species.", SpeciesN(100));
        m.S("shellos_both", N("Both Seas", "East Meets West"), "Own Shellos or Gastrodon in both forms.", new OwnBy(Sp(S.Shellos, S.Gastrodon), 2, ByForm));
        m.S("burmy3", N("Three Cloaks", "Full Wardrobe"), "Own Burmy or Wormadam in all 3 cloaks.", new OwnBy(Sp(S.Burmy, S.Wormadam), 3, ByForm));
        m.S("spiritomb", N("Odd Keystone", "Hallowed Tower"), "Own a Spiritomb.", Have(S.Spiritomb));
        m.S("lake", N("Lake Guardian", "Lakeside Legend"), "Own Uxie, Mesprit or Azelf.", Have(S.Uxie, S.Mesprit, S.Azelf));
        m.S("shiny1", N("Sinnoh Sparkle", "Sinnoh Shimmer"), "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", N("Snowpoint Survivor", "Snowpoint Sentinel"), "Raise a Pokémon to level 60.", Level(60));
        m.S("hours50", N("Sinnoh Resident", "Sinnoh Local"), "Play for 50 hours.", new Hours(50));
        m.S("catch200", N("Grand Underground Regular", "Grand Underground Resident"), "Catch 200 Pokémon.", CatchN(200));
        m.S("catch500", N("Grand Underground Glutton", "Grand Underground Gourmand"), "Catch 500 Pokémon.", CatchN(500));
        m.S("friend", N("Amity Square", "Amity Square Regular"), "Max out a Pokémon's friendship.", new Own(new F { MaxFriendship = true }));
        m.S("hidden", N("Hideaway Hidden Ability", "Hideaway Secret"), "Own a Pokémon with its Hidden Ability.", new Own(new F { HiddenAbility = true }));
        m.G("champion", N("Sinnoh Champion", "Cynthia Surpassed"), "Defeat Cynthia and enter the Hall of Fame.", new Champion());
        m.G("lakes", N("Lake Trio", "Spirits of the Lakes"), "Own Uxie, Mesprit and Azelf.", Each(S.Uxie, S.Mesprit, S.Azelf));
        m.G("giratina", N("Turnback Cave", "Distortion Seeker"), "Own Giratina.", Have(S.Giratina));
        m.G("unown", N("Solaceon Scholar", "Solaceon Linguist"), "Own 10 different Unown.", new OwnBy(Sp(S.Unown), 10, ByForm));
        m.G("cynthia", N("Celestica Cultural Appropriation", "Champion Cosplay"), "Have a party of Spiritomb, Lucario, Roserade, Togekiss, Garchomp and either Milotic or Arcanine.",
            new TeamHas(Sp(S.Spiritomb), Sp(S.Lucario), Sp(S.Roserade), Sp(S.Togekiss), Sp(S.Garchomp), Sp(S.Milotic, S.Arcanine)));
        m.G("damned", N("Legion of the Damned", "Legion of the Lost"), "Have a party that includes Giratina, Flareon and Kabutops.", new TeamHas(Sp(S.Giratina), Sp(S.Flareon), Sp(S.Kabutops)));
        m.G("lv100", N("Sinnoh Centurion", "Sinnoh Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Ten Brilliant Diamonds", "Ten Shining Pearls"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", N("National Dex Hunter", "National Dex Tracker"), "Own 300 different species.", SpeciesN(300));
        m.G("ramanas", N("Ramanas Park", "Ramanas Gardens"), "Own 10 different legendary Pokémon.", new Own(new F { Legendary = true }, 10, distinct: true));
        m.G("money1m", N("Pastoria Patron", "Pastoria Benefactor"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", N("Sinnoh Iron Will", "Sinnoh Steel Nerve"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("hours150", N("Sinnoh Lifer", "Sinnoh Lifetime"), "Play for 150 hours.", new Hours(150));
        m.G("rotom", N("Appliance Overload", "Haunted Appliances"), "Own Rotom in all 6 forms.", new OwnBy(Sp(S.Rotom), 6, ByForm));
        m.G("shiny_starter", N("Starter Sparkle", "Starter Shine"), "Own a shiny Sinnoh starter (or its evolution).", new Own(ShinyOf(S.Turtwig, S.Grotle, S.Torterra, S.Chimchar, S.Monferno, S.Infernape, S.Piplup, S.Prinplup, S.Empoleon)));
        m.P("gods", N("Champion of the Gods", "Hall of the Gods"), "Have a party that includes Arceus, Pidgeot and Omastar.", new TeamHas(Sp(S.Arceus), Sp(S.Pidgeot), Sp(S.Omastar)));
        m.P("unown_all", N("Unown Linguist", "Unown Lexicon"), "Own all 28 forms of Unown.", new OwnBy(Sp(S.Unown), 28, ByForm));
        m.P("species440", N("Sinnoh's National Dex", "Sinnoh's Full Archive"), "Own 440 different species.", SpeciesN(440));
        m.P("shiny25", N("Diamond Dust", "Pearl Dust"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Sinnoh Elite", "Sinnoh Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Flawless Sinnohan", "Pristine Sinnohan"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("legends20", N("Legend Archive", "Legend Vault"), "Own 20 different legendary Pokémon.", new Own(new F { Legendary = true }, 20, distinct: true));
        m.P("shiny_spiritomb", N("Haunting Glow", "Haunting Gleam"), "Own a shiny Spiritomb.", new Own(ShinyOf(S.Spiritomb)));
        return m.Done(N("Brilliant Diamond Master", "Shining Pearl Master"));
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
    private static readonly S[] Ancients = { S.GreatTusk, S.ScreamTail, S.BruteBonnet, S.FlutterMane, S.SlitherWing, S.SandyShocks, S.RoaringMoon };
    private static readonly S[] Futures = { S.IronTreads, S.IronBundle, S.IronHands, S.IronJugulis, S.IronMoth, S.IronThorns, S.IronValiant };

    private static AchievementSet ScarletViolet(bool sl)
    {
        string N(string a, string b) => sl ? a : b;
        var m = new Maker(new AchievementSet
        {
            Id = N("scarlet", "violet"), Title = N("Pokémon Scarlet", "Pokémon Violet"), GameIds = new[] { N("sw_scarlet", "sw_violet") },
            Versions = new[] { sl ? GameVersion.SL : GameVersion.VL }, Context = EntityContext.Gen9, ChampionRibbon = "RibbonChampionPaldea",
        });
        m.B("first_catch", N("Cabo Poco Kickoff", "Cabo Poco Liftoff"), "Catch your first Pokémon.", CatchN(1));
        m.B("paldea_starter", N("Nemona's Rival", "Nemona's Sparring Partner"), "Own Sprigatito, Fuecoco or Quaxly (or an evolution).", Have(S.Sprigatito, S.Floragato, S.Meowscarada, S.Fuecoco, S.Crocalor, S.Skeledirge, S.Quaxly, S.Quaxwell, S.Quaquaval));
        m.B("lechonk", N("Pork Chop", "Hog Wild"), "Own a Lechonk.", Have(S.Lechonk));
        m.B("species25", N("Paldea Tourist", "Paldea Visitor"), "Own 25 different species.", SpeciesN(25));
        m.B("species50", N("Paldea Sightseer", "Paldea Stargazer"), "Own 50 different species.", SpeciesN(50));
        m.B("catch50", N("Ball Juggler", "Ball Spinner"), "Catch 50 Pokémon.", CatchN(50));
        m.B("tera", N("Terastal Debut", "Crystal Debut"), "Own a Pokémon whose Tera Type differs from its own types.", new Own(new F { Extra = pk => pk is ITeraType t && PersonalTable.SV.GetFormEntry(pk.Species, pk.Form) is var p && (byte)t.TeraType != p.Type1 && (byte)t.TeraType != p.Type2 && (byte)t.TeraType < 18 }));
        m.B("mark", N("Marked Paldean", "Paldean Insignia"), "Own a Pokémon with a mark.", new Own(new F { AnyMark = true }));
        m.B("lv30", N("Treasure Hunt Underway", "Treasure Hunt Begun"), "Raise a Pokémon to level 30.", Level(30));
        m.B("smoliv", N("Olive Branch", "Olive Oil"), "Own a Smoliv, Dolliv or Arboliva.", Have(S.Smoliv, S.Dolliv, S.Arboliva));
        m.B("money", N("Mesagoza Shopper", "Mesagoza Spender"), "Have ₽100,000.", new Money(100_000));
        m.B("pawmi", N("Paw Patrol", "Paw Power"), "Own a Pawmi, Pawmo or Pawmot.", Have(S.Pawmi, S.Pawmo, S.Pawmot));
        m.B("tandemaus", N("Family of Three", "Family of Four"), "Own a Maushold.", Have(S.Maushold));
        m.B("hours10", N("Picnic Weekend", "Picnic Getaway"), "Play for 10 hours.", new Hours(10));
        if (sl)
        {
            m.B("larvitar", "Rock Skin", "Own a Larvitar, Pupitar or Tyranitar - a Scarlet version exclusive.", Have(S.Larvitar, S.Pupitar, S.Tyranitar));
            m.B("drifloon", "Balloon Ride", "Own a Drifloon or Drifblim - a Scarlet version exclusive.", Have(S.Drifloon, S.Drifblim));
            m.S("armarouge", "Auspicious Armour", "Own an Armarouge - Scarlet's Charcadet evolution.", Have(S.Armarouge));
            m.S("stonjourner", "Standing Stone", "Own a Stonjourner - a Scarlet version exclusive.", Have(S.Stonjourner));
            m.S("paradox3", "Echoes of the Past", "Own 3 different ancient Paradox Pokémon.", new Own(Sp(Ancients), 3, distinct: true));
            m.G("box_legend", "Winged King", "Own Koraidon.", Have(S.Koraidon));
            m.G("paradox_line", "Professor Sada's Research", "Own Great Tusk, Scream Tail, Brute Bonnet, Flutter Mane, Slither Wing, Sandy Shocks and Roaring Moon.", Each(Ancients));
            m.G("indigo", "Legends of the Past", "Own Gouging Fire and Raging Bolt (The Indigo Disk).", Each(S.GougingFire, S.RagingBolt));
            m.G("type_champ", "Dragon's Roar", "Pass the Champion Assessment with a team of only Dragon types.", new ChampionWith(new F { Types = new[] { T.Dragon } }, 3));
        }
        else
        {
            m.B("bagon", "Sky Dreamer", "Own a Bagon, Shelgon or Salamence - a Violet version exclusive.", Have(S.Bagon, S.Shelgon, S.Salamence));
            m.B("misdreavus", "Screech in the Dark", "Own a Misdreavus or Mismagius - a Violet version exclusive.", Have(S.Misdreavus, S.Mismagius));
            m.S("ceruledge", "Malicious Armour", "Own a Ceruledge - Violet's Charcadet evolution.", Have(S.Ceruledge));
            m.S("eiscue", "Ice Face", "Own an Eiscue - a Violet version exclusive.", Have(S.Eiscue));
            m.S("paradox3", "Signals from the Future", "Own 3 different future Paradox Pokémon.", new Own(Sp(Futures), 3, distinct: true));
            m.G("box_legend", "Iron Serpent", "Own Miraidon.", Have(S.Miraidon));
            m.G("paradox_line", "Professor Turo's Research", "Own Iron Treads, Iron Bundle, Iron Hands, Iron Jugulis, Iron Moth, Iron Thorns and Iron Valiant.", Each(Futures));
            m.G("indigo", "Visions of the Future", "Own Iron Boulder and Iron Crown (The Indigo Disk).", Each(S.IronBoulder, S.IronCrown));
            m.G("type_champ", "Electric Dreams", "Pass the Champion Assessment with a team of only Electric types.", new ChampionWith(new F { Types = new[] { T.Electric } }, 3));
        }
        m.S("species100", N("Paldea Researcher", "Paldea Naturalist"), "Own 100 different species.", SpeciesN(100));
        m.S("titan", N("Path of Legends", "Titan Tamer"), "Own a Pokémon with the Titan Mark.", new Own(new F { Ribbon = "RibbonMarkTitan" }));
        m.S("dawn", N("Early Riser", "First Light"), "Own a Pokémon with the Dawn Mark (caught at dawn).", new Own(new F { Ribbon = "RibbonMarkDawn" }));
        m.S("tera6", N("Kaleidoscope", "Prismatic"), "Own Pokémon with 6 different Tera Types.", new OwnBy(F.Any, 6, pk => pk is ITeraType t ? (int)t.TeraType : -1));
        m.S("shiny1", N("Paldean Sparkle", "Paldean Shimmer"), "Own a shiny Pokémon.", Shinies(1));
        m.S("lv60", N("Area Zero Ready", "Area Zero Bound"), "Raise a Pokémon to level 60.", Level(60));
        m.S("catch200", N("Outbreak Opportunist", "Outbreak Chaser"), "Catch 200 Pokémon.", CatchN(200));
        m.S("tauros", N("Bull Market", "Running of the Bulls"), "Own Paldean Tauros in 2 different breeds.", new OwnBy(new F { Species = new[] { (ushort)S.Tauros }, Extra = pk => pk.Form != 0 }, 2, ByForm));
        m.S("marks5", N("Paldean Marks", "Paldean Emblems"), "Own Pokémon with 5 different marks.", new Marks(5));
        m.S("hatched", N("Picnic Basket Baby", "Picnic Blanket Baby"), "Own a Pokémon you hatched from an Egg.", new Own(new F { Hatched = true, OwnOT = true }));
        m.S("hours50", N("Paldea Resident", "Paldea Local"), "Play for 50 hours.", new Hours(50));
        m.S("gimmighoul", N("Coin Chaser", "Coin Collector"), "Own a Gimmighoul.", Have(S.Gimmighoul));
        m.G("champion", N("Champion Assessment", "Champion Rank"), "Pass the Champion Assessment (Paldea Hall of Fame).", new Champion());
        m.G("ruinous", N("Treasures of Ruin", "Ruinous Quartet"), "Own Wo-Chien, Chien-Pao, Ting-Lu and Chi-Yu.", Each(S.WoChien, S.ChienPao, S.TingLu, S.ChiYu));
        m.G("gholdengo", N("999 Coins", "Golden Body"), "Own a Gholdengo.", Have(S.Gholdengo));
        m.G("tera18", N("Every Colour of Crystal", "Full Crystal Spectrum"), "Own Pokémon with all 18 standard Tera Types.", new OwnBy(new F { Extra = pk => pk is ITeraType t && (byte)t.TeraType < 18 }, 18, pk => (int)((ITeraType)pk).TeraType));
        m.G("jumbo", N("Jumbo Jackpot", "Jumbo Jamboree"), "Own a Pokémon with the Jumbo Mark.", new Own(new F { Ribbon = "RibbonMarkJumbo" }));
        m.G("mini", N("Mini Marvel", "Mini Miracle"), "Own a Pokémon with the Mini Mark.", new Own(new F { Ribbon = "RibbonMarkMini" }));
        m.G("lv100", N("Paldean Centurion", "Paldean Hundred"), "Raise a Pokémon to level 100.", Level(100));
        m.G("shiny10", N("Ten Scarlet Stars", "Ten Violet Stars"), "Own 10 shiny Pokémon.", Shinies(10));
        m.G("species300", N("Paldea Completionist", "Paldea Cataloguer"), "Own 300 different species.", SpeciesN(300));
        m.G("paradox6", N("Paradox Party", "Paradox Parade"), "Own 6 different Paradox Pokémon.", new Own(new F { Paradox = true }, 6, distinct: true));
        m.G("shiny_hatched", N("Egg-cellent Luck", "Egg-ceptional Luck"), "Own a shiny Pokémon you hatched from an Egg.", new Own(new F { Shiny = true, Hatched = true, OwnOT = true }));
        m.G("money1m", N("Paldean Tycoon", "Paldean Magnate"), "Have ₽1,000,000.", new Money(1_000_000));
        m.G("ev", N("Academy Valedictorian", "Academy Top Student"), "Own a level 100 Pokémon with maxed-out EVs.", new Own(new F { MinLevel = 100, MaxEvs = true }));
        m.G("bug_champ", N("Bug Bonanza", "Bug Brigade"), "Pass the Champion Assessment with a team of only Bug types.", new ChampionWith(new F { Types = new[] { T.Bug } }, 3));
        m.G("no_legends", N("Commoner's Crown", "People's Champion"), "Pass the Champion Assessment with a full team of six and no legendary, mythical or Paradox Pokémon.", new ChampionWith(new F { NotSpecial = true }, 6));
        m.P("spiritomb108", N("Malevolence Squared", "One Hundred and Eight Souls"), "Own 108 Spiritomb.", new Own(Sp(S.Spiritomb), 108));
        m.P("all_starters", N("I Choose ALL OF YOU", "Starter Reunion"), "Have a party of six different starter species (The Indigo Disk brings back the starters of every region).", new Team(new F { Starter = true }, 6, distinct: true));
        m.P("shiny25", N("Scarlet Starlight", "Violet Starlight"), "Own 25 shiny Pokémon.", Shinies(25));
        m.P("team100", N("Paldean Elite", "Paldean Pinnacle"), "Have a party of six level 100 Pokémon.", new Team(new F { MinLevel = 100 }, 6));
        m.P("iv6", N("Flawless Paldean", "Pristine Paldean"), "Own a Pokémon with six perfect IVs.", new Own(new F { PerfectIvs = 6 }));
        m.P("shiny_paradox", N("Shiny from the Past", "Shiny from the Future"), "Own a shiny Paradox Pokémon.", new Own(new F { Paradox = true, Shiny = true }));
        m.P("paradox_all", N("Time Paradox", "Time Loop"), "Own 14 different Paradox Pokémon (The Indigo Disk's Area Zero Underdepths has both kinds).", new Own(new F { Paradox = true }, 14, distinct: true));
        m.P("species400", N("Paldea Professor", "Paldea Archivist"), "Own 400 different species (The Teal Mask and The Indigo Disk help).", SpeciesN(400));
        return m.Done(N("Scarlet Master", "Violet Master"));
    }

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

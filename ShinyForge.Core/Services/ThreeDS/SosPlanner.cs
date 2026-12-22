using PKHeX.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>One party Pokémon as the planner sees it (from the SOS hunt window or read from the 3DS). Ability / Item 0 = not known.</summary>
public sealed class SosPlanMon
{
    public int Species { get; init; }
    public int[] Moves { get; init; } = new int[4];
    public int Ability { get; init; }
    public int Item { get; init; }
    /// <summary>PP left per move when read from the game; null when not known.</summary>
    public int[]? Pp { get; init; }
    public string Name => Species > 0 ? SpeciesName.GetSpeciesName((ushort)Species, 2) : "?";
    public bool Knows(int move) => move > 0 && Moves.Contains(move);

    public static SosPlanMon From(PKM pk) => new()
    {
        Species = pk.Species, Moves = pk.Moves.Select(m => (int)m).ToArray(), Ability = pk.Ability, Item = pk.HeldItem,
        Pp = new[] { pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP },
    };

    public static SosPlanMon From(SosPartyMember m) => new() { Species = m.Species, Moves = m.Moves.ToArray(), Ability = m.Ability };
}

/// <summary>The wild Pokémon that calls for help. Before a battle only the species is known (Level 0, Moves null): the planner then
/// goes by what the species learns.</summary>
public sealed class SosPlanCaller
{
    public int Species { get; init; }
    public int Form { get; init; }
    public int Level { get; init; }
    public int[]? Moves { get; init; }
    public int Ability { get; init; }
    public string Name => Species > 0 ? SpeciesName.GetSpeciesName((ushort)Species, 2) : "the caller";

    public static SosPlanCaller From(PKM pk) => new()
    {
        Species = pk.Species, Form = pk.Form, Level = pk.CurrentLevel, Moves = pk.Moves.Select(m => (int)m).ToArray(), Ability = pk.Ability,
    };
}

/// <summary>What the user picked in the SOS hunt window; -1 = let the planner choose.</summary>
public sealed class SosPlanChoices
{
    public int SwiperSlot { get; init; } = -1;
    public int KoMove { get; init; } = -1;
    public bool DoSetup { get; init; } = true;
    public bool UseImprison { get; init; } = true;
    public int ImprisonSlot { get; init; } = -1;
    public int[]? ImprisonKoMoves { get; init; }
    public bool UseOrb { get; init; } = true;
    /// <summary>The party slot that comes in to knock out helpers once the caller is at 1 HP (-1 = the False Swipe Pokémon).</summary>
    public int KnockerSlot { get; init; } = -1;
    public int[]? KnockerKoMoves { get; init; }
    /// <summary>Ultra Sun / Ultra Moon learnsets (else Sun / Moon).</summary>
    public bool UltraGame { get; init; }
}

/// <summary>The plan: who does what. Steps are the order of play; Notes are 0 = fine, 1 = a warning, 2 = can't work.</summary>
public sealed class SosAutoPlan
{
    public bool Setup { get; set; }
    public int Main { get; set; } = -1;
    public int MainKo { get; set; } = -1;
    /// <summary>The Pokémon that comes in for Imprison once the caller is at 1 HP (the main one itself when it knows it); -1 = no Imprison.</summary>
    public int Imprisoner { get; set; } = -1;
    public int[] ImprisonKo { get; set; } = Array.Empty<int>();
    /// <summary>The Pokémon in <see cref="Imprisoner"/> uses Imprison when it comes in (false: it was picked only to knock out helpers).</summary>
    public bool SecondImprisons { get; set; }
    /// <summary>The caller's moves (or, before a battle, the ones it can learn) that end the battle.</summary>
    public List<int> Threats { get; } = new();
    public List<string> Steps { get; } = new();
    public List<(int Level, string Text)> Notes { get; } = new();
    public bool Works => Main >= 0 && MainKo >= 0 && Notes.All(n => n.Level < 2);
}

/// <summary>
/// Works out the SOS plan from the target and the party: who does the Harvest set-up, which Pokémon stays in to False Swipe and
/// knock out helpers (the one that best covers what the caller can do - Damp against Self-Destruct / Explosion, Imprison against
/// moves Damp can't stop), its knock-out move, and whether Imprison is needed at all. Before a battle it goes by what the target
/// species learns; at the start of the hunt by the caller's real moves and ability.
/// </summary>
public static class SosPlanner
{
    // ---- facts the plan depends on (Gen 7)
    private static readonly string[] BoomNames = { "Self-Destruct", "Explosion", "Mind Blown" };
    private static readonly string[] OtherEnderNames = { "Memento", "Healing Wish", "Lunar Dance", "Final Gambit", "Teleport", "Roar", "Whirlwind", "Perish Song" };
    // a caller with a status condition (asleep, paralysed, poisoned, burned, frozen) doesn't call for help
    private static readonly string[] StatusNames =
    {
        "Spore", "Sleep Powder", "Hypnosis", "Sing", "Lovely Kiss", "Grass Whistle", "Dark Void", "Yawn", "Thunder Wave", "Stun Spore",
        "Glare", "Nuzzle", "Zap Cannon", "Toxic", "Poison Powder", "Poison Gas", "Toxic Thread", "Will-O-Wisp", "Inferno",
    };
    // moves that never do damage, so they can't knock a helper out (the ones a False Swipe / Imprison Pokémon is likely to have)
    private static readonly string[] NoDamageNames = new[]
    {
        "Imprison", "Skill Swap", "Bestow", "Trick", "Switcheroo", "Attract", "Protect", "Detect", "Substitute", "Swords Dance", "Agility",
        "Growth", "Leech Seed", "Aromatherapy", "Synthesis", "Rest", "Sleep Talk", "Ingrain", "Sunny Day", "Rain Dance", "Sandstorm", "Hail",
        "Taunt", "Encore", "Disable", "Torment", "Spite", "Baton Pass", "Transform", "Sketch", "Fury Cutter", "Endure", "False Swipe",
        "Rage Powder", "Spiky Shield", "Leer", "Growl", "Tail Whip", "Sand Attack", "Smokescreen", "Screech", "Scary Face", "String Shot",
        "Cotton Spore", "Charm", "Sweet Scent", "Defense Curl", "Harden", "Withdraw", "Iron Defense", "Amnesia", "Calm Mind", "Bulk Up",
        "Dragon Dance", "Nasty Plot", "Belly Drum", "Recover", "Roost", "Moonlight", "Morning Sun", "Wish", "Heal Bell", "Reflect",
        "Light Screen", "Safeguard", "Mist", "Haze", "Mean Look", "Spider Web", "Block", "Trick Room", "Gravity", "Magic Room", "Wonder Room",
        "Stealth Rock", "Spikes", "Toxic Spikes", "Sticky Web", "Destiny Bond", "Perish Song", "Memento", "Healing Wish", "Lunar Dance",
        "Teleport", "Roar", "Whirlwind", "Confuse Ray", "Supersonic", "Swagger", "Flatter", "Sweet Kiss", "Teeter Dance", "Captivate",
        "Role Play", "Entrainment", "Simple Beam", "Worry Seed", "Gastro Acid", "Soak", "Forest's Curse", "Trick-or-Treat", "Powder",
        "After You", "Quash", "Ally Switch", "Helping Hand", "Follow Me", "Magic Coat", "Snatch", "Recycle", "Pain Split", "Mimic",
        "Metronome", "Copycat", "Mirror Move", "Me First", "Assist", "Nature Power", "Lock-On", "Mind Reader", "Foresight", "Odor Sleuth",
        "Miracle Eye", "Camouflage", "Conversion", "Conversion 2", "Reflect Type", "Power Split", "Guard Split", "Power Swap", "Guard Swap",
        "Heart Swap", "Speed Swap", "Acupressure", "Psych Up", "Kinesis", "Flash", "Minimize", "Double Team", "Splash", "Celebrate",
        "Hold Hands", "Happy Hour", "Baby-Doll Eyes", "Play Nice", "Noble Roar", "Tearful Look", "Confide", "Venom Drench", "Parting Shot",
        "Topsy-Turvy", "Purify", "Floral Healing", "Strength Sap", "Instruct", "Spotlight", "Laser Focus", "Gear Up", "Magnetic Flux",
        "Electrify", "Ion Deluge", "Fairy Lock", "Crafty Shield", "Mat Block", "Quick Guard", "Wide Guard", "King's Shield", "Baneful Bunker",
        "Shore Up", "Lucky Chant", "Aqua Ring", "Charge", "Stockpile", "Swallow", "Refresh", "Shell Smash", "Shift Gear", "Quiver Dance",
        "Coil", "Hone Claws", "Work Up", "Cotton Guard", "Autotomize", "Rock Polish", "Cosmic Power", "Tail Glow", "Geomancy", "Barrier",
        "Acid Armor", "Meditate", "Sharpen", "Howl", "Focus Energy", "Tickle", "Fake Tears", "Metal Sound", "Eerie Impulse", "Captivate",
        "Mud Sport", "Water Sport", "Grassy Terrain", "Misty Terrain", "Electric Terrain", "Psychic Terrain", "Imprison", "Grudge",
        "Telekinesis", "Magnet Rise", "Embargo", "Heal Block", "Heal Pulse", "Heal Order", "Milk Drink", "Soft-Boiled", "Slack Off",
        "Synthesis", "Nightmare", "Curse", "Defog", "Tailwind", "Lock-On", "Sketch", "Stuff Cheeks",
    }.Concat(StatusNames).ToArray();
    // abilities of the Pokémon facing the caller that can give it a status (it stops calling) or knock it out at 1 HP on contact
    private static readonly Dictionary<string, string> RiskyOwnAbilities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Effect Spore"] = "can put the caller to sleep, paralyse or poison it when it makes contact (a caller with a status doesn't call for help)",
        ["Static"] = "can paralyse the caller when it makes contact (a paralysed caller doesn't call for help)",
        ["Flame Body"] = "can burn the caller when it makes contact (a burned caller doesn't call for help, and the burn can knock it out)",
        ["Poison Point"] = "can poison the caller when it makes contact (a poisoned caller doesn't call for help, and the poison knocks it out)",
        ["Poison Touch"] = "can poison the caller with False Swipe (a poisoned caller doesn't call for help, and the poison knocks it out)",
        ["Rough Skin"] = "hurts the caller when it makes contact - at 1 HP that knocks it out",
        ["Iron Barbs"] = "hurts the caller when it makes contact - at 1 HP that knocks it out",
    };
    private static readonly string[] Unswappable =
    {
        "Wonder Guard", "Multitype", "Illusion", "Stance Change", "Schooling", "Comatose", "Shields Down", "Disguise", "RKS System",
        "Battle Bond", "Power Construct", "Zen Mode",
    };
    private static readonly Dictionary<string, string> CallerContact = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Static"] = "can paralyse", ["Flame Body"] = "can burn", ["Poison Point"] = "can poison", ["Effect Spore"] = "can put to sleep, paralyse or poison",
        ["Rough Skin"] = "hurts", ["Iron Barbs"] = "hurts",
    };
    private const int RockyHelmet = 540, Damp = 6, SuctionCups = 21, Soundproof = 43, Harvest = 139, LeppaBerry = 154;

    private static HashSet<int>? _boom, _others, _status, _noDamage;
    private static HashSet<int> Boom => _boom ??= SosMoves.Ids(BoomNames);
    private static HashSet<int> Others => _others ??= SosMoves.Ids(OtherEnderNames);
    private static HashSet<int> Status => _status ??= SosMoves.Ids(StatusNames);
    private static HashSet<int> NoDamage => _noDamage ??= SosMoves.Ids(NoDamageNames);

    public static bool IsBoom(int move) => Boom.Contains(move);
    public static bool EndsBattle(int move) => Boom.Contains(move) || Others.Contains(move);
    public static bool GivesStatus(int move) => Status.Contains(move);
    /// <summary>Can this move knock out a helper? (does damage, hits one Pokémon, doesn't faint the user.)</summary>
    public static bool CanKnockOut(int move) => SosMoves.CanKnockOut(move) && !NoDamage.Contains(move);

    private static string MoveName(int m) => m > 0 && m < GameInfo.Strings.Move.Count ? GameInfo.Strings.Move[m] : "?";
    private static string AbilityName(int a) => a > 0 && a < GameInfo.Strings.Ability.Count ? GameInfo.Strings.Ability[a] : "?";
    private static string Join(IEnumerable<int> moves) => string.Join(" and ", moves.Select(MoveName));

    /// <summary>Does this ability stop the move while its Pokémon is in battle?</summary>
    public static bool AbilityStops(int ability, int move) => ability switch
    {
        Damp => Boom.Contains(move),
        SuctionCups => MoveName(move) is "Roar" or "Whirlwind",
        Soundproof => MoveName(move) is "Roar" or "Perish Song",
        _ => false,
    };

    /// <summary>The moves a wild Pokémon of this species and level knows (its last four level-up moves), from the game's learnset.</summary>
    public static int[] WildMoves(int species, int form, int level, bool ultra)
    {
        var ls = Learnset(species, form, ultra);
        if (ls == null) return Array.Empty<int>();
        var moves = ls.GetAllMoves(); var levels = ls.GetAllLevels();
        var known = new List<int>();
        for (int i = 0; i < moves.Length; i++)
        {
            if (levels[i] > level) break;
            known.Remove(moves[i]);
            known.Add(moves[i]);
        }
        return known.TakeLast(4).ToArray();
    }

    /// <summary>The battle-ending moves the species learns by level-up (any form), with their levels.</summary>
    public static List<(int Move, int Level)> LearnableThreats(int species, bool ultra)
    {
        var found = new Dictionary<int, int>();
        for (int form = 0; form < 3; form++)
        {
            if (Learnset(species, form, ultra) is not { } ls) continue;
            var moves = ls.GetAllMoves(); var levels = ls.GetAllLevels();
            for (int i = 0; i < moves.Length; i++)
                if (EndsBattle(moves[i]) && (!found.TryGetValue(moves[i], out var l) || levels[i] < l)) found[moves[i]] = Math.Max(1, (int)levels[i]);
        }
        return found.Select(kv => (kv.Key, kv.Value)).OrderBy(t => t.Value).ToList();
    }

    private static Learnset? Learnset(int species, int form, bool ultra)
    {
        try
        {
            var pt = ultra ? PersonalTable.USUM : PersonalTable.SM;
            if (species <= 0 || species > pt.MaxSpeciesID || form >= pt[(ushort)species].FormCount) return null;
            return ultra ? LearnSource7USUM.Instance.GetLearnset((ushort)species, (byte)form) : LearnSource7SM.Instance.GetLearnset((ushort)species, (byte)form);
        }
        catch { return null; }
    }

    /// <summary>Works out the plan. <paramref name="party"/> is in party order (null = an empty slot).</summary>
    public static SosAutoPlan Build(IReadOnlyList<SosPlanMon?> party, SosPlanCaller caller, SosPlanChoices choices)
    {
        var plan = new SosAutoPlan();
        void Ok(string t) => plan.Notes.Add((0, t));
        void Warn(string t) => plan.Notes.Add((1, t));
        void Fail(string t) => plan.Notes.Add((2, t));
        SosPlanMon? At(int s) => s >= 0 && s < party.Count ? party[s] : null;

        // ---- what the caller can do that ends the battle
        bool known = caller.Moves != null;
        var threatLevels = new Dictionary<int, int>();
        if (known) foreach (var m in caller.Moves!.Where(EndsBattle).Distinct()) threatLevels[m] = 0;
        else if (caller.Species > 0)
            foreach (var (m, l) in LearnableThreats(caller.Species, choices.UltraGame)) threatLevels[m] = l;
        plan.Threats.AddRange(threatLevels.Keys);

        // ---- the Pokémon that stays in: False Swipe, a knock-out move, and the best cover against the caller's threats
        var swipers = Enumerable.Range(0, party.Count).Where(s => At(s)?.Knows(SosChain7.FalseSwipe) == true).ToList();
        if (swipers.Count == 0) { Fail("No Pokémon in your party knows False Swipe."); return plan; }
        int Covered(SosPlanMon p) => plan.Threats.Count(t => AbilityStops(p.Ability, t) || (p.Knows(SosMoves.Imprison) && p.Knows(t)));
        int Score(int s)
        {
            var p = At(s)!;
            int score = Covered(p) * 100;
            if (KnockOutMoves(p).Length > 0) score += 50;
            if (RiskyAbility(p) != null) score -= 30;
            if (p.Item == RockyHelmet) score -= 30;
            if (s == 0 && choices.DoSetup) score -= 5;   // the lead is busy with the set-up
            return score;
        }
        bool chosen = choices.SwiperSlot >= 0 && swipers.Contains(choices.SwiperSlot);
        plan.Main = chosen ? choices.SwiperSlot : swipers.OrderByDescending(Score).ThenBy(s => s).First();
        var main = At(plan.Main)!;

        // ---- its knock-out move (a surer one when a helper can take the caller's berry)
        bool canPickUp = choices.DoSetup && CanHavePickup(caller, choices.UltraGame);
        var kos = KnockOutMoves(main);
        if (choices.KoMove is >= 0 and < 4 && main.Moves[choices.KoMove] > 0 && SosMoves.CanKnockOut(main.Moves[choices.KoMove]) && !GivesStatus(main.Moves[choices.KoMove]))
            plan.MainKo = choices.KoMove;
        else if (kos.Length > 0) plan.MainKo = canPickUp ? kos.OrderByDescending(k => SosMoves.Sureness(main.Moves[k])).First() : kos[0];
        if (plan.MainKo < 0) Fail($"{main.Name} has no move that can knock out a helper (one that does damage to one Pokémon).");
        else if (choices.KoMove is >= 0 and < 4 && choices.KoMove != plan.MainKo && main.Moves[choices.KoMove] > 0)
            Warn($"{MoveName(main.Moves[choices.KoMove])} can't knock a helper out safely - {MoveName(main.Moves[plan.MainKo])} is used instead.");

        // ---- the Harvest set-up by the lead
        var lead = At(0);
        plan.Setup = choices.DoSetup && plan.Main != 0 && lead != null;
        if (plan.Setup)
        {
            bool skill = lead!.Knows(SosChain7.SkillSwap), give = lead.Knows(SosChain7.Bestow) || lead.Knows(SosChain7.Trick) || lead.Knows(SosChain7.Switcheroo);
            if (!skill) Fail($"{lead.Name} (slot 1, the lead) doesn't know Skill Swap for the Harvest set-up.");
            if (!give) Fail($"{lead.Name} (slot 1) doesn't know Bestow, Trick or Switcheroo for the Harvest set-up.");
            if (lead.Ability > 0 && lead.Ability != Harvest) Warn($"{lead.Name} (slot 1) has {AbilityName(lead.Ability)}, not Harvest - the caller won't get Harvest from Skill Swap.");
            if (lead.Item > 0 && lead.Item != LeppaBerry) Warn($"{lead.Name} (slot 1) isn't holding a Leppa Berry.");
            if (caller.Ability > 0 && Unswappable.Contains(AbilityName(caller.Ability)))
                Warn($"{caller.Name}'s {AbilityName(caller.Ability)} can't be swapped - Skill Swap fails and the caller won't get Harvest.");
            string giveMove = lead.Knows(SosChain7.Bestow) ? "Bestow" : lead.Knows(SosChain7.Trick) ? "Trick" : "Switcheroo";
            plan.Steps.Add($"{lead.Name} (slot 1) uses Skill Swap on the caller (it gets Harvest), then {giveMove} (it gets the Leppa Berry, so it never runs out of PP).");
            plan.Steps.Add($"Switch to {main.Name} (slot {plan.Main + 1})" + (Covered(main) > 0 ? $" - {CoverText(main, plan.Threats)}." : "."));
        }
        else if (plan.Main != 0) plan.Steps.Add($"{main.Name} (slot {plan.Main + 1}) must already be in battle (no set-up).");

        plan.Steps.Add($"{main.Name} False Swipes the caller until it's at 1 HP" +
                       (choices.UseOrb ? ", uses an Adrenaline Orb on turns without a helper" : "") +
                       (plan.MainKo >= 0 ? $" and knocks out each helper with {MoveName(main.Moves[plan.MainKo])}." : "."));

        // ---- the threats: covered by the main Pokémon, by Imprison, or not at all
        var open = plan.Threats.Where(t => !AbilityStops(main.Ability, t)).ToList();
        var byDamp = plan.Threats.Where(t => AbilityStops(main.Ability, t)).ToList();
        if (byDamp.Count > 0)
        {
            Ok($"{main.Name}'s {AbilityName(main.Ability)} stops {Join(byDamp)} while it's in battle.");
            if (plan.Setup && lead != null && byDamp.Any(t => !AbilityStops(lead.Ability, t)))
                Warn($"During the set-up {lead.Name} is in battle, not {main.Name}: the {caller.Name} can still use {Join(byDamp.Where(t => !AbilityStops(lead.Ability, t)))} for those turns.");
        }
        if (choices.UseImprison)
        {
            // Imprison stops only the moves its Pokémon knows too, and only while it stays in battle
            int Blocks(int s) => At(s) is { } p && p.Knows(SosMoves.Imprison) ? open.Count(p.Knows) : 0;
            var candidates = Enumerable.Range(0, party.Count).Where(s => Blocks(s) > 0).ToList();
            // the Pokémon picked for Imprison always uses it, whatever the caller knows. Auto: the best one against a move that
            // ends the battle; with nothing to stop, the one that stays in anyway uses it if it knows it (nobody extra comes in)
            bool picked = At(choices.ImprisonSlot)?.Knows(SosMoves.Imprison) == true;
            int imp = picked ? choices.ImprisonSlot
                    : candidates.OrderByDescending(Blocks).ThenByDescending(s => s == plan.Main).ThenBy(s => s).FirstOrDefault(-1);
            if (imp < 0)
            {
                int stays = At(choices.KnockerSlot) != null ? choices.KnockerSlot : plan.Main;
                if (At(stays)!.Knows(SosMoves.Imprison)) imp = stays;
            }
            // Imprison takes away every move its Pokémon knows too. A caller with no move left uses Struggle, and at 1 HP its
            // recoil knocks it out: a real Ultra Moon chain ended at 273 that way (Smeargle knew the Meowth's Scratch and Bite,
            // so it had only Growl; the Leppa Berry wasn't back in time once), another right after Imprison (all three moves)
            if (imp >= 0 && known)
            {
                var ip = At(imp)!;
                var moves = caller.Moves!.Where(m => m > 0).Distinct().ToList();
                var left = moves.Where(m => !ip.Knows(m)).ToList();
                var taken = moves.Except(left).ToList();
                string struggle = "uses Struggle, and at 1 HP that knocks it out and ends the chain";
                if (taken.Count > 0 && left.Count == 0)
                {
                    if (picked) Fail($"{ip.Name}'s Imprison would block every move the {caller.Name} knows ({Join(taken)}). It then {struggle}. Turn Imprison off under Edit the plan, or give {ip.Name} other moves.");
                    else { Warn($"Imprison isn't used: {ip.Name} knows every move of the {caller.Name} ({Join(taken)}). With all of them blocked it {struggle}."); imp = -1; }
                }
                else if (taken.Count > 0 && left.Count == 1)
                {
                    if (!picked && !open.Any(ip.Knows)) { Ok($"Imprison isn't used: it would leave the {caller.Name} only {Join(left)}, and when that runs out of PP it {struggle}."); imp = -1; }
                    else Warn($"{ip.Name}'s Imprison blocks {Join(taken)}, so the {caller.Name} has only {Join(left)} left. If that runs out of PP before the Leppa Berry is back, it {struggle}. " +
                              (open.Any(ip.Knows) ? $"Moves {ip.Name} doesn't share with it are safer." : $"The {caller.Name} has nothing Imprison needs to stop, so the chain is safer with Imprison off (Edit the plan)."));
                }
            }
            if (imp >= 0)
            {
                var ip = At(imp)!;
                var blocked = open.Where(ip.Knows).ToList();
                var shared = known ? caller.Moves!.Where(m => ip.Knows(m)).Distinct().ToList() : blocked;
                string stops = shared.Count > 0 ? $"it knows {Join(shared)} too, so the caller can't use it" : "the caller can't use any move it knows";
                plan.Imprisoner = imp;
                plan.SecondImprisons = true;
                plan.ImprisonKo = imp == plan.Main ? new[] { plan.MainKo } : KnockOutChoices(ip, !picked && imp == choices.KnockerSlot ? choices.KnockerKoMoves : choices.ImprisonKoMoves);
                if (imp == plan.Main)
                    plan.Steps.Add($"Once the caller is at 1 HP, {main.Name} uses Imprison ({stops}).");
                else if (plan.ImprisonKo.Length == 0)
                {
                    Fail($"{ip.Name} (Imprison) has no move that can knock out a helper.");
                    plan.Imprisoner = -1;
                }
                else
                    plan.Steps.Add($"Once the caller is at 1 HP, {ip.Name} (slot {imp + 1}) comes in, uses Imprison first ({stops}) " +
                                   $"and stays in, knocking out helpers with {string.Join(", then ", plan.ImprisonKo.Select(k => MoveName(ip.Moves[k])))}.");
                open = open.Except(blocked).ToList();
                if (plan.Imprisoner >= 0 && imp != plan.Main && byDamp.Where(t => !AbilityStops(ip.Ability, t) && !ip.Knows(t)).ToList() is { Count: > 0 } lost)
                    Warn($"Once {ip.Name} is in, {main.Name}'s {AbilityName(main.Ability)} no longer stops {Join(lost)}.");
                if (plan.Imprisoner >= 0 && blocked.Count > 0)
                    Warn($"Until Imprison is used the {caller.Name} can still use {Join(blocked)}.");
            }
        }
        // ---- another Pokémon picked to knock out helpers: it comes in once the caller is at 1 HP and stays in (like the Imprison
        // Pokémon, without Imprison). The Imprison Pokémon has to stay in itself, so with Imprison in use it knocks them out
        if (choices.KnockerSlot >= 0 && choices.KnockerSlot != plan.Main && At(choices.KnockerSlot) is { } kp)
        {
            if (plan.Imprisoner >= 0 && plan.Imprisoner != choices.KnockerSlot)
                Warn($"{kp.Name} doesn't knock out helpers: {At(plan.Imprisoner)!.Name} has to stay in after Imprison, so it does that.");
            else if (plan.Imprisoner < 0)
            {
                var moves = KnockOutChoices(kp, choices.KnockerKoMoves);
                if (moves.Length == 0) Fail($"{kp.Name} (slot {choices.KnockerSlot + 1}) has no move that can knock out a helper.");
                else
                {
                    plan.Imprisoner = choices.KnockerSlot;
                    plan.SecondImprisons = false;
                    plan.ImprisonKo = moves;
                    plan.Steps.Add($"Once the caller is at 1 HP, {kp.Name} (slot {choices.KnockerSlot + 1}) comes in and stays in, knocking out helpers with " +
                                   string.Join(", then ", moves.Select(k => MoveName(kp.Moves[k]))) + ".");
                    if (!kp.Knows(SosChain7.FalseSwipe))
                        Ok($"If the caller heals, {main.Name} comes back in to False Swipe it, then {kp.Name} again.");
                }
            }
        }
        if (open.Count > 0)
            Warn(known ? $"The {caller.Name} knows {Join(open)}: nothing in your party stops it, so it can end the battle and the chain at any time."
                       : $"{caller.Name} learns {string.Join(", ", open.Select(t => $"{MoveName(t)} (Lv {threatLevels[t]})"))}: nothing in your party stops it, so a caller that knows it can end the chain at any time.");
        if (plan.Threats.Count == 0)
            Ok(known ? $"The {caller.Name} has no move that ends the battle by itself." : caller.Species > 0 ? $"{caller.Name} learns no move that ends the battle by itself." : "No target picked: the plan can't tell what the caller can do yet.");
        else if (!known && caller.Species > 0)
            Ok($"Before a battle the plan goes by what {caller.Name} learns: {string.Join(", ", threatLevels.Select(kv => $"{MoveName(kv.Key)} (Lv {kv.Value})"))}. At the start it reads the caller's real moves.");
        if (choices.UseImprison && !plan.Notes.Any(n => n.Text.StartsWith("Imprison isn't used")) && plan.Imprisoner < 0 && party.Any(p => p?.Knows(SosMoves.Imprison) == true))
            Ok("Imprison isn't needed" + (plan.Threats.Count == 0 ? " (nothing to stop)." : byDamp.Count > 0 && open.Count == 0 ? $" ({main.Name}'s {AbilityName(main.Ability)} covers it)." : " (no Pokémon with Imprison knows the caller's moves).") + " To use it anyway, pick its Pokémon under Edit the plan.");

        // ---- helpers with Pickup: one still standing when the caller eats its Leppa Berry can take it for good
        if (plan.Setup && canPickUp)
        {
            var who = plan.Imprisoner >= 0 ? At(plan.Imprisoner)! : main;
            var ko = plan.Imprisoner >= 0 && plan.Imprisoner != plan.Main ? plan.ImprisonKo : plan.MainKo >= 0 ? new[] { plan.MainKo } : Array.Empty<int>();
            var sure = ko.Where(k => SosMoves.Sureness(who.Moves[k]) > 0).OrderByDescending(k => SosMoves.Sureness(who.Moves[k])).Select(k => who.Moves[k]).ToList();
            string risk = $"{caller.Name} can have Pickup: a helper with it that survives a turn can take the caller's Leppa Berry for good, and the caller later runs out of PP and knocks itself out with Struggle.";
            Warn(risk + (sure.Count > 0 ? $" {who.Name} knocks those out with {MoveName(sure[0])} first, which doesn't miss."
                                        : $" {who.Name}'s knock-out moves can miss - give it one that doesn't (Moonblast, Thunderbolt or X-Scissor, for example)."));
        }

        // ---- the Pokémon facing the caller: no status on the caller, nothing that knocks it out at 1 HP
        foreach (var s in new[] { plan.Main, plan.Imprisoner }.Where(s => s >= 0).Distinct())
        {
            var p = At(s)!;
            if (RiskyAbility(p) is { } why) Warn($"{p.Name}'s {AbilityName(p.Ability)} {why}.");
            if (p.Item == RockyHelmet) Warn($"{p.Name}'s Rocky Helmet hurts the caller when it makes contact - at 1 HP that knocks it out.");
            var status = p.Moves.Where(GivesStatus).ToList();
            if (status.Count > 0) Ok($"{p.Name}'s {Join(status)} is never used: a caller that's asleep (or paralysed, poisoned, burned or frozen) doesn't call for help.");
            if (p.Ability == 0) Warn($"{p.Name}'s ability isn't known - use Fill from my 3DS (or pick it) so the plan can count on it.");
        }
        if (caller.Ability > 0 && CallerContact.TryGetValue(AbilityName(caller.Ability), out var effect))
            Warn($"The {caller.Name}'s {AbilityName(caller.Ability)} {effect} {main.Name} when False Swipe makes contact - the bot heals it with Max Potions / Full Restores.");
        return plan;
    }

    /// <summary>Can this wild Pokémon's species have Pickup (its helpers are mostly the same species)? Before a battle every form counts.</summary>
    private static bool CanHavePickup(SosPlanCaller caller, bool ultra)
    {
        PersonalTable7? pt = ultra ? PersonalTable.USUM : PersonalTable.SM;
        if (caller.Species <= 0 || caller.Species > pt.MaxSpeciesID) return false;
        int forms = pt[(ushort)caller.Species].FormCount;
        var look = caller.Moves != null && caller.Form < forms ? new[] { caller.Form } : Enumerable.Range(0, Math.Min(3, Math.Max(1, forms))).ToArray();
        return look.Any(f => { var pi = pt[(ushort)caller.Species, (byte)f]; return pi.Ability1 == SosMoves.Pickup || pi.Ability2 == SosMoves.Pickup || pi.AbilityH == SosMoves.Pickup; });
    }

    private static string? RiskyAbility(SosPlanMon p) => p.Ability > 0 && RiskyOwnAbilities.TryGetValue(AbilityName(p.Ability), out var why) ? why : null;

    private static string CoverText(SosPlanMon p, List<int> threats)
    {
        var stops = threats.Where(t => AbilityStops(p.Ability, t)).ToList();
        return stops.Count > 0 ? $"its {AbilityName(p.Ability)} stops {Join(stops)}" : "it can stop the caller's moves with Imprison";
    }

    /// <summary>The main Pokémon's moves that can knock out a helper, best first (by the order they're listed).</summary>
    public static int[] KnockOutMoves(SosPlanMon p) => Enumerable.Range(0, 4).Where(k => p.Moves[k] > 0 && CanKnockOut(p.Moves[k])).ToArray();

    private static int[] KnockOutChoices(SosPlanMon p, int[]? chosen)
    {
        var ok = KnockOutMoves(p).ToList();
        if (chosen is { Length: > 0 } && chosen.Where(ok.Contains).Distinct().ToArray() is { Length: > 0 } picked) return picked;
        return ok.ToArray();
    }
}

using System.Buffers.Binary;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.Services;

/// <summary>One Pokémon the encounter viewer found. <paramref name="Partial"/> = only some of its data is known (an overworld
/// spawn the game hasn't rolled IVs for yet), so the viewer shows only species, form, shiny and what the game stored.</summary>
public sealed record EncounterSlot(string Where, PKM Pokemon, bool Partial = false, string? Extra = null);

/// <summary>What one read of the console found.</summary>
public sealed class EncounterSnapshot
{
    public List<EncounterSlot> Slots { get; } = new();
    public List<string> Notes { get; } = new();
}

/// <summary>
/// Reads the wild Pokémon of a running game, read-only (never presses anything unless the user asks to save the game so its
/// overworld list is refreshed). Switch games through sys-botbase, 3DS games through ShinyForge Link / Rosalina's debugger -
/// the same memory the shiny hunts read. Offsets: SysBot.NET / Sys-EncounterBot (kwsch, Lusamine), PokeViewer.NET and
/// NotForkBot.NET (zyro670), PKMN-NTR / 3DSShinyHunter (3DS).
/// </summary>
public abstract class EncounterReader : IDisposable
{
    /// <summary>"Sword (Switch, sys-botbase)".</summary>
    public abstract string Source { get; }
    /// <summary>The game keeps a list of Pokémon walking on the map that only refreshes when the game is saved.</summary>
    public virtual bool HasOverworldSave => false;
    public abstract EncounterSnapshot Read();
    /// <summary>Saves the game (presses buttons) so the overworld list in memory is current. Only on the user's own click.</summary>
    public virtual void SaveGame() { }
    public abstract void Dispose();

    /// <summary>Games whose wild Pokémon can be read live, and why not for the others.</summary>
    public static string? Unsupported(Game game) => game.Platform switch
    {
        Platform.GBA or Platform.NDS =>
            "A 3DS runs Game Boy Advance and DS games in a compatibility mode where Luma3DS can't read the game's memory, so their " +
            "wild Pokémon can't be read live. (FireRed / LeafGreen on the Switch can.)",
        Platform.GB or Platform.GBC when !Games3DS.All.Any(g => g.ShinyForgeId == game.Id) =>
            "Only the English 3DS Virtual Console releases of Red, Blue, Yellow, Gold, Silver and Crystal can be read live.",
        Platform.Switch when game.Id == "sw_za" =>
            "Legends: Z-A's wild Pokémon can't be read yet: nobody has found where the game keeps them in memory (no open-source tool reads them).",
        Platform.Switch when game.Id == GameCatalog.Home.Id => "Pokémon HOME has no wild Pokémon.",
        _ => null,
    };

    /// <summary>Connects to the console that runs <paramref name="game"/> (the IP addresses come from Settings).</summary>
    public static EncounterReader Open(Game game, string switchIp, int switchPort, string threeDsIp, Action<string>? log = null)
    {
        if (Unsupported(game) is { } why) throw new InvalidOperationException(why);
        if (game.Platform == Platform.Switch) return SwitchEncounters.Open(game, switchIp, switchPort);
        return new ThreeDSEncounters(game, threeDsIp, log);
    }

    // ------------------------------------------------------------------ describing a Pokémon
    public static string SpeciesName(PKM pk) => PKHeX.Core.SpeciesName.GetSpeciesName(pk.Species, 2);

    /// <summary>The form's name ("Antique Form"), or "" for a species with one form.</summary>
    public static string FormName(PKM pk)
    {
        // the first form of most species is just "Normal": only named when it matters (Phony / Counterfeit)
        if (pk.Form == 0 && !RareFormSpecies(pk) && (Species)pk.Species is not (Species.Maushold or Species.Dudunsparce)) return "";
        try
        {
            var s = GameInfo.Strings;
            var forms = FormConverter.GetFormList(pk.Species, s.Types, s.forms, GameInfo.GenderSymbolUnicode, pk.Context);
            if (forms.Length <= 1 || pk.Form >= forms.Length) return pk.Form == 0 ? "" : $"form {pk.Form}";
            var name = forms[pk.Form];
            if (string.IsNullOrWhiteSpace(name) || name == "-") return "";
            return name.EndsWith("Form", StringComparison.OrdinalIgnoreCase) || name.Contains(' ') ? name : name + " Form";
        }
        catch { return pk.Form == 0 ? "" : $"form {pk.Form}"; }
    }

    /// <summary>
    /// The thing hunters look for that the game barely shows: the rare form of Sinistea / Polteageist (Antique, genuine
    /// tea set, Sword/Shield), Poltchageist / Sinistcha (Artisan, genuine tea caddy, Scarlet/Violet) and the 1-in-100 forms of
    /// Tandemaus / Maushold (Family of Three) and Dunsparce / Dudunsparce (Three-Segment). Null for others.
    /// </summary>
    public static string? RareForm(PKM pk) => (Species)pk.Species switch
    {
        Species.Sinistea or Species.Polteageist => pk.Form == 1 ? "ANTIQUE FORM (the genuine one - evolves with a Chipped Pot)" : "Phony Form (the common one - evolves with a Cracked Pot)",
        Species.Poltchageist or Species.Sinistcha => pk.Form == 1 ? "ARTISAN FORM (the genuine one - evolves with a Masterpiece Teacup)" : "Counterfeit Form (the common one - evolves with an Unremarkable Teacup)",
        Species.Tandemaus when EcKnown(pk) => EcRare(pk)
            ? "FAMILY OF THREE (the rare one, 1 in 100 - evolves into Maushold Family of Three)"
            : "Family of Four (the usual one - evolves into Maushold Family of Four)",
        Species.Dunsparce when EcKnown(pk) => EcRare(pk)
            ? "THREE-SEGMENT (the rare one, 1 in 100 - evolves into Three-Segment Dudunsparce)"
            : "Two-Segment (the usual one - evolves into Two-Segment Dudunsparce)",
        Species.Maushold or Species.Dudunsparce => IsThreeForm(pk)
            ? "THREE (the rare 1-in-100 form)"
            : "the usual form (the rare one is Family of Three / Three-Segment, 1 in 100)",
        _ => null,
    };

    public static bool IsRareForm(PKM pk) => (Species)pk.Species switch
    {
        Species.Tandemaus or Species.Dunsparce => EcKnown(pk) && EcRare(pk),
        Species.Maushold or Species.Dudunsparce => IsThreeForm(pk),
        _ => pk.Form == 1 && RareFormSpecies(pk),
    };

    private static bool RareFormSpecies(PKM pk) => (Species)pk.Species is Species.Sinistea or Species.Polteageist or Species.Poltchageist or Species.Sinistcha;

    // Tandemaus / Dunsparce: the form they evolve into is fixed by the encryption constant when they are caught - divisible
    // by 100 = Maushold Family of Three / Three-Segment Dudunsparce (same rule as the ThreeFinder PKHeX plugin). Only games
    // that store an encryption constant (Gen 6+); an overworld record without one (EC 0) is "unknown".
    private static bool EcKnown(PKM pk) => pk.Format >= 6 && pk.EncryptionConstant != 0;
    private static bool EcRare(PKM pk) => pk.EncryptionConstant % 100 == 0;
    private static bool IsThreeForm(PKM pk) => FormName(pk).Contains("Three", StringComparison.OrdinalIgnoreCase);

    public static string ShinyText(PKM pk) => !pk.IsShiny ? "No" : pk.Format >= 8 && pk.ShinyXor == 0 ? "Yes - square ■" : pk.Format <= 2 ? "Yes" : "Yes - star ★";

    public static string GenderText(PKM pk) => pk.Gender switch { 0 => "♂ Male", 1 => "♀ Female", _ => "Genderless" };

    /// <summary>Encounter marks (Sword/Shield, Scarlet/Violet): "Lunchtime", "Jumbo"...</summary>
    public static List<string> Marks(PKM pk)
    {
        var list = new List<string>();
        if (pk is not IRibbonIndex r) return list;
        foreach (var m in Enum.GetValues<RibbonIndex>())
        {
            var n = m.ToString();
            if (!n.StartsWith("Mark", StringComparison.Ordinal) || n.Length <= 4) continue;
            try { if (r.GetRibbonIndex(m)) list.Add(n[4..]); } catch { }
        }
        return list;
    }

    /// <summary>One line headline: "★ SHINY Sinistea - Antique Form ♀ Lv.17".</summary>
    public static string Headline(PKM pk, bool partial = false)
    {
        var form = FormName(pk);
        var lvl = partial || pk.Species == 0 ? "" : $"  Lv.{Level(pk)}";
        var shiny = pk.IsShiny ? "★ SHINY " : "";
        var alpha = pk is IAlpha { IsAlpha: true } ? "Alpha " : "";
        var g = pk.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" };
        return $"{shiny}{alpha}{SpeciesName(pk)}{(form.Length > 0 ? " - " + form : "")}{g}{lvl}";
    }

    private static int Level(PKM pk)
    {
        var l = pk.CurrentLevel;
        return l is > 0 and <= 100 ? l : pk.MetLevel;
    }

    /// <summary>Everything known about the Pokémon, label / value.</summary>
    public static List<(string Label, string Value)> Details(PKM pk, bool partial = false)
    {
        var d = new List<(string, string)>();
        var s = GameInfo.Strings;
        string Safe(Func<string> f) { try { return f(); } catch { return "?"; } }
        d.Add(("Species", $"{SpeciesName(pk)} (#{pk.Species:0000})"));
        var form = FormName(pk);
        if (form.Length > 0 || pk.Form != 0) d.Add(("Form", form.Length > 0 ? $"{form} (form {pk.Form})" : $"form {pk.Form}"));
        if (RareForm(pk) is { } rare) d.Add(("Rare form?", rare));
        d.Add(("Shiny", ShinyText(pk)));
        if (pk.Format >= 2 || pk.Format == 0) d.Add(("Gender", GenderText(pk)));
        if (pk is IAlpha a) d.Add(("Alpha", a.IsAlpha ? "Yes" : "No"));
        if (pk is IGigantamax gm && gm.CanGigantamax) d.Add(("Gigantamax", "Yes (Gigantamax Factor)"));
        if (Marks(pk) is { Count: > 0 } marks) d.Add(("Mark", string.Join(", ", marks)));
        if (pk.Format <= 2)
        {
            d.Add(("Level", Level(pk).ToString()));
            d.Add(("DVs", $"Atk {pk.IV_ATK}  Def {pk.IV_DEF}  Spe {pk.IV_SPE}  Spc {pk.IV_SPA}  (HP {pk.IV_HP})"));
            return d;
        }
        d.Add(("Nature", Safe(() => ((Nature)pk.Nature).ToString())));
        d.Add(("Ability", Safe(() =>
        {
            var name = s.Ability[pk.Ability];
            var hidden = pk.Format >= 5 && pk.AbilityNumber == 4 ? " (Hidden Ability)" : "";
            return name + hidden;
        })));
        if (pk is ITeraType tera) d.Add(("Tera Type", Safe(() => s.Types[(int)tera.TeraType])));
        if (partial)
        {
            if (pk.Move1 != 0) d.Add(("Move", Safe(() => s.Move[pk.Move1])));
            d.Add(("Note", "Walking on the map: IVs, nature details and level are rolled when the battle starts. Start the battle and read again for everything."));
            return d;
        }
        d.Add(("Level", Level(pk).ToString()));
        d.Add(("IVs", $"{pk.IV_HP} / {pk.IV_ATK} / {pk.IV_DEF} / {pk.IV_SPA} / {pk.IV_SPD} / {pk.IV_SPE}   (total {pk.IVTotal}{(pk.IVTotal == 186 ? ", perfect" : "")})"));
        var maxIvs = new[] { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE }.Count(v => v == 31);
        if (maxIvs > 0) d.Add(("Perfect IVs", $"{maxIvs} of 6"));
        d.Add(("EVs", $"{pk.EV_HP} / {pk.EV_ATK} / {pk.EV_DEF} / {pk.EV_SPA} / {pk.EV_SPD} / {pk.EV_SPE}"));
        d.Add(("Stats", Safe(() =>
        {
            var c = pk.Clone();
            c.ResetPartyStats();
            return $"HP {c.Stat_HPMax}  Atk {c.Stat_ATK}  Def {c.Stat_DEF}  SpA {c.Stat_SPA}  SpD {c.Stat_SPD}  Spe {c.Stat_SPE}";
        })));
        d.Add(("Hidden Power", Safe(() => pk.Format <= 7 ? s.Types[pk.HPType] : "")));
        var moves = new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 }.Where(m => m != 0).Select(m => Safe(() => s.Move[m])).ToList();
        if (moves.Count > 0) d.Add(("Moves", string.Join(", ", moves)));
        if (pk.HeldItem != 0) d.Add(("Held item", Safe(() => s.GetItemStrings(pk.Context, pk.Version)[pk.HeldItem])));
        if (pk is IScaledSize3 sc3) d.Add(("Size", $"Scale {sc3.Scale}{(sc3.Scale == 0 ? " (smallest - Mini)" : sc3.Scale == 255 ? " (biggest - Jumbo)" : "")}"));
        if (pk is IScaledSize sz) d.Add(("Height / weight", $"{sz.HeightScalar} / {sz.WeightScalar}{(sz.HeightScalar == 0 ? " (XXXS)" : sz.HeightScalar == 255 ? " (XXXL)" : "")}"));
        d.Add(("Characteristic", Safe(() => pk.Characteristic is >= 0 and var c && c < s.characteristics.Length ? s.characteristics[c] : "")));
        d.Add(("PID", pk.PID.ToString("X8")));
        if (pk.Format >= 6) d.Add(("Encryption constant", pk.EncryptionConstant.ToString("X8")));
        if (pk.TID16 != 0 || pk.SID16 != 0) d.Add(("Trainer ID", $"{pk.DisplayTID}" + (pk.DisplaySID != 0 ? $" / SID {pk.DisplaySID}" : "")));
        d.RemoveAll(x => string.IsNullOrEmpty(x.Item2));
        return d;
    }

    /// <summary>
    /// The same Pokémon read twice gives the same key (to tell a new encounter from the last one). One walking on the map (Partial) has
    /// no PID yet, and the one it's shown with is made up at every read: the game's own seed (in Extra) tells those apart. The number in
    /// "On the map 3" is only its place in the list, which changes when another one leaves.
    /// </summary>
    public static string Key(EncounterSlot s) => s.Partial
        ? $"{s.Where}|{s.Pokemon.Species}|{s.Pokemon.Form}|{s.Extra}|{s.Pokemon.IsShiny}"
        : $"{s.Where.TrimEnd("0123456789 ".ToCharArray())}|{s.Pokemon.Species}|{s.Pokemon.Form}|{s.Pokemon.PID:X8}|{s.Pokemon.EncryptionConstant:X8}|{s.Pokemon.IV_HP}.{s.Pokemon.IV_ATK}.{s.Pokemon.IV_DEF}.{s.Pokemon.IV_SPA}.{s.Pokemon.IV_SPD}.{s.Pokemon.IV_SPE}|{s.Pokemon.IsShiny}";
}

// ====================================================================== Switch (sys-botbase)
internal sealed class SwitchEncounters : EncounterReader
{
    private readonly SysBotSession _bot;
    private readonly string _title;
    private readonly string _gameName;
    private ulong _svBlockAddress;

    // title ids
    private const string Sword = "0100ABF008968000", Shield = "01008DB008C2C000";
    private const string BD = "0100000011D90000", SP = "010018E011D92000";
    private const string PLA = "01001F5010DFA000";
    private const string Scarlet = "0100A3D008C5C000", Violet = "01008F6008C5E000";
    private const string LGP = "010003F003A34000", LGE = "0100187003A36000";
    private const string ZA = "0100F43008C44000";

    private SwitchEncounters(SysBotSession bot, string title)
    {
        _bot = bot;
        _title = title;
        _gameName = SwitchGameLauncher.GameName(title);
    }

    public string Title => _title;

    public static SwitchEncounters Open(Game game, string ip, int port)
    {
        if (string.IsNullOrWhiteSpace(ip)) throw new InvalidOperationException("The Switch's IP address isn't set yet.");
        // read-only: never touches the virtual controller, so a running hunt keeps it
        var bot = new SysBotSession(ip, port, controller: false);
        try
        {
            var title = bot.TitleId() ?? throw new IOException("No game is running on the Switch.");
            title = title.ToUpperInvariant();
            if (title == ZA) throw new InvalidOperationException(Unsupported(game) ?? "Legends: Z-A can't be read yet.");
            if (!Known(title))
                throw new InvalidOperationException($"{SwitchGameLauncher.GameName(title)} is running on the Switch - start a Pokémon game whose wild Pokémon ShinyForge can read " +
                                                    "(FireRed/LeafGreen, Let's Go, Sword/Shield, BD/SP, Legends: Arceus, Scarlet/Violet).");
            return new SwitchEncounters(bot, title);
        }
        catch { bot.Dispose(); throw; }
    }

    private static bool Known(string t) => t is Sword or Shield or BD or SP or PLA or Scarlet or Violet or LGP or LGE || FrlgWild(t) != null;

    /// <summary>FireRed / LeafGreen on the Switch: the wild battle's Pokémon (heap), the same address the Python hunter reads.</summary>
    private static uint? FrlgWild(string t) => t switch
    {
        "01006FA0233F8000" or "0100F1E0233FA000" => 0x120BF88,
        "0100554023408000" or "010034D02340E000" or "01004B3023412000" or "010087C02342E000" or "010092302342A000" or
        "01005C7023432000" or "01007F8023416000" or "0100FD6023430000" => 0x120C028,
        _ => null,
    };

    public override string Source => $"{_gameName} on the Switch (sys-botbase, read only)";
    public override bool HasOverworldSave => _title is Sword or Shield or Scarlet or Violet;

    public override EncounterSnapshot Read()
    {
        var snap = new EncounterSnapshot();
        // closed: say so and stop reading, the next command could hit the start of another game (see EncounterWatch)
        var now = _bot.TitleId()?.ToUpperInvariant() ?? throw new IOException($"{_gameName} was closed on the Switch.");
        if (now != _title)
            throw new InvalidOperationException($"The Switch now runs {SwitchGameLauncher.GameName(now)}, not {_gameName} - close this window and open it again.");
        switch (_title)
        {
            case Sword or Shield: ReadSwSh(snap); break;
            case BD or SP: ReadBdsp(snap); break;
            case PLA: ReadPla(snap); break;
            case Scarlet or Violet: ReadSv(snap); break;
            case LGP or LGE: ReadLgpe(snap); break;
            default: ReadFrlg(snap); break;
        }
        return snap;
    }

    private static T? Valid<T>(T? pk) where T : PKM => pk is { Species: > 0 } && pk.Species <= (ushort)Species.MAX_COUNT && pk.ChecksumValid ? pk : null;

    private static T? Try<T>(Func<T> make) where T : PKM { try { return Valid(make()); } catch { return null; } }

    // ---- FireRed / LeafGreen
    private void ReadFrlg(EncounterSnapshot snap)
    {
        var data = _bot.Peek(FrlgWild(_title)!.Value, 100);
        if (data != null && Try(() => new PK3(data)) is { } pk) snap.Slots.Add(new("Wild battle (current or last)", pk));
        else snap.Notes.Add("No wild Pokémon in memory yet - start a battle.");
    }

    // ---- Let's Go
    private void ReadLgpe(EncounterSnapshot snap)
    {
        PB7? pk = null;
        if (_bot.PeekMain(0x163EDC0, 0x104) is { } m) pk = Try(() => new PB7(m));
        if (pk == null && _bot.Peek(0x9A118D68, 0x104) is { } st) pk = Try(() => new PB7(st));
        if (pk != null) snap.Slots.Add(new("Battle / catch (current or last)", pk));
        // the last Pokémon that appeared on the map: species + shiny flag only
        if (_bot.Peek(0x419BB180, 2) is { } sp && _bot.Peek(0x419BB184, 2) is { } fl)
        {
            var species = BinaryPrimitives.ReadUInt16LittleEndian(sp);
            var flag = BinaryPrimitives.ReadUInt16LittleEndian(fl);
            if (species is > 0 and <= 809)
                snap.Notes.Add($"Last Pokémon that appeared on the map: {PKHeX.Core.SpeciesName.GetSpeciesName(species, 2)}{(flag is 2 or 3 ? " - ★ SHINY" : " (not shiny)")}");
        }
        if (snap.Slots.Count == 0) snap.Notes.Add("No Pokémon in the battle / catch slot yet - start an encounter.");
    }

    // ---- Sword / Shield
    private void ReadSwSh(EncounterSnapshot snap)
    {
        PK8? pk = null;
        if (_bot.Peek(0x8FEA3648, 0x158) is { } w) pk = Try(() => new PK8(w));
        if (pk != null) snap.Slots.Add(new("Wild battle (current or last)", pk));
        else if (_bot.Peek(0x886BC348, 0x158) is { } l && Try(() => new PK8(l)) is { } leg)
            snap.Slots.Add(new("Legendary / static (current or last)", leg));
        // the Pokémon walking on the map (from the last save)
        var seen = 0;
        foreach (var o in SwShOverworld())
        {
            snap.Slots.Add(o);
            seen++;
        }
        if (seen == 0) snap.Notes.Add("No Pokémon walking on the map were found - \"Save & read the map\" saves the game so the list in memory is current.");
        else snap.Notes.Add("Pokémon walking on the map are as of the last save - \"Save & read the map\" refreshes them.");
    }

    private IEnumerable<EncounterSlot> SwShOverworld()
    {
        const uint fishing = 0x4505B640, start = 0x4505B880, step = 192;
        var found = new List<EncounterSlot>();
        var keys = new HashSet<string>();
        void Scan(uint from, int count, string where)
        {
            var all = _bot.Peek(from, (int)(count * step));
            if (all == null) return;
            for (int i = 0; i < count; i++)
            {
                var e = all.AsSpan(i * (int)step, (int)step);
                var species = BinaryPrimitives.ReadUInt16LittleEndian(e);
                var form = (byte)BinaryPrimitives.ReadUInt16LittleEndian(e[2..]);
                if (species == 0 || species > (ushort)Species.MAX_COUNT || !PersonalTable.SWSH.IsPresentInGame(species, form)) continue;
                if (e[0x39] != 255) continue;
                var pk = new PK8 { Species = species, Form = form };
                try
                {
                    pk.Gender = (byte)BinaryPrimitives.ReadUInt16LittleEndian(e[0x10..]);
                    pk.Nature = (Nature)e[8];
                    if (e[12] > 0) pk.SetAbilityIndex(e[12] - 1);
                    if (e[22] != 255) pk.SetRibbonIndex((RibbonIndex)e[22]);
                    pk.Move1 = BinaryPrimitives.ReadUInt16LittleEndian(e[0x30..]);
                    CommonEdits.SetIsShiny(pk, BinaryPrimitives.ReadUInt16LittleEndian(e[6..]) == 1);
                }
                catch { }
                var aura = BinaryPrimitives.ReadUInt16LittleEndian(e[0x20..]) != 0;
                var seed = BinaryPrimitives.ReadUInt32LittleEndian(e[0x18..]);
                var slot = new EncounterSlot(where, pk, Partial: true, Extra: (aura ? "Brilliant aura. " : "") + $"Seed {seed:X8}");
                if (keys.Add($"{species}-{form}-{seed:X8}")) found.Add(slot);
            }
        }
        Scan(fishing, 10, "On the map");
        if (found.Count == 0) Scan(start, 50, "On the map");
        return found;
    }

    // ---- Brilliant Diamond / Shining Pearl
    private void ReadBdsp(EncounterSnapshot snap)
    {
        long[] chain = _title == BD ? new long[] { 0x4C59EF0, 0x20, 0x98, 0x00, 0x20 } : new long[] { 0x4E70FC8, 0x20, 0x98, 0x00, 0x20 };
        var addr = Walk(chain);
        if (addr != 0 && _bot.PeekAbsolute(addr, 0x158) is { } d && Try(() => new PB8(d)) is { } pk)
            snap.Slots.Add(new("Wild battle (current or last)", pk));
        else snap.Notes.Add("No wild Pokémon in memory yet - start a battle.");
    }

    // ---- Legends: Arceus
    private void ReadPla(EncounterSnapshot snap)
    {
        var battle = Walk(new long[] { 0x42A6F00, 0xD0, 0xB8, 0x300, 0x70, 0x60, 0x98, 0x10, 0x00 });
        var keys = new HashSet<string>();
        if (battle != 0 && _bot.PeekAbsolute(battle, 0x168) is { } b && Try(() => new PA8(b)) is { } bp)
        {
            var s = new EncounterSlot("Battle (current or last)", bp);
            snap.Slots.Add(s);
            keys.Add($"{bp.PID:X8}{bp.EncryptionConstant:X8}");
        }
        int n = 0;
        foreach (var v in new long[] { 0x90, 0xF0, 0x150, 0x1B0, 0x210 })
        {
            n++;
            var a = Walk(new long[] { 0x42A6F00, 0x98, v, 0x10, 0x58, 0x00 });
            if (a == 0 || _bot.PeekAbsolute(a, 0x168) is not { } d || Try(() => new PA8(d)) is not { } pk) continue;
            if (!PersonalTable.LA.IsPresentInGame(pk.Species, pk.Form) || !keys.Add($"{pk.PID:X8}{pk.EncryptionConstant:X8}")) continue;
            snap.Slots.Add(new($"Nearby {n}", pk));
        }
        if (snap.Slots.Count == 0) snap.Notes.Add("No Pokémon found near you yet - walk somewhere with Pokémon or start a battle.");
    }

    // ---- Scarlet / Violet: the "Overworld" save block (the Pokémon spawned around the player), as NotForkBot / PokeViewer read it
    private const uint OverworldKey = 0x173304D8;

    // The Pokémon you're battling isn't read in Scarlet/Violet: on 4.0.0 the game rebuilds it somewhere new in memory for every
    // battle (no pointer path reaches it twice) and leaves earlier battles' copies behind, so no reading of it was reliable.
    // The map list holds it before the battle (the game autosaves after every battle).
    private void ReadSv(EncounterSnapshot snap)
    {
        var data = ReadSvBlock(OverworldKey);
        var keys = new HashSet<string>();
        for (int i = 0; i * 0x1D4 + 0x158 <= data.Length; i++)
        {
            var raw = data.AsSpan(i * 0x1D4, 0x158).ToArray();
            if (raw.All(x => x == 0)) continue;
            if (Try(() => new PK9(raw)) is not { } pk) continue;
            if (!PersonalTable.SV.IsPresentInGame(pk.Species, pk.Form)) continue;
            if (keys.Add($"{pk.PID:X8}{pk.EncryptionConstant:X8}")) snap.Slots.Add(new($"On the map {snap.Slots.Count + 1}", pk));
        }
        snap.Notes.Add(snap.Slots.Count == 0
            ? "No Pokémon around you in the game's map list - \"Save & read the map\" saves the game so the list in memory is current."
            : "\"On the map\" = the Pokémon spawned around you as of the last save. With Auto Save on, the game saves after every battle; " +
              "\"Save & read the map\" saves now. The Pokémon you walk into is one of them (Scarlet/Violet's battle Pokémon itself can't be read).");
    }

    private byte[] ReadSvBlock(uint key) => ReadSvBlock(_bot, key, ref _svBlockAddress);

    /// <summary>One of Scarlet/Violet's save blocks, as of the last save; <paramref name="_svBlockAddress"/> remembers where it is (0 = look it up).</summary>
    internal static byte[] ReadSvBlock(SysBotSession _bot, uint key, ref ulong _svBlockAddress)
    {
        if (_svBlockAddress == 0)
        {
            var baseBlock = Walk(_bot, new long[] { 0x47350D8, 0xD8, 0x0, 0x0, 0x30, 0x0 });
            if (baseBlock == 0) throw new IOException("Couldn't find Scarlet/Violet's save data in memory (is the game past the title screen, version 4.0.0?).");
            var range = Abs(_bot, baseBlock + 8, 16);
            ulong start = BinaryPrimitives.ReadUInt64LittleEndian(range), end = BinaryPrimitives.ReadUInt64LittleEndian(range.AsSpan(8));
            ulong found = 0;
            while (start < end)
            {
                var count = (end - start) / 48;
                var mid = start + (count >> 1) * 48;
                var k = BinaryPrimitives.ReadUInt32LittleEndian(Abs(_bot, mid, 4));
                if (k == key) { found = mid; break; }
                if (k >= key) end = mid; else start = mid + 48;
            }
            if (found == 0) throw new IOException("Scarlet/Violet's save data wasn't found in memory.");
            _svBlockAddress = BinaryPrimitives.ReadUInt64LittleEndian(Abs(_bot, found + 8, 8));
        }
        var header = Decrypt(key, Abs(_bot, _svBlockAddress, 5));
        var size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1));
        if (size is 0 or > 0x40000) { _svBlockAddress = 0; throw new IOException("Scarlet/Violet's save data didn't read correctly - try again."); }
        var all = new byte[5 + size];
        for (int off = 0; off < all.Length; off += 0x1000)
            Abs(_bot, _svBlockAddress + (ulong)off, Math.Min(0x1000, all.Length - off)).CopyTo(all, off);
        return Decrypt(key, all)[5..];
    }

    /// <summary>
    /// Follows a pointer chain like sys-botbase's pointerAll (first jump from main, the last offset added, not followed), but
    /// with plain reads: sys-botbase-cpp never answers a pointerAll whose chain hits a null pointer (e.g. the battle object
    /// once the battle is over), which froze the viewer. 0 = the chain is broken right now.
    /// </summary>
    private ulong Walk(IReadOnlyList<long> chain) => Walk(_bot, chain);

    internal static ulong Walk(SysBotSession bot, IReadOnlyList<long> chain)
    {
        if (bot.PeekMain((ulong)chain[0], 8) is not { } first) return 0;
        var a = BinaryPrimitives.ReadUInt64LittleEndian(first);
        for (int i = 1; i < chain.Count - 1; i++)
        {
            if (a < 0x1000000 || bot.PeekAbsolute(a + (ulong)chain[i], 8) is not { } next) return 0;
            a = BinaryPrimitives.ReadUInt64LittleEndian(next);
        }
        return a < 0x1000000 ? 0 : a + (ulong)chain[^1];
    }

    private static byte[] Abs(SysBotSession bot, ulong addr, int size) => bot.PeekAbsolute(addr, size) ?? throw new IOException("sys-botbase couldn't read the game's memory.");

    private static byte[] Decrypt(uint key, byte[] block)
    {
        var rng = new SCXorShift32(key);
        for (int i = 0; i < block.Length; i++) block[i] ^= rng.Next();
        return block;
    }

    // ---- saving (the overworld lists are only current after a save)
    public override void SaveGame()
    {
        // through the viewer's own connection: sys-botbase-cpp accepts a second one but never answers it, so the presses were lost
        using var control = _bot.TakeController();
        var pad = _bot;
        // the first press of a new connection only attaches the controller
        pad.Send("click LSTICK");
        Thread.Sleep(400);
        if (_title is Scarlet or Violet)
        {
            pad.Tap("X", 2000); pad.Tap("R", 1800); pad.Tap("A", 5000); pad.Tap("B", 1500);
        }
        else
        {
            pad.Tap("X", 1000); pad.Tap("R", 2000); pad.Tap("A", 3500); pad.Tap("B", 1000);
        }
        _svBlockAddress = 0;
    }

    public override void Dispose()
    {
        try { _bot.Dispose(); } catch { }
    }
}

// ====================================================================== 3DS (ShinyForge Link / Rosalina)
internal sealed class ThreeDSEncounters : EncounterReader
{
    private readonly Bot3DS _bot;
    private readonly Game3DS _game;

    public ThreeDSEncounters(Game game, string ip, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(ip)) throw new InvalidOperationException("The 3DS's IP address isn't set yet.");
        _bot = new Bot3DS(new Bot3DSOptions { Host = ip, UseCapture = false });
        if (log != null) _bot.Log += log;
        try { _game = _bot.Connect(game.Id, watchOnly: true); }
        catch { _bot.Close(); throw; }
    }

    public override string Source => $"{_game.Name} on the 3DS (read only)";

    public override EncounterSnapshot Read()
    {
        var snap = new EncounterSnapshot();
        if (_bot.ReadWild() is { } pk) snap.Slots.Add(new("Wild battle (current or last)", pk));
        else snap.Notes.Add("No wild Pokémon in memory yet - start a battle.");
        return snap;
    }

    public override void Dispose() => _bot.Close();
}

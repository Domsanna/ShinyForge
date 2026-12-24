using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>Buttons and the touch screen of the 3DS, as the SOS bot uses them (tests replace it).</summary>
public interface ISosPad
{
    void Press(N3DSButton button);
    void Touch(int x, int y);
    void ReleaseAll();
}

/// <summary>The real 3DS through Rosalina InputRedirection / ShinyForge Link.</summary>
public sealed class InputSosPad : ISosPad
{
    private readonly InputRedirection _input;
    public InputSosPad(InputRedirection input) => _input = input;
    public void Press(N3DSButton button) => _input.Press(button, 120, 350);
    public void Touch(int x, int y) => _input.Touch(x, y, 0.10);
    public void ReleaseAll() => _input.ReleaseAll();
}

/// <summary>Where the SOS bot touches the bottom screen (320 x 240). Saved as sos_layout.json so it can be lined up
/// with the real screen without a new version.</summary>
public sealed class SosLayout
{
    /// <summary>Bumped when the built-in spots change: an older saved file is replaced.</summary>
    public const int CurrentVersion = 4;
    /// <summary>0 when the saved file has none (the first files had none): such a file is replaced.</summary>
    public int Version { get; set; }
    // measured on a real Ultra Moon (3DS Capture): the command menu has FIGHT on the right, POKÉMON top left, BAG bottom left,
    // RUN at the bottom; the moves are four bars down the right side (the "i" info buttons at x 150 are avoided); the
    // in-battle party screen has two columns; tapping a Pokémon opens a box with Switch in the middle
    public int[] FightButton { get; set; } = { 285, 120 };
    public int[][] Moves { get; set; } = { new[] { 250, 48 }, new[] { 250, 103 }, new[] { 250, 158 }, new[] { 250, 212 } };
    public int[] FoeLeft { get; set; } = { 95, 60 };
    public int[] FoeRight { get; set; } = { 225, 60 };
    public int[] PokemonButton { get; set; } = { 40, 95 };
    public int[][] PartySlots { get; set; } =
        { new[] { 80, 40 }, new[] { 240, 60 }, new[] { 80, 95 }, new[] { 240, 115 }, new[] { 80, 150 }, new[] { 240, 170 } };
    public int[] SwitchIn { get; set; } = { 180, 180 };
    // the Bag in battle: BAG bottom left of the command menu; pocket tabs along the bottom (Roto Powers, HP/PP restore,
    // status, Poké Balls, battle items); seven item rows on the right; tapping an item shows it with a Use button; a
    // medicine then asks which Pokémon - the one in battle is the top of the party list on the left
    public int[] BagButton { get; set; } = { 30, 170 };
    public int[][] BagTabs { get; set; } = { new[] { 127, 228 }, new[] { 165, 228 }, new[] { 207, 228 }, new[] { 250, 228 }, new[] { 295, 228 } };
    public int MedicineTab { get; set; } = 1;
    public int BattleItemsTab { get; set; } = 4;
    public int ItemRowX { get; set; } = 235;
    public int ItemRowFirstY { get; set; } = 18;
    public int ItemRowStep { get; set; } = 28;
    public int ItemRows { get; set; } = 7;
    public int[] ItemUse { get; set; } = { 180, 220 };
    // Sun / Moon's battle Bag (measured on a real Sun): four pocket tabs along the TOP (HP/PP restore, status restore, Poké
    // Balls, battle items), the seven item rows from y 47 (28 apart); the item's Use button and the "which Pokémon" list
    // (the one in battle at the top left) are where Ultra Moon has them
    public int[][] SunMoonBagTabs { get; set; } = { new[] { 170, 12 }, new[] { 210, 12 }, new[] { 253, 12 }, new[] { 295, 12 } };
    public int SunMoonItemRowFirstY { get; set; } = 47;
    public int[] BagPokemonInBattle { get; set; } = { 70, 25 };
    /// <summary>Which side the Pokémon that calls for help stands on once a helper has come (the helper takes the other) -
    /// only used when the HP bars on the top screen can't tell them apart. Seen on a real Ultra Moon: the caller on the right.</summary>
    public string CallerSide { get; set; } = "Right";

    public static string FilePath => Path.Combine(AppPaths.DataDir, "sos_layout.json");

    public static SosLayout Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<SosLayout>(File.ReadAllText(FilePath)) is { Version: >= CurrentVersion } saved)
                return saved;
        }
        catch { }
        var d = new SosLayout { Version = CurrentVersion };
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true })); } catch { }
        return d;
    }
}

public sealed class SosOptions
{
    public string Host { get; set; } = "";
    /// <summary>Do the Harvest set-up first (Skill Swap, then Bestow / Trick, then switch to the False Swipe Pokémon).</summary>
    public bool DoSetup { get; set; } = true;
    /// <summary>Which move of the False Swipe Pokémon knocks out the helpers (0-3), or -1 = the first move that isn't False Swipe.</summary>
    public int KoMove { get; set; } = -1;
    /// <summary>Stop when the chain reaches this length (int.MaxValue = no limit: on until a shiny or a stop target).</summary>
    public int MaxChain { get; set; } = int.MaxValue;
    public int TurnTimeoutMs { get; set; } = 60_000;
    /// <summary>No helper: use an Adrenaline Orb from the Bag instead of a move (the first works; later ones pass the turn
    /// for free - not used up, no PP).</summary>
    public bool UseOrb { get; set; } = true;
    /// <summary>Use a Max Elixir / Elixir on the Pokémon in battle when False Swipe or the knock-out move runs low.</summary>
    public bool RestorePp { get; set; } = true;
    public int LowPp { get; set; } = 3;
    /// <summary>Use a Max Potion (else a Full Restore / Hyper Potion) on the Pokémon in battle when its HP bar is at or below <see cref="LowHp"/>.</summary>
    public bool RestoreHp { get; set; } = true;
    public double LowHp { get; set; } = 0.5;
    /// <summary>Use a Full Restore on the Pokémon in battle the turn after it gets a status condition (paralysis, sleep, poison,
    /// burn, freeze), read from the badge on its HP box.</summary>
    public bool CureStatus { get; set; } = true;
    public SosLayout Layout { get; set; } = new() { Version = SosLayout.CurrentVersion };
    public Func<Screen7.Reading>? Screen { get; set; }
    /// <summary>Saves the bottom screen the first time each step is reached (to line the touch spots up). Null = off.</summary>
    public Action<string>? SaveScreen { get; set; }
    /// <summary>The bottom screen right now, to wait for animations to finish (null = don't wait; tests).</summary>
    public Func<Frame?>? Bottom { get; set; }
    /// <summary>The top screen right now, to tell the caller from the helper by their HP bars (null = use CallerSide).</summary>
    public Func<Frame?>? Top { get; set; }
    public Func<PKM, string?>? StopRule { get; set; }
    /// <summary>The SOS hunt window's target (null = stop on every shiny and the stop rules, as before).</summary>
    public SosTarget? Target { get; set; }
    /// <summary>The party as entered in the SOS hunt window, checked against the game before the chain starts (null = not entered).</summary>
    public List<SosPartyMember>? Party { get; set; }
    /// <summary>The party slot that False Swipes (-1 = the first that knows it).</summary>
    public int SwiperSlot { get; set; } = -1;
    /// <summary>Once the caller is at 1 HP, switch to the Pokémon that knows Imprison, use it, then knock out helpers with that
    /// Pokémon's other moves.</summary>
    public bool UseImprison { get; set; } = true;
    /// <summary>The party slot with Imprison (-1 = the swiper if it knows it, else the first that does).</summary>
    public int ImprisonSlot { get; set; } = -1;
    /// <summary>The Imprison Pokémon's knock-out moves (0-3) in use order (null = every safe move it has).</summary>
    public int[]? ImprisonKoMoves { get; set; }
    /// <summary>The party slot that comes in to knock out helpers once the caller is at 1 HP (-1 = the False Swipe Pokémon).</summary>
    public int KnockerSlot { get; set; } = -1;
    /// <summary>Its knock-out moves (0-3) in use order (null = every safe move it has).</summary>
    public int[]? KnockerKoMoves { get; set; }
    /// <summary>Warn when this few of an item the hunt uses are left.</summary>
    public int LowItems { get; set; } = 5;
    /// <summary>Where the chain's note is kept, so a stopped chain goes on where it was (null = none; tests).</summary>
    public string? ResumeFile { get; set; }
    /// <summary>Tests: the name of your Pokémon in battle, instead of reading the top screen.</summary>
    public Func<string?>? ReadName { get; set; }
    public string LogFile { get; set; } = Path.Combine(AppPaths.DataDir, "3ds_sos_chain.csv");
}

/// <summary>Memory of an SOS battle in Sun / Moon / Ultra Sun / Ultra Moon (from PokeReader, checked on a real Ultra Moon):
/// the wild Pokémon and the helpers it calls sit in four 484-byte slots (each starts with the 232-byte PK7); the chain
/// counter and the Adrenaline Orb flag are bytes; the battle copy of the party is six 484-byte slots.</summary>
public sealed record SosMap(uint Foes, uint Chain, uint Orb, uint Party)
{
    public const int Stride = 484;
    public static readonly SosMap SunMoon = new(0x3002F7B8, 0x3003960D, 0x3003960C, 0x34195E10);
    public static readonly SosMap UltraSunMoon = new(0x3002F9A0, 0x300397F9, 0x300397F8, 0x33F7FA44);
    public static SosMap For(Game3DS g) => g.ShinyForgeId is "3ds_usun" or "3ds_umoon" ? UltraSunMoon : SunMoon;

    /// <summary>Which foe slot the newest helper is in (PokeReader's rule: the helpers take slots 1, 2, 3 in turn).</summary>
    public static int HelperSlot(int chain) => chain <= 0 ? 0 : (chain - 1) % 3 + 1;
}

/// <summary>
/// SOS chaining bot for Sun / Moon / Ultra Sun / Ultra Moon. The Harvest set-up: the lead (Exeggutor or Trevenant with
/// Harvest, holding a Leppa Berry) Skill Swaps Harvest onto the wild Pokémon and gives it the Leppa Berry (Bestow, or
/// Trick / Switcheroo), so it can call for help for ever without running out of PP; then the False Swipe Pokémon comes
/// in. Each turn after that: a helper on the field is knocked out (never the caller), otherwise False Swipe on the caller
/// (it can't faint from it). Every helper is read from memory, logged, and the bot stops on a shiny (or a stop rule)
/// with the game left in the battle. The screen is watched through 3DS Capture to know when a move can be picked.
/// </summary>
public sealed class SosChain7
{
    public const ushort SkillSwap = 285, Bestow = 516, Trick = 271, Switcheroo = 415, FalseSwipe = 206;
    public const int Harvest = 139, LeppaBerry = 154;

    private readonly SosOptions _o;
    private I3DSMemory? _mem;
    private ISosPad? _pad;
    private InputRedirection? _input;
    private SosMap _map = SosMap.UltraSunMoon;
    public Game3DS? Game { get; private set; }
    public event Action<string>? Log;
    public event Action<string>? Warning;
    public event Action<PKM, bool>? Encounter;   // a helper, isStopTarget
    /// <summary>An item the hunt needs is running out (the message) - for a phone alert.</summary>
    public event Action<string>? LowItem;

    public int Chain { get; private set; }
    public int Helpers { get; private set; }

    // ------------------------------------------------------------------ what the SOS hunt window shows while it runs
    /// <summary>A Pokémon the chain met: when, at which chain, whether it stopped the hunt and why (or why not).</summary>
    public sealed record Met(DateTime Time, int Chain, PKM Pokemon, bool Stop, string Why);
    private readonly List<Met> _met = new();
    public DateTime StartedAt { get; private set; } = DateTime.Now;
    /// <summary>The last Pokémon met, newest last.</summary>
    public IReadOnlyList<Met> Recent { get { lock (_met) return _met.TakeLast(12).ToList(); } }
    /// <summary>Seconds between helpers lately (the last 20), or null before there are two.</summary>
    public double? SecondsPerCall
    {
        get
        {
            lock (_met)
            {
                var t = _met.TakeLast(21).Select(m => m.Time).ToList();
                return t.Count < 2 ? null : (t[^1] - t[0]).TotalSeconds / (t.Count - 1);
            }
        }
    }
    /// <summary>Every item in the Bag and how many (read from memory), or null when the Bag couldn't be read.</summary>
    public Dictionary<int, int>? BagCounts { get; private set; }
    /// <summary>Sun / Moon: the game's counter starts over after 255 (and the shiny odds with it).</summary>
    public bool CounterRollsOver => _map != SosMap.UltraSunMoon;
    /// <summary>The chain the shiny odds, perfect IVs and Hidden Ability of the next helper go by.</summary>
    public int BonusChain => SosOdds.Counter(Chain, CounterRollsOver);
    public bool ShinyCharm => BagCounts?.ContainsKey(Bag7.ShinyCharm) == true;
    /// <summary>Items the bot used this run, by name.</summary>
    public Dictionary<string, int> UsedItems { get; } = new();
    /// <summary>How full the caller's HP bar is (0-1), last read.</summary>
    public double? CallerHp { get; private set; }
    private uint? _bagAt;
    private bool _bagLooked;
    private readonly HashSet<string> _lowWarned = new();
    private int _extraSwipes, _sameBar;
    private bool _helperOut;
    private bool _callerSwiped;
    private int _turnsSinceCall;
    // Imprison: in effect now, turned off for the run, which knock-out move is first, the last one used, missed knock-outs
    private bool _imprisoned, _imprisonOff;
    // Imprison's PP just before it was chosen (-1 = nothing to check), and how often in a row it didn't go through
    private int _imprisonPp = -1, _imprisonMisses;
    private int _impKoAt, _lastKo = -1, _koMisses;
    /// <summary>The newest helper (its Pickup decides how it's knocked out).</summary>
    private PKM? _helper;
    /// <summary>Knock-out moves the newest helper survived.</summary>
    private readonly HashSet<int> _survived = new();
    private readonly HashSet<string> _saved = new();

    public SosChain7(SosOptions o) => _o = o;

    /// <summary>Tests: a fake 3DS.</summary>
    public SosChain7(SosOptions o, Game3DS game, I3DSMemory mem, ISosPad pad) : this(o)
    {
        Game = game; _mem = mem; _pad = pad; _map = SosMap.For(game);
    }

    // every line also goes to ShinyForge's log with its time (a 3-minute stall at the battle menu on a real Sun couldn't be
    // placed from the window's log, which has no times)
    private void Say(string s) { Log?.Invoke(s); if (_mem != null) AppPaths.Log("SOS: " + s.Trim()); }
    private void Warn(string s) { Log?.Invoke("⚠ " + s); AppPaths.Log("SOS bot: " + s); Warning?.Invoke(s); }

    // ------------------------------------------------------------------ connection
    public Game3DS Connect(string? preferredGameId)
    {
        Say($"Connecting to the 3DS at {_o.Host}...");
        ShinyForgeLink? found = null;
        for (int i = 0; i < 3 && found == null; i++) { found = ShinyForgeLink.TryConnectShared(_o.Host); if (found == null) Thread.Sleep(1500); }
        if (found is { } link)
        {
            Say($"Using ShinyForge Link (Luma {link.Hello.LumaText}, battery {link.Hello.BatteryPercent}%).");
            if (!link.Hello.InputRedirectionOn)
                Warn("Rosalina's InputRedirection is off, so button presses won't arrive. Open Rosalina (L + Down + Select) → InputRedirection.");
            UseLink(link);
        }
        else
        {
            Say("ShinyForge Link isn't running on the 3DS - using Rosalina's debugger (run the ShinyForge Link launcher on the 3DS for steadier reads).");
            _input = new InputRedirection(_o.Host);
            var gdb = new LumaGdb(_o.Host);
            _mem = gdb;
            gdb.Connect();
        }
        _input.ReleaseAll();
        _pad = new InputSosPad(_input);
        var procs = _mem.ListProcesses();
        var game = Games3DS.Detect(procs, preferredGameId);
        if (game is not { Gen: 7, Gb: null })
            throw new InvalidOperationException("SOS chaining needs Sun, Moon, Ultra Sun or Ultra Moon running on the 3DS.");
        Game = game;
        _mem.Attach(Games3DS.FindProcess(procs, game)!.Pid);
        _map = SosMap.For(game);
        Say($"Detected {(game.ShinyForgeId is "3ds_usun" or "3ds_umoon" ? "Ultra Sun / Ultra Moon" : "Sun / Moon")}.");
        return game;
    }

    private ShinyForgeLink? _link;

    private void UseLink(ShinyForgeLink link)
    {
        _link = link;
        link.ConnectionChanged += m => Say("   " + m);   // "Lost the connection ... reconnecting" / "Reconnected"
        _input = new InputRedirection(_o.Host, link);
        _mem = new LinkMemory(link, ownsLink: true);
        _pad = new InputSosPad(_input);
    }

    /// <summary>After the Link itself gave up: keeps trying to reach the 3DS for <paramref name="patience"/>, then attaches
    /// to the game again. False when it never came back (or Stop was pressed).</summary>
    private bool ReconnectLink(CancellationToken token, TimeSpan patience)
    {
        Say($"Trying to reach the 3DS again for up to {patience.TotalMinutes:0} minutes (is it on and on Wi-Fi?)...");
        if (_link != null) _link.ReconnectFor = TimeSpan.Zero;   // the dead connection: letting go must not start its own 2-minute retry
        try { _input?.Dispose(); } catch { }
        try { _mem?.Dispose(); } catch { }
        var until = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        while (!token.IsCancellationRequested && Environment.TickCount64 < until)
        {
            try
            {
                if (ShinyForgeLink.TryConnectShared(_o.Host) is { } link)
                {
                    // a quick try per attempt here (the Link's own 2-minute retry would overrun this wait); restored once back
                    link.ReconnectFor = TimeSpan.FromSeconds(3);
                    UseLink(link);
                    var procs = _mem!.ListProcesses();
                    link.ReconnectFor = TimeSpan.FromMinutes(2);
                    if (Games3DS.FindProcess(procs, Game!) is not { } proc) { Warn("The 3DS is back but the game isn't running - stopping."); return false; }
                    _mem.Attach(proc.Pid);
                    _ppBlocks.Clear();   // found again on the next turn
                    return true;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { }
            token.WaitHandle.WaitOne(5000);
        }
        return false;
    }

    /// <summary>For the self-test: the long reconnect on its own.</summary>
    public bool ReconnectForTest(TimeSpan patience) => ReconnectLink(CancellationToken.None, patience);

    public void Close()
    {
        try { _pad?.ReleaseAll(); } catch { }
        try { _input?.Dispose(); } catch { }
        try { _mem?.Dispose(); } catch { }
    }

    // ------------------------------------------------------------------ memory
    private PKM? ReadPk(uint addr)
    {
        try
        {
            var pk = new PK7(Mem(addr, 232));
            return pk.Species is > 0 and <= 807 && pk.ChecksumValid ? pk : null;
        }
        catch (IOException) { throw; }
        catch { return null; }
    }

    public PKM? Foe(int slot) => ReadPk(_map.Foes + (uint)(slot * SosMap.Stride));
    public PKM? PartyMember(int slot) => ReadPk(_map.Party + (uint)(slot * SosMap.Stride));
    public int ReadChain() => Mem(_map.Chain, 1)[0];

    /// <summary>The highest number the game's own chain counter shows.</summary>
    public const int GameChainTop = 255;

    /// <summary>A memory read. Through ShinyForge Link a reply under one network packet (~1460 bytes) waits ~40 ms for the
    /// network (measured: 2 bytes 50 ms, 1600 bytes 8 ms), so small reads are made 1600 bytes long and cut down.</summary>
    private byte[] Mem(uint addr, int length)
    {
        if (_mem is not LinkMemory || length >= 1600) return _mem!.Read(addr, length);
        try { return _mem.Read(addr, 1600).AsSpan(0, length).ToArray(); }
        catch (IOException) { throw; }
        catch { return _mem.Read(addr, length); }   // near the end of a memory block: the exact size
    }
    private readonly Dictionary<string, int> _itemRow = new();
    /// <summary>The Bag pocket each item was found in (searched for once, then gone to straight away).</summary>
    private readonly Dictionary<string, int> _itemTab = new();
    private bool SunMoonBag => _map == SosMap.SunMoon;
    private int[][] BagTabs => SunMoonBag ? _o.Layout.SunMoonBagTabs : _o.Layout.BagTabs;
    private int RowY(int row) => (SunMoonBag ? _o.Layout.SunMoonItemRowFirstY : _o.Layout.ItemRowFirstY) + row * _o.Layout.ItemRowStep;
    private int MedicineTab => SunMoonBag ? 0 : _o.Layout.MedicineTab;
    private int StatusTab => SunMoonBag ? 1 : 2;
    private int BattleItemsTab => SunMoonBag ? 3 : _o.Layout.BattleItemsTab;
    /// <summary>Where the live PP of the Pokémon with these moves was found.</summary>
    private readonly Dictionary<string, uint> _ppBlocks = new();

    /// <summary>Live PP of the Pokémon with these moves in this battle, or null when it can't be found. The battle keeps
    /// each party Pokémon's moves as 14-byte entries (move, PP, max PP, PP Ups, flag, the same again, 1) - found by the
    /// moves near the start of the battle heap (measured on Ultra Moon: 0x30002964 + 0x330 per party slot), so no fixed
    /// address per game.</summary>
    public int[]? LivePp(ushort[] moves)
    {
        try
        {
            var key = string.Join(",", moves);
            if (_ppBlocks.TryGetValue(key, out var at) && Mem(at, 56) is var now && Matches(now, 0, moves)) return Pp(now);
            _ppBlocks.Remove(key);
            for (uint a = 0x30000000; a < 0x30010000; a += 0x7F00)
            {
                var b = _mem!.Read(a, 0x8000);
                for (int i = 0; i + 56 <= b.Length; i += 2)
                    if (Matches(b, i, moves)) { _ppBlocks[key] = a + (uint)i; return Pp(b.AsSpan(i, 56).ToArray()); }
            }
        }
        catch (IOException) { throw; }
        catch { }
        return null;
        static int[] Pp(byte[] e) => Enumerable.Range(0, 4).Select(k => (int)e[k * 14 + 2]).ToArray();
    }

    private static bool Matches(byte[] b, int i, ushort[] moves)
    {
        for (int k = 0; k < 4; k++)
        {
            int e = i + k * 14;
            if (BitConverter.ToUInt16(b, e) != moves[k] || BitConverter.ToUInt16(b, e + 6) != moves[k]) return false;
            if (moves[k] != 0 && (b[e + 3] == 0 || b[e + 2] > b[e + 3])) return false;   // max PP set, PP not above it
        }
        return moves.Any(m => m != 0);
    }

    public bool OrbActive() => (Mem(_map.Orb, 1)[0] & 1) != 0;

    private static string Name(PKM pk) => SpeciesName.GetSpeciesName(pk.Species, 2);
    private static string Key(PKM pk) => $"{pk.EncryptionConstant:X8}{pk.PID:X8}{pk.Species}";

    /// <summary>Where each party slot sits in the battle's copy of the party (battle position → party slot), or null when it
    /// couldn't be matched up. The battle lists the Pokémon in battle first, and a switch swaps two places.</summary>
    private int[]? _battleOrder;

    private static bool Same(PKM a, PKM b) => a.EncryptionConstant == b.EncryptionConstant && a.PID == b.PID && a.Species == b.Species;

    /// <summary>The party in its real order (slot 1 first). During a battle the game reorders both its battle copy of the
    /// party and the party next to the trainer data (the one in battle first - seen on a real Sun: Smeargle switched in for the
    /// Exeggutor lead read Smeargle, Exeggutor, ...). The order from the start of the battle is kept in the battle heap just
    /// before the wild Pokémon (Sun: 0x3002E070, the foes at 0x3002F7B8), so it's taken from there; each Pokémon is taken from
    /// the battle copy, which has its live PP and HP. The battle copy alone when the party can't be read.</summary>
    private List<PKM?> GameParty()
    {
        var battle = Enumerable.Range(0, 6).Select(PartyMember).ToList();
        _battleOrder = null;
        try
        {
            if (_mem != null && Game != null && Boxes3DS.ReadParty(_mem, Game) is { Count: > 0 } now)
            {
                // in a battle when the battle copy holds this party; only then is the start-of-battle order looked for (a copy left
                // from an earlier battle could be in an order changed since)
                var inBattle = battle.Count(x => x != null) == now.Count && battle.Where(x => x != null).All(x => now.Any(r => Same(r, x!)));
                var real = inBattle ? StartOrder(now) ?? now : now;
                if (inBattle) _battleOrder = battle.Where(x => x != null).Select(x => real.FindIndex(r => Same(r, x!))).ToArray();
                // not in a battle (or another party's battle left in memory): the party next to the trainer data is in its real order
                var list = real.Select(r => (inBattle ? battle.FirstOrDefault(x => x != null && Same(x, r)) : null) ?? r).Select(x => (PKM?)x).ToList();
                while (list.Count < 6) list.Add(null);
                return list;
            }
        }
        catch (Exception e) { AppPaths.Log("SOS bot (party order): " + e.Message); }
        return battle;
    }

    /// <summary>The party's order at the start of the battle: copies of the party a battle slot (484 bytes) apart in the 8 KB
    /// before the wild Pokémon (null = not found - not in a battle, or another layout).</summary>
    private List<PKM>? StartOrder(IReadOnlyList<PKM> members)
    {
        const int Back = 0x2000;
        var d = _mem!.Read(_map.Foes - Back, Back);
        var found = new Dictionary<int, PKM>();
        for (int off = 0; off + 232 <= Back; off += 4)
            if (TradeOffer3DS.Decode(Game!, d, off) is { } pk && members.Any(m => Same(m, pk))) found[off] = pk;
        foreach (var start in found.Keys.OrderBy(k => k))
        {
            var run = Enumerable.Range(0, members.Count).Select(i => found.GetValueOrDefault(start + i * SosMap.Stride)).ToList();
            if (run.All(r => r != null) && members.All(m => run.Count(r => Same(r!, m)) == 1)) return run!;
        }
        return null;
    }

    /// <summary>The plan worked out from the party: which moves and which Pokémon.</summary>
    public sealed record Plan(int SetupSkillSwap, int SetupGive, string GiveName, int SwiperSlot, int SwipeMove, int KoMove, string Lead, string Swiper, string KoName)
    {
        public ushort[]? SwiperMoves { get; init; }
        /// <summary>The Imprison Pokémon's party slot (-1 = no Imprison), its Imprison move, its knock-out moves in use order,
        /// its False Swipe (-1 = it has none), its name and moves.</summary>
        public int ImprisonSlot { get; init; } = -1;
        public int ImprisonMove { get; init; } = -1;
        public int[] ImprisonKo { get; init; } = Array.Empty<int>();
        public int ImprisonSwipe { get; init; } = -1;
        public string Imprisoner { get; init; } = "";
        public ushort[]? ImprisonerMoves { get; init; }
        /// <summary>Every party slot's name ("" = empty).</summary>
        public string[] Names { get; init; } = Array.Empty<string>();
        /// <summary>A Pokémon other than the swiper uses Imprison (so the bot switches to it).</summary>
        public bool SwitchesToImprison => ImprisonSlot >= 0 && ImprisonSlot != SwiperSlot;
    }

    /// <summary>The party slot of the Imprison Pokémon in the game's party, or -1.</summary>
    /// <summary>The plan for the caller in battle now (its real moves and ability) and the party in the game.</summary>
    private SosAutoPlan AutoPlan(IReadOnlyList<PKM?> party)
    {
        var caller = Foe(0) is { } c ? SosPlanCaller.From(c) : new SosPlanCaller { Species = _o.Target?.Species ?? 0 };
        return SosPlanner.Build(party.Select(p => p == null ? null : SosPlanMon.From(p)).ToList(), caller, new SosPlanChoices
        {
            SwiperSlot = _o.SwiperSlot, KoMove = _o.KoMove, DoSetup = _o.DoSetup, UseImprison = _o.UseImprison, ImprisonSlot = _o.ImprisonSlot,
            ImprisonKoMoves = _o.ImprisonKoMoves, UseOrb = _o.UseOrb, UltraGame = _map == SosMap.UltraSunMoon,
            KnockerSlot = _o.KnockerSlot, KnockerKoMoves = _o.KnockerKoMoves,
        });
    }

    public Plan MakePlan()
    {
        var party = GameParty();
        var lead = party[0] ?? throw new InvalidOperationException("Couldn't read your party (is the battle on?).");
        // the party entered in the SOS hunt window must be the one in the game: the bot taps moves by their place in the list
        if (_o.Party is { Count: > 0 } entered && PartyDifferences(party, entered) is { Count: > 0 } diffs && diffs.Any(d => d.Level == 2))
            throw new InvalidOperationException("Your party isn't the one entered in the SOS hunt window:\n" + string.Join("\n", diffs.Select(d => d.Text)) +
                                                "\nFix the party there (or use \"Fill from my 3DS\"), then start again.");
        var auto = AutoPlan(party);
        foreach (var (level, text) in auto.Notes.Where(n => n.Level == 2)) throw new InvalidOperationException(text);
        int swiper = auto.Main, ko = auto.MainKo;
        var sw = party[swiper]!;
        int swipe = Array.IndexOf(sw.Moves, FalseSwipe);
        int skill = -1, give = -1;
        string giveName = "";
        if (auto.Setup)
        {
            skill = Array.IndexOf(lead.Moves, SkillSwap);
            foreach (var (m, n) in new[] { (Bestow, "Bestow"), (Trick, "Trick"), (Switcheroo, "Switcheroo") })
                if (Array.IndexOf(lead.Moves, m) is var i and >= 0) { give = i; giveName = n; break; }
        }
        foreach (var step in auto.Steps) Say("Plan: " + step);
        foreach (var (level, text) in auto.Notes.Where(n => n.Level == 1)) Say("   (" + text + ")");
        var moveNames = GameInfo.Strings.Move;
        int imp = auto.Imprisoner, impMove = -1, impSwipe = -1;
        int[] impKo = auto.ImprisonKo;
        if (imp >= 0)
        {
            var ip = party[imp]!;
            // the Pokémon that comes in at 1 HP uses Imprison first - unless it's the one picked only to knock out helpers
            impMove = auto.SecondImprisons ? Array.IndexOf(ip.Moves, (ushort)SosMoves.Imprison) : -1;
            impSwipe = Array.IndexOf(ip.Moves, FalseSwipe);
        }
        return new Plan(skill, give, giveName, swiper, swipe, ko, Name(lead), Name(sw), moveNames[sw.Moves[ko]])
        {
            SwiperMoves = sw.Moves.ToArray(),
            ImprisonSlot = imp, ImprisonMove = impMove, ImprisonKo = impKo, ImprisonSwipe = impSwipe,
            Imprisoner = imp >= 0 ? Name(party[imp]!) : "", ImprisonerMoves = imp >= 0 ? party[imp]!.Moves.ToArray() : null,
            // the battle shows a nickname when there is one
            Names = party.Select(p => p == null ? "" : p.IsNicknamed && p.Nickname.Length > 0 ? p.Nickname : Name(p)).ToArray(),
        };
    }

    /// <summary>One line of the pre-start check: 0 = fine, 1 = a warning, 2 = must be fixed first.</summary>
    public sealed record CheckLine(int Level, string Text);

    private static string MoveName(int m) => m > 0 && m < GameInfo.Strings.Move.Count ? GameInfo.Strings.Move[m] : "-";

    /// <summary>Where the game's party and the entered one differ. A difference in the lead or the False Swipe Pokémon must be
    /// fixed (2); elsewhere it's a warning (1).</summary>
    public List<CheckLine> PartyDifferences(IReadOnlyList<PKM?> game, IReadOnlyList<SosPartyMember> entered)
    {
        var lines = new List<CheckLine>();
        var swiper = _o.SwiperSlot is >= 0 and < 6 ? _o.SwiperSlot : entered.ToList().FindIndex(m => m.Moves.Contains(FalseSwipe));
        var imprisoner = !_o.UseImprison ? -1 : _o.ImprisonSlot is >= 0 and < 6 ? _o.ImprisonSlot : entered.ToList().FindIndex(m => m.Species > 0 && m.Moves.Contains(SosMoves.Imprison));
        var knocker = _o.KnockerSlot is >= 0 and < 6 ? _o.KnockerSlot : -1;
        for (int i = 0; i < 6; i++)
        {
            var g = i < game.Count ? game[i] : null;
            var e = i < entered.Count ? entered[i] : null;
            // the bot taps these Pokémon's moves by their place: a difference there must be fixed
            int level = i == 0 || i == swiper || i == imprisoner || i == knocker ? 2 : 1;
            if ((e == null || e.Species == 0) && g == null) continue;
            if (e == null || e.Species == 0) { lines.Add(new(1, $"Slot {i + 1}: {Name(g!)} is in your party but not entered.")); continue; }
            if (g == null) { lines.Add(new(level, $"Slot {i + 1}: {SpeciesName.GetSpeciesName((ushort)e.Species, 2)} is entered, but the slot is empty in the game.")); continue; }
            if (g.Species != e.Species) { lines.Add(new(level, $"Slot {i + 1}: the game has {Name(g)}, {SpeciesName.GetSpeciesName((ushort)e.Species, 2)} is entered.")); continue; }
            for (int m = 0; m < 4; m++)
                if (g.Moves[m] != e.Moves[m])
                    lines.Add(new(level, $"Slot {i + 1} ({Name(g)}): move {m + 1} is {MoveName(g.Moves[m])} in the game, {MoveName(e.Moves[m])} is entered."));
        }
        return lines;
    }

    /// <summary>The party as the game has it now: species and moves in order (for "Fill from my 3DS").</summary>
    public List<SosPartyMember> ReadParty() =>
        GameParty().Where(p => p != null)
            .Select(p => new SosPartyMember { Species = p!.Species, Moves = p.Moves.Select(m => (int)m).ToArray(), Ability = p.Ability }).ToList();

    /// <summary>
    /// Before the first tap: the battle, the party against what was entered, the set-up Pokémon, the False Swipe Pokémon and
    /// the Bag. Lines of level 2 must be fixed first; the user decides about warnings.
    /// </summary>
    public List<CheckLine> PreCheck()
    {
        var lines = new List<CheckLine>();
        void Ok(string t) => lines.Add(new(0, t));
        void WarnLine(string t) => lines.Add(new(1, t));
        void Fail(string t) => lines.Add(new(2, t));
        if (Foe(0) is { } caller)
        {
            Ok($"In a battle with a wild {Name(caller)} (Lv.{caller.CurrentLevel}) - chain {ReadChain()}.");
            if (ReadChain() > 0) Ok("A chain is already going: Start carries on from where it is. Set-up steps that are done aren't repeated.");
            if (OrbActive()) Ok("The Adrenaline Orb is active.");
            else if (_o.UseOrb) WarnLine("No Adrenaline Orb used yet - the bot uses one on the first turn without a helper.");
            else WarnLine("No Adrenaline Orb used - helpers come far less often without one.");
        }
        else Fail("No wild Pokémon in battle: find and start a battle with the Pokémon you want to chain, then check again.");

        var party = GameParty();
        if (party[0] == null) { Fail("Couldn't read your party."); return lines; }
        if (_o.Party is { Count: > 0 } entered)
        {
            var diffs = PartyDifferences(party, entered);
            if (diffs.Count == 0) Ok("Your party and every move order match what you entered.");
            lines.AddRange(diffs);
        }
        else WarnLine("No party entered - the bot takes the party from the game as it is.");

        var auto = AutoPlan(party);
        if (auto.Steps.Count > 0)
            Ok("The plan:\n" + string.Join("\n", auto.Steps.Select((t, i) => $"{i + 1}. {t}")));
        foreach (var (level, text) in auto.Notes) lines.Add(new(level, text));
        // PP already low for the moves the plan leans on
        if (auto.Main >= 0 && auto.MainKo >= 0 && party[auto.Main] is { } sw)
        {
            var pps = new[] { sw.Move1_PP, sw.Move2_PP, sw.Move3_PP, sw.Move4_PP };
            int swipeLeft = pps[Array.IndexOf(sw.Moves, FalseSwipe)], koLeft = pps[auto.MainKo];
            if (swipeLeft <= _o.LowPp || koLeft <= _o.LowPp)
                WarnLine($"PP is low already: False Swipe {swipeLeft}, {MoveName(sw.Moves[auto.MainKo])} {koLeft}" + (_o.RestorePp ? " (a PP item is used on the first turn)." : "."));
        }
        if (auto.Imprisoner >= 0 && auto.Imprisoner != auto.Main && party[auto.Imprisoner] is { } ip && auto.ImprisonKo.Length > 0)
        {
            var ipp = new[] { ip.Move1_PP, ip.Move2_PP, ip.Move3_PP, ip.Move4_PP };
            if (auto.ImprisonKo.All(k => ipp[k] <= _o.LowPp))
                WarnLine($"{Name(ip)}'s knock-out moves are low on PP already" + (_o.RestorePp ? " (a PP item is used when it comes in)." : "."));
            if (!_o.UseOrb && !ip.Moves.Contains(FalseSwipe))
                WarnLine($"Adrenaline Orbs are off and {Name(ip)} has no False Swipe: on turns with no helper the bot switches back to {Name(party[auto.Main]!)} and stops using Imprison.");
        }

        RefreshBag(warn: false);
        if (BagCounts is not { } bag) WarnLine("Couldn't read your Bag from the 3DS's memory - make sure you have Adrenaline Orbs, Max Elixirs / Elixirs and Max Potions yourself.");
        else
        {
            int Count(params int[] items) => items.Sum(i => bag.GetValueOrDefault(i));
            void Need(bool on, string what, int n, bool mustHave)
            {
                if (!on) return;
                if (n == 0) { if (mustHave) Fail($"No {what} in your Bag."); else WarnLine($"No {what} in your Bag."); }
                else if (n <= _o.LowItems) WarnLine($"Only {n} {what} left.");
                else Ok($"{n} {what} in your Bag.");
            }
            Need(_o.UseOrb, "Adrenaline Orbs", Count(Bag7.AdrenalineOrb), false);
            Need(_o.RestorePp, "Max Elixirs / Elixirs", Count(Bag7.MaxElixir, Bag7.Elixir), false);
            Need(_o.RestoreHp, "Max Potions / Full Restores / Hyper Potions", Count(Bag7.MaxPotion, Bag7.FullRestore, Bag7.HyperPotion), false);
            Ok(ShinyCharm ? "You have the Shiny Charm (more shiny chances)." : "No Shiny Charm.");
        }
        return lines;
    }

    /// <summary>Reads the Bag's counts from memory (finding it the first time) and warns about items running out.</summary>
    public void RefreshBag(bool warn = true)
    {
        if (_mem == null || Game == null) return;
        try
        {
            if (_bagAt == null && !_bagLooked) { _bagLooked = true; _bagAt = Bag7.Find(_mem, Game); }
            if (_bagAt is { } at) BagCounts = Bag7.Read(_mem, Game, at) ?? BagCounts;
        }
        catch (IOException) { throw; }
        catch (Exception e) { AppPaths.Log("SOS bot (Bag): " + e.Message); }
        if (warn) WarnLowItems();
    }

    private void WarnLowItems()
    {
        if (BagCounts is not { } bag) return;
        int Count(params int[] items) => items.Sum(i => bag.GetValueOrDefault(i));
        void Check(bool on, string key, string what, int n)
        {
            if (!on) return;
            var level = n == 0 ? key + ":0" : n <= _o.LowItems ? key + ":low" : null;
            if (level == null || !_lowWarned.Add(level)) return;
            var msg = n == 0 ? $"No {what} left in the Bag." : $"Only {n} {what} left in the Bag.";
            Warn(msg);
            LowItem?.Invoke(msg);
        }
        Check(_o.UseOrb, "orb", "Adrenaline Orbs", Count(Bag7.AdrenalineOrb));
        Check(_o.RestorePp, "pp", "Max Elixirs / Elixirs", Count(Bag7.MaxElixir, Bag7.Elixir));
        Check(_o.RestoreHp, "hp", "Max Potions / Full Restores / Hyper Potions", Count(Bag7.MaxPotion, Bag7.FullRestore, Bag7.HyperPotion));
    }

    // ------------------------------------------------------------------ screen
    private Screen7.Reading Look()
    {
        try { return _o.Screen?.Invoke() ?? (Capture3DS.Available ? Screen7.Now() : new(ScreenState.Unknown, false, "no 3DS Capture")); }
        catch { return new(ScreenState.Unknown, false, "error"); }
    }

    private void Snap(string step)
    {
        if (_o.SaveScreen == null || !_saved.Add(step)) return;
        try { _o.SaveScreen(step); } catch { }
    }

    /// <summary>A status condition seen on the badge of the Pokémon in battle (null = none seen since the last cure).</summary>
    private string? _status;
    private int _turnNo, _ppRetryAt;
    // an item was just used: the turn must be seen to start before the next battle menu counts (on a real Sun the menu showed
    // for a moment between the Bag and the turn, so the next item was tried mid-turn - the BAG tap did nothing, and one such
    // miss turned the Adrenaline Orbs off for the rest of the run)
    private bool _itemJustUsed;
    // the Bag opened (false = the BAG tap did nothing - not a sign the item is missing); Orb searches in a row that found none
    private bool _bagOpened;
    private int _orbMisses;
    /// <summary>The last HP bar reading of the Pokémon in battle during this turn: on Sun / Moon the "What will ... do?" box
    /// covers the HP box at the battle menu, so it's read while the turn plays out.</summary>
    private double? _turnHp;
    private long _nextBoxLook;

    /// <summary>While a turn plays out: the HP and the status badge of the Pokémon in battle, when its box is showing.</summary>
    private void WatchOwnBox()
    {
        if (_o.Top == null || Environment.TickCount64 < _nextBoxLook) return;
        _nextBoxLook = Environment.TickCount64 + 400;
        var top = SafeTop();
        if (OwnHp(top) is not double hp) return;
        _turnHp = hp;
        if (_o.CureStatus && _status == null && TextRecognition.Available && StatusOnBox(top!) is { } st) _status = st;
    }

    /// <summary>The status badge on your Pokémon's HP box - it takes turns with the level ("Lv. 100") at the box's top right
    /// (measured on a real Sun: x 60-145, y 194-212; read as "PARALYSIS", ", PAR.QLYSTS", "- P4RAYSiS").</summary>
    public static string? StatusOnBox(Frame top) => top.Width == 400 && top.Height == 240 ? StatusWord(Ocr(top, 60, 194, 145, 212) ?? "") : null;

    /// <summary>The status condition named in a badge as text recognition read it, or null.</summary>
    public static string? StatusWord(string text)
    {
        var t = new string(text.ToUpperInvariant().Select(c => c switch { '4' => 'A', '0' => 'O', '1' => 'I', '5' => 'S', _ => c }).Where(char.IsLetter).ToArray());
        if (t.Contains("LYS") || t.Contains("YSIS") || t.Contains("RALY") || t.Contains("AYSI")) return "paralysis";
        if (t.Contains("SLEE") || t.Contains("LEEP")) return "sleep";
        if (t.Contains("POIS") || t.Contains("OISO")) return "poison";
        if (t.Contains("BURN")) return "a burn";
        if (t.Contains("FROZ") || t.Contains("REEZ")) return "freezing";
        return null;
    }

    /// <summary>Waits for the command menu ("What will ... do?"). False when the battle ended or nothing came.</summary>
    private bool WaitForMenu(CancellationToken token, out string why)
    {
        why = "";
        _turnHp = null;
        if (_itemJustUsed) WaitForTurnToStart(token);
        var end = Environment.TickCount64 + _o.TurnTimeoutMs;
        var since = Environment.TickCount64;
        int overworld = 0, menu = 0;
        while (!token.IsCancellationRequested && Environment.TickCount64 < end)
        {
            var r = Look();
            if (r.State == ScreenState.BattleMenu) { if (++menu >= 2) { WaitStill(); return true; } Thread.Sleep(60); continue; }
            WatchOwnBox();
            menu = 0;
            if (r.State == ScreenState.Overworld) { if (++overworld >= 3) { why = "the battle is over (back in the overworld)"; return false; } }
            else overworld = 0;
            // a screen waiting for a button (a message, or a target / move screen left open): B moves on or backs out
            if (Environment.TickCount64 - since > 12_000) { _pad!.Press(N3DSButton.B); since = Environment.TickCount64; }
            Thread.Sleep(100);
        }
        why = token.IsCancellationRequested ? "stopped" : $"the battle menu didn't come back within {_o.TurnTimeoutMs / 1000} s";
        return false;
    }

    /// <summary>After an item: until the turn has started - neither the battle menu nor the Bag (or its Pokémon list) on the
    /// bottom screen for a moment. At most 10 s (the next WaitForMenu then goes on as before).</summary>
    private void WaitForTurnToStart(CancellationToken token)
    {
        _itemJustUsed = false;
        if (_o.Bottom == null) return;
        int away = 0;
        for (var until = Environment.TickCount64 + 10_000; Environment.TickCount64 < until && !token.IsCancellationRequested; Thread.Sleep(80))
        {
            Frame? f = null;
            try { f = _o.Bottom(); } catch { }
            bool inTurn = f != null && Look().State != ScreenState.BattleMenu && CursorRow(f) == null && !PartyListShown(f);
            if (!inTurn) { away = 0; continue; }
            if (++away >= 3) return;
        }
    }

    /// <summary>The Bag's "which Pokémon" list on the left of the bottom screen (Sun: white boxes with HP bars at x 0-145).</summary>
    public static bool PartyListShown(Frame f)
    {
        if (f.Width != 320 || f.Height != 240) return false;
        int white = 0, n = 0;
        for (int y = 30; y < 200; y += 4)
            for (int x = 30; x < 120; x += 4) { var (r, g, b) = f.At(x, y); n++; if (r > 225 && g > 225 && b > 225) white++; }
        return white > n * 0.35;
    }

    // ------------------------------------------------------------------ actions
    private enum Target { None, Caller, Helper }

    private static bool BarGreen(int r, int g, int b) => g > 150 && r < 150 && b < 120;

    /// <summary>Which side the helper is on, from the two HP bars at the top of the top screen (measured on Ultra Moon: the
    /// left foe's bar at x 160-240, the right foe's at x 290-375, y 19-25): a new helper is at full HP (green), the caller
    /// has been False Swiped (red / almost empty). Null when they look alike.</summary>
    public static string? HelperSideFromBars(Frame? top)
    {
        if (top == null) return null;
        // Sun / Moon: the two bar boxes (the helper's left, the caller's right): the fuller one is the new helper
        if (top.Width == 400 && top.Height == 240 && HelperBarSunMoon(top) is { } hb)
        {
            int cf = CallerBarSunMoon(top)?.Fill ?? 0;
            if (hb.Fill > cf + 35) return "Left";
            if (cf > hb.Fill + 35) return "Right";
            return null;
        }
        double left = top.Share(160, 19, 240, 25, BarGreen), right = top.Share(290, 19, 375, 25, BarGreen);
        if (left > right + 0.35) return "Left";
        if (right > left + 0.35) return "Right";
        return null;
    }

    private static bool White(int r, int g, int b) => r > 200 && g > 200 && b > 200;

    /// <summary>
    /// How full your Pokémon's HP bar is (0-1) on the top screen, or null when the bar isn't there. The bar sits in the box at
    /// the bottom left, x 4-89 on rows 217-220 (measured on Ultra Moon): coloured (green, yellow, red) for the HP left, grey for
    /// the HP lost, inside a black frame with the box's blue on both sides - checked first, so nothing else is taken for it.
    /// </summary>
    public static double? OwnHp(Frame? top)
    {
        if (top == null || top.Width != 400 || top.Height != 240) return null;
        if (OwnHpSunMoon(top) is double sm) return sm;
        static bool Black((int R, int G, int B) c) => Math.Max(c.R, Math.Max(c.G, c.B)) < 14;
        if (!Black(top.At(2, 218)) || !Black(top.At(3, 218)) || !Black(top.At(90, 218)) || !Black(top.At(91, 218)) ||
            !Black(top.At(3, 215)) || !Black(top.At(3, 222))) return null;
        var left = top.At(1, 218); var right = top.At(92, 218);
        if (!(left.R < 30 && left.G > 60 && left.B > 100) || !(right.R < 60 && right.B > 130)) return null;
        int coloured = 0, grey = 0;
        for (int y = 217; y <= 220; y++)
            for (int x = 4; x <= 89; x++)
            {
                var (r, g, b) = top.At(x, y);
                int mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                if (mx > 150 && mx - mn > 80) coloured++;
                else if (Math.Abs(r - g) < 14 && Math.Abs(g - b) < 14 && r is >= 35 and <= 105) grey++;
            }
        return coloured + grey < 86 * 4 * 0.8 ? null : coloured / (double)(coloured + grey);
    }

    private static bool BarFill(int r, int g, int b) => (g > 150 && r < 150 && b < 120) || (r > 200 && g > 150 && b < 90) || (r > 200 && g < 90 && b < 90);
    // Sun / Moon's bars run from yellow-green ((162, 240, 50) at the left end) to green; low HP is yellow, then red
    private static bool BarFillSunMoon(int r, int g, int b) => (g > 150 && r < 200 && b < 120) || BarFill(r, g, b);

    private static bool Dark((int R, int G, int B) c) => Math.Max(c.R, Math.Max(c.G, c.B)) < 50;

    /// <summary>Sun / Moon's own HP bar (measured on a real Sun, Exeggutor 318/318): the teal box at the bottom left, the bar
    /// between dark edges at x 5 and 105, filled from x 6, rows 213-219. Null when it isn't that layout.</summary>
    private static double? OwnHpSunMoon(Frame top)
    {
        if (!Dark(top.At(5, 216)) || !Dark(top.At(5, 214)) || !Dark(top.At(105, 216))) return null;
        var teal = top.At(2, 216);
        if (!(teal.R < 60 && teal.G > 150 && teal.B > 140)) return null;
        int coloured = 0, dark = 0;
        for (int y = 214; y <= 218; y++)
            for (int x = 6; x <= 103; x++)
            {
                var (r, g, b) = top.At(x, y);
                if (BarFillSunMoon(r, g, b)) coloured++;
                else if (Math.Max(r, Math.Max(g, b)) < 70) dark++;
            }
        return coloured + dark < 98 * 5 * 0.8 ? null : coloured / (double)(coloured + dark);
    }

    /// <summary>Sun / Moon's caller bar with no helper out (measured on a real Sun, a full Geodude): between dark edges at x
    /// 268 and 368, filled from x 269 (99 pixels), rows 20-25.</summary>
    private static (int Fill, int Width)? CallerBarSunMoon(Frame top) => SunMoonBar(top, 268);

    /// <summary>Sun / Moon's helper bar: its own box left of the caller's, between dark edges at x 127 and 227 (measured on a
    /// real Sun with a full Geodude helper out and the caller at 1 HP on the right). Null when no helper is out.</summary>
    public static (int Fill, int Width)? HelperBarSunMoon(Frame? top) =>
        top == null || top.Width != 400 || top.Height != 240 ? null : SunMoonBar(top, 127);

    private static (int Fill, int Width)? SunMoonBar(Frame top, int edge)
    {
        (int, int)? best = null;
        foreach (var y in new[] { 22, 23 })
        {
            if (!Dark(top.At(edge, y)) || !Dark(top.At(edge + 100, y))) return null;
            // the bar's dark top edge (row 18 on a real Sun; the frame around it lets the background show through)
            if (!new[] { 7, 32, 62, 92 }.All(ex => Dark(top.At(edge + ex, 18)))) return null;
            int x = edge + 1;
            while (x < edge + 100 && BarFillSunMoon(top.At(x, y).R, top.At(x, y).G, top.At(x, y).B)) x++;
            int fill = x - edge - 1, width = 99;
            if (fill == 0) return null;
            if (fill < width - 2 && x < edge + 98 && Math.Max(top.At(x + 2, y).R, Math.Max(top.At(x + 2, y).G, top.At(x + 2, y).B)) > 140) return null;
            if (best == null || fill > best.Value.Item1) best = (Math.Min(fill, width), width);
        }
        return best;
    }

    /// <summary>
    /// The caller's HP bar on the top screen: its filled pixels and its length. The caller's bar is the one on the right: 70
    /// pixels from x 302 when it's alone, 83 from x 286 once a helper has come (measured on Ultra Moon, rows 22-23 - the empty
    /// part is striped grey). Null when there's no bar there.
    /// </summary>
    public static (int Fill, int Width)? CallerBar(Frame? top)
    {
        if (top == null || top.Width != 400 || top.Height != 240) return null;
        if (CallerBarSunMoon(top) is { } sm) return sm;
        (int, int)? best = null;
        foreach (var y in new[] { 22, 23 })
        {
            int x = 280;
            while (x <= 310 && !Fill(x, y)) x++;
            if (x > 310) return null;
            int start = x;
            while (x < 399 && Fill(x, y)) x++;
            int fill = x - start, width = start >= 298 ? 70 : 83;
            if (fill > width + 2) return null;
            // a bar that isn't full goes on as the striped grey track: a coloured blob elsewhere isn't a bar
            if (fill < width - 2)
            {
                var (r, g, b) = top.At(Math.Min(398, x + 2), y);
                if (Math.Max(r, Math.Max(g, b)) > 140) return null;
            }
            if (best == null || fill > best.Value.Item1) best = (Math.Min(fill, width), width);
        }
        return best;

        bool Fill(int x, int y) { var (r, g, b) = top.At(x, y); return BarFill(r, g, b); }
    }

    /// <summary>A Pokémon's highest HP (the game's formula; wild Pokémon have no EVs).</summary>
    public static int MaxHp(PKM pk) => pk.Species == 292 ? 1 : (2 * pk.PersonalInfo.HP + pk.IV_HP) * pk.CurrentLevel / 100 + pk.CurrentLevel + 10;

    /// <summary>Is the caller down to 1 HP? Its bar shows no more than one HP's worth of pixels (rounded up, plus one for the
    /// edge). Null when the bar can't be seen.</summary>
    public static bool? AtOneHp(PKM caller, Frame? top)
    {
        if (CallerBar(top) is not { } bar) return null;
        var perHp = bar.Width / (double)Math.Max(1, MaxHp(caller));
        return bar.Fill <= Math.Ceiling(perHp) + 1;
    }

    /// <summary>Is a helper on the field? Each wild Pokémon has its own HP bar at the top of the top screen: the caller's on the
    /// right, a helper's left of it. The helper's bar itself is looked for - its name box (white on dark) isn't enough: at night the
    /// trainer's white shorts or a Smeargle's hat, passing by while the camera moves at the battle menu, looked just like it, and the
    /// caller was attacked (a real Ultra Moon). Null when neither bar can be seen.</summary>
    public static bool? HelperOnField(Frame? top)
    {
        if (top == null || top.Width != 400 || top.Height != 240) return null;
        // Sun / Moon: the helper's bar has its own box left of the caller's, which stays where it was (measured on a real Sun)
        if (HelperBarSunMoon(top) != null) return true;
        if (CallerBarSunMoon(top) != null) return false;
        if (FoeBarUltra(top, 153)) return true;
        return FoeBarUltra(top, 286) ? false : null;
    }

    /// <summary>Ultra Sun / Ultra Moon: is there a wild Pokémon's HP bar starting at this x? 86 pixels of colour (HP left) and grey
    /// (HP lost) between two black lines. Measured on 5 real recordings, 2240 pictures: 1.00 of it there with a bar, at most 0.67
    /// without one.</summary>
    private static bool FoeBarUltra(Frame top, int x0)
    {
        for (int dy = -1; dy <= 1; dy++)
        {
            int bar = 0;
            for (int y = 22 + dy; y <= 23 + dy; y++)
                for (int x = x0 + 2; x < x0 + 84; x++)
                {
                    var (r, g, b) = top.At(x, y);
                    int mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                    if (BarFillSunMoon(r, g, b) || mx - mn < 24 && mx is >= 30 and <= 125) bar++;
                }
            if (bar >= 82 * 2 * 0.9 && Line(17 + dy) && Line(26 + dy)) return true;
        }
        return false;

        // a black line in one of these 3 rows
        bool Line(int from)
        {
            for (int y = from; y < from + 3; y++)
            {
                int dark = 0;
                for (int x = x0 + 2; x < x0 + 84; x++) if (Dark(top.At(x, y))) dark++;
                if (dark >= 82 * 0.9) return true;
            }
            return false;
        }
    }

    /// <summary>Is a helper on the field, looked at until two looks running say the same (about a second at most). Null when the
    /// screen can't tell. Never true before the first helper of the chain: then an attack could only hit the caller.</summary>
    private bool? LookForHelper()
    {
        bool? last = null;
        for (int look = 0; look < 6; look++)
        {
            if (look > 0) Thread.Sleep(200);
            var top = SafeTop();
            if (top == null) return null;
            var now = HelperOnField(top);
            if (now != null && now == last) return now == true && !HelperPossible() ? false : now;
            last = now;
        }
        return null;
    }

    /// <summary>Can there be a helper at all? Not with the chain at 0 and no other wild Pokémon in the game's memory.</summary>
    private bool HelperPossible() => Chain > 0 || Enumerable.Range(1, 3).Any(k => Foe(k) != null);

    /// <summary>Does this box on the target screen hold a Pokémon (its white name), or is it an empty slot? Tapping an
    /// empty foe slot sends the move at the other foe - that knocked out a caller on a real Ultra Moon.</summary>
    public static bool TargetScreen(Frame bottom) => bottom.Share(30, 135, 140, 185, (r, g, b) => b > 170 && r < 140) > 0.6;

    /// <summary>(Only on the target screen - see <see cref="TargetScreen"/>: the battle menu and move list have white text in
    /// the same places.)</summary>
    public static bool TargetBoxFilled(Frame bottom, bool left) =>
        left ? bottom.Share(40, 84, 120, 102, White) > 0.03 : bottom.Share(170, 84, 250, 102, White) > 0.03;

    private int[] TargetSpot(Target t)
    {
        string? helperSide = null;
        try { helperSide = HelperSideFromBars(_o.Top?.Invoke()); } catch { }
        var callerLeft = helperSide != null ? helperSide == "Right" : !_o.Layout.CallerSide.Equals("Right", StringComparison.OrdinalIgnoreCase);
        Say(helperSide != null ? $"   (helper on the {helperSide.ToLowerInvariant()} by the HP bars)"
                               : $"   (HP bars alike - caller taken to be on the {(callerLeft ? "left" : "right")})");
        return (t == Target.Caller) == callerLeft ? _o.Layout.FoeLeft : _o.Layout.FoeRight;
    }

    private int _taps;

    /// <summary>Waits until the bottom screen stops moving (menus slide in; a tap during the slide lands on whatever is
    /// passing under it - that picked Hypnosis instead of Skill Swap on a real 3DS).</summary>
    private void WaitStill(int maxMs = 3000)
    {
        if (_o.Bottom == null) return;
        var end = Environment.TickCount64 + maxMs;
        Frame? prev = null;
        int still = 0;
        while (Environment.TickCount64 < end)
        {
            Frame? f;
            try { f = _o.Bottom(); } catch { return; }
            if (f == null) return;
            if (prev != null && Diff(prev, f) < 3) { if (++still >= 3) return; }
            else still = 0;
            prev = f;
            Thread.Sleep(50);
        }
    }

    private static double Diff(Frame a, Frame b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return 999;
        long sum = 0; int n = 0;
        for (int y = 0; y < a.Height; y += 4)
            for (int x = 0; x < a.Width; x += 4)
            {
                var (r1, g1, b1) = a.At(x, y); var (r2, g2, b2) = b.At(x, y);
                sum += Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2); n++;
            }
        return n == 0 ? 0 : sum / (double)n;
    }

    /// <summary>One tap, once the screen is still, with a picture before and after (the first 150 taps of a run).</summary>
    private void Tap(string what, int[] at, int changeMs = 600)
    {
        WaitStill();
        var n = ++_taps;
        Trace($"{n:000}a-{what}");
        Frame? before = null;
        try { before = _o.Bottom?.Invoke(); } catch { }
        _pad!.Touch(at[0], at[1]);
        WaitChanged(before, changeMs);
        Trace($"{n:000}b-after-{what}");
    }

    /// <summary>After a tap: until the bottom screen starts to change (at most 0.6 s - a tap that did nothing). The next
    /// WaitStill then waits for the new screen to settle, so nothing is tapped on the old screen.</summary>
    private void WaitChanged(Frame? before, int maxMs = 600)
    {
        if (before == null || _o.Bottom == null) { Thread.Sleep(250); return; }
        var end = Environment.TickCount64 + maxMs;
        while (Environment.TickCount64 < end)
        {
            Frame? f;
            try { f = _o.Bottom(); } catch { return; }
            if (f == null || Diff(before, f) >= 3) return;
            Thread.Sleep(30);
        }
    }

    private void Trace(string name)
    {
        if (_o.SaveScreen == null || _taps > 60) return;
        try { _o.SaveScreen("trace/" + name); } catch { }
    }

    /// <summary>Uses a move (and picks its target). False when it backed out instead (an empty target box).</summary>
    private bool UseMove(int move, Target target)
    {
        Snap("1-battle-menu");
        // FIGHT is tapped, not A: the menu cursor stays where it was last (on BAG after the Adrenaline Orb)
        Tap("fight", _o.Layout.FightButton);
        WaitStill();
        // still the command menu (its bright BAG button): the tap didn't take - once more (the move list never reads as the menu)
        if (Look().State == ScreenState.BattleMenu) { Tap("fight-again", _o.Layout.FightButton); WaitStill(); }
        Snap("2-moves");
        Tap("move" + (move + 1), _o.Layout.Moves[move]);
        if (target != Target.None)
        {
            // the target screen comes after a fade (the menu dims first - a still moment that isn't the target screen yet):
            // wait for it - your own Pokémon's big blue box at the bottom left - at most 2 s
            Frame? tf = null;
            for (var until = Environment.TickCount64 + 2000; Environment.TickCount64 < until; Thread.Sleep(50))
            {
                try { tf = _o.Bottom?.Invoke(); } catch { tf = null; }
                if (tf == null || TargetScreen(tf)) break;
                tf = null;
            }
            WaitStill();
            try { tf = _o.Bottom?.Invoke() ?? tf; } catch { }
            Snap("3-targets");
            if (tf != null && !TargetScreen(tf))
            {
                // no target screen came: only one wild Pokémon was out, so the game didn't ask - nothing to tap
                Say("   (no target screen - one wild Pokémon out)");
                return true;
            }
            var spot = TargetSpot(target);
            if (tf != null && !TargetBoxFilled(tf, spot == _o.Layout.FoeLeft))
            {
                // the box is empty (the helper is gone): never tap it - back out to the command menu, nothing is used
                Say($"   The {(spot == _o.Layout.FoeLeft ? "left" : "right")} box is empty - no {target.ToString().ToLowerInvariant()} there; backing out.");
                for (int k = 0; k < 4 && Look().State != ScreenState.BattleMenu; k++) { _pad!.Press(N3DSButton.B); Thread.Sleep(300); WaitStill(); }
                return false;
            }
            Tap("target-" + target, spot);
        }
        return true;
    }

    /// <summary>With two wild Pokémon out, should the game show its target screen for a move that isn't aimed at one of them
    /// (Imprison): a tap on a wild Pokémon, then on your own, confirms it. Nothing is tapped when the screen doesn't come.</summary>
    private void ConfirmTargets()
    {
        if (_o.Bottom == null) return;
        bool Shown()
        {
            for (var until = Environment.TickCount64 + 1000; Environment.TickCount64 < until; Thread.Sleep(50))
                try { if (_o.Bottom() is { } f && TargetScreen(f)) return true; } catch { }
            return false;
        }
        foreach (var spot in new[] { _o.Layout.FoeLeft, new[] { 85, 160 } })
        {
            if (!Shown()) return;
            WaitStill();
            Tap("confirm", spot);
        }
    }

    /// <summary>The party as the in-battle Pokémon screen lists it: the Pokémon in battle first, so a switch swaps two places
    /// (position → party slot).</summary>
    private readonly int[] _order = { 0, 1, 2, 3, 4, 5 };
    /// <summary>The party slot of the Pokémon in battle.</summary>
    private int _active;
    private string[] _names = Array.Empty<string>();

    // this battle's note (SosResume): the caller it belongs to, the set-up moves used, the helpers checked; switches gone wrong
    private string? _resumeCaller;
    private string _resumeSaved = "";
    private bool _skillDone, _giveDone;
    private readonly HashSet<string> _seen = new();
    private int _wrongIn;

    /// <summary>This party slot is the one in battle: the battle's Pokémon screen has it first, in a swap with the one before.</summary>
    private void PutInBattle(int slot)
    {
        _active = slot;
        int p = Array.IndexOf(_order, slot);
        (_order[0], _order[p]) = (_order[p], _order[0]);
    }

    /// <summary>Notes where the chain is (at every turn and at the end), so a stopped chain goes on from there.</summary>
    private void SaveResume()
    {
        if (_o.ResumeFile == null || _resumeCaller == null) return;
        try
        {
            var json = JsonSerializer.Serialize(new SosResume
            {
                Caller = _resumeCaller, Chain = Chain, SkillDone = _skillDone, GiveDone = _giveDone, Active = _active, Order = _order.ToArray(),
                Swiped = _callerSwiped, Imprisoned = _imprisoned, ImprisonPp = _imprisonPp, Seen = _seen.TakeLast(12).ToList(),
            });
            if (json == _resumeSaved) return;
            File.WriteAllText(_o.ResumeFile + ".new", json);
            File.Move(_o.ResumeFile + ".new", _o.ResumeFile, overwrite: true);
            _resumeSaved = json;
        }
        catch (Exception e) { AppPaths.Log("SOS bot (note of the chain): " + e.Message); }
    }

    /// <summary>The names on the battle's Pokémon screen, by place (measured on a real Ultra Moon); null = empty or not read.</summary>
    public static string?[] PartyScreenNames(Frame f)
    {
        if (f.Width != 320 || f.Height != 240) return new string?[6];
        return Enumerable.Range(0, 6).Select(i =>
        {
            int x = i % 2 == 0 ? 45 : 206, y = 17 + i / 2 * 60 + (i % 2 == 0 ? 0 : 18);
            return Ocr(f, x, y, x + (i % 2 == 0 ? 85 : 100), y + 21);
        }).ToArray();
    }

    /// <summary>Which party slot is at each place of the battle's Pokémon screen (-1 = not read), by the names.</summary>
    public static int[] PartyScreenOrder(IReadOnlyList<string?> read, string[] names)
    {
        var at = read.Select(n => n == null ? -1 : ClosestName(n, names) ?? -1).ToArray();
        return at.Select(s => s >= 0 && at.Count(x => x == s) == 1 ? s : -1).ToArray();   // one read twice can't be trusted
    }

    /// <summary>Switches party slot <paramref name="slot"/> in: its place on the battle's Pokémon screen, which then lists it first.</summary>
    private void SwitchTo(int slot)
    {
        _status = null;   // a status belongs to the Pokémon going out
        int pos = Array.IndexOf(_order, slot);
        if (pos <= 0) return;   // already in battle
        Snap("1-battle-menu");
        Tap("pokemon", _o.Layout.PokemonButton);
        WaitStill();
        if (Look().State == ScreenState.BattleMenu) { Tap("pokemon-again", _o.Layout.PokemonButton); WaitStill(); }
        Snap("4-party");
        // the list itself says where everyone is (after a restart the bot's own order was wrong: Exeggutor came in for Scyther)
        if (_o.Bottom != null && TextRecognition.Available && _names.Length > 0)
            try
            {
                if (_o.Bottom() is { } list)
                {
                    var shown = PartyScreenOrder(PartyScreenNames(list), _names);
                    for (int i = 0; i < shown.Length; i++)
                        if (shown[i] >= 0 && Array.IndexOf(_order, shown[i]) is var j && j != i) (_order[i], _order[j]) = (_order[j], _order[i]);
                    pos = Array.IndexOf(_order, slot);
                }
            }
            catch { }
        if (pos == 0)
        {
            // it's the one in battle already: back to the battle menu
            for (int k = 0; k < 4 && Look().State != ScreenState.BattleMenu; k++) { _pad!.Press(N3DSButton.B); Thread.Sleep(400); }
            _active = slot;
            return;
        }
        Tap("party" + (pos + 1), _o.Layout.PartySlots[pos]);
        WaitStill();
        Snap("5-switch");
        Tap("switch", _o.Layout.SwitchIn);
        (_order[0], _order[pos]) = (_order[pos], _order[0]);
        _active = slot;
    }

    /// <summary>Tests: the party slot in battle.</summary>
    public int ActiveSlot => _active;

    /// <summary>The top screen now, or null.</summary>
    private Frame? SafeTop() { try { return _o.Top?.Invoke(); } catch { return null; } }

    /// <summary>The party slot whose name is on the top screen's name box (bottom left), or null when it can't be read or
    /// no name is clearly the nearest.</summary>
    private int? ActiveFromScreen(string[] names)
    {
        return ReadActiveName() is { } read ? ClosestName(read, names) : null;
    }

    private static int? ClosestName(string read, string[] names)
    {
        var r = Letters(read);
        if (r.Length < 3) return null;
        var d = names.Select((n, i) => (i, n.Length == 0 ? int.MaxValue : Distance(r, Letters(n)))).OrderBy(x => x.Item2).ToList();
        if (d.Count == 0 || d[0].Item2 == int.MaxValue || d[0].Item2 > Letters(names[d[0].i]).Length / 2) return null;
        if (d.Count > 1 && d[1].Item2 == d[0].Item2) return null;
        return d[0].i;
    }

    /// <summary>The text of the name box of the Pokémon in battle (top screen, bottom left), or null.</summary>
    private string? ReadActiveName()
    {
        if (_o.ReadName != null) return _o.ReadName();
        if (_o.Top == null || !TextRecognition.Available) return null;
        try { return _o.Top() is { } f ? ActiveName(f) : null; }
        catch { return null; }
    }

    /// <summary>
    /// The name of your Pokémon in battle, read from the top screen: on the battle menu from the question "What will NAME do?"
    /// (on a real Sun that box covers the name box), otherwise from the name box at the bottom left. Null when neither reads.
    /// </summary>
    public static string? ActiveName(Frame f)
    {
        if (f.Width != 400 || f.Height != 240) return null;
        var question = Ocr(f, 0, 190, 400, 228);
        if (question != null && System.Text.RegularExpressions.Regex.Match(question, @"[Ww]ill\s+(.+?)\s+d[o0]\b") is { Success: true } m) return m.Groups[1].Value.Trim();
        // no question on screen (a move or a switch is playing out): the name box
        if (question != null && question.Contains("will", StringComparison.OrdinalIgnoreCase)) return null;
        return Ocr(f, 0, 198, 80, 216);
    }

    private static string? Ocr(Frame f, int x0, int y0, int x1, int y1)
    {
        int i = 0;
        var px = new byte[(x1 - x0) * (y1 - y0) * 3];
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) { var (r, g, b) = f.At(x, y); px[i++] = (byte)r; px[i++] = (byte)g; px[i++] = (byte)b; }
        return TextRecognition.Read(new RgbImage(x1 - x0, y1 - y0, px), "en");
    }

    /// <summary>True when the read text is clearly nearer <paramref name="name"/> than <paramref name="other"/>, false when
    /// nearer the other, null when it's neither.</summary>
    public static bool? CloserTo(string read, string name, string other)
    {
        var r = Letters(read);
        if (r.Length < 3) return null;
        int a = Distance(r, Letters(name)), b = Distance(r, Letters(other));
        if (a == b || Math.Min(a, b) > Math.Max(Letters(name).Length, Letters(other).Length) / 2) return null;
        return a < b;
    }

    private static int Distance(string s, string t)
    {
        var d = new int[s.Length + 1, t.Length + 1];
        for (int i = 0; i <= s.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= t.Length; j++) d[0, j] = j;
        for (int i = 1; i <= s.Length; i++)
            for (int j = 1; j <= t.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (s[i - 1] == t[j - 1] ? 0 : 1));
        return d[s.Length, t.Length];
    }

    // ------------------------------------------------------------------ the Bag
    /// <summary>Item names as the reader sees them: letters only, lower case ("Max Elixir" → "maxelixir").</summary>
    private static string Letters(string s) => new(s.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Does a row read as this item? A stray letter or two in front is allowed (the cursor arrow, the row's
    /// edge), and "Elixir" is not "Max Elixir".</summary>
    public static bool RowIs(string read, string item)
    {
        var r = Letters(read); var want = Letters(item);
        int at = r.IndexOf(want, StringComparison.Ordinal);
        // the cursor arrow over a row's first letter: "Max Elixir" can read as "Nax Elixir" / "lax Elixir"
        if (at < 0 && want.StartsWith("max")) { at = r.IndexOf(want[1..], StringComparison.Ordinal); if (at >= 0 && at <= 4) return true; }
        if (at < 0 && want.Length >= 10 && r.IndexOf(want[1..], StringComparison.Ordinal) is >= 0 and <= 2) return true;   // "drenaline Orb"
        if (at < 0 || at > 3) return false;
        return !(want == "elixir" || want == "ether") || !r[..at].EndsWith("x") && !r.Contains("max");
    }

    /// <summary>Has the Bag's item list scrolled between two pictures? (the rows' text, right of the pointer arrow)</summary>
    public static bool ListMoved(Frame a, Frame b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return true;
        long sum = 0; int n = 0;
        for (int y = 34; y < Math.Min(a.Height, 238); y += 2)
            for (int x = 175; x < Math.Min(a.Width, 300); x += 3)
            {
                var (r1, g1, b1) = a.At(x, y); var (r2, g2, b2) = b.At(x, y);
                sum += Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2); n++;
            }
        return n > 0 && sum / (double)n > 12;
    }

    /// <summary>The item row the Bag's red pointer arrow is on (left of the rows, x ≈ 145-172), or null.</summary>
    public int? CursorRow(Frame f)
    {
        var l = _o.Layout;
        for (int r = 0; r < l.ItemRows; r++)
        {
            int cy = RowY(r);
            if (f.Share(145, Math.Max(0, cy - 7), 168, Math.Min(f.Height, cy + 7), (R, G, B) => R > 190 && G < 100 && B < 100) > 0.04) return r;
        }
        return null;
    }

    /// <summary>The text of item row <paramref name="row"/> on the bottom screen (Windows text recognition).</summary>
    private string ReadRow(Frame f, int row)
    {
        var l = _o.Layout;
        int cy = RowY(row), x0 = l.ItemRowX - 75, x1 = Math.Min(f.Width, l.ItemRowX + 75), y0 = Math.Max(0, cy - 11), y1 = Math.Min(f.Height, cy + 11);
        var px = new byte[(x1 - x0) * (y1 - y0) * 3];
        int i = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) { var (r, g, b) = f.At(x, y); px[i++] = (byte)r; px[i++] = (byte)g; px[i++] = (byte)b; }
        return TextRecognition.Read(new RgbImage(x1 - x0, y1 - y0, px), "en") ?? "";
    }

    /// <summary>Uses the first of <paramref name="items"/> found in a Bag pocket: BAG, the pocket, the item (looked for
    /// page by page with the D-pad - this is inside the battle's Bag, never the overworld), Use, and the Pokémon in battle
    /// for a medicine. Returns the item used, or null (backed out to the command menu with B).</summary>
    private int _lastTab = -1;

    private string? UseBagItem(int tab, string[] items, bool onPokemon)
    {
        if (_o.Bottom == null || !TextRecognition.Available) { Say("   (can't read the Bag on this computer - skipped)"); return null; }
        var l = _o.Layout;
        Tap("bag", l.BagButton);
        WaitStill();
        if (Look().State == ScreenState.BattleMenu) { Tap("bag-again", l.BagButton); WaitStill(); }
        // the Bag opens where it was left: the last pocket, the list where it was, the pointer on the item used last. Look
        // there first - tapping the pocket's tab again would send its list back to the top (measured: the Orb went from on
        // screen to 8 s of scrolling)
        // (the Bag fades in after the menu fades out - a still moment in between isn't the Bag yet: wait for its pointer)
        bool open = false;
        _bagOpened = false;
        for (int attempt = 0; attempt < 3 && !open; attempt++)
        {
            if (attempt > 0) { Say("   (the Bag didn't open - tapping BAG again)"); if (Look().State == ScreenState.BattleMenu) Tap("bag-retry", l.BagButton); }
            for (var until = Environment.TickCount64 + 2500; Environment.TickCount64 < until; Thread.Sleep(50))
                if (_o.Bottom() is { } fb && CursorRow(fb) != null) { WaitStill(); open = true; break; }
        }
        // never search a screen that isn't the Bag: pressing Up on the battle menu for every pocket wasted 3 minutes a turn
        if (!open)
        {
            Say($"   The Bag didn't open - {string.Join(" / ", items)} not used this turn.");
            for (int k = 0; k < 4 && Look().State != ScreenState.BattleMenu; k++) { _pad!.Press(N3DSButton.B); Thread.Sleep(400); }
            return null;
        }
        _bagOpened = true;
        int pocket = _lastTab;
        if (QuickItem() is { } first) return first;
        // the pocket where one of these was found before, then the one it belongs in, then every other pocket in turn: the
        // whole Bag is searched once, and where the item was is remembered for next time
        var order = items.Where(_itemTab.ContainsKey).Select(i => _itemTab[i]).Append(tab).Concat(Enumerable.Range(0, BagTabs.Length))
                         .Where(t => t >= 0 && t < BagTabs.Length).Distinct().ToList();
        foreach (var t in order)
        {
            pocket = t;
            Tap("pocket" + t, BagTabs[t]);
            WaitStill();
            if (QuickItem() is { } second) return second;
            if (SearchPocket() is { } paged) return paged;
        }
        Say($"   Couldn't find {string.Join(" / ", items)} in the Bag - backing out.");
        for (int k = 0; k < 4 && Look().State != ScreenState.BattleMenu; k++) { _pad!.Press(N3DSButton.B); Thread.Sleep(400); }
        return null;

        // through the pocket with the D-pad's Up, one press at a time: a pocket keeps its own pointer (tapping its tab doesn't send
        // it to the top - measured on a real Sun), the list only scrolls to keep the pointer in view, and Up on the first item
        // goes round to the last. Paging 7 at a time skipped Sun's last battle item (the Adrenaline Orb); a press that only moves
        // the pointer inside the page would look like "nothing new". So: the rows are read whenever the list has moved, and the
        // search ends when a page seen before comes round again (the whole pocket read)
        string? SearchPocket()
        {
            var seenPages = new HashSet<string>();
            Frame? shown = null;
            int still = 0;
            for (int press = 0; press < 90; press++)
            {
                if (press > 0) { _pad!.Press(N3DSButton.Up); WaitStill(1500); }
                var f = _o.Bottom();
                if (f == null || CursorRow(f) == null) return null;   // not the Bag (any more)
                if (shown != null && !ListMoved(shown, f))
                {
                    if (++still >= 8) return null;                    // a short pocket that never scrolls, or a list that's stuck
                    continue;                                         // the pointer moved inside the page
                }
                still = 0;
                shown = f;
                var rows = Enumerable.Range(0, l.ItemRows).Select(r => ReadRow(f, r)).ToList();
                var key = string.Join("|", rows.Select(Letters));
                if (!seenPages.Add(key)) break;                       // round to a page seen before: the whole pocket read
                foreach (var item in items)
                {
                    int r = Enumerable.Range(0, l.ItemRows).FirstOrDefault(k => RowIs(rows[k], item), -1);
                    if (r < 0) continue;
                    _itemRow[item] = r; _itemTab[item] = pocket; _lastTab = pocket;
                    Tap("item-" + Letters(item), new[] { l.ItemRowX, RowY(r) });
                    WaitStill();
                    Tap("use", l.ItemUse);
                    if (onPokemon) { WaitStill(); Tap("on-pokemon", l.BagPokemonInBattle); }
                    _itemJustUsed = true;
                    return item;
                }
            }
            return null;
        }

        // the pointer's row, then the row each item was on last time - one or two reads instead of the whole page
        // the list slides in and slows to a crawl at the end - the last tiny moves look still, and a read then sees "Orb" or
        // "drenaline Orb" (measured on a real Ultra Moon): look again a few times before deciding the item isn't there
        string? QuickItem()
        {
            for (int tryNo = 0; tryNo < 6; tryNo++)
            {
                if (tryNo > 0) Thread.Sleep(120);
                var hitItem = QuickOnce(out bool pointerSeen);
                if (hitItem != null || !pointerSeen) return hitItem;
            }
            return null;
        }

        string? QuickOnce(out bool pointerSeen)
        {
            pointerSeen = false;
            var f0 = _o.Bottom();
            if (f0 == null) return null;
            var quick = new List<int>();
            if (CursorRow(f0) is int cr) { quick.Add(cr); pointerSeen = true; }
            foreach (var item in items)
                if (_itemRow.TryGetValue(item, out var kr) && !quick.Contains(kr)) quick.Add(kr);
            var read = quick.ToDictionary(r => r, r => ReadRow(f0, r));
            foreach (var item in items)
                if (read.FirstOrDefault(kv => RowIs(kv.Value, item)) is { Value: not null } hit)
                {
                    var known = hit.Key;
                    _itemRow[item] = known;
                    if (pocket >= 0) { _itemTab[item] = pocket; _lastTab = pocket; }
                    Tap("item-" + Letters(item), new[] { l.ItemRowX, RowY(known) });
                    WaitStill();
                    Tap("use", l.ItemUse);
                    if (onPokemon) { WaitStill(); Tap("on-pokemon", l.BagPokemonInBattle); }
                    _itemJustUsed = true;
                    return item;
                }
            return null;
        }
    }

    // ------------------------------------------------------------------ the chain
    /// <summary>Runs until a shiny / stop target helper, the chain target, the battle ending, or Stop. True = stopped on a find.</summary>
    public bool Run(CancellationToken token)
    {
        var caller = Foe(0) ?? throw new InvalidOperationException("No wild Pokémon in battle. First find and start a battle with the Pokémon you want to SOS hunt (and use an Adrenaline Orb), then press Start SOS chain.");
        var callerKey = Key(caller);
        var plan = MakePlan();
        _names = plan.Names;
        StartedAt = DateTime.Now;
        // stopped in the middle of a turn: let it play out first - the screen can only be judged at the battle menu
        if (!WaitForMenu(token, out var notReady)) { Say("Stopped: " + notReady + "."); return false; }
        caller = Foe(0) ?? caller;
        Chain = ReadChain();
        RefreshBag();
        Say($"Caller: {Name(caller)} Lv.{caller.CurrentLevel}. Chain {Chain}. Adrenaline Orb {(OrbActive() ? "used" : "NOT used")}.");
        if (!OrbActive())
        {
            if (_o.UseOrb) Say("The Adrenaline Orb isn't active yet - one is used from the Bag on the first turn without a helper.");
            else Warn("The Adrenaline Orb isn't active - helpers come far less often. Stop, use one from the Bag, then start again.");
        }
        Say($"{plan.Swiper} False Swipes the caller and knocks out helpers with {plan.KoName}.");
        if (caller.IsShiny)
        {
            var (stopNow, why) = _o.Target?.Judge(caller) ?? (true, "");
            if (stopNow) { Say($"★ The caller {Name(caller)} is shiny already!"); return true; }
            Say($"✦ The caller {Name(caller)} is shiny, but not your target ({why}) - chaining on (the caller is never knocked out).");
        }
        // where the hunt is: read from the game now that the battle menu is up, with the note of this battle for what it doesn't show
        var steps = new Queue<string>();
        var rec = SosResume.Load(_o.ResumeFile, callerKey, Chain, CounterRollsOver);
        if (rec != null) Chain = rec.Chain;   // past 255 the game's counter can't tell
        _resumeCaller = callerKey;
        _seen.Clear();
        var top0 = SafeTop();
        var onField0 = LookForHelper();
        _helperOut = onField0 ?? Chain > 0;
        _helper = Chain > 0 ? Foe(SosMap.HelperSlot(Chain)) : null;
        // helpers in memory count as checked - but not one that is out now and wasn't checked yet, and never a shiny one
        foreach (var h in Enumerable.Range(1, 3).Select(Foe).Where(p => p != null && Key(p) != callerKey)) _seen.Add(Key(h!));
        if (Chain > 0 && onField0 != false)
            foreach (var slot in rec != null ? new[] { 1, 2, 3 } : new[] { SosMap.HelperSlot(Chain) })
                if (Foe(slot) is { } out1 && Key(out1) != callerKey
                    && (rec != null ? !rec.Seen.Contains(Key(out1)) || onField0 == true && out1.IsShiny && slot == SosMap.HelperSlot(Chain) : onField0 == true))
                    _seen.Remove(Key(out1));

        // who is in battle: the name on the top screen, matched against the whole party (the battle's copy of the party in
        // memory can't tell - on a real Sun it listed Smeargle first with Exeggutor, the lead, in battle)
        bool canRead = _o.ReadName != null || _o.Top != null && TextRecognition.Available;
        int? onScreen = null;
        for (int look = 0; look < 8 && canRead && onScreen == null && !token.IsCancellationRequested; look++)
        {
            if (look > 0) Thread.Sleep(250);
            onScreen = ActiveFromScreen(plan.Names);
        }
        int[]? memOrder = null;
        if (_battleOrder is { Length: > 0 } bo && bo.All(x => x is >= 0 and < 6) && bo.Distinct().Count() == bo.Length)
            memOrder = bo.Concat(Enumerable.Range(0, 6).Except(bo)).ToArray();
        if (onScreen is int read) { _active = read; Say($"In battle now: {NameOf(_active)} (read from the screen)."); }
        else if (rec != null) { _active = rec.Active; Say($"In battle: {NameOf(_active)} (as when the chain was stopped - its name couldn't be read)."); }
        else if (canRead && Chain > 0 && plan.SetupSkillSwap >= 0)
        {
            // a chain is going, so it needn't be the lead: guessing would tap another Pokémon's moves (and could knock out the caller)
            if (_map != SosMap.UltraSunMoon || memOrder == null)
            {
                Warn("A chain is going, but your Pokémon's name couldn't be read from the top screen - nothing was pressed. Check 3DS Capture shows the top screen, then start again.");
                return false;
            }
            _active = memOrder[0];
            Say($"In battle: {NameOf(_active)} (read from the game's memory).");
        }
        else _active = plan.SetupSkillSwap >= 0 ? 0 : plan.SwiperSlot;   // a fresh battle: the lead (or, with no set-up, the False Swipe Pokémon)
        // the battle's Pokémon screen: the note, else the game's memory, when they agree on who is in battle (it's read again from
        // the screen itself at every switch)
        var startOrder = SosResume.IsOrder(rec?.Order) && rec!.Order[0] == _active ? rec.Order : memOrder != null && memOrder[0] == _active ? memOrder
                  : SosResume.IsOrder(rec?.Order) ? rec!.Order : new[] { 0, 1, 2, 3, 4, 5 };
        startOrder.CopyTo(_order, 0);
        PutInBattle(_active);

        // the caller at 1 HP already? Its HP bar says; without it the note, else a helper's bar that differs from the caller's, or
        // the knock-out Pokémon in battle (it only comes in at 1 HP)
        // (a fresh battle always starts with False Swipe: one too many is harmless)
        _callerSwiped = (Chain > 0 || rec != null) && (AtOneHp(caller, top0) ?? rec?.Swiped
                        ?? (Chain > 0 && (onField0 ?? Enumerable.Range(1, 3).Any(k => Foe(k) != null)) && HelperSideFromBars(top0) != null
                            || canRead && OnImprisoner()));

        // the set-up: only with the lead in battle, and only what isn't done yet (Skill Swap a second time would take Harvest back)
        _skillDone = _giveDone = true;
        if (plan.SetupSkillSwap >= 0 && _active == 0)
        {
            _skillDone = rec?.SkillDone == true; _giveDone = rec?.GiveDone == true;
            if (Chain > 0 && GameParty()[0] is { } leadNow)
            {
                // no note: a move of the set-up below its full PP, or the berry gone, with a chain going = it was used
                var livePp = LivePp(leadNow.Moves);
                bool Spent(int k) => livePp != null && livePp[k] < leadNow.GetMovePP(leadNow.Moves[k], k switch { 0 => leadNow.Move1_PPUps, 1 => leadNow.Move2_PPUps, 2 => leadNow.Move3_PPUps, _ => leadNow.Move4_PPUps });
                _giveDone |= leadNow.HeldItem != LeppaBerry || Spent(plan.SetupGive);
                _skillDone |= _giveDone || Spent(plan.SetupSkillSwap);
            }
            if (!_skillDone) steps.Enqueue("skill");
            if (!_giveDone) steps.Enqueue("give");
            if (steps.Count > 0) steps.Enqueue("switch");
        }
        bool going = rec != null || Chain > 0 || _active != 0 && plan.SetupSkillSwap >= 0;
        _imprisoned = rec is { Imprisoned: true } && plan.ImprisonMove >= 0 && _active == plan.ImprisonSlot && rec.Active == _active;
        _imprisonPp = _imprisoned ? rec!.ImprisonPp : -1;
        if (going)
            Say($"Carrying on with the chain at {Chain}: {NameOf(_active)} is in battle, " +
                (plan.SetupSkillSwap < 0 ? "" : steps.Count == 0 ? "the set-up is done, " : _skillDone ? $"Skill Swap is done ({plan.GiveName} is next), " : "the set-up isn't done yet, ") +
                (_callerSwiped ? "the caller is at 1 HP" : "the caller isn't at 1 HP yet") +
                (_imprisoned ? ", Imprison is in effect" : "") + (_helperOut ? ", a helper is out." : "."));
        NeedFighter();
        SaveResume();

        if (plan.SwitchesToImprison)
            Say($"Once the caller is at 1 HP: {plan.Imprisoner} comes in, {(plan.ImprisonMove >= 0 ? "uses Imprison, then " : "")}knocks out helpers with " +
                string.Join(", then ", plan.ImprisonKo.Select(k => MoveName(plan.ImprisonerMoves![k]))) + ".");
        else if (plan.ImprisonSlot >= 0) Say($"{plan.Swiper} uses Imprison once the caller is at 1 HP.");

        bool OnImprisoner() => plan.SwitchesToImprison && _active == plan.ImprisonSlot;
        string NameOf(int slot) => slot >= 0 && slot < plan.Names.Length && plan.Names[slot].Length > 0 ? plan.Names[slot]
                                 : slot == plan.SwiperSlot ? plan.Swiper : slot == plan.ImprisonSlot ? plan.Imprisoner : plan.Lead;
        string ActiveName() => NameOf(_active);
        // the move that False Swipes for the Pokémon in battle (-1 = it can't)
        int SwipeOf() => _active == plan.SwiperSlot ? plan.SwipeMove : OnImprisoner() ? plan.ImprisonSwipe : -1;

        // neither the False Swipe nor the knock-out Pokémon is in battle (the lead after the set-up, or one you switched in): the
        // False Swipe Pokémon comes in - unless the caller is at 1 HP and the knock-out Pokémon comes in next anyway
        void NeedFighter()
        {
            if (steps.Count == 0 && _active != plan.SwiperSlot && !OnImprisoner() && !(_callerSwiped && plan.SwitchesToImprison && !_imprisonOff))
                steps.Enqueue("switch");
        }

        for (;;)
        {
            try
            {
            while (!token.IsCancellationRequested)
            {
                if (!WaitForMenu(token, out var why)) { Say("Stopped: " + why + "."); return false; }
                _turnNo++;
                SaveResume();

                // what changed since the last turn
                var chain = ReadChain();
                if (Foe(0) is not { } c || Key(c) != callerKey) { Warn("The caller is gone (fainted or caught?) - the chain is over."); return false; }
                // the Pokémon in battle must be the one the bot thinks it is, or its moves would be tapped by the wrong list (a
                // switch that didn't happen or brought in another, or one you made yourself): the screen is believed, read twice
                if (ActiveFromScreen(plan.Names) is int shown && shown != _active)
                {
                    Thread.Sleep(200);
                    if (ActiveFromScreen(plan.Names) == shown)
                    {
                        if (++_wrongIn > 3) { Warn($"{NameOf(_active)} didn't come in after 3 switches - stopping so the wrong moves aren't used (the battle is left open)."); return false; }
                        Say($"   {NameOf(shown)} is in battle, not {NameOf(_active)} - carrying on from there.");
                        PutInBattle(shown);
                        _imprisoned = false;
                        _imprisonPp = -1;
                        if (shown != 0) steps.Clear();
                        NeedFighter();
                    }
                }
                else _wrongIn = 0;
                // the game's counter stops at 255 (one byte; the shiny chance stays at its best from there): past it the bot counts
                // the helpers itself, and a lower number is not taken for a broken chain (a broken chain shows as the caller gone)
                bool rose = chain > Chain;
                if (chain < Chain && Chain < GameChainTop) { Warn($"The chain counter went back from {Chain} to {chain} - the chain broke."); return false; }
                if (rose) { Chain = chain; _turnsSinceCall = 0; }
                else _turnsSinceCall++;
                // every foe slot, not only the newest helper's: any Pokémon not seen before is a new helper (a shiny is never missed)
                foreach (var slot in new[] { SosMap.HelperSlot(Chain), 1, 2, 3 }.Distinct())
                {
                    if (Foe(slot) is not { } helper || Key(helper) == callerKey || !_seen.Add(Key(helper))) continue;
                    if (!rose && Chain >= GameChainTop) { Chain++; _turnsSinceCall = 0; }   // past 255: counted by the bot
                    rose = false;
                    _helperOut = true;
                    _helper = helper;
                    _survived.Clear();
                    if (OnHelper(helper)) return true;
                    if (CounterRollsOver && Chain >= 256 && Chain % 256 == 0)
                        Say($"The game's chain counter started over at {Chain}: the shiny odds are back to {SosOdds.OneIn(0, ShinyCharm)} and climb to their best again over the next 31 helpers.");
                }
                if (Chain >= _o.MaxChain) { Say($"Reached the chain target ({_o.MaxChain}) - stopping with the battle left open."); return false; }

                // is a helper on the field? The top screen says (the left name box) - it catches a helper that survived a hit, and
                // one already knocked out. Without the screen: what memory said (a new helper this turn)
                if (LookForHelper() is bool onField)
                {
                    if (onField && !_helperOut)
                    {
                        Say("   A helper is still on the field - attacking it.");
                        if (_lastKo >= 0) _survived.Add(_lastKo);
                        // the Imprison Pokémon's move didn't knock it out twice running: its next knock-out move from now on
                        if (_lastKo >= 0 && ++_koMisses >= 2 && plan.ImprisonKo.Length > 1)
                        {
                            _impKoAt++;
                            _koMisses = 0;
                            Say($"   {MoveName(plan.ImprisonerMoves![_lastKo])} didn't knock the helper out twice - {plan.Imprisoner} tries its next move.");
                        }
                    }
                    else if (!onField) _koMisses = 0;
                    _helperOut = onField;
                }
                else if (_helperOut && !HelperPossible()) _helperOut = false;

                // a helper with Pickup must be gone by the end of the turn, or it can take the caller's Leppa Berry: items wait for
                // a turn without it, as long as that's safe
                bool hurry = _helperOut && _callerSwiped && steps.Count == 0 && _helper?.Ability == SosMoves.Pickup;

                // pick this turn's move
                if (steps.Count > 0)
                {
                    var step = steps.Peek();
                    var target = _helperOut ? Target.Caller : Target.None;
                    switch (step)
                    {
                        case "skill": Say($"Set-up: {plan.Lead} uses Skill Swap on the caller."); if (UseMove(plan.SetupSkillSwap, target)) { steps.Dequeue(); _skillDone = true; } break;
                        case "give": Say($"Set-up: {plan.Lead} uses {plan.GiveName} (the Leppa Berry to the caller)."); if (UseMove(plan.SetupGive, target)) { steps.Dequeue(); _giveDone = true; } break;
                        case "switch": Say($"Switching to {plan.Swiper}."); SwitchTo(plan.SwiperSlot); steps.Dequeue(); break;
                    }
                    continue;
                }

                // a status condition: seen on its HP box while the turn played out, or now - on Sun the box with its badge shows at
                // the battle menu once the question has gone (a real Sun: paralysis there for 4 minutes, missed during the turns,
                // where the box showed for 3 s and the badge takes turns with the level). A few looks a moment apart
                if (_o.CureStatus && _status == null && TextRecognition.Available)
                    for (int look = 0; look < 3 && _status == null; look++)
                    {
                        if (look > 0) Thread.Sleep(350);
                        var st = SafeTop();
                        if (st == null || OwnHp(st) == null) break;            // the box isn't showing
                        _status = StatusOnBox(st);
                    }
                if (_o.CureStatus && !hurry && _status is { } status)
                {
                    _status = null;
                    Say($"{ActiveName()} has {status} - using a Full Restore on it.");
                    if (UseBagItem(StatusTab, new[] { "Full Restore" }, onPokemon: true) is { } cured) { Used(cured); _turnHp = null; continue; }
                    Warn($"No Full Restore found for {ActiveName()}'s {status} - carrying on.");
                }

                // HP at half or less (helpers hit back): a Max Potion this turn, before anything else - a fainted Pokémon ends the hunt.
                // Read twice a moment apart, the higher kept: the bar could still be sliding down after a hit. On Sun / Moon the
                // box is covered at the battle menu: the last reading from the turn is used
                if (_o.RestoreHp && (OwnHp(SafeTop()) ?? _turnHp) is double hp1)
                {
                    Thread.Sleep(150);
                    var hp = Math.Max(hp1, OwnHp(SafeTop()) ?? hp1);
                    if (hp <= (hurry ? Math.Min(_o.LowHp, 0.35) : _o.LowHp))
                    {
                        Say($"HP low ({hp:P0} of the bar) - using a Max Potion on {ActiveName()}.");
                        if (UseBagItem(MedicineTab, new[] { "Max Potion", "Full Restore", "Hyper Potion" }, onPokemon: true) is { } used) { Used(used); continue; }
                        if (hp <= 0.25) { Warn($"{ActiveName()}'s HP is very low and no Max Potion / Full Restore / Hyper Potion was found - stopping so it doesn't faint."); return false; }
                        Warn("No Max Potion / Full Restore / Hyper Potion found - carrying on (it stops if HP falls to a quarter).");
                    }
                }

                // PP low: a Max Elixir / Elixir this turn, before attacking. The False Swipe Pokémon: when False Swipe or its
                // knock-out move runs low. The Imprison Pokémon: when every one of its knock-out moves has run low (it uses them
                // one after another first)
                if (_o.RestorePp && OnImprisoner() && plan.ImprisonerMoves is { } im && LivePp(im) is { } ipp)
                {
                    if (plan.ImprisonKo.All(k => ipp[k] <= _o.LowPp) && !(hurry && plan.ImprisonKo.Any(k => ipp[k] > 0)))
                    {
                        Say($"PP low ({string.Join(", ", plan.ImprisonKo.Select(k => $"{MoveName(im[k])} {ipp[k]}"))}) - using a PP item on {plan.Imprisoner}.");
                        if (UseBagItem(MedicineTab, new[] { "Max Elixir", "Elixir" }, onPokemon: true) is { } used) { Used(used); continue; }
                        if (plan.ImprisonKo.All(k => ipp[k] == 0)) { Warn($"{plan.Imprisoner} is out of PP and no Max Elixir / Elixir was found - stopping (Struggle could knock out the caller)."); return false; }
                    }
                }
                else if (_o.RestorePp && _active == plan.SwiperSlot && plan.SwiperMoves is { } sm && LivePp(sm) is { } pp)
                {
                    int ko = pp[plan.KoMove], swipe = pp[plan.SwipeMove];
                    if ((ko <= _o.LowPp || swipe <= _o.LowPp) && !(hurry && ko > 0) && (_turnNo >= _ppRetryAt || ko == 0 || swipe == 0))
                    {
                        Say($"PP low ({plan.KoName} {ko}, False Swipe {swipe}) - using a PP item on {plan.Swiper}.");
                        if (UseBagItem(MedicineTab, new[] { "Max Elixir", "Elixir" }, onPokemon: true) is { } used) { Used(used); continue; }
                        _ppRetryAt = _turnNo + 5;   // not found: not looked for again every turn (unless PP runs out)
                        if (ko == 0 && swipe == 0) { Warn("Out of PP and no Max Elixir / Elixir found - stopping (Struggle could knock out the caller)."); return false; }
                        if (ko == 0 && _helperOut) { Warn($"{plan.KoName} is out of PP and no Max Elixir / Elixir was found - stopping."); return false; }
                    }
                }

                // the caller not yet at 1 HP: False Swipe on it comes before anything else (Orbs, knock-outs). One False Swipe
                // may not be enough - its HP bar is read every turn, and False Swipe is used again until it shows 1 HP
                // (False Swipe never knocks it out). When the bar can't be seen, one False Swipe is taken as enough
                if (_callerSwiped)
                {
                    var top = SafeTop();
                    var before = CallerHp;
                    CallerHp = CallerBar(top) is { } cb ? cb.Fill / (double)cb.Width : CallerHp;
                    if (AtOneHp(c, top) == false)
                    {
                        // False Swipe always takes HP unless it misses: a bar that doesn't move at all after 3 more is a misread
                        // (or bad luck) - the chain goes on, and no more False Swipes are added this run unless the bar is seen at 1 HP again
                        _sameBar = _extraSwipes > 0 && CallerHp is double now && before is double was && Math.Abs(now - was) < 0.02 ? _sameBar + 1 : 0;
                        if (_extraSwipes < 10 && _sameBar < 3) { _callerSwiped = false; _extraSwipes++; Say($"The caller still has {CallerHp:P0} of its HP bar - False Swipe again."); }
                        else if (_extraSwipes < 99)
                        {
                            Warn(_sameBar >= 3 ? $"The caller's HP bar doesn't move ({CallerHp:P0}) after {_extraSwipes} more False Swipes - carrying on with the chain."
                                               : $"The caller's HP bar still doesn't look like 1 HP after {_extraSwipes} more False Swipes - carrying on with the chain.");
                            _extraSwipes = 99;
                        }
                    }
                    else if (AtOneHp(c, top) == true) { _extraSwipes = 0; _sameBar = 0; }
                }
                if (!_callerSwiped)
                {
                    // the Pokémon in battle can't False Swipe (the Imprison Pokémon): the False Swipe Pokémon comes back in for it,
                    // and Imprison is used again afterwards (it ends when its Pokémon leaves the battle)
                    if (SwipeOf() < 0)
                    {
                        Say($"The caller isn't at 1 HP - switching back to {plan.Swiper} to False Swipe it.");
                        SwitchTo(plan.SwiperSlot);
                        _imprisoned = false;
                        _imprisonPp = -1;
                        continue;
                    }
                    Say($"{ActiveName()} uses False Swipe on the caller.");
                    if (!UseMove(SwipeOf(), _helperOut ? Target.Caller : Target.None)) continue;
                    _callerSwiped = true;
                    continue;
                }

                // did Imprison go through? Its PP went down if it did. If not (the tap was missed, or it couldn't move), it's used
                // again before anything else, at most twice more
                if (_imprisoned && _imprisonPp >= 0 && _active == plan.ImprisonSlot)
                {
                    bool used = LivePp(plan.ImprisonerMoves!) is not { } nowPp || nowPp[plan.ImprisonMove] < _imprisonPp;
                    _imprisonPp = -1;
                    if (used) _imprisonMisses = 0;
                    else if (++_imprisonMisses <= 2) { _imprisoned = false; Say("   Imprison wasn't used (its PP didn't go down) - using it again."); }
                    else Warn("Imprison didn't go through 3 times in a row - carrying on without it.");
                }

                // the caller is at 1 HP: Imprison next (switching to its Pokémon first) - the wild Pokémon can't use any move the
                // Imprison Pokémon knows from then on, while it stays in battle
                if (plan.ImprisonSlot >= 0 && !_imprisoned && !_imprisonOff)
                {
                    if (_active != plan.ImprisonSlot)
                    {
                        Say($"The caller is at 1 HP - switching to {plan.Imprisoner} " + (plan.ImprisonMove >= 0 ? "for Imprison." : "to knock out helpers."));
                        SwitchTo(plan.ImprisonSlot);
                        continue;
                    }
                    _imprisoned = true;
                    _impKoAt = 0;
                    if (plan.ImprisonMove >= 0)
                    {
                        Say($"{plan.Imprisoner} uses Imprison.");
                        _imprisonPp = LivePp(plan.ImprisonerMoves!)?[plan.ImprisonMove] ?? -1;
                        UseMove(plan.ImprisonMove, Target.None);
                        if (_helperOut) ConfirmTargets();
                        continue;
                    }
                    // picked only to knock out helpers: it's in - this turn goes on (an Orb, or a helper to knock out)
                }

                // the caller running out of moves: with no move left it uses Struggle, which knocks it out at 1 HP
                if (CallerOutOfMoves(c, plan)) return false;

                // no helper: an Adrenaline Orb from the Bag instead of a move. The first one makes helpers come more often; any
                // later one "had no effect" - tested on a real Ultra Moon: the turn passes, the Orb is NOT used up and no PP is
                // spent, so it is a free turn (False Swipe on the caller would cost PP)
                if (!_helperOut && _o.UseOrb)
                {
                    Say(OrbActive() ? "No helper - using an Adrenaline Orb for the turn (no effect, but it costs no PP and isn't used up)."
                                    : "No helper and no Adrenaline Orb active - using an Adrenaline Orb.");
                    if (UseBagItem(BattleItemsTab, new[] { "Adrenaline Orb" }, onPokemon: false) is { } orb) { _orbMisses = 0; Used(orb, quiet: true); continue; }
                    // the caller is at 1 HP: False Swipe is only for a caller that has healed (its HP bar is read every turn), so a
                    // missed Orb is simply tried again - the BAG tap may have come at a bad moment. A Bag that opened and was
                    // searched without finding one, 3 times in a row with the Bag in memory not showing any, means they've run
                    // out; a Bag that won't open 6 times in a row means something is wrong on screen: both stop the chain
                    if (_o.Bottom == null || !TextRecognition.Available)
                    {
                        Warn("The Bag can't be read on this computer - False Swipe passes the turns without a helper instead of an Adrenaline Orb.");
                        _o.UseOrb = false;
                    }
                    else
                    {
                    bool orbsInBag = BagCounts?.GetValueOrDefault(Bag7.AdrenalineOrb) > 0;
                    ++_orbMisses;
                    if (_bagOpened && !orbsInBag && _orbMisses >= 3)
                    {
                        Warn("Out of Adrenaline Orbs (none found in the Bag 3 times in a row) - stopping the chain. Add Orbs and start again.");
                        LowItem?.Invoke("Out of Adrenaline Orbs - the SOS chain stopped.");
                        return false;
                    }
                    if (_orbMisses >= 6)
                    {
                        Warn("The Bag wouldn't open for an Adrenaline Orb 6 times in a row - stopping the chain so nothing goes wrong. Check the 3DS and start again.");
                        return false;
                    }
                    Say("   No Adrenaline Orb used - trying again (the caller is at 1 HP, so no False Swipe).");
                    Thread.Sleep(600);
                    continue;
                    }
                }
                if (_helperOut)
                {
                    int move = plan.KoMove;
                    _lastKo = -1;
                    if (OnImprisoner())
                    {
                        // its knock-out moves one after another: each until its PP runs low, then the next (then a PP item)
                        var left = plan.ImprisonerMoves is { } ims ? LivePp(ims) : null;
                        var order = Enumerable.Range(0, plan.ImprisonKo.Length).Select(i => plan.ImprisonKo[(_impKoAt + i) % plan.ImprisonKo.Length]).ToList();
                        bool pickup = _helper?.Ability == SosMoves.Pickup && plan.ImprisonerMoves != null;
                        if (pickup) order = SosMoves.OrderFor(_helper, plan.ImprisonerMoves!.Select(m => (int)m).ToArray(), order).OrderBy(_survived.Contains).ToList();
                        move = left == null ? order[0]
                             : pickup ? order.FirstOrDefault(k => left[k] > 0, order[0])   // its last PP too: the surest move counts here
                             : order.FirstOrDefault(k => left[k] > _o.LowPp, order.FirstOrDefault(k => left[k] > 0, order[0]));
                        _lastKo = move;
                        Say($"{plan.Imprisoner} uses {MoveName(plan.ImprisonerMoves![move])} on the helper" + (pickup ? " (it has Pickup: the surest move first)." : "."));
                    }
                    if (!UseMove(move, Target.Helper)) { _helperOut = false; continue; }
                    _helperOut = false;
                }
                else if (SwipeOf() >= 0) UseMove(SwipeOf(), Chain > 0 ? Target.Caller : Target.None);
                else
                {
                    // no Orbs, and the Imprison Pokémon has no False Swipe to pass the turn with: back to the False Swipe Pokémon
                    Warn($"No Adrenaline Orbs and {plan.Imprisoner} has no False Swipe - switching back to {plan.Swiper} " +
                         (plan.ImprisonMove >= 0 ? "(Imprison is off for the rest of the run)." : $"({plan.Swiper} knocks out helpers for the rest of the run)."));
                    _imprisonOff = true;
                    SwitchTo(plan.SwiperSlot);
                }
            }
            return false;
            }
            catch (IOException ex) when (!token.IsCancellationRequested && _mem is LinkMemory)
            {
                // the Link gave up after its own 2 minutes of trying: keep trying for longer - the chain lives on in the game
                Warn("Lost the 3DS: " + ex.Message);
                if (!ReconnectLink(token, TimeSpan.FromMinutes(10))) throw;
                Say("Back on the 3DS - carrying on with the chain.");
            }
            finally { SaveResume(); }
        }
    }

    // the caller's PP: turns in a row with a move at 0 (its Leppa Berry would fill that up at once), and how often it wasn't found
    private int _callerDry, _callerPpMisses;

    /// <summary>The caller's Leppa Berry is gone and its last usable PP is about to go: true = stop now, with the battle left open.
    /// A held Leppa Berry fills a move up the moment it reaches 0, so a move that stays at 0 for turns means there's no berry.</summary>
    private bool CallerOutOfMoves(PKM caller, Plan plan)
    {
        if (plan.SetupGive < 0 || !_giveDone || _callerPpMisses >= 3) return false;
        var moves = caller.Moves.ToArray();
        if (LivePp(moves) is not { } pp) { _callerPpMisses++; return false; }
        _callerPpMisses = 0;
        bool Sealed(ushort m) => _imprisoned && plan.ImprisonMove >= 0 && plan.ImprisonerMoves!.Contains(m);
        var usable = Enumerable.Range(0, 4).Where(k => moves[k] > 0 && !Sealed(moves[k])).ToList();
        _callerDry = usable.Any(k => pp[k] == 0) ? _callerDry + 1 : 0;
        if (_callerDry < 3) return false;
        int left = usable.Sum(k => pp[k]);
        var list = string.Join(", ", usable.Select(k => $"{MoveName(moves[k])} {pp[k]}"));
        if (left > 1)
        {
            if (_callerDry == 3) Warn($"The caller's Leppa Berry seems to be gone ({list} PP left). The bot stops before it runs out of moves.");
            return false;
        }
        Warn($"The caller has almost no PP left ({list}) and its Leppa Berry is gone. Next it would use Struggle and knock itself out - stopping with the battle left open. " +
             "Give it another Leppa Berry (Bestow or Trick) to go on, or run.");
        return true;
    }

    /// <summary>A new helper: log it, stop on a shiny / stop rule.</summary>
    private bool OnHelper(PKM pk)
    {
        Helpers++;
        Say($"Chain {Chain}: {Bot3DS.Format(pk)}");
        AppendCsv(pk);
        bool stop;
        string why;
        if (_o.Target is { } target)
        {
            (stop, why) = target.Judge(pk);
            // a shiny that isn't the target: knocked out like any helper (the window warns about it; "Stop at any shiny" keeps it)
            if (!stop && pk.IsShiny) Say($"✦ Shiny {Name(pk)} at chain {Chain}, but not your target ({why}) - treated like any helper.");
        }
        else
        {
            var rule = pk.IsShiny ? null : _o.StopRule?.Invoke(pk);
            stop = pk.IsShiny || rule != null;
            why = pk.IsShiny ? "shiny" : rule ?? "";
        }
        lock (_met) _met.Add(new Met(DateTime.Now, Chain, pk, stop, why));
        if (Helpers % 20 == 0) RefreshBag();
        Encounter?.Invoke(pk, stop);
        if (!stop) return false;
        Say(pk.IsShiny ? $"★ SHINY {Name(pk)} at chain {Chain}! Stopping - catch it yourself (knock out the caller first if you like)."
                       : $"Stopping: {Name(pk)} - {why}.");
        try { Sounds.Play(); } catch { }
        _pad?.ReleaseAll();
        return true;
    }

    /// <summary>An item was used: counted, said, and the Bag read again (its counts and the low-item warnings).</summary>
    private void Used(string item, bool quiet = false)
    {
        UsedItems[item] = UsedItems.GetValueOrDefault(item) + 1;
        if (!quiet) Say($"   Used a {item}.");
        RefreshBag();
    }

    private void AppendCsv(PKM pk)
    {
        try
        {
            var newFile = !File.Exists(_o.LogFile);
            using var w = new StreamWriter(_o.LogFile, append: true);
            if (newFile) w.WriteLine("time,game,chain,species,level,nature,ability,iv_hp,iv_atk,iv_def,iv_spa,iv_spd,iv_spe,shiny,pid");
            w.WriteLine(string.Join(",", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Game?.Name ?? "", Chain, Name(pk), pk.CurrentLevel,
                (Nature)pk.Nature, GameInfo.Strings.Ability[pk.Ability], pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE,
                pk.IsShiny, pk.PID.ToString("X8")));
        }
        catch { }
    }
}

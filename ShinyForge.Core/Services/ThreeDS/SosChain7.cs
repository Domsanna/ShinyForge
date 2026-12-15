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
    public SosLayout Layout { get; set; } = new() { Version = SosLayout.CurrentVersion };
    public Func<Screen7.Reading>? Screen { get; set; }
    /// <summary>Saves the bottom screen the first time each step is reached (to line the touch spots up). Null = off.</summary>
    public Action<string>? SaveScreen { get; set; }
    /// <summary>The bottom screen right now, to wait for animations to finish (null = don't wait; tests).</summary>
    public Func<Frame?>? Bottom { get; set; }
    /// <summary>The top screen right now, to tell the caller from the helper by their HP bars (null = use CallerSide).</summary>
    public Func<Frame?>? Top { get; set; }
    public Func<PKM, string?>? StopRule { get; set; }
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

    public int Chain { get; private set; }
    public int Helpers { get; private set; }
    private bool _helperOut;
    private bool _callerSwiped;
    private int _turnsSinceCall;
    private readonly HashSet<string> _saved = new();

    public SosChain7(SosOptions o) => _o = o;

    /// <summary>Tests: a fake 3DS.</summary>
    public SosChain7(SosOptions o, Game3DS game, I3DSMemory mem, ISosPad pad) : this(o)
    {
        Game = game; _mem = mem; _pad = pad; _map = SosMap.For(game);
    }

    private void Say(string s) => Log?.Invoke(s);
    private void Warn(string s) { Say("⚠ " + s); AppPaths.Log("SOS bot: " + s); Warning?.Invoke(s); }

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
                    _ppBlock = null;   // found again on the next turn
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
    private uint? _ppBlock;
    private ushort[]? _ppMoves;

    /// <summary>Live PP of the Pokémon with these moves in this battle, or null when it can't be found. The battle keeps
    /// each party Pokémon's moves as 14-byte entries (move, PP, max PP, PP Ups, flag, the same again, 1) - found by the
    /// moves near the start of the battle heap (measured on Ultra Moon: 0x30002964 + 0x330 per party slot), so no fixed
    /// address per game.</summary>
    public int[]? LivePp(ushort[] moves)
    {
        try
        {
            if (_ppBlock is { } at && _ppMoves != null && _ppMoves.SequenceEqual(moves) && Matches(Mem(at, 56), 0, moves) is var ok && ok) return Pp(Mem(at, 56));
            _ppBlock = null; _ppMoves = moves;
            for (uint a = 0x30000000; a < 0x30010000; a += 0x7F00)
            {
                var b = _mem!.Read(a, 0x8000);
                for (int i = 0; i + 56 <= b.Length; i += 2)
                    if (Matches(b, i, moves)) { _ppBlock = a + (uint)i; return Pp(b.AsSpan(i, 56).ToArray()); }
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

    /// <summary>The plan worked out from the party: which moves and which Pokémon.</summary>
    public sealed record Plan(int SetupSkillSwap, int SetupGive, string GiveName, int SwiperSlot, int SwipeMove, int KoMove, string Lead, string Swiper, string KoName)
    {
        public ushort[]? SwiperMoves { get; init; }
    }

    public Plan MakePlan()
    {
        var party = Enumerable.Range(0, 6).Select(PartyMember).ToList();
        var lead = party[0] ?? throw new InvalidOperationException("Couldn't read your party (is the battle on?).");
        int swiper = party.FindIndex(p => p != null && p.Moves.Contains(FalseSwipe));
        if (swiper < 0) throw new InvalidOperationException("No Pokémon in your party knows False Swipe.");
        var sw = party[swiper]!;
        int swipe = Array.IndexOf(sw.Moves, FalseSwipe);
        int ko = _o.KoMove is >= 0 and < 4 ? _o.KoMove : Array.FindIndex(sw.Moves, m => m != 0 && m != FalseSwipe);
        if (ko < 0 || sw.Moves[ko] == 0 || sw.Moves[ko] == FalseSwipe)
            throw new InvalidOperationException($"{Name(sw)} needs a move besides False Swipe to knock out the helpers.");
        int skill = -1, give = -1;
        string giveName = "";
        if (_o.DoSetup && swiper != 0)
        {
            skill = Array.IndexOf(lead.Moves, SkillSwap);
            foreach (var (m, n) in new[] { (Bestow, "Bestow"), (Trick, "Trick"), (Switcheroo, "Switcheroo") })
                if (Array.IndexOf(lead.Moves, m) is var i and >= 0) { give = i; giveName = n; break; }
            if (skill < 0 || give < 0)
                throw new InvalidOperationException($"{Name(lead)} (your lead) needs Skill Swap and Bestow, Trick or Switcheroo for the Harvest set-up " +
                                                    "- or turn off \"Do the Harvest set-up\".");
            if (lead.Ability != Harvest) Warn($"{Name(lead)} doesn't have Harvest - the wild Pokémon won't get it from Skill Swap.");
            if (lead.HeldItem != LeppaBerry) Warn($"{Name(lead)} isn't holding a Leppa Berry.");
        }
        var moveNames = GameInfo.Strings.Move;
        return new Plan(skill, give, giveName, swiper, swipe, ko, Name(lead), Name(sw), moveNames[sw.Moves[ko]]) { SwiperMoves = sw.Moves.ToArray() };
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

    /// <summary>Waits for the command menu ("What will ... do?"). False when the battle ended or nothing came.</summary>
    private bool WaitForMenu(CancellationToken token, out string why)
    {
        why = "";
        var end = Environment.TickCount64 + _o.TurnTimeoutMs;
        var since = Environment.TickCount64;
        int overworld = 0, menu = 0;
        while (!token.IsCancellationRequested && Environment.TickCount64 < end)
        {
            var r = Look();
            if (r.State == ScreenState.BattleMenu) { if (++menu >= 2) { WaitStill(); return true; } Thread.Sleep(60); continue; }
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

    // ------------------------------------------------------------------ actions
    private enum Target { None, Caller, Helper }

    private static bool BarGreen(int r, int g, int b) => g > 150 && r < 150 && b < 120;

    /// <summary>Which side the helper is on, from the two HP bars at the top of the top screen (measured on Ultra Moon: the
    /// left foe's bar at x 160-240, the right foe's at x 290-375, y 19-25): a new helper is at full HP (green), the caller
    /// has been False Swiped (red / almost empty). Null when they look alike.</summary>
    public static string? HelperSideFromBars(Frame? top)
    {
        if (top == null) return null;
        double left = top.Share(160, 19, 240, 25, BarGreen), right = top.Share(290, 19, 375, 25, BarGreen);
        if (left > right + 0.35) return "Left";
        if (right > left + 0.35) return "Right";
        return null;
    }

    private static bool White(int r, int g, int b) => r > 200 && g > 200 && b > 200;

    /// <summary>Is a helper on the field? The top screen shows a name box (white name and level) for each wild Pokémon: the
    /// caller's on the right is there in one-on-one and two-on-one battles alike, the left one only while a helper is out
    /// (measured on Ultra Moon: 0.09 white with a helper, 0.000 alone). Null without a picture.</summary>
    /// <summary>
    /// How full your Pokémon's HP bar is (0-1) on the top screen, or null when the bar isn't there. The bar sits in the box at
    /// the bottom left, x 4-89 on rows 217-220 (measured on Ultra Moon): coloured (green, yellow, red) for the HP left, grey for
    /// the HP lost, inside a black frame with the box's blue on both sides - checked first, so nothing else is taken for it.
    /// </summary>
    public static double? OwnHp(Frame? top)
    {
        if (top == null || top.Width != 400 || top.Height != 240) return null;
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

    public static bool? HelperOnField(Frame? top) => top == null ? null : top.Share(136, 5, 236, 16, White) > 0.03;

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

    private void SwitchTo(int slot)
    {
        Snap("1-battle-menu");
        Tap("pokemon", _o.Layout.PokemonButton);
        WaitStill();
        if (Look().State == ScreenState.BattleMenu) { Tap("pokemon-again", _o.Layout.PokemonButton); WaitStill(); }
        Snap("4-party");
        Tap("party" + (slot + 1), _o.Layout.PartySlots[slot]);
        WaitStill();
        Snap("5-switch");
        Tap("switch", _o.Layout.SwitchIn);
    }

    /// <summary>Is the Pokémon in battle <paramref name="name"/> rather than <paramref name="other"/>? Read from its name
    /// box at the bottom left of the top screen (Ultra Moon read "Scyther" and "&amp;gggutor" for Exeggutor, so the closer name
    /// wins). Null when it can't be read.</summary>
    private Frame? SafeTop() { try { return _o.Top?.Invoke(); } catch { return null; } }

    private bool? ActiveIs(string name, string other)
    {
        if (_o.Top == null || !TextRecognition.Available) return null;
        try
        {
            var f = _o.Top();
            if (f == null) return null;
            int x0 = 0, x1 = 80, y0 = 198, y1 = 216, i = 0;
            var px = new byte[(x1 - x0) * (y1 - y0) * 3];
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++) { var (r, g, b) = f.At(x, y); px[i++] = (byte)r; px[i++] = (byte)g; px[i++] = (byte)b; }
            return CloserTo(TextRecognition.Read(new RgbImage(x1 - x0, y1 - y0, px), "en") ?? "", name, other);
        }
        catch { return null; }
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

    /// <summary>The item row the Bag's red pointer arrow is on (left of the rows, x ≈ 145-172), or null.</summary>
    public int? CursorRow(Frame f)
    {
        var l = _o.Layout;
        for (int r = 0; r < l.ItemRows; r++)
        {
            int cy = l.ItemRowFirstY + r * l.ItemRowStep;
            if (f.Share(145, Math.Max(0, cy - 7), 168, Math.Min(f.Height, cy + 7), (R, G, B) => R > 190 && G < 100 && B < 100) > 0.04) return r;
        }
        return null;
    }

    /// <summary>The text of item row <paramref name="row"/> on the bottom screen (Windows text recognition).</summary>
    private string ReadRow(Frame f, int row)
    {
        var l = _o.Layout;
        int cy = l.ItemRowFirstY + row * l.ItemRowStep, x0 = l.ItemRowX - 75, x1 = Math.Min(f.Width, l.ItemRowX + 75), y0 = Math.Max(0, cy - 11), y1 = Math.Min(f.Height, cy + 11);
        var px = new byte[(x1 - x0) * (y1 - y0) * 3];
        int i = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) { var (r, g, b) = f.At(x, y); px[i++] = (byte)r; px[i++] = (byte)g; px[i++] = (byte)b; }
        return TextRecognition.Read(new RgbImage(x1 - x0, y1 - y0, px), "en") ?? "";
    }

    /// <summary>Uses the first of <paramref name="items"/> found in a Bag pocket: BAG, the pocket, the item (looked for
    /// page by page with the D-pad - this is inside the battle's Bag, never the overworld), Use, and the Pokémon in battle
    /// for a medicine. Returns the item used, or null (backed out to the command menu with B).</summary>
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
        for (var until = Environment.TickCount64 + 1500; Environment.TickCount64 < until; Thread.Sleep(50))
            if (_o.Bottom() is { } fb && CursorRow(fb) != null) { WaitStill(); break; }
        if (QuickItem() is { } first) return first;
        Tap("pocket" + tab, l.BagTabs[tab]);
        WaitStill();
        if (QuickItem() is { } second) return second;
        var seenPages = new HashSet<string>();
        for (int page = 0; page < 12; page++)
        {
            var f = _o.Bottom();
            if (f == null) break;
            var rows = Enumerable.Range(0, l.ItemRows).Select(r => ReadRow(f, r)).ToList();
            var key = string.Join("|", rows.Select(Letters));
            if (!seenPages.Add(key)) break;                      // went round the whole pocket
            List<string>? rows2 = null;
            if (!items.Any(item => rows.Any(t => RowIs(t, item))))
            {
                Thread.Sleep(120);
                var f2 = _o.Bottom() ?? f;
                rows2 = Enumerable.Range(0, l.ItemRows).Select(r => ReadRow(f2, r)).ToList();
            }
            foreach (var item in items)
            {
                int r = Enumerable.Range(0, l.ItemRows).FirstOrDefault(k => RowIs(rows[k], item) || rows2 != null && RowIs(rows2[k], item), -1);
                if (r < 0) continue;
                _itemRow[item] = r;
                Tap("item-" + Letters(item), new[] { l.ItemRowX, l.ItemRowFirstY + r * l.ItemRowStep });
                WaitStill();
                Tap("use", l.ItemUse);
                if (onPokemon) { WaitStill(); Tap("on-pokemon", l.BagPokemonInBattle); }
                return item;
            }
            // next page: the cursor down past the last row
            for (int k = 0; k < l.ItemRows; k++) _pad!.Press(N3DSButton.Down);   // (the pad's press: 0.12 s held, 0.35 s apart)
            WaitStill();
        }
        Say($"   Couldn't find {string.Join(" / ", items)} in the Bag - backing out.");
        for (int k = 0; k < 4 && Look().State != ScreenState.BattleMenu; k++) { _pad!.Press(N3DSButton.B); Thread.Sleep(400); }
        return null;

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
                    Tap("item-" + Letters(item), new[] { l.ItemRowX, l.ItemRowFirstY + known * l.ItemRowStep });
                    WaitStill();
                    Tap("use", l.ItemUse);
                    if (onPokemon) { WaitStill(); Tap("on-pokemon", l.BagPokemonInBattle); }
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
        Chain = ReadChain();
        Say($"Caller: {Name(caller)} Lv.{caller.CurrentLevel}. Chain {Chain}. Adrenaline Orb {(OrbActive() ? "used" : "NOT used")}.");
        if (!OrbActive())
        {
            if (_o.UseOrb) Say("The Adrenaline Orb isn't active yet - one is used from the Bag on the first turn without a helper.");
            else Warn("The Adrenaline Orb isn't active - helpers come far less often. Stop, use one from the Bag, then start again.");
        }
        Say($"{plan.Swiper} False Swipes the caller and knocks out helpers with {plan.KoName}.");
        if (caller.IsShiny) { Say($"★ The caller {Name(caller)} is shiny already!"); return true; }
        _helperOut = Chain > 0;   // a chain already going: assume a helper may be out (it is checked on the way)
        // the caller must be brought down to 1 HP with False Swipe first (a wild Pokémon low on HP calls far more often).
        // Already done when the two HP bars differ (a restart mid-chain); a False Swipe too many is harmless (it stays at 1 HP)
        // (only with a helper out: a fresh battle has just the caller's bar, which must never count as "already low")
        bool twoFoes = HelperOnField(SafeTop()) ?? Enumerable.Range(1, 3).Any(k => Foe(k) != null);
        try { _callerSwiped = twoFoes && HelperSideFromBars(_o.Top?.Invoke()) != null; } catch { _callerSwiped = false; }
        if (!_callerSwiped) Say("The caller is brought down with False Swipe first (it calls for help more at low HP), then Adrenaline Orbs.");
        var seen = new HashSet<string>(Enumerable.Range(1, 3).Select(Foe).Where(p => p != null).Select(p => Key(p!)));

        var steps = new Queue<string>();
        // the set-up already done (the False Swipe Pokémon is the one in battle - its name on the top screen): skip it, or
        // its first step would tap the False Swipe Pokémon's first move (an attack) at the caller
        if (plan.SetupSkillSwap >= 0 && ActiveIs(plan.Swiper, plan.Lead) == true)
            Say($"{plan.Swiper} is already in battle - skipping the Harvest set-up.");
        else if (plan.SetupSkillSwap >= 0) { steps.Enqueue("skill"); steps.Enqueue("give"); steps.Enqueue("switch"); }
        else if (plan.SwiperSlot != 0 && _o.DoSetup == false) Say("No set-up: the False Swipe Pokémon must be the one in battle now.");

        for (;;)
        {
            try
            {
            while (!token.IsCancellationRequested)
            {
                if (!WaitForMenu(token, out var why)) { Say("Stopped: " + why + "."); return false; }

                // what changed since the last turn
                var chain = ReadChain();
                if (Foe(0) is not { } c || Key(c) != callerKey) { Warn("The caller is gone (fainted or caught?) - the chain is over."); return false; }
                // the game's counter stops at 255 (one byte; the shiny chance stays at its best from there): past it the bot counts
                // the helpers itself, and a lower number is not taken for a broken chain (a broken chain shows as the caller gone)
                bool rose = chain > Chain;
                if (chain < Chain && Chain < GameChainTop) { Warn($"The chain counter went back from {Chain} to {chain} - the chain broke."); return false; }
                if (rose) { Chain = chain; _turnsSinceCall = 0; }
                else _turnsSinceCall++;
                // every foe slot, not only the newest helper's: any Pokémon not seen before is a new helper (a shiny is never missed)
                foreach (var slot in new[] { SosMap.HelperSlot(Chain), 1, 2, 3 }.Distinct())
                {
                    if (Foe(slot) is not { } helper || Key(helper) == callerKey || !seen.Add(Key(helper))) continue;
                    if (!rose && Chain >= GameChainTop) { Chain++; _turnsSinceCall = 0; }   // past 255: counted by the bot
                    rose = false;
                    _helperOut = true;
                    if (OnHelper(helper)) return true;
                }
                if (Chain >= _o.MaxChain) { Say($"Reached the chain target ({_o.MaxChain}) - stopping with the battle left open."); return false; }

                // is a helper on the field? The top screen says (the left name box) - it catches a helper that survived a hit, and
                // one already knocked out. Without the screen: what memory said (a new helper this turn)
                if (HelperOnField(SafeTop()) is bool onField)
                {
                    if (onField && !_helperOut) Say("   A helper is still on the field - attacking it.");
                    _helperOut = onField;
                }

                // pick this turn's move
                if (steps.Count > 0)
                {
                    var step = steps.Peek();
                    var target = _helperOut ? Target.Caller : Target.None;
                    switch (step)
                    {
                        case "skill": Say($"Set-up: {plan.Lead} uses Skill Swap on the caller."); if (UseMove(plan.SetupSkillSwap, target)) steps.Dequeue(); break;
                        case "give": Say($"Set-up: {plan.Lead} uses {plan.GiveName} (the Leppa Berry to the caller)."); if (UseMove(plan.SetupGive, target)) steps.Dequeue(); break;
                        case "switch": Say($"Set-up: switching to {plan.Swiper}."); SwitchTo(plan.SwiperSlot); steps.Dequeue(); break;
                    }
                    continue;
                }

                // HP at half or less (helpers hit back): a Max Potion this turn, before anything else - a fainted swiper ends the hunt.
                // Read twice a moment apart, the higher kept: the bar could still be sliding down after a hit
                if (_o.RestoreHp && OwnHp(SafeTop()) is double hp1)
                {
                    Thread.Sleep(150);
                    var hp = Math.Max(hp1, OwnHp(SafeTop()) ?? hp1);
                    if (hp <= _o.LowHp)
                    {
                        Say($"HP low ({hp:P0} of the bar) - using a Max Potion on {plan.Swiper}.");
                        if (UseBagItem(_o.Layout.MedicineTab, new[] { "Max Potion", "Full Restore", "Hyper Potion" }, onPokemon: true) is { } used) { Say($"   Used a {used}."); continue; }
                        if (hp <= 0.25) { Warn($"{plan.Swiper}'s HP is very low and no Max Potion / Full Restore / Hyper Potion was found - stopping so it doesn't faint."); return false; }
                        Warn("No Max Potion / Full Restore / Hyper Potion found - carrying on (it stops if HP falls to a quarter).");
                    }
                }

                // PP low on False Swipe or the knock-out move: a Max Elixir / Elixir this turn, before attacking
                if (_o.RestorePp && plan.SwiperMoves is { } sm && LivePp(sm) is { } pp)
                {
                    int ko = pp[plan.KoMove], swipe = pp[plan.SwipeMove];
                    if (ko <= _o.LowPp || swipe <= _o.LowPp)
                    {
                        Say($"PP low ({plan.KoName} {ko}, False Swipe {swipe}) - using a PP item on {plan.Swiper}.");
                        if (UseBagItem(_o.Layout.MedicineTab, new[] { "Max Elixir", "Elixir" }, onPokemon: true) is { } used) { Say($"   Used a {used}."); continue; }
                        if (ko == 0 && swipe == 0) { Warn("Out of PP and no Max Elixir / Elixir found - stopping (Struggle could knock out the caller)."); return false; }
                        if (ko == 0 && _helperOut) { Warn($"{plan.KoName} is out of PP and no Max Elixir / Elixir was found - stopping."); return false; }
                    }
                }

                // the caller not yet False Swiped: that comes before anything else (Orbs, knock-outs)
                if (!_callerSwiped)
                {
                    Say($"{plan.Swiper} uses False Swipe on the caller.");
                    if (!UseMove(plan.SwipeMove, _helperOut ? Target.Caller : Target.None)) continue;
                    _callerSwiped = true;
                    continue;
                }

                // no helper: an Adrenaline Orb from the Bag instead of a move. The first one makes helpers come more often; any
                // later one "had no effect" - tested on a real Ultra Moon: the turn passes, the Orb is NOT used up and no PP is
                // spent, so it is a free turn (False Swipe on the caller would cost PP)
                if (!_helperOut && _o.UseOrb)
                {
                    Say(OrbActive() ? "No helper - using an Adrenaline Orb for the turn (no effect, but it costs no PP and isn't used up)."
                                    : "No helper and no Adrenaline Orb active - using an Adrenaline Orb.");
                    if (UseBagItem(_o.Layout.BattleItemsTab, new[] { "Adrenaline Orb" }, onPokemon: false) != null) continue;
                    Warn("Couldn't use an Adrenaline Orb (none in the Bag?) - False Swipe on the caller instead from now on.");
                    _o.UseOrb = false;
                }
                if (_helperOut)
                {
                    if (!UseMove(plan.KoMove, Target.Helper)) { _helperOut = false; continue; }
                    _helperOut = false;
                }
                else UseMove(plan.SwipeMove, Chain > 0 ? Target.Caller : Target.None);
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
        }
    }

    /// <summary>A new helper: log it, stop on a shiny / stop rule.</summary>
    private bool OnHelper(PKM pk)
    {
        Helpers++;
        Say($"Chain {Chain}: {Bot3DS.Format(pk)}");
        AppendCsv(pk);
        var rule = pk.IsShiny ? null : _o.StopRule?.Invoke(pk);
        var stop = pk.IsShiny || rule != null;
        Encounter?.Invoke(pk, stop);
        if (!stop) return false;
        Say(pk.IsShiny ? $"★ SHINY {Name(pk)} at chain {Chain}! Stopping - catch it yourself (knock out the caller first if you like)."
                       : $"Stopping: {Name(pk)} {rule}.");
        try { Sounds.Play(); } catch { }
        _pad?.ReleaseAll();
        return true;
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

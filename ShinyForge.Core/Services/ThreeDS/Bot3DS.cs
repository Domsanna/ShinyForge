using System.Text;
using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

public enum Hunt3DSMode { Auto, StaticSoftReset, WildWalking, GiftSoftReset }

public sealed class Bot3DSOptions
{
    public string Host { get; set; } = "";
    public Hunt3DSMode Mode { get; set; } = Hunt3DSMode.Auto;
    public bool WalkHorizontal { get; set; } = true;
    public int WalkMs { get; set; } = 450;
    public int ResetWaitMs { get; set; } = 9000;     // after L+R+Start+Select before mashing A through the title screen
    public int OpenGameWaitMs { get; set; } = 10_000; // Virtual Console: HOME Menu A → the game's title screen
    public int EncounterTimeoutMs { get; set; } = 90_000;
    public string LogFile { get; set; } = Path.Combine(AppPaths.DataDir, "3ds_encounters.csv");
    /// <summary>Every steering step (position, target, stick, learned stick directions) for working out what went wrong;
    /// started afresh each hunt. Null = none.</summary>
    public string? SteerTrace { get; set; } = Path.Combine(AppPaths.DataDir, "3ds_steer_trace.csv");
    /// <summary>A movement the user taught ("Teach movement"): replayed between encounters instead of the left/right walk.</summary>
    public TaughtMovement? Movement { get; set; }
    /// <summary>Watch the 3DS through 3DS Capture when it is open (Sun / Moon / Ultra Sun / Ultra Moon): run away by
    /// looking at the battle menu, close the map if it opens, notice leaving the hunting area.</summary>
    public bool UseCapture { get; set; } = true;
    /// <summary>Where 3DS Capture frames come from (tests replace it).</summary>
    public Func<Screen7.Reading>? Screen { get; set; }
    /// <summary>Extra stop rules (natures / IVs / species, from Hunt options). Returns why to stop, or null.</summary>
    public Func<PKM, string?>? StopRule { get; set; }
    /// <summary>The gift Pokémon of a <see cref="Hunt3DSMode.GiftSoftReset"/> hunt (e.g. the Partner Cap Pikachu QR gift).</summary>
    public GiftTarget? Gift { get; set; }
    /// <summary>Gift hunts: how long A is pressed at the deliveryman before an attempt counts as failed.</summary>
    public int GiftTimeoutMs { get; set; } = 60_000;
}

/// <summary>
/// Shiny-hunting bot for the 3DS Pokémon games (X/Y, ORAS, Sun/Moon, Ultra Sun/Ultra Moon) and the Gen 1 / Gen 2 Virtual
/// Console games (Red, Blue, Yellow, Gold, Silver, Crystal - see <see cref="VirtualConsoleGb"/>) on a real 3DS with Luma3DS:
/// presses buttons through Rosalina InputRedirection and reads the wild Pokémon through Rosalina's debugger.
/// Recognises the game, logs every encounter (stats, IVs, EVs, nature, where it was met), stops on shinies, soft resets for
/// static/legendary encounters and runs from ordinary wild Pokémon (never from legendaries).
/// </summary>
public sealed partial class Bot3DS
{
    private readonly Bot3DSOptions _o;
    private I3DSMemory? _gdb;
    private InputRedirection? _input;
    private uint? _wildAddress;           // remembered wild slot (Gen 6 scans once)
    private uint? _wram;                  // Virtual Console: where the Game Boy's 0xC000 is in the emulator (found once)
    private ulong _lastKey;
    private int _count;
    /// <summary>Encounters (or gift tries) so far in this run.</summary>
    public int Encounters => _count;
    public Game3DS? Game { get; private set; }
    public (string Name, ushort TID, ushort SID) Trainer { get; private set; }
    public event Action<string>? Log;
    public event Action<PKM, bool>? Encounter; // Pokémon, isStopTarget

    public Bot3DS(Bot3DSOptions options) => _o = options;

    private void Say(string s) => Log?.Invoke(s);

    private ShinyForgeLink? _link;
    private bool _watchOnly;
    private void OnLinkMessage(string msg) { Say(msg); AppPaths.Log("3DS bot: " + msg); }

    // ------------------------------------------------------------------ watching the 3DS (3DS Capture)
    private bool _visionAnnounced;

    /// <summary>What the 3DS shows, or null when the hunt can't see it (no 3DS Capture, or not a Gen 7 game).</summary>
    private Screen7.Reading? Look()
    {
        if (!_o.UseCapture || Game is not { Gen: 7, Gb: null }) return null;
        try
        {
            var r = _o.Screen != null ? _o.Screen() : Capture3DS.Available ? Screen7.Now() : null;
            if (r != null && !_visionAnnounced)
            {
                _visionAnnounced = true;
                Say("Watching the 3DS through 3DS Capture (running away and the map are checked on screen).");
            }
            return r;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ connection
    /// <param name="watchOnly">Only read memory (the encounter viewer): no input is sent and a closed game isn't opened.</param>
    public Game3DS Connect(string? preferredGameId = null, bool watchOnly = false)
    {
        _watchOnly = watchOnly;
        Say($"Connecting to the 3DS at {_o.Host}...");
        // ShinyForge Link (our 3DS sysmodule) when it runs: acknowledged, console-timed input and memory reads that never
        // pause the game. Otherwise stock Rosalina: InputRedirection (UDP) + the debugger.
        if (ShinyForgeLink.TryConnectShared(_o.Host) is { } link)
        {
            _link = link;
            var st = link.Hello;
            Say($"Using ShinyForge Link (Luma {st.LumaText}, battery {st.BatteryPercent}%)." +
                (st.Protocol < 2 ? " This ShinyForge Link is an older one - put the new one on the SD card for automatic reconnects." : ""));
            if (st.Protocol < 4)
                Warn("The ShinyForge Link on the 3DS is an older one: its stick input can reach the game up to a second late, so the " +
                     "taught path can't be followed closely. Put the new one on the SD card (3DS controller window → SD card), restart the 3DS and run the launcher.");
            // Wi-Fi hiccups: the Link reconnects by itself and repeats the request, so the hunt keeps going - just log it
            link.ConnectionChanged += OnLinkMessage;
            if (!st.InputRedirectionOn)
                Warn("Rosalina's InputRedirection is off on the 3DS, so button presses won't arrive. Open Rosalina (L + Down + Select) → InputRedirection.");
            if (!watchOnly) _input = new InputRedirection(_o.Host, link);
            _gdb = new LinkMemory(link, ownsLink: true);
        }
        else
        {
            if (!watchOnly) _input = new InputRedirection(_o.Host);
            var gdb = new LumaGdb(_o.Host);
            _gdb = gdb;
            gdb.Connect();
        }
        _input?.ReleaseAll();
        var procs = _gdb.ListProcesses();
        Game = Games3DS.Detect(procs, preferredGameId)
               ?? throw new InvalidOperationException("No supported Pokémon game is running on the 3DS (X/Y, ORAS, Sun/Moon, US/UM). " +
                                                      "Running: " + string.Join(", ", procs.Select(p => p.Name).Where(n => n.Length > 0).Take(12)));
        if (Game.Gb != null) { ConnectVirtualConsole(procs); return Game; }
        var proc = Games3DS.FindProcess(procs, Game)!;
        _gdb.Attach(proc.Pid);
        Say($"Detected {Game.Name} (process {proc.Name}, pid {proc.Pid}).");
        ReadTrainer();
        return Game;
    }

    /// <summary>
    /// Virtual Console: try the newest non-system processes until one holds the Game Boy RAM (the search runs once). If none does,
    /// the game isn't open (or is still on its title screen): open it from the HOME Menu, go through the title screen and CONTINUE,
    /// and search again.
    /// </summary>
    private void ConnectVirtualConsole(List<GdbProcess> procs)
    {
        var list = string.Join(", ", procs.Select(p => $"{p.Name}({p.Pid})"));
        AppPaths.Log("3DS bot: processes: " + list);
        if (TryFindVirtualConsole(procs)) return;
        if (_watchOnly)
            throw new InvalidOperationException($"Couldn't find {Game!.Name}'s memory on the 3DS - start the game and CONTINUE into your save (with a Pokémon in your party), then try again.");

        OpenGameFromHome();
        if (TryFindVirtualConsole(_gdb!.ListProcesses())) return;
        throw new InvalidOperationException($"Couldn't find {Game!.Name}'s memory on the 3DS, even after trying to open it. " +
                                            $"On the HOME Menu put the cursor on {Game.Name} (or start it yourself), CONTINUE into your save " +
                                            "(with at least one Pokémon in your party), then connect again.");
    }

    private bool TryFindVirtualConsole(List<GdbProcess> procs)
    {
        foreach (var proc in VirtualConsoleGb.Candidates(procs).Take(3))
        {
            _gdb!.Attach(proc.Pid);
            Say($"Looking for {Game!.Name} in process {proc.Name} (pid {proc.Pid})...");
            if (_wram is { } known && Probe(known)) { Say($"Game Boy RAM at 0x{known:X8} (remembered)."); ReadTrainer(); return true; }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var found = VirtualConsoleGb.FindWram(_gdb, Game.Gb!, Say);
            if (found != null)
            {
                _wram = found;
                Say($"Detected {Game.Name}: Game Boy RAM at 0x{found:X8} in process {proc.Name} (found in {sw.Elapsed.TotalSeconds:0} s).");
                AppPaths.Log($"3DS bot: VC process '{proc.Name}' pid {proc.Pid}, WRAM 0x{found:X8}, search {sw.Elapsed.TotalSeconds:0.0} s");
                ReadTrainer();
                return true;
            }
            _gdb.Detach();
        }
        return false;
    }

    /// <summary>
    /// Opens the game when it isn't running: on the HOME Menu, A starts the selected title (the cursor stays on the game played
    /// last) or resumes a suspended one. Luma's debugger can launch titles too (vRun), but not ones that use APT like VC games,
    /// so the buttons are used. Then A through the title screen and CONTINUE, and B to close the "previous save" box.
    /// </summary>
    private void OpenGameFromHome()
    {
        Say($"{Game!.Name} doesn't seem to be open - opening it from the HOME Menu (A on the selected icon)...");
        _input!.Press(N3DSButton.A, 150, 0);
        Thread.Sleep(_o.OpenGameWaitMs); // HOME Menu → game boots → Game Boy logo
        Say("Going through the title screen and CONTINUE...");
        for (int i = 0; i < 10; i++) _input.Press(N3DSButton.A, 120, 900);
        for (int i = 0; i < 3; i++) _input.Press(N3DSButton.B, 120, 500);
        Thread.Sleep(1500);
    }

    /// <summary>Is the remembered Game Boy RAM still there (the party list checks out)?</summary>
    private bool Probe(uint wram)
    {
        try { return VirtualConsoleGb.IsWram(_gdb!.Read(wram, 0x2000), 0, Game!.Gb!); }
        catch { return false; }
    }

    private void ReadTrainer()
    {
        try
        {
            if (Game!.Gb is { } gb && _wram is { } wram)
            {
                var (gbName, gbId) = VirtualConsoleGb.ReadTrainer(_gdb!, wram, gb);
                Trainer = (gbName, gbId, 0);
                Say($"Trainer {gbName}, ID {gbId:00000}.");
                return;
            }
            var id = _gdb!.Read(Game!.TrainerTID, 4);
            var nameRaw = _gdb.Read(Game.TrainerName, 26);
            var name = Encoding.Unicode.GetString(nameRaw).Split('\0')[0];
            Trainer = (name, BitConverter.ToUInt16(id, 0), BitConverter.ToUInt16(id, 2));
            var display = Game.Gen >= 7 ? $"{((uint)(Trainer.SID << 16 | Trainer.TID)) % 1_000_000:000000}" : Trainer.TID.ToString();
            Say($"Trainer {Trainer.Name}, ID {display}.");
        }
        catch (Exception e) { Say("Couldn't read the trainer card: " + e.Message); }
    }

    // ------------------------------------------------------------------ reading the wild Pokémon
    private PKM? ReadAt(uint addr)
    {
        try { return Game!.Decode(_gdb!.Read(addr, 232)); }
        catch (IOException) { throw; }
        catch { return null; }
    }

    /// <summary>The Pokémon in the current/last wild battle, or null.</summary>
    public PKM? ReadWild()
    {
        if (Game!.Gb is { } gb)
            return _wram is { } wram ? VirtualConsoleGb.ReadWild(_gdb!, wram, gb) : null;
        if (_wildAddress is { } known && ReadAt(known) is { } k)
            return k;
        foreach (var a in Game!.WildAddresses)
            if (ReadAt(a) is { } pk) { _wildAddress = a; return pk; }
        if (Game.WildScanLength > 0)
            return ScanGen6();
        return null;
    }

    /// <summary>Gen 6: the wild Pokémon lives somewhere in a 512 KB window; scan it (slow, done once, then remembered).</summary>
    private PKM? ScanGen6()
    {
        Say("Searching the 3DS memory for the wild Pokémon (first time only - this can take a little while)...");
        const int chunk = 0x6000;
        for (int off = 0; off < Game!.WildScanLength; off += chunk)
        {
            var data = _gdb!.Read(Game.WildScanStart + (uint)off, Math.Min(chunk + 232, Game.WildScanLength - off));
            for (int i = 0; i + 232 <= data.Length; i += 4)
            {
                var pk = Game.Decode(data.AsSpan(i, 232).ToArray());
                if (pk == null || pk.PID == 0) continue;
                _wildAddress = Game.WildScanStart + (uint)(off + i);
                Say($"Found the wild Pokémon at 0x{_wildAddress:X8}.");
                return pk;
            }
        }
        return null;
    }

    /// <summary>Identity of an encounter (a new battle overwrites the wild slot; PID alone isn't trusted).</summary>
    private static ulong Key(PKM pk) =>
        ((ulong)pk.PID << 32 ^ pk.EncryptionConstant) ^ ((ulong)pk.Species << 48) ^ (ulong)(uint)(pk.IV_HP | pk.IV_ATK << 5 | pk.IV_DEF << 10 | pk.IV_SPE << 15 | pk.IV_SPA << 20 | pk.IV_SPD << 25) * 2654435761UL;

    private bool IsNew(PKM? pk) => pk != null && Key(pk) != _lastKey;

    // ------------------------------------------------------------------ actions
    private void SoftReset()
    {
        Say(Game!.Gb != null ? "Soft resetting (A+B+Start+Select)..." : "Soft resetting (L+R+Start+Select)...");
        _input!.Press(Game!.SoftReset, _resetHoldMs, 300);
    }

    // ------------------------------------------------------------------ same-Pokémon guard
    private int _resetHoldMs = 700;
    private int _stuck;                                    // static attempts in a row that didn't give a new Pokémon
    private readonly HashSet<ulong> _seen = new();          // every encounter of this hunt
    /// <summary>Raised for problems the user should know about (same Pokémon repeating, reset not working...).</summary>
    public event Action<string>? Warning;

    private void Warn(string text)
    {
        Say("⚠ WARNING: " + text);
        AppPaths.Log("3DS bot: " + text);
        Warning?.Invoke(text);
    }

    /// <summary>A static attempt ended without a new Pokémon (the old one stayed): the reset didn't work. Fix: longer hold + reconnect.</summary>
    private void FixStuckReset()
    {
        _stuck++;
        if (_stuck < 2) return;
        _resetHoldMs = Math.Min(_resetHoldMs + 500, 3000);
        Warn($"The same Pokémon is still there after {_stuck} soft resets - the reset isn't registering. " +
             $"Fixing automatically: holding the reset buttons {_resetHoldMs} ms and reconnecting to the 3DS.");
        try
        {
            var id = Game?.ShinyForgeId;
            _input?.Dispose();
            _gdb?.Dispose();
            Game = null;
            Connect(id);
        }
        catch (Exception e) { Warn("Reconnecting failed: " + e.Message); }
        if (_stuck >= 6) throw new InvalidOperationException("The soft reset still doesn't work after the automatic fixes - stopping.");
    }

    /// <summary>Mash A until a new wild Pokémon appears (static encounters, after a reset).</summary>
    private PKM? MashUntilEncounter(CancellationToken token)
    {
        var end = Environment.TickCount64 + _o.EncounterTimeoutMs;
        while (Environment.TickCount64 < end && !token.IsCancellationRequested)
        {
            var pk = ReadWild();
            if (IsNew(pk)) return pk;
            _input!.Press(N3DSButton.A, 120, 450);
        }
        return null;
    }

    /// <summary>Walk back and forth until a new wild Pokémon appears.</summary>
    private PKM? WalkUntilEncounter(CancellationToken token)
    {
        bool flip = false;
        int steps = 0;
        var since = Environment.TickCount64;
        var warnAt = since + 5 * 60_000;
        while (!token.IsCancellationRequested)
        {
            // hours of walking without a single encounter (GitHub issue #4: 166 minutes) means the game isn't where the
            // hunt needs it (no grass, a menu or message open, the 3DS asleep) - say so instead of walking silently
            if (Environment.TickCount64 > warnAt)
            {
                Warn($"No wild Pokémon appeared in {(Environment.TickCount64 - since) / 60_000} minutes of walking - is the character " +
                     "standing in grass / a cave, with no menu or message open, and the 3DS awake (lid open)?");
                warnAt = Environment.TickCount64 + 15 * 60_000;
                _input!.Press(N3DSButton.B, 100, 300);
                _input.Press(N3DSButton.B, 100, 300);
            }
            var dx = _o.WalkHorizontal ? (flip ? -1 : 1) : 0;
            var dy = _o.WalkHorizontal ? 0 : (flip ? -1 : 1);
            _input!.Tilt(dx, dy, _o.WalkMs);
            flip = !flip;
            if (++steps % 6 == 0)
            {
                _input.Press(N3DSButton.B, 100, 150); // clear stray messages
                if (Look() is { State: ScreenState.Map }) { Say("The map opened - closing it (B)."); _input.Press(N3DSButton.B, 100, 1200); }
            }
            var pk = ReadWild();
            if (IsNew(pk)) return pk;
        }
        return null;
    }

    /// <summary>Run from a wild battle: B through the intro text, then Run (D-pad Down from FIGHT, then A), repeated.
    /// Game Boy games: RUN is bottom-right of FIGHT / PKMN / ITEM (PACK) / RUN - Down, Right, A.</summary>
    private void Flee(CancellationToken token)
    {
        Say("Running away...");
        if (Game!.Gen == 7 && Game.Gb == null)
        {
            if (Look() != null) FleeWatching(token); else FleeBlind(token);
            return;
        }
        Thread.Sleep(3500); // battle intro
        for (int i = 0; i < 4 && !token.IsCancellationRequested; i++)
        {
            _input!.Press(N3DSButton.B, 120, 300);
            _input.Press(N3DSButton.B, 120, 300);
            _input.Press(N3DSButton.Down, 120, 250);
            if (Game!.Gb != null) _input.Press(N3DSButton.Right, 120, 250);
            _input.Press(N3DSButton.A, 120, 1800);
            if (Game.Gb != null && ReadWild() == null) break; // the battle is over
        }
        for (int i = 0; i < 6; i++) _input!.Press(N3DSButton.B, 100, 400);
    }

    /// <summary>Sun / Moon / Ultra Sun / Ultra Moon with 3DS Capture: waits for the battle menu, selects RUN (Down) and
    /// presses A, and is done only once the overworld is back - nothing is pressed after that. (In the overworld D-pad Down
    /// opens the map and A then confirms a Fly: the old fixed sequence flew the player away.)</summary>
    private void FleeWatching(CancellationToken token)
    {
        var end = Environment.TickCount64 + 45_000;
        var sinceChange = Environment.TickCount64;
        ScreenState last = ScreenState.Unknown;
        int overworld = 0, attempts = 0;
        while (Environment.TickCount64 < end && !token.IsCancellationRequested)
        {
            var r = Look();
            if (r == null) { FleeBlind(token); return; }       // 3DS Capture was closed
            if (r.State != last) { last = r.State; sinceChange = Environment.TickCount64; }
            switch (r.State)
            {
                case ScreenState.BattleMenu:
                    overworld = 0;
                    // Sun / Moon: RUN tapped on the touch screen (their menu shows no RUN glow to go by)
                    if (r.SunMoonMenu) { attempts++; _input!.Touch(160, 222); Thread.Sleep(1500); }
                    else if (!r.RunSelected) StickTap(0, -1);      // circle pad, never the D-pad (see FleeBlind)
                    else { attempts++; _input!.Press(N3DSButton.A, 100, 1500); }
                    break;
                case ScreenState.Overworld:
                    if (++overworld >= 2) { if (attempts == 0) Say("The battle was already over."); return; }
                    Thread.Sleep(250);
                    break;
                case ScreenState.Map:
                    overworld = 0;
                    Say("The map opened - closing it (B).");
                    _input!.Press(N3DSButton.B, 100, 1200);
                    break;
                default:
                    overworld = 0;
                    // battle text that waits for a button ("Can't escape!") - B moves it on; harmless in the battle intro
                    if (Environment.TickCount64 - sinceChange > 7000) { _input!.Press(N3DSButton.B, 100, 300); sinceChange = Environment.TickCount64; }
                    else Thread.Sleep(250);
                    break;
            }
        }
        if (!token.IsCancellationRequested)
            Warn("Couldn't confirm getting away from the battle within 45 s (last screen: " + last + ").");
    }

    /// <summary>Sun / Moon / Ultra Sun / Ultra Moon without 3DS Capture. RUN is selected with the CIRCLE PAD, never the
    /// D-pad: in the overworld D-pad Down opens the map and A then confirms a Fly (that flew a player away on a real 3DS),
    /// while the circle pad only takes a step. When the player's position can be read, "still in the battle" is told by
    /// the player not being able to walk, and RUN is tried again (B first closes a menu opened by mistake); otherwise one
    /// try and a long wait.</summary>
    private void FleeBlind(CancellationToken token)
    {
        Thread.Sleep(4500);                         // battle intro until the command menu
        for (int round = 0; round < 5 && !token.IsCancellationRequested; round++)
        {
            if (round > 0) _input!.Press(N3DSButton.B, 100, 700);   // closes a battle menu opened by mistake; nothing in the overworld
            StickTap(0, -1);                                        // the cursor to RUN
            _input!.Press(N3DSButton.A, 100, 600);
            if (WaitUntilWalking(token, 12_000) != false) return;   // walking again (or can't tell): done
        }
        if (!token.IsCancellationRequested) Warn("Couldn't get away from the battle (the player still can't walk after 5 tries).");
    }

    /// <summary>A short tilt of the circle pad (moves a menu cursor; a step in the overworld).</summary>
    private void StickTap(double x, double y)
    {
        _input!.CirclePad(x, y);
        Thread.Sleep(130);
        _input.CirclePad(0, 0);
        Thread.Sleep(350);
    }

    /// <summary>After choosing RUN: true once the player walks again (checked with a small stick tap every second after the
    /// escape text), false if they still can't after <paramref name="ms"/>, null when the position can't be read (then it
    /// just waits).</summary>
    private bool? WaitUntilWalking(CancellationToken token, int ms)
    {
        var end = Environment.TickCount64 + ms;
        Thread.Sleep(3000);                                         // "You got away safely!"
        if (Position() == null) { Thread.Sleep(Math.Max(0, ms - 3000)); return null; }
        while (Environment.TickCount64 < end && !token.IsCancellationRequested)
        {
            var a = Position();
            StickTap(0, 1);
            var b = Position();
            if (a != null && b != null && a.Value.DistanceTo(b.Value) > 1) { StickTap(0, -1); return true; }   // and the step back
            Thread.Sleep(900);
        }
        return false;
    }

    // ------------------------------------------------------------------ taught movement
    private List<List<LinkStep>>? _pieces;
    private int _piece;
    private int _darkSince = -1;

    // ------------------------------------------------------------------ steering by the player's real position
    private PathSteer? _steer;
    private StickMap? _stickMap;
    private StickLearner? _learner;
    private int _lapsSaid;
    private bool _pathAnnounced;

    /// <summary>The player's position on the map, or null when it can't be read.</summary>
    private PathPoint? Position()
    {
        try { return PlayerPosition.Read(_gdb!, Game!); }
        catch (Exception e) when (PlayerPosition.Unmapped(e)) { return null; }
    }

    /// <summary>Tilts the stick for a moment and returns how far the player moved (world units).</summary>
    private (double Dx, double Dz)? Probe(double sx, double sy, int ms)
    {
        var a = Position();
        if (a == null) return null;
        _input!.CirclePad(sx, sy);
        Thread.Sleep(ms);
        _input.CirclePad(0, 0);
        Thread.Sleep(250);
        var b = Position();
        return b == null ? null : (b.Value.X - a.Value.X, b.Value.Z - a.Value.Z);
    }

    /// <summary>Measures which way the player walks for each tilt of the stick, from steady walking: the stick is held
    /// right for about a second (then left, back to where it was), then up and down, and the speed is taken over the second
    /// half of each hold - Ultra Moon turns on the spot first and finishes a step after a short tap (measured: a 0.3 s tap
    /// walks on for 0.7-0.9 s, a 1 s hold stops within 50 ms), so short taps don't tell the speed.</summary>
    private StickMap? MeasureStick()
    {
        const int warm = 550, span = 550;
        _measureWild = null;
        (double Vx, double Vz)? Hold(double sx, double sy)
        {
            _input!.CirclePad(sx, sy);
            Thread.Sleep(warm);
            var a = Position(); var t0 = Environment.TickCount64;
            Thread.Sleep(span);
            var b = Position(); var t1 = Environment.TickCount64;
            _input.CirclePad(0, 0);
            Thread.Sleep(250);
            if (a == null || b == null) return null;
            var dt = (t1 - t0) / 1000.0;
            return ((b.Value.X - a.Value.X) / dt, (b.Value.Z - a.Value.Z) / dt);
        }
        var v = new Dictionary<(double, double), (double Vx, double Vz)?>();
        foreach (var d in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
        {
            v[d] = Hold(d.Item1, d.Item2);
            // a wild Pokémon jumped out: the battle comes first, measured again afterwards
            if (ReadWild() is { } w && IsNew(w)) { _measureWild = w; return null; }
        }
        Thread.Sleep(500);
        static (double, double)? Axis((double Vx, double Vz)? plus, (double Vx, double Vz)? minus, double min)
        {
            bool okP = plus is { } p && Math.Sqrt(p.Vx * p.Vx + p.Vz * p.Vz) > min, okM = minus is { } m && Math.Sqrt(m.Vx * m.Vx + m.Vz * m.Vz) > min;
            if (okP && okM) return ((plus!.Value.Vx - minus!.Value.Vx) / 2, (plus.Value.Vz - minus.Value.Vz) / 2);
            if (okP) return (plus!.Value.Vx, plus.Value.Vz);
            if (okM) return (-minus!.Value.Vx, -minus.Value.Vz);
            return null;   // walked into something both ways
        }
        var r = Axis(v[(1.0, 0.0)], v[(-1.0, 0.0)], 20);
        var u = Axis(v[(0.0, 1.0)], v[(0.0, -1.0)], 20);
        if (r == null && u == null) { Say("Measuring the stick: the player didn't walk (a wall or an NPC all round?)."); return null; }
        var m = StickMap.FromAxes(r, u, _o.Movement?.Stick);
        if (m == null) { Say("Measuring the stick: the walks didn't make sense (sliding along a wall?)."); return null; }
        Say($"Measured the stick: right walks ({m.Rx:0},{m.Rz:0}), up walks ({m.Ux:0},{m.Uz:0}) units/s.");
        return m.Valid && m.Speed > 0.01 ? m : null;
    }

    private int _measureFails;
    private PKM? _measureWild;

    private bool _locateTried;

    /// <summary>Steering by position: a taught path, the Link, and the player found in memory (looked for once).</summary>
    private bool CanSteer
    {
        get
        {
            if (_o.Movement is not { HasPath: true } || _input?.ViaLink != true) return false;
            if (Position() != null) return true;
            if (_locateTried) return false;
            _locateTried = true;
            Say("Finding the player on the map (the character steps right and back)...");
            var found = PlayerPosition.LocateWithStick(_gdb!, Game!, _input, Say, stop: () => IsNew(ReadWild()));
            if (found == null && IsNew(ReadWild()))
            {
                // a wild Pokémon jumped out while the player was being nudged: deal with it, then look again
                _locateTried = false;
                Say("A wild Pokémon appeared while finding the player - looking again after the battle.");
                return false;
            }
            Say(found != null ? "Found the player - steering along the taught path by position."
                              : "Couldn't find the player's position in memory - replaying the taught movement instead.");
            return found != null;
        }
    }

    /// <summary>Walks the taught path by the player's real position (closed loop): steers to the next point of the path a
    /// few times a second, back onto the path when pushed off it, round walls when blocked, and back through an exit when
    /// the map changed. Checks for a wild Pokémon all the time.</summary>
    private PKM? WalkPath(CancellationToken token)
    {
        var path = _o.Movement!.Path;
        if (_stickMap == null)
        {
            // measured on the spot (what the teaching saw can be one-sided: walking one line only shows one direction),
            // then kept right while walking
            _stickMap = MeasureStick();
            if (_stickMap == null && _measureWild == null) _stickMap = MeasureStick();
            if (_measureWild is { } wild) { _stickMap = null; _measureWild = null; return wild; }
            _stickMap ??= _o.Movement.Stick;
            if (_stickMap == null)
            {
                // not for good: tried again after the next encounter (a wall or an NPC next to the player can spoil it)
                if (++_measureFails >= 5) { Warn("Couldn't work out which way the stick walks after 5 tries - replaying the movement instead."); _o.Movement.Path.Clear(); }
                else Say("Couldn't work out which way the stick walks here - replaying the movement until the next encounter, then trying again.");
                return WalkTaught(token);
            }
            _learner = new StickLearner(_stickMap);
        }
        _learner ??= new StickLearner(_stickMap);
        if (_steer == null)
        {
            // tolerances: a quarter second of walking (the slower estimate: the quick probes overshoot), and never coarse
            // next to the path itself, so a short path keeps its shape
            var speed = Math.Min(_stickMap.Speed, _o.Movement.Stick?.Speed ?? double.MaxValue);
            var unit = Math.Min(speed * 0.25, PathPoint.Length(path) / 10);
            _steer = new PathSteer(path, Math.Max(unit, 1e-3));
        }
        if (!_pathAnnounced)
        {
            _pathAnnounced = true;
            Say($"Steering along your taught path by the player's position ({_steer.Length:0} units long, there and back, keeping to the line you walked); " +
                "it steers back onto the path if anything pushes the player off it.");
        }
        var since = Environment.TickCount64;
        var warnAt = since + 5 * 60_000;
        PathPoint? prev = null;
        long prevMs = 0, lastMovedMs = Environment.TickCount64;
        PathPoint? lastSpot = null;
        bool stallChecked = false;
        (double X, double Y) held = (0, 0);
        int lost = 0;
        // (re)start from where the player stands: after a battle the "blocked" timer mustn't count the battle
        if (Position() is { } here) _steer.Start(here, Environment.TickCount64);
        try
        {
            while (!token.IsCancellationRequested)
            {
                var pk = ReadWild();
                if (IsNew(pk)) { _input!.CirclePad(0, 0); return pk; }
                var p = Position();
                if (p == null)
                {
                    _input!.CirclePad(0, 0);
                    // the remembered place stopped holding the player (the game moved it): look again, a few times
                    if (lost % 10 == 0 && lost < 40 && Look() is not { State: ScreenState.Battle or ScreenState.BattleMenu or ScreenState.Dark })
                        PlayerPosition.LocateWithStick(_gdb!, Game!, _input, Say, stop: () => IsNew(ReadWild()));
                    if (++lost > 40) { Warn("Can't read the player's position any more - replaying the movement instead."); _o.Movement.Path.Clear(); return WalkTaught(token); }
                    Thread.Sleep(150);
                    continue;
                }
                lost = 0;
                // a jump far beyond walking speed = the map changed (walked through an exit): go back the way it came
                if (prev is { } q && p.Value.DistanceTo(q) > _stickMap.Speed * 3 && _steer.DistanceFromPath(p.Value) > _steer.OffPath)
                {
                    // a battle starting moves the player too (a moment before the wild Pokémon is in memory): look first
                    _input!.CirclePad(0, 0);
                    for (int w = 0; w < 10; w++)
                    {
                        Thread.Sleep(200);
                        if (ReadWild() is { } bw && IsNew(bw)) return bw;
                    }
                    var seen = Look()?.State;
                    if (seen is ScreenState.Battle or ScreenState.BattleMenu) { prev = null; continue; }
                    if (seen is ScreenState.Dark) { Thread.Sleep(1500); continue; }   // a fade: check the jump again after it
                    if (Position() is { } again && _steer.DistanceFromPath(again) <= _steer.OffPath) { prev = again; continue; }
                    Warn("The player left the taught area (the map changed) - walking back through the exit.");
                    if (Look() is { State: ScreenState.Map }) _input!.Press(N3DSButton.B, 100, 1200);
                    _input!.CirclePad(-_lastStick.X, -_lastStick.Y);
                    Thread.Sleep(1500);
                    _input.CirclePad(0, 0);
                    Thread.Sleep(2500);   // screen fade
                    prev = null; held = (0, 0);
                    if (Position() is { } r && _steer.DistanceFromPath(r) > _steer.OffPath * 4)
                        throw new InvalidOperationException("The player left the taught area and couldn't get back - stopped so it doesn't wander off. " +
                                                            "Walk the character back to the grass and start the hunt again.");
                    continue;
                }
                var nowMs = Environment.TickCount64;
                // stopped although steered: a battle starting freezes the player about a second before the wild Pokémon is
                // in memory - look for it before the steering calls it "blocked" (and skips part of the path)
                if (lastSpot is { } ls && p.Value.DistanceTo(ls) < 1)
                {
                    if (nowMs - lastMovedMs > 500 && !stallChecked)
                    {
                        stallChecked = true;
                        _input!.CirclePad(0, 0);
                        for (int w = 0; w < 8; w++)
                        {
                            Thread.Sleep(200);
                            if (ReadWild() is { } sw && IsNew(sw)) return sw;
                        }
                        // no battle: really stuck - carry on, and the steering's own "blocked" handling takes over
                        _steer.Paused(Environment.TickCount64);
                        prev = null;
                        continue;
                    }
                }
                else { lastSpot = p; lastMovedMs = nowMs; stallChecked = false; }
                // learn from the last step: the stick that was held and how the player really moved
                if (prev is { } pp && nowMs - prevMs is > 40 and < 600)
                {
                    var dt = (nowMs - prevMs) / 1000.0;
                    _learner.Add(held.X, held.Y, (p.Value.X - pp.X) / dt, (p.Value.Z - pp.Z) / dt);
                }
                prev = p; prevMs = nowMs;
                var (target, note) = _steer.Next(p.Value, nowMs);
                if (note != null) Say(note);
                if (_steer.Laps > _lapsSaid)
                {
                    _lapsSaid = _steer.Laps;
                    Say(_steer.Closed ? $"Walked your route round {_lapsSaid} time(s) - going round again."
                                      : $"Reached the {(_lapsSaid % 2 == 1 ? "end" : "start")} of your route ({_lapsSaid} pass(es)) - walking it again the other way.");
                }
                var (sx, sy) = _learner.Current.Stick(target.X - p.Value.X, target.Z - p.Value.Z);
                held = (sx, sy);
                Trace(nowMs, p.Value, target, sx, sy, note);
                _lastStick = (sx, sy);
                _input!.CirclePad(sx, sy);
                Thread.Sleep(90);
                if (Environment.TickCount64 > warnAt)
                {
                    Warn($"No wild Pokémon appeared in {(Environment.TickCount64 - since) / 60_000} minutes of walking the taught path - is it in grass / a cave?");
                    warnAt = Environment.TickCount64 + 15 * 60_000;
                }
            }
        }
        finally { try { _input!.CirclePad(0, 0); } catch { } }
        return null;
    }

    private (double X, double Y) _lastStick;
    private StreamWriter? _trace;

    private void Trace(long ms, PathPoint p, PathPoint target, double sx, double sy, string? note)
    {
        if (_o.SteerTrace == null) return;
        try
        {
            if (_trace == null)
            {
                _trace = new StreamWriter(_o.SteerTrace, false) { AutoFlush = true };
                _trace.WriteLine("ms,x,z,target_x,target_z,stick_x,stick_y,off_path,progress,right_x,right_z,up_x,up_z,note");
            }
            var m = _learner!.Current;
            _trace.WriteLine(FormattableString.Invariant(
                $"{ms},{p.X:0.0},{p.Z:0.0},{target.X:0.0},{target.Z:0.0},{sx:0.00},{sy:0.00},{_steer!.DistanceFromPath(p):0.0},{_steer.Progress:0},{m.Rx:0},{m.Rz:0},{m.Ux:0},{m.Uz:0},{note}"));
        }
        catch { _trace = null; }
    }

    /// <summary>Replays the taught movement in quarter-second pieces, checking for an encounter after each; after a battle
    /// it carries on with the piece that was interrupted, so the path doesn't drift.</summary>
    private PKM? WalkTaught(CancellationToken token)
    {
        _pieces ??= _o.Movement!.Chunks(250);
        var since = Environment.TickCount64;
        var warnAt = since + 5 * 60_000;
        while (!token.IsCancellationRequested)
        {
            if (Environment.TickCount64 > warnAt)
            {
                Warn($"No wild Pokémon appeared in {(Environment.TickCount64 - since) / 60_000} minutes of the taught movement - is the character " +
                     "where you taught it, with no menu or message open, and the 3DS awake (lid open)?");
                warnAt = Environment.TickCount64 + 15 * 60_000;
            }
            var piece = _pieces[_piece];
            _input!.Play(piece);
            var pk = ReadWild();
            if (IsNew(pk)) return pk;                        // resume this same piece after the battle
            _piece = (_piece + 1) % _pieces.Count;
            if (_piece % 8 == 0) CheckArea();
        }
        return null;
    }

    /// <summary>With 3DS Capture: closes the map / notices a screen change that wasn't a battle (the player walked out of
    /// the area through an exit), and walks back the last second of the movement.</summary>
    private void CheckArea()
    {
        var r = Look();
        if (r == null) return;
        if (r.State == ScreenState.Map) { Say("The map opened - closing it (B)."); _input!.Press(N3DSButton.B, 100, 1200); return; }
        if (r.State == ScreenState.Dark) { _darkSince = Environment.TickCount; return; }
        if (r.State == ScreenState.Overworld && _darkSince >= 0 && ReadWild() is var pk && !IsNew(pk))
        {
            _darkSince = -1;
            Warn("The screen faded without a battle - the player probably walked out of the hunting area. Walking back.");
            for (int k = 1; k <= 4 && _pieces != null; k++)
                _input!.Play(TaughtMovement.Reversed(_pieces[(_piece - k + _pieces.Count) % _pieces.Count]));
        }
    }

    // ------------------------------------------------------------------ main loop
    public void Run(CancellationToken token)
    {
        if (Game == null) Connect();
        if (_o.Mode == Hunt3DSMode.GiftSoftReset) { RunGift(token); return; }
        _lastKey = ReadWild() is { } current ? Key(current) : 0;
        var mode = _o.Mode;
        if (mode == Hunt3DSMode.Auto)
            mode = DetectMode(token);
        Say($"Mode: {(mode == Hunt3DSMode.StaticSoftReset ? "soft-reset (static encounter)" : "wild encounters")}.");
        if (mode == Hunt3DSMode.WildWalking && _o.Movement != null)
            Say(UseTaught ? $"Walking your taught movement: {_o.Movement.Describe()}."
                          : "A taught movement needs ShinyForge Link on the 3DS - walking left / right instead.");

        while (!token.IsCancellationRequested)
        {
            var pk = mode == Hunt3DSMode.StaticSoftReset ? MashUntilEncounter(token)
                   : UseTaught ? (CanSteer ? WalkPath(token) : WalkTaught(token)) : WalkUntilEncounter(token);
            if (token.IsCancellationRequested) break;
            if (pk == null)
            {
                Say("No encounter before the timeout.");
                if (mode == Hunt3DSMode.StaticSoftReset)
                {
                    if (ReadWild() is { } old && Key(old) == _lastKey) FixStuckReset(); // the old Pokémon is still there
                    SoftReset(); Thread.Sleep(_o.ResetWaitMs); continue;
                }
                break;
            }
            _stuck = 0;
            _lastKey = Key(pk);
            if (!_seen.Add(_lastKey))
                Warn($"{SpeciesName.GetSpeciesName(pk.Species, 2)} (PID {pk.PID:X8}) was already found earlier in this hunt - " +
                     "it's counted again but the timing is being varied more.");
            var stop = HandleEncounter(pk);
            if (stop)
            {
                _input!.ReleaseAll();
                Say("Stopping - the game is left in the battle for you.");
                return;
            }

            if (mode == Hunt3DSMode.StaticSoftReset)
            {
                SoftReset();
                Thread.Sleep(_o.ResetWaitMs);
            }
            else if (Games3DS.IsLegendaryOrMythical(pk))
            {
                Say($"{SpeciesName.GetSpeciesName(pk.Species, 2)} is legendary - not running. Switching to soft resets (save in front of it first!).");
                mode = Hunt3DSMode.StaticSoftReset;
                SoftReset();
                Thread.Sleep(_o.ResetWaitMs);
            }
            else
            {
                Flee(token);
            }
        }
        _input?.ReleaseAll();
    }

    private bool UseTaught => _o.Movement is { HasMovement: true } && _input?.ViaLink == true;

    /// <summary>Auto: press A a few times; if a battle starts it's a static encounter in front of the player, otherwise walk.</summary>
    private Hunt3DSMode DetectMode(CancellationToken token)
    {
        Say("Auto mode: checking whether a Pokémon is in front of you (pressing A)...");
        for (int i = 0; i < 12 && !token.IsCancellationRequested; i++)
        {
            _input!.Press(N3DSButton.A, 120, 700);
            var pk = ReadWild();
            if (IsNew(pk))
            {
                Say($"A battle started with {SpeciesName.GetSpeciesName(pk!.Species, 2)} - static encounter.");
                _lastKey = 0; // let the main loop handle this first encounter
                return Hunt3DSMode.StaticSoftReset;
            }
        }
        _input!.Press(N3DSButton.B, 100, 300);
        return Hunt3DSMode.WildWalking;
    }

    private bool HandleEncounter(PKM pk)
    {
        _count++;
        var legendary = Games3DS.IsLegendaryOrMythical(pk);
        Say($"Encounter {_count}:{Environment.NewLine}{Format(pk)}");
        AppendCsv(pk);
        var rule = pk.IsShiny ? null : _o.StopRule?.Invoke(pk);
        Encounter?.Invoke(pk, pk.IsShiny || rule != null);
        if (pk.IsShiny || rule != null)
        {
            Say(pk.IsShiny ? $"★ SHINY {SpeciesName.GetSpeciesName(pk.Species, 2)} after {_count} encounters!"
                           : $"Stopping: {SpeciesName.GetSpeciesName(pk.Species, 2)} {rule}.");
            Sounds.Play();
            return true;
        }
        _ = legendary;
        return false;
    }

    public static string LocationName(PKM pk)
    {
        try
        {
            // A wild Pokémon still in battle hasn't been "met" yet: location 0 → PKHeX returns a dash placeholder.
            if (pk.MetLocation == 0) return "not recorded (wild battle)";
            var name = GameInfo.GetLocationName(false, pk.MetLocation, pk.Format, pk.Generation, pk.Version);
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Trim('—', '-', '–').Length == 0) return $"location {pk.MetLocation}";
            return name;
        }
        catch { return $"location {pk.MetLocation}"; }
    }

    public static string Format(PKM pk)
    {
        if (pk.Format <= 2)
        {
            // Game Boy: DVs (0-15). Shiny = the Gen 2 rule, which Pokémon Bank uses for Gen 1 / Gen 2 Pokémon too.
            var dv = $"DVs Atk {pk.IV_ATK} Def {pk.IV_DEF} Spe {pk.IV_SPE} Spc {pk.IV_SPA} (HP {pk.IV_HP})";
            return $"{SpeciesName.GetSpeciesName(pk.Species, 2)}  Lv.{pk.CurrentLevel}  Shiny: {(pk.IsShiny ? "Yes" : "No")}{Environment.NewLine}" +
                   $"   {dv}" + (pk.IsShiny ? $"{Environment.NewLine}   Shiny in Pokémon Bank too (Gen 2 DV rule)." : "");
        }
        var s = pk.Clone();
        s.ResetPartyStats();
        var shiny = !pk.IsShiny ? "No" : pk.ShinyXor == 0 ? "Square" : "Star";
        return $"{SpeciesName.GetSpeciesName(pk.Species, 2)}  Lv.{pk.MetLevel}  Shiny: {shiny}  Met: {LocationName(pk)}{Environment.NewLine}" +
               $"   Nature {(Nature)pk.Nature}  Ability {GameInfo.Strings.Ability[pk.Ability]}  HP {s.Stat_HPMax} Atk {s.Stat_ATK} Def {s.Stat_DEF} SpA {s.Stat_SPA} SpD {s.Stat_SPD} Spe {s.Stat_SPE}{Environment.NewLine}" +
               $"   IVs {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}  EVs {pk.EV_HP}/{pk.EV_ATK}/{pk.EV_DEF}/{pk.EV_SPA}/{pk.EV_SPD}/{pk.EV_SPE}  PID {pk.PID:X8}";
    }

    private void AppendCsv(PKM pk)
    {
        try
        {
            var s = pk.Clone();
            s.ResetPartyStats();
            var newFile = !File.Exists(_o.LogFile);
            using var w = new StreamWriter(_o.LogFile, append: true);
            if (newFile)
                w.WriteLine("time,game,encounter,species,level,location,hp,atk,def,spa,spd,spe,iv_hp,iv_atk,iv_def,iv_spa,iv_spd,iv_spe,iv_total," +
                            "nature,ability,shiny,legendary,pid");
            w.WriteLine(string.Join(",", new object[]
            {
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Game?.Name ?? "", _count, SpeciesName.GetSpeciesName(pk.Species, 2), pk.Format <= 2 ? pk.CurrentLevel : pk.MetLevel,
                $"\"{LocationName(pk)}\"", s.Stat_HPMax, s.Stat_ATK, s.Stat_DEF, s.Stat_SPA, s.Stat_SPD, s.Stat_SPE,
                pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE, pk.IVTotal,
                // Game Boy Pokémon have no nature, ability or PID (Gen 1 / 2): the DVs go in the pid column instead
                pk.Format <= 2 ? "" : ((Nature)pk.Nature).ToString(), pk.Format <= 2 ? "" : GameInfo.Strings.Ability[pk.Ability],
                pk.IsShiny, Games3DS.IsLegendaryOrMythical(pk), pk.Format <= 2 ? $"DV{((GBPKM)pk).DV16:X4}" : pk.PID.ToString("X8"),
            }));
        }
        catch (Exception e) { Say("Couldn't write the encounter log: " + e.Message); }
    }

    public void Close()
    {
        if (_link != null) _link.ConnectionChanged -= OnLinkMessage;
        try { _input?.Dispose(); } catch { }
        try { _gdb?.Dispose(); } catch { }
        try { _trace?.Dispose(); } catch { }
    }
}

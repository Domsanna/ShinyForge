using System.Text.Json;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>One change of the player's own input, recorded on the 3DS: milliseconds since the start, the buttons held
/// (HID bits, same as <see cref="N3DSButton"/>) and the circle pad (about -156..156, 0 = centre).</summary>
public readonly record struct InputSample(int Ms, N3DSButton Buttons, short X, short Y);

/// <summary>What <see cref="ShinyForgeLink.StopRecording"/> returns.</summary>
public sealed record InputRecording(List<InputSample> Samples, int TotalMs, bool BufferFull);

/// <summary>
/// A movement the user taught by walking it on the real 3DS ("Teach movement"): the hunter replays it between encounters,
/// timed on the console, instead of guessing a walk. Only the circle pad and B (running) are kept: the D-pad, X, Y, A,
/// START and the rest would open the map or menus or talk to people mid-hunt (D-pad Down opens Ultra Sun / Ultra Moon's
/// map, and A then confirms a Fly). Idle time at the start and end is trimmed.
/// </summary>
public sealed class TaughtMovement
{
    public const double PadFull = 150;           // HID circle pad value that counts as a full tilt
    public const int ChunkMs = 1500;              // replayed in pieces this long, so encounters are checked in between
    private const N3DSButton Kept = N3DSButton.B;

    public sealed record Step(int Ms, N3DSButton Buttons, short X, short Y);

    public List<Step> Steps { get; set; } = new();
    public string GameId { get; set; } = "";
    public DateTime Taught { get; set; }
    /// <summary>Buttons the user pressed that were left out (for the message after teaching).</summary>
    public List<string> Dropped { get; set; } = new();
    /// <summary>Where the player actually walked while teaching (world X / Z, read from the game about 10 times a second).
    /// With it the hunt steers along the path by the player's real position instead of replaying the stick blindly.</summary>
    public List<PathPoint> Path { get; set; } = new();
    /// <summary>Which way the stick walked while teaching (measured from the stick and the positions), if it could be told.</summary>
    public StickMap? Stick { get; set; }

    /// <summary>Enough of the walked path to steer by.</summary>
    public bool HasPath => Path.Count >= 4 && PathPoint.Length(Path) > 1;

    public int TotalMs => Steps.Sum(s => s.Ms);

    /// <summary>Turns a recording into a movement: idle trimmed, unsafe buttons dropped, equal neighbours merged.</summary>
    public static TaughtMovement From(InputRecording rec, string gameId)
    {
        var m = new TaughtMovement { GameId = gameId, Taught = DateTime.Now };
        var dropped = new HashSet<string>();
        var samples = rec.Samples;
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            var extra = s.Buttons & ~Kept;
            foreach (N3DSButton b in Enum.GetValues<N3DSButton>())
                if (b != N3DSButton.None && extra.HasFlag(b)) dropped.Add(b.ToString());
            var end = i + 1 < samples.Count ? samples[i + 1].Ms : rec.TotalMs;
            var ms = Math.Max(0, end - s.Ms);
            if (ms == 0) continue;
            var step = new Step(ms, s.Buttons & Kept, s.X, s.Y);
            if (m.Steps.Count > 0 && m.Steps[^1] is var last && last.Buttons == step.Buttons && last.X == step.X && last.Y == step.Y)
                m.Steps[^1] = last with { Ms = last.Ms + ms };
            else m.Steps.Add(step);
        }
        // idle (no stick, no B) at the start and the end is just the user getting ready / reaching for Stop
        while (m.Steps.Count > 0 && IsIdle(m.Steps[0])) m.Steps.RemoveAt(0);
        while (m.Steps.Count > 0 && IsIdle(m.Steps[^1])) m.Steps.RemoveAt(m.Steps.Count - 1);
        m.Dropped = dropped.OrderBy(x => x).ToList();
        return m;
    }

    private static bool IsIdle(Step s) => s.X == 0 && s.Y == 0 && s.Buttons == N3DSButton.None;

    /// <summary>Adds where the player walked while teaching (positions the PC read, timed from the start of the recording)
    /// and works out from it which way the stick walks.</summary>
    public void AddTrace(InputRecording rec, IReadOnlyList<(long Ms, PathPoint P)> trace)
    {
        Path = new List<PathPoint>();
        foreach (var (_, p) in trace)
            if (Path.Count == 0 || p.DistanceTo(Path[^1]) > 0.01) Path.Add(p);
        var samples = new List<(long, double, double, PathPoint)>();
        int k = 0;
        foreach (var (ms, p) in trace)
        {
            while (k + 1 < rec.Samples.Count && rec.Samples[k + 1].Ms <= ms) k++;
            var s = rec.Samples.Count > 0 && rec.Samples[k].Ms <= ms ? rec.Samples[k] : default;
            samples.Add((ms, Math.Clamp(s.X / PadFull, -1, 1), Math.Clamp(s.Y / PadFull, -1, 1), p));
        }
        Stick = StickMap.Fit(samples);
    }

    /// <summary>Did the user actually move?</summary>
    public bool HasMovement => Steps.Any(s => s.X != 0 || s.Y != 0);

    public static byte[] StateOf(Step s) =>
        InputRedirection.StateFor(s.Buttons, Math.Clamp(s.X / PadFull, -1, 1), Math.Clamp(s.Y / PadFull, -1, 1));

    /// <summary>The movement in pieces of at most <see cref="ChunkMs"/> (long steps are split), ready for
    /// <see cref="InputRedirection.Play"/>.</summary>
    public List<List<LinkStep>> Chunks(int chunkMs = ChunkMs)
    {
        var chunks = new List<List<LinkStep>>();
        var cur = new List<LinkStep>();
        int curMs = 0;
        foreach (var s in Steps)
        {
            var left = s.Ms;
            var state = StateOf(s);
            while (left > 0)
            {
                var take = Math.Min(left, chunkMs - curMs);
                cur.Add(new LinkStep(state, take));
                curMs += take;
                left -= take;
                if (curMs >= chunkMs) { chunks.Add(cur); cur = new List<LinkStep>(); curMs = 0; }
            }
        }
        if (cur.Count > 0) chunks.Add(cur);
        return chunks;
    }

    /// <summary>The same piece played backwards with the stick the other way: walks back what it walked.</summary>
    public static List<LinkStep> Reversed(List<LinkStep> chunk)
    {
        var back = new List<LinkStep>(chunk.Count);
        for (int i = chunk.Count - 1; i >= 0; i--)
        {
            var st = chunk[i].State.ToArray();
            var pad = BitConverter.ToUInt32(st, 8);
            if (pad != 0x007FF7FF)
            {
                int x = (int)(pad & 0xFFF), y = (int)((pad >> 12) & 0xFFF);
                pad = (uint)((0x1000 - x) & 0xFFF | ((0x1000 - y) & 0xFFF) << 12);
                BitConverter.GetBytes(pad).CopyTo(st, 8);
            }
            back.Add(new LinkStep(st, chunk[i].Milliseconds));
        }
        return back;
    }

    public string Describe() =>
        $"{TotalMs / 1000.0:0.0} s of movement ({Steps.Count} steps){(HasPath ? $", a {PathPoint.Length(Path):0} unit path" : "")}, taught {Taught:yyyy-MM-dd HH:mm}" +
        (Dropped.Count > 0 ? $" - left out: {string.Join(", ", Dropped)}" : "");

    // ------------------------------------------------------------------ saved per game
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static string FileFor(string gameId) => System.IO.Path.Combine(AppPaths.DataDir, $"3ds_movement_{gameId}.json");

    public static TaughtMovement? Load(string gameId)
    {
        try
        {
            var f = FileFor(gameId);
            return File.Exists(f) ? JsonSerializer.Deserialize<TaughtMovement>(File.ReadAllText(f), Json) : null;
        }
        catch { return null; }
    }

    public void Save() => SafeFile.WriteAllText(FileFor(GameId), JsonSerializer.Serialize(this, Json));

    public static void Delete(string gameId)
    {
        try { File.Delete(FileFor(gameId)); } catch { }
    }
}

/// <summary>A point of the player's position on the map (world units, X right/left, Z forward/back on the ground).</summary>
public readonly record struct PathPoint(float X, float Z)
{
    public double DistanceTo(PathPoint o) => Math.Sqrt((X - o.X) * (X - o.X) + (Z - o.Z) * (Z - o.Z));

    public static double Length(IReadOnlyList<PathPoint> p)
    {
        double l = 0;
        for (int i = 1; i < p.Count; i++) l += p[i].DistanceTo(p[i - 1]);
        return l;
    }
}

/// <summary>
/// Steers the player along a taught path by the player's real position, tracing the line the user walked (corners and
/// all, in the same order) and then walking it back: it aims a short way ahead of where the player is along the path
/// ("pure pursuit"), so small errors are corrected continuously instead of piling up. When pushed off the path (an
/// encounter, a slope, a cutscene) it steers straight back to the nearest point; when blocked (an NPC, a wall) it steps to
/// one side, then the other, then skips ahead, and in the end turns round. The stick direction for a wanted direction on
/// the map comes from <see cref="StickMap"/>.
/// </summary>
public sealed class PathSteer
{
    private readonly List<PathPoint> _pts;     // the path, evenly resampled
    private readonly double[] _arc;            // distance along the path to each point
    private double _s;                         // where the player is along the path
    private int _dir = 1;
    private long _lastMoveMs;
    private PathPoint _stuckFrom;
    private int _stuckSkips;
    private readonly Queue<PathPoint> _side = new();   // a way round something in the way
    private long _sideUntil;
    private bool _started;

    /// <summary>How far ahead along the path the player is steered to.</summary>
    public double Lookahead { get; }
    /// <summary>Closer than this to an end of the path = reached (turn round).</summary>
    public double Reach { get; }
    /// <summary>Further than this from the path = outside the taught area: steer straight back.</summary>
    public double OffPath { get; }
    /// <summary>Not moving at least this far in <see cref="StuckMs"/> while steering = blocked.</summary>
    public double StuckDistance { get; }
    public int StuckMs { get; init; } = 900;
    /// <summary>After (re)starting - e.g. right after a battle, while the screen fades back - not moving isn't "blocked".</summary>
    public int GraceMs { get; init; } = 2000;

    public bool Correcting { get; private set; }
    public double Length => _arc.Length == 0 ? 0 : _arc[^1];
    public double Progress => Closed && Length > 0 ? ((_s % Length) + Length) % Length : _s;
    /// <summary>How many times the path was walked (each way counts for a there-and-back path).</summary>
    public int Laps { get; private set; }
    public IReadOnlyList<PathPoint> Waypoints => _pts;

    /// <param name="unit">How far the player walks in about a quarter second (sets the tolerances).</param>
    public PathSteer(IReadOnlyList<PathPoint> path, double unit)
    {
        Lookahead = unit * 0.8;
        Reach = unit * 0.5;
        OffPath = unit * 2.0;
        StuckDistance = unit * 0.3;
        // resample the path every fifth of a unit, so corners keep their shape and projection is smooth
        var step = Math.Max(unit * 0.2, 1e-3);
        _pts = new List<PathPoint>();
        for (int i = 0; i < path.Count; i++)
        {
            if (_pts.Count == 0) { _pts.Add(path[i]); continue; }
            var a = _pts[^1]; var b = path[i];
            var d = a.DistanceTo(b);
            if (d < 1e-6) continue;
            int n = (int)Math.Ceiling(d / step);
            for (int k = 1; k <= n; k++)
                _pts.Add(new PathPoint((float)(a.X + (b.X - a.X) * k / n), (float)(a.Z + (b.Z - a.Z) * k / n)));
        }
        if (_pts.Count == 0) _pts.Add(new PathPoint(0, 0));
        _arc = new double[_pts.Count];
        for (int i = 1; i < _pts.Count; i++) _arc[i] = _arc[i - 1] + _pts[i].DistanceTo(_pts[i - 1]);
        Closed = _pts.Count > 2 && _pts[0].DistanceTo(_pts[^1]) <= OffPath && _arc[^1] > OffPath * 4;
    }

    /// <summary>The path ends where it starts (a loop): walked round and round. Otherwise to the end and back again.</summary>
    public bool Closed { get; }

    private PathPoint At(double s)
    {
        s = Closed && Length > 0 ? ((s % Length) + Length) % Length : Math.Clamp(s, 0, Length);
        int i = Array.BinarySearch(_arc, s);
        if (i >= 0) return _pts[i];
        i = ~i;
        if (i <= 0) return _pts[0];
        if (i >= _pts.Count) return _pts[^1];
        var t = (s - _arc[i - 1]) / Math.Max(_arc[i] - _arc[i - 1], 1e-9);
        return new PathPoint((float)(_pts[i - 1].X + (_pts[i].X - _pts[i - 1].X) * t), (float)(_pts[i - 1].Z + (_pts[i].Z - _pts[i - 1].Z) * t));
    }

    /// <summary>The point of the path nearest <paramref name="p"/> (searched only near <paramref name="around"/> when given,
    /// so a path that crosses itself is followed in order) - distance along the path and distance from it.</summary>
    private (double S, double Off) Project(PathPoint p, double? around = null, double window = double.MaxValue)
    {
        double bestS = 0, best = double.MaxValue;
        for (int i = 0; i < _pts.Count; i++)
        {
            // along the path from the given place (round the loop either way when it's closed)
            double s = _arc[i];
            if (around is { } c)
            {
                var diff = s - c;
                if (Closed && Length > 0) { diff = ((diff % Length) + Length * 1.5) % Length - Length / 2; s = c + diff; }
                if (Math.Abs(diff) > window) continue;
            }
            var d = p.DistanceTo(_pts[i]);
            if (d < best) { best = d; bestS = s; }
        }
        return (bestS, best);
    }

    /// <summary>Nearest point of the path (index into <see cref="Waypoints"/>) and how far it is.</summary>
    public (int Index, double Distance) Nearest(PathPoint p)
    {
        int bi = 0; double bd = double.MaxValue;
        for (int k = 0; k < _pts.Count; k++) { var d = p.DistanceTo(_pts[k]); if (d < bd) { bd = d; bi = k; } }
        return (bi, bd);
    }

    public double DistanceFromPath(PathPoint p) => Nearest(p).Distance;

    /// <summary>(Re)starts from where the player stands, keeping the direction it was walking the path in.</summary>
    public void Start(PathPoint p, long nowMs)
    {
        // carry on from the same place on the path (after a battle): a path that runs over the same ground twice (out and
        // back, a figure eight) must not jump to the other pass - only when the player is really somewhere else
        var near = _started ? Project(p, _s, Lookahead * 6) : (S: 0.0, Off: double.MaxValue);
        _s = near.Off <= OffPath ? near.S : Project(p).S;
        if (!_started && _s >= Length - Reach) _dir = -1;
        _started = true;
        _stuckFrom = p; _lastMoveMs = nowMs + GraceMs; _stuckSkips = 0; _side.Clear(); Correcting = false;
    }

    /// <summary>The steering was paused (nothing pushed) until now: that time doesn't count as being blocked. What it was
    /// doing about an obstacle carries on.</summary>
    public void Paused(long nowMs) { _lastMoveMs = Math.Max(_lastMoveMs, nowMs); if (_side.Count > 0) _sideUntil = Math.Max(_sideUntil, nowMs + StuckMs * 4); }

    private double Ahead(double d) => Closed ? _s + _dir * d : Math.Clamp(_s + _dir * d, 0, Length);

    /// <summary>Where to go now (a point on the map) and a note when something happened (for the log).</summary>
    public (PathPoint Target, string? Note) Next(PathPoint p, long nowMs)
    {
        string? note = null;
        if (!_started) Start(p, nowMs);
        // blocked: hasn't moved for a while although it was steered
        if (p.DistanceTo(_stuckFrom) >= StuckDistance) { _stuckFrom = p; _lastMoveMs = Math.Max(_lastMoveMs, nowMs); if (_side.Count == 0) _stuckSkips = 0; }
        else if (nowMs - _lastMoveMs > StuckMs)
        {
            _stuckSkips++;
            _lastMoveMs = nowMs;
            _side.Clear();
            // the path's direction just past the player, and a point beside it (never further out than the taught area)
            var a0 = At(_s + _dir * Lookahead * 0.25); var a1 = At(_s + _dir * Lookahead * 1.25);
            double vx = a1.X - a0.X, vz = a1.Z - a0.Z, len = Math.Sqrt(vx * vx + vz * vz);
            if (len < 1e-6) { vx = a0.X - p.X; vz = a0.Z - p.Z; len = Math.Sqrt(vx * vx + vz * vz); }
            if (len < 1e-6) { vx = 1; vz = 0; len = 1; }
            switch (_stuckSkips)
            {
                case 1: case 2:
                {
                    var w = OffPath * (_stuckSkips == 1 ? 0.6 : -0.8);              // to the left, then to the right
                    // beside the path here, then along beside it past the obstacle, then back onto the path
                    var a2 = At(_s + _dir * Lookahead * 3);
                    _side.Enqueue(new PathPoint((float)(a0.X - vz / len * w), (float)(a0.Z + vx / len * w)));
                    _side.Enqueue(new PathPoint((float)(a2.X - vz / len * w), (float)(a2.Z + vx / len * w)));
                    _sideUntil = nowMs + StuckMs * 4;
                    _s = Ahead(Lookahead * 3);       // and carry on past it, not back into it
                    note = "Blocked - stepping round it.";
                    break;
                }
                case 3: _s = Ahead(Lookahead * 3); note = "Blocked - skipping ahead on the path."; break;
                default: _dir = -_dir; _stuckSkips = 0; note = "Blocked - turning round on the path."; break;
            }
        }
        while (_side.Count > 0)
        {
            if (nowMs >= _sideUntil) { _side.Clear(); break; }
            if (p.DistanceTo(_side.Peek()) > Reach) return (_side.Peek(), note);
            _side.Dequeue();
        }
        // where the player is along the path (looked for near the last place, so a path crossing itself is walked in order)
        var (s, off) = Project(p, _s, Lookahead * 3);
        if (off > OffPath)
        {
            // pushed off: back to the same place on the path when it's near, else to the nearest point of the path
            var near = Project(p, _s, Lookahead * 6);
            var back = near.Off <= OffPath * 4 ? near : Project(p);
            if (!Correcting) note ??= $"Off the taught path ({back.Off:0.#} units) - steering back.";
            Correcting = true;
            _s = back.S;
            return (At(back.S), note);
        }
        if (Correcting && off <= Reach) { Correcting = false; note ??= "Back on the taught path."; }
        // progress only forward (in the walking direction); at an end, walk the path back
        _s = _dir > 0 ? Math.Max(_s, s) : Math.Min(_s, s);
        if (Closed) { Laps = (int)Math.Abs(Math.Floor(_s / Math.Max(Length, 1e-9))); return (At(_s + _dir * Lookahead), note); }   // round and round
        if (_dir > 0 && _s >= Length - Reach) { _dir = -1; Laps++; }
        else if (_dir < 0 && _s <= Reach) { _dir = 1; Laps++; }
        return (At(_s + _dir * Lookahead), note);
    }
}

/// <summary>Which way the player walks for a tilt of the circle pad (the camera decides it): measured by tilting right
/// and up for a moment and watching the position. Stick() turns a wanted direction on the map into a full tilt.</summary>
public sealed class StickMap
{
    // world movement for a full tilt right (R) and up (U), per second
    public double Rx { get; }
    public double Rz { get; }
    public double Ux { get; }
    public double Uz { get; }

    public StickMap(double rx, double rz, double ux, double uz) { Rx = rx; Rz = rz; Ux = ux; Uz = uz; }

    /// <summary>Usable: the two directions aren't (nearly) the same line.</summary>
    public bool Valid => Math.Abs(Rx * Uz - Rz * Ux) > 1e-6 * Math.Max(1, (Rx * Rx + Rz * Rz + Ux * Ux + Uz * Uz));

    /// <summary>Walking speed (world units per second, full tilt).</summary>
    public double Speed => (Math.Sqrt(Rx * Rx + Rz * Rz) + Math.Sqrt(Ux * Ux + Uz * Uz)) / 2;

    /// <summary>Stick x / y (-1..1, full tilt) that walks towards (dx, dz) on the map.</summary>
    public (double X, double Y) Stick(double dx, double dz)
    {
        var det = Rx * Uz - Rz * Ux;
        if (Math.Abs(det) < 1e-9) return (0, 0);
        // solve sx * R + sy * U = d
        var sx = (dx * Uz - dz * Ux) / det;
        var sy = (Rx * dz - Rz * dx) / det;
        var m = Math.Max(Math.Abs(sx), Math.Abs(sy));
        return m < 1e-9 ? (0, 0) : (sx / m, sy / m);
    }

    /// <summary>From a teaching recording: the stick samples and the positions the PC read at the same time. Least squares
    /// of the player's speed against the stick. Null if there isn't enough movement in two directions.</summary>
    public static StickMap? Fit(IReadOnlyList<(long Ms, double Sx, double Sy, PathPoint P)> s)
    {
        double a11 = 0, a12 = 0, a22 = 0, bx1 = 0, bx2 = 0, bz1 = 0, bz2 = 0; int n = 0;
        for (int i = 1; i < s.Count; i++)
        {
            var dt = (s[i].Ms - s[i - 1].Ms) / 1000.0;
            if (dt <= 0.03 || dt > 0.5) continue;
            double sx = s[i - 1].Sx, sy = s[i - 1].Sy;
            if (Math.Abs(sx) + Math.Abs(sy) < 0.3) continue;
            double vx = (s[i].P.X - s[i - 1].P.X) / dt, vz = (s[i].P.Z - s[i - 1].P.Z) / dt;
            a11 += sx * sx; a12 += sx * sy; a22 += sy * sy;
            bx1 += sx * vx; bx2 += sy * vx; bz1 += sx * vz; bz2 += sy * vz; n++;
        }
        if (n < 8) return null;
        var det = a11 * a22 - a12 * a12;
        if (Math.Abs(det) < 1e-6) return FitTurn(s);
        // one line only (the stick pointed one way): the game turns the stick by the camera at one speed, so one way is
        // enough for a turn+speed - the mirror image is Sun / Moon's (right = +x, up = -z)
        if (!WellSpread(a11 / n, a12 / n, a22 / n)) return FitTurn(s);
        var map = new StickMap((a22 * bx1 - a12 * bx2) / det, (a22 * bz1 - a12 * bz2) / det,
                               (a11 * bx2 - a12 * bx1) / det, (a11 * bz2 - a12 * bz1) / det);
        return map.Valid && map.Speed > 0.01 ? map : null;
    }

    /// <summary>A turn+speed (mirrored) map from stick samples and positions: least squares in complex numbers.</summary>
    private static StickMap? FitTurn(IReadOnlyList<(long Ms, double Sx, double Sy, PathPoint P)> s)
    {
        double wx = 0, wz = 0, ww = 0; int n = 0;
        for (int i = 1; i < s.Count; i++)
        {
            var dt = (s[i].Ms - s[i - 1].Ms) / 1000.0;
            if (dt <= 0.03 || dt > 0.5) continue;
            double sx = s[i - 1].Sx, sy = s[i - 1].Sy;
            if (Math.Abs(sx) + Math.Abs(sy) < 0.3) continue;
            double vx = (s[i].P.X - s[i - 1].P.X) / dt, vz = (s[i].P.Z - s[i - 1].P.Z) / dt;
            double ax = sx, az = -sy;
            wx += vx * ax + vz * az; wz += vz * ax - vx * az; ww += sx * sx + sy * sy; n++;
        }
        if (n < 8 || ww < 1e-9) return null;
        double cx = wx / ww, cz = wz / ww;
        var m = new StickMap(cx, cz, cz, -cx);
        return m.Speed > 0.01 ? m : null;
    }

    /// <summary>The stick samples (second moments) cover two directions: the smaller spread is at least a fifth of the
    /// larger one.</summary>
    internal static bool WellSpread(double a11, double a12, double a22)
    {
        var tr = a11 + a22; var d = Math.Sqrt(Math.Max(0, (a11 - a22) * (a11 - a22) / 4 + a12 * a12));
        double big = tr / 2 + d, small = tr / 2 - d;
        return big > 1e-9 && small / big > 0.2;
    }

    /// <summary>
    /// A map from measured walks right (<paramref name="r"/>) and up (<paramref name="u"/>), world units per second (null =
    /// that way was blocked). The camera looks down on the ground, so up and right on the stick walk at right angles on the
    /// map: when one of them was blocked, or slid along a wall (nearly the same line as the other), it's made from the
    /// other one - at a right angle, the game's way round (mirrored, like Sun / Moon's world: right = +x, up = -z), or the
    /// way <paramref name="hint"/> has it. Null when neither tells anything.
    /// </summary>
    public static StickMap? FromAxes((double X, double Z)? r, (double X, double Z)? u, StickMap? hint = null)
    {
        static double Len((double X, double Z) a) => Math.Sqrt(a.X * a.X + a.Z * a.Z);
        if (r is { } a && u is { } b)
        {
            var sin = Math.Abs(a.X * b.Z - a.Z * b.X) / (Len(a) * Len(b));
            if (sin > 0.6) return new StickMap(a.X, a.Z, b.X, b.Z);
            // nearly one line: the slower one slid along something - keep the faster
            if (Len(a) >= Len(b)) u = null; else r = null;
        }
        var mirrored = hint?.Mirrored ?? true;
        if (r is { } rr)   // up from right: turned a quarter, the game's way round
        {
            var (ux, uz) = mirrored ? (rr.Z, -rr.X) : (-rr.Z, rr.X);
            return new StickMap(rr.X, rr.Z, ux, uz);
        }
        if (u is { } uu)   // right from up
        {
            var (rx, rz) = mirrored ? (-uu.Z, uu.X) : (uu.Z, -uu.X);
            return new StickMap(rx, rz, uu.X, uu.Z);
        }
        return null;
    }

    /// <summary>The map is a mirror image (right-handed vs left-handed axes) - fixed by the game, not by the camera.</summary>
    public bool Mirrored => Rx * Uz - Rz * Ux < 0;
}

/// <summary>
/// Keeps the stick direction right while the hunter walks: every step compares the stick it pushed with how the player
/// actually moved. The game turns the stick by the camera and walks at one speed, so the map is a turn and a speed (and a
/// mirror image, which never changes): only those two numbers are learned - one walk in any direction tells them, and a
/// step that slid along a wall can't twist the map. Older steps count less and less; the start map keeps counting a little.
/// Steps far from what's expected (blocked, sliding, turning on the spot, a cutscene) are left out.
/// </summary>
public sealed class StickLearner
{
    private readonly bool _mirrored;
    private readonly double _forget;
    private const double PriorWeight = 1.5;
    private readonly double _c0x, _c0z;   // the start map as a turn+speed: right on the stick walks (c0x, c0z)
    private double _wx, _wz, _ww;         // weighted sums of v * s' and |s|^2 (s' = s, or mirrored s)
    public int Samples { get; private set; }
    public int Rejected { get; private set; }
    public StickMap Current { get; private set; }

    public StickLearner(StickMap start, double forget = 0.94)
    {
        _mirrored = start.Mirrored;
        _forget = forget;
        // the nearest turn+speed to the start map: right as measured, and up turned back a quarter
        var (ux, uz) = _mirrored ? (-start.Uz, start.Ux) : (start.Uz, -start.Ux);
        _c0x = (start.Rx + ux) / 2; _c0z = (start.Rz + uz) / 2;
        Current = Make(_c0x, _c0z);
    }

    private StickMap Make(double cx, double cz) =>
        _mirrored ? new StickMap(cx, cz, cz, -cx) : new StickMap(cx, cz, -cz, cx);

    /// <summary>One step: the stick (sx, sy) that was held and the player's speed (world units per second) meanwhile.</summary>
    public void Add(double sx, double sy, double vx, double vz)
    {
        var mag = Math.Sqrt(sx * sx + sy * sy);
        if (mag < 0.3) return;
        // what the current map expects for this stick
        var px = sx * Current.Rx + sy * Current.Ux; var pz = sx * Current.Rz + sy * Current.Uz;
        double pl = Math.Sqrt(px * px + pz * pz), vl = Math.Sqrt(vx * vx + vz * vz);
        if (pl < 1e-9) return;
        var cos = (px * vx + pz * vz) / (pl * Math.Max(vl, 1e-9));
        // free walking is full speed whatever the direction (a turned camera only turns it); sliding along a wall is slower
        // (only the part of the push along the wall), turning on the spot slower still
        if (vl < pl * 0.75 || vl > pl * 1.5 || cos < 0) { Rejected++; return; }
        // v = c * s' in complex numbers (s' = sx - i sy when mirrored): c = sum(v * conj(s')) / sum(|s|^2)
        double ax = sx, az = _mirrored ? -sy : sy;            // s'
        double nx = vx * ax + vz * az, nz = vz * ax - vx * az; // v * conj(s')
        _wx = _wx * _forget + nx; _wz = _wz * _forget + nz; _ww = _ww * _forget + mag * mag;
        Samples++;
        var w = _ww + PriorWeight;
        Current = Make((_wx + PriorWeight * _c0x) / w, (_wz + PriorWeight * _c0z) / w);
    }
}

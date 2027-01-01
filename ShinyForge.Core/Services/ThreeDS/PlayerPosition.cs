namespace ShinyForge.Services.ThreeDS;

/// <summary>
/// Where the player stands on the map, read from the game's memory (world X / Z). Sun / Moon / Ultra Sun / Ultra Moon keep
/// every character on the map as a transform - position x, y, z, then the scale 1, 1, 1, then the facing - and the player's
/// isn't at a fixed address (measured on a real 3DS: Ultra Moon had it at 0x33F82254 for a whole session, while other copies
/// of it came and went). So it's found by looking: the transforms in the game's heap are listed, the stick is tilted for a
/// moment, and the one that walked with it is the player. The address is remembered and checked on every read.
/// </summary>
public static class PlayerPosition
{
    /// <summary>Where it was found before (tried first).</summary>
    private static readonly Dictionary<string, uint> Known = new() { ["3ds_umoon"] = 0x33F82254, ["3ds_usun"] = 0x33F82254 };
    /// <summary>Where the game keeps its characters (searched in this order; the first window is where it was seen).</summary>
    private static readonly (uint Start, uint End)[] Windows = { (0x33E00000, 0x34184000), (0x33000000, 0x33E00000), (0x30000000, 0x33000000) };

    private static readonly object Gate = new();
    private static readonly Dictionary<string, uint> Found = new();

    /// <summary>The address in use for the game (null until found).</summary>
    public static uint? AddressFor(Game3DS game) { lock (Gate) return Found.TryGetValue(game.ShinyForgeId, out var a) ? a : null; }

    /// <summary>A read of memory the game doesn't have (as opposed to a lost connection).</summary>
    public static bool Unmapped(Exception e) => e is LinkException || e.InnerException is LinkException;

    public static void Forget(Game3DS game) { lock (Gate) Found.Remove(game.ShinyForgeId); }

    /// <summary>The player's position, or null when it isn't found (yet) or the remembered place no longer holds a
    /// transform.</summary>
    public static PathPoint? Read(I3DSMemory mem, Game3DS game)
    {
        if (game.Gen != 7 || game.Gb != null) return null;
        var a = AddressFor(game);
        if (a == null) return null;
        byte[] d;
        try { d = mem.Read(a.Value, 24); }
        catch (Exception e) when (Unmapped(e)) { Forget(game); return null; }
        if (Parse(d, 0) is { } p) return p;
        Forget(game);
        return null;
    }

    /// <summary>A transform at <paramref name="o"/>: plausible x / y / z then a scale of exactly 1, 1, 1.</summary>
    internal static PathPoint? Parse(byte[] d, int o)
    {
        if (o + 24 > d.Length) return null;
        if (BitConverter.ToSingle(d, o + 12) != 1f || BitConverter.ToSingle(d, o + 16) != 1f || BitConverter.ToSingle(d, o + 20) != 1f) return null;
        float x = BitConverter.ToSingle(d, o), y = BitConverter.ToSingle(d, o + 4), z = BitConverter.ToSingle(d, o + 8);
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return null;
        if (Math.Abs(x) > 1e6 || Math.Abs(z) > 1e6 || Math.Abs(y) > 1e6) return null;
        if (Math.Abs(x) < 1 && Math.Abs(z) < 1) return null;   // identity / unused transforms
        return new PathPoint(x, z);
    }

    /// <summary>Finds the player: lists the transforms (remembered place first, then the heap windows), tilts the stick with
    /// <paramref name="nudges"/> (+1 = out, -1 = back the same way) and keeps the transform that moved out and back with it.
    /// <paramref name="say"/> gets progress for the log.</summary>
    public static PathPoint? Locate(I3DSMemory mem, Game3DS game, IReadOnlyList<Action<int>> nudges, Action<string>? say = null, bool search = false,
                                    Func<bool>? stop = null)
    {
        if (game.Gen != 7 || game.Gb != null) return null;
        // stop (a wild Pokémon jumped out on a nudge) is checked after every nudge: the player can't move in a battle
        nudges = nudges.Select(n => (Action<int>)(dir => { if (stop?.Invoke() == true) throw new OperationCanceledException(); n(dir); })).ToList();
        try { return LocateCore(mem, game, nudges, say, search); }
        catch (OperationCanceledException) { return null; }
    }

    private static PathPoint? LocateCore(I3DSMemory mem, Game3DS game, IReadOnlyList<Action<int>> nudges, Action<string>? say, bool search)
    {
        var tried = new List<uint>();
        if (search) goto Scan;
        if (AddressFor(game) is { } last) tried.Add(last);
        if (Known.TryGetValue(game.ShinyForgeId, out var hint) && !tried.Contains(hint)) tried.Add(hint);
        foreach (var nudge in nudges)
            if (Try(mem, tried, nudge) is { } h) return Remember(game, h, mem);
        Scan:
        foreach (var (start, end) in Windows)
        {
            say?.Invoke($"Looking for the player in the 3DS memory ({start:X8}-{end:X8}, this can take a minute)...");
            var list = Transforms(mem, start, end);
            if (list.Count == 0) continue;
            foreach (var nudge in nudges)
                if (Try(mem, list, nudge) is { } a) return Remember(game, a, mem);
        }
        return null;
    }

    /// <summary><see cref="Locate"/> with the circle pad: a short step right and back, and if that finds nothing (a wall
    /// on that side), up and back.</summary>
    public static PathPoint? LocateWithStick(I3DSMemory mem, Game3DS game, InputRedirection input, Action<string>? say = null, bool search = false,
                                             Func<bool>? stop = null)
    {
        var nudges = new[] { (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0), (0.0, -1.0) }
            .Select(d => (Action<int>)(dir =>
            {
                input.CirclePad(d.Item1 * dir, d.Item2 * dir);
                Thread.Sleep(dir > 0 ? 300 : 420);   // the way back starts with turning on the spot
                input.CirclePad(0, 0);
                Thread.Sleep(1300);                  // a short tap walks on for up to ~0.9 s: wait until the player stands
            })).ToList();
        return Locate(mem, game, nudges, say, search, stop);
    }

    private static PathPoint? Remember(Game3DS game, uint a, I3DSMemory mem)
    {
        lock (Gate) Found[game.ShinyForgeId] = a;
        return Parse(mem.Read(a, 24), 0);
    }

    /// <summary>Every transform in [start, end) (read in 64 KB blocks; unreadable blocks are skipped).</summary>
    internal static List<uint> Transforms(I3DSMemory mem, uint start, uint end)
    {
        var list = new List<uint>();
        const int block = 0x10000;
        for (uint a = start; a < end; a += block)
        {
            byte[] d;
            try { d = mem.Read(a, (int)Math.Min(block + 20, end - a)); }
            catch (Exception e) when (Unmapped(e)) { continue; }
            for (int o = 0; o + 24 <= d.Length && o < block; o += 4)
                if (Parse(d, o) != null) list.Add(a + (uint)o);
        }
        return list;
    }

    /// <summary>Reads every candidate while nobody touches the stick, then nudges out and back. The player is the one that
    /// kept still on its own, moved with the nudge, and moved the other way on the way back. (On the real game the walk back
    /// is shorter - the character turns on the spot first - and NPCs wander by themselves, so "came back to the same
    /// place" isn't asked; "kept still while untouched" is what tells them apart.)</summary>
    private static uint? Try(I3DSMemory mem, List<uint> cands, Action<int> nudge)
    {
        var rest = ReadAll(mem, cands);
        if (rest.Count == 0) return null;
        Thread.Sleep(600);
        var before = ReadAll(mem, cands);
        nudge(1);
        var mid = ReadAll(mem, cands);
        nudge(-1);
        var after = ReadAll(mem, cands);
        Thread.Sleep(600);
        var still = ReadAll(mem, cands);
        uint? best = null; double bestOut = 0;
        foreach (var (a, p0) in before)
        {
            if (!rest.TryGetValue(a, out var r) || !mid.TryGetValue(a, out var p1) || !after.TryGetValue(a, out var p2) ||
                !still.TryGetValue(a, out var p3)) continue;
            var outD = p0.DistanceTo(p1);
            if (outD < 1) continue;                                           // didn't move with the stick
            if (r.DistanceTo(p0) > outD * 0.05 || p3.DistanceTo(p2) > outD * 0.05) continue;   // moves on its own (an NPC)
            double ox = p1.X - p0.X, oz = p1.Z - p0.Z, bx = p2.X - p1.X, bz = p2.Z - p1.Z;
            var backD = Math.Sqrt(bx * bx + bz * bz);
            if (backD < outD * 0.1 || (ox * bx + oz * bz) / (outD * backD) > -0.5) continue;   // didn't walk back the other way
            if (outD > bestOut) { bestOut = outD; best = a; }
        }
        return best;
    }

    private static Dictionary<uint, PathPoint> ReadAll(I3DSMemory mem, List<uint> cands)
    {
        var r = new Dictionary<uint, PathPoint>();
        for (int i = 0; i < cands.Count;)
        {
            int j = i;
            while (j + 1 < cands.Count && cands[j + 1] - cands[i] < 0x8000) j++;
            try
            {
                var d = mem.Read(cands[i], (int)(cands[j] - cands[i] + 24));
                for (int k = i; k <= j; k++)
                    if (Parse(d, (int)(cands[k] - cands[i])) is { } p) r[cands[k]] = p;
            }
            catch (Exception e) when (Unmapped(e)) { }
            i = j + 1;
        }
        return r;
    }

    // ------------------------------------------------------------------ finding the player without touching the controls
    /// <summary>The circle pad the player is holding right now, read from the game's HID shared memory (-1..1), or null.</summary>
    public static (double X, double Y)? ReadStick(I3DSMemory mem, uint hidPage)
    {
        try
        {
            var h = mem.Read(hidPage, 0xA8);
            var idx = BitConverter.ToUInt32(h, 0x10);
            if (idx > 7) return null;
            var o = 0x28 + (int)idx * 0x10;
            double x = BitConverter.ToInt16(h, o + 12), y = BitConverter.ToInt16(h, o + 14);
            return (Math.Clamp(x / 150.0, -1, 1), Math.Clamp(y / 150.0, -1, 1));
        }
        catch (Exception e) when (Unmapped(e)) { return null; }
    }

    /// <summary>
    /// Finds the player while the user walks the character themselves - nothing is pressed for them. The transforms in the
    /// heap are read over and over together with the circle pad the user holds: the player is the one that walks while the
    /// stick is held and stands still while it's let go (characters that wander on their own are dropped). The remembered
    /// place is checked first. Returns the address and everything read of it so far (so the start of the walk isn't lost),
    /// or null when stopped first.
    /// </summary>
    public static (uint Address, List<(long Ms, PathPoint P)> Trace)? Watch(I3DSMemory mem, Game3DS game, uint hidPage, System.Diagnostics.Stopwatch clock,
                                                                         CancellationToken token, Action<string>? say = null)
    {
        if (game.Gen != 7 || game.Gb != null) return null;
        var first = new List<uint>();
        if (AddressFor(game) is { } last) first.Add(last);
        if (Known.TryGetValue(game.ShinyForgeId, out var hint) && !first.Contains(hint)) first.Add(hint);
        first = ReadAll(mem, first).Keys.ToList();   // only places that hold a transform now
        var sets = new List<Func<List<uint>>> { () => first };
        foreach (var (start, end) in Windows)
            sets.Add(() =>
            {
                say?.Invoke($"Looking for your character in the 3DS memory ({start:X8}-{end:X8}) - keep walking...");
                return Transforms(mem, start, end);
            });
        foreach (var make in sets)
        {
            if (token.IsCancellationRequested) return null;
            var cands = make();
            if (cands.Count == 0) continue;
            if (WatchSet(mem, cands, hidPage, clock, token, first) is { } found)
            {
                lock (Gate) Found[game.ShinyForgeId] = found.Address;
                return found;
            }
        }
        return null;
    }

    private sealed class Evidence { public int HeldMove, HeldStill, IdleMove, IdleStill; public List<(long, PathPoint)> Trace = new(); }

    /// <summary>Watches one set of candidates until one is clearly the player, all are ruled out, or about a minute of walking
    /// shows nothing.</summary>
    private static (uint Address, List<(long Ms, PathPoint P)> Trace)? WatchSet(I3DSMemory mem, List<uint> cands, uint hid, System.Diagnostics.Stopwatch clock,
                                                                             CancellationToken token, List<uint> preferred)
    {
        var ev = cands.ToDictionary(c => c, _ => new Evidence());
        long heldSince = -1, idleSince = clock.ElapsedMilliseconds, heldTotal = 0;
        Dictionary<uint, PathPoint>? prev = null;
        long prevMs = 0; bool prevOk = false;
        bool prevHeld = false, prevIdle = false;
        while (!token.IsCancellationRequested)
        {
            var s0 = ReadStick(mem, hid);
            var t0 = clock.ElapsedMilliseconds;
            var now = ReadAll(mem, ev.Keys.ToList());
            var s1 = ReadStick(mem, hid);
            var t1 = clock.ElapsedMilliseconds;
            bool Held((double X, double Y)? s) => s is { } v && Math.Sqrt(v.X * v.X + v.Y * v.Y) > 0.4;
            bool Idle((double X, double Y)? s) => s is { } v && Math.Abs(v.X) < 0.05 && Math.Abs(v.Y) < 0.05;
            // how long the stick has been held / let go (the character turns on the spot first, and stops a moment after)
            foreach (var (s, t) in new[] { (s0, t0), (s1, t1) })
            {
                if (Held(s)) { if (heldSince < 0) heldSince = t; idleSince = -1; }
                else if (Idle(s)) { if (idleSince < 0) idleSince = t; heldSince = -1; }
                else { heldSince = -1; idleSince = -1; }
            }
            var held = heldSince >= 0 && t1 - heldSince > 350 && Held(s0);
            var idle = idleSince >= 0 && t0 - idleSince > 500 && Idle(s0);
            foreach (var (a, p) in now) ev[a].Trace.Add(((t0 + t1) / 2, p));
            if (prev != null && prevOk)
            {
                // an interval counts when the stick was the same way at both ends of it
                if (held && prevHeld) heldTotal += t1 - prevMs;
                foreach (var (a, p) in now)
                {
                    if (!prev.TryGetValue(a, out var q)) continue;
                    var d = p.DistanceTo(q);
                    var e = ev[a];
                    if (held && prevHeld) { if (d > 2) e.HeldMove++; else e.HeldStill++; }
                    else if (idle && prevIdle) { if (d > 0.5) e.IdleMove++; else e.IdleStill++; }
                }
                // ruled out: moves by itself, or never moves although the user walks
                foreach (var a in ev.Keys.ToList())
                {
                    var e = ev[a];
                    if (e.IdleMove >= 2 || (e.HeldStill >= 6 && e.HeldMove * 3 < e.HeldStill) || !now.ContainsKey(a) && e.Trace.Count > 0 && prev.ContainsKey(a))
                        ev.Remove(a);
                }
                if (ev.Count == 0) return null;
                // the player: walked with the stick several times and never moved on its own (copies of the player's
                // transform behave the same - the remembered one, else the one seen walking most, is kept)
                var good = ev.Where(kv => kv.Value.HeldMove >= 4 && kv.Value.IdleMove == 0 && kv.Value.IdleStill >= 1).ToList();
                if (good.Count > 0)
                {
                    var best = good.OrderByDescending(kv => preferred.Contains(kv.Key)).ThenByDescending(kv => kv.Value.HeldMove).First();
                    return (best.Key, best.Value.Trace.Select(x => (x.Item1, x.Item2)).ToList());
                }
                if (heldTotal > 60_000) return null;   // a minute of walking showed nothing here
            }
            prev = now; prevMs = t1; prevOk = true; prevHeld = held; prevIdle = idle;
            Thread.Sleep(60);
        }
        return null;
    }
}

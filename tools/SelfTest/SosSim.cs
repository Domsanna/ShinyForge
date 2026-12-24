using PKHeX.Core;
using ShinyForge.Services.ThreeDS;

/// <summary>A pretend Ultra Moon SOS battle for the SOS bot: memory, touch screen and the battle's rules.</summary>
sealed class SosSim : I3DSMemory, ISosPad
{
    private readonly Dictionary<uint, byte[]> _mem = new();
    private readonly SosMap _map = SosMap.UltraSunMoon;
    private readonly SosLayout _l;
    private readonly List<(int X, int Y)> _touches = new();
    private bool _a;
    public int Active;                 // party slot in battle
    public bool CallerHarvest, CallerLeppa, CallerFainted, HelperOut, Untargeted;
    public int Chain, ShinyAt = 6, MissAt = 3;
    private bool _missed;
    /// <summary>The caller's call goes unanswered at the end of these turns.</summary>
    public Func<SosSim, bool>? NoHelp;
    /// <summary>The ability of the helper that comes at this chain number (Rattled otherwise).</summary>
    public Func<int, int>? HelperAbility;
    /// <summary>Helpers survive this move.</summary>
    public int Useless;
    public readonly List<string> Turns = new();
    public readonly PKM[] Party;
    /// <summary>The battle's Pokémon screen: the one in battle first, a switch swaps two places (position → party slot).</summary>
    private readonly int[] _order = { 0, 1, 2, 3, 4, 5 };
    public bool Imprisoned;
    /// <summary>Imprison fails to go through this many times (its PP stays), with <see cref="ShowPp"/> called first.</summary>
    public int LoseImprison;
    private byte[]? _pp;
    /// <summary>The caller's live PP by move place (null = not in memory). It uses the first one left that Imprison doesn't
    /// block each turn; with <see cref="CallerLeppa"/> a move at 0 is filled up at once.</summary>
    public int[]? CallerPp;
    public bool Struggled;
    /// <summary>The caller's berry is gone for good from this turn on.</summary>
    public int LoseLeppaAt = int.MaxValue;
    private ushort[] _callerMoves = { 33, 39, 0, 0 };
    public void ShowCallerPp(params int[] pp)
    {
        CallerPp = pp;
        if (_pp == null) _mem[0x30000000] = _pp = new byte[0x18000];
        for (int k = 0; k < 4; k++)
        {
            int e = 0x2964 + 0x330 * 6 + k * 14;
            BitConverter.GetBytes(_callerMoves[k]).CopyTo(_pp, e);
            BitConverter.GetBytes(_callerMoves[k]).CopyTo(_pp, e + 6);
            _pp[e + 2] = (byte)pp[k]; _pp[e + 3] = 40;
        }
    }
    /// <summary>Puts the battle's live PP entries of party slot <paramref name="slot"/> in memory, 10 PP each.</summary>
    public void ShowPp(int slot)
    {
        _mem[0x30000000] = _pp = new byte[0x18000];
        for (int k = 0; k < 4; k++)
        {
            int e = 0x2964 + k * 14;
            BitConverter.GetBytes(Party[slot].Moves[k]).CopyTo(_pp, e);
            BitConverter.GetBytes(Party[slot].Moves[k]).CopyTo(_pp, e + 6);
            _pp[e + 2] = _pp[e + 3] = 10;
        }
    }
    /// <summary>Starts with this party slot already in battle (switched in earlier).</summary>
    public void StartWith(int slot) { Active = slot; int p = Array.IndexOf(_order, slot); (_order[0], _order[p]) = (_order[p], _order[0]); }

    /// <summary>A chain already going (the counter as the game shows it, never above 255).</summary>
    public void StartAt(int chain) { Chain = chain; _mem[_map.Orb][1] = (byte)Math.Min(chain, 255); }

    /// <summary>A helper is out already (the one that brought the chain to where it is).</summary>
    public void HelperNow(bool shiny) { HelperOut = true; Put(_map.Foes, SosMap.HelperSlot(Chain), Make(Species.Rattata, 3, new ushort[] { 33, 39, 0, 0 }, 55, 0, shiny)); }

    public SosSim(SosLayout l, params PKM[] more)
    {
        _l = l;
        _mem[_map.Foes] = new byte[SosMap.Stride * 4];
        _mem[_map.Party] = new byte[SosMap.Stride * 6];
        _mem[_map.Orb] = new byte[] { 1, 0 };   // orb byte, then the chain byte (0x300397F8 / F9)
        Party = new PKM[]
        {
            Make(Species.Exeggutor, 100, new ushort[] { SosChain7.SkillSwap, 95, SosChain7.Bestow, 213 }, SosChain7.Harvest, SosChain7.LeppaBerry, false),
            Make(Species.Scyther, 58, new ushort[] { 404, 400, SosChain7.FalseSwipe, 403 }, 68, 0, false),
        }.Concat(more).ToArray();
        for (int i = 0; i < Party.Length; i++) Put(_map.Party, i, Party[i]);
        Put(_map.Foes, 0, Make(Species.Rattata, 2, new ushort[] { 33, 39, 0, 0 }, 82, 0, false));
    }

    /// <summary>Gives the caller these moves (the planner reads them at the start).</summary>
    public void CallerKnows(params ushort[] moves) { _callerMoves = moves.Concat(new ushort[4]).Take(4).ToArray(); PutCaller(moves); }
    private void PutCaller(ushort[] moves) => Put(_map.Foes, 0, Make(Species.Rattata, 2, moves, 82, 0, false));

    private static uint _pid = 0x12345678;
    public static PKM Make(Species s, int level, ushort[] moves, int ability, int item, bool shiny)
    {
        var pk = new PK7 { Species = (ushort)s, CurrentLevel = (byte)level, Ability = ability, HeldItem = item, TID16 = 12345, SID16 = 54321,
                           EncryptionConstant = _pid * 7, PID = _pid += 0x01010101, Nature = Nature.Adamant, Version = GameVersion.UM, Language = 2 };
        pk.SetMoves(moves);
        if (shiny) pk.SetShiny(); else if (pk.IsShiny) pk.PID ^= 0x10000000;
        pk.RefreshChecksum();
        return pk;
    }

    /// <summary>A battle as a real Sun keeps the party: next to the trainer data (trainer + 0xCC, 260 bytes a slot) and in the
    /// battle's copy it's in <paramref name="battleOrder"/> (party slots, the one in battle first); the order from the start of
    /// the battle (the real one) sits in the battle heap before the wild Pokémon (Sun: foes - 0x1748, a battle slot apart).
    /// <paramref name="inBattle"/> false: the party next to the trainer data in its real order, nothing in the heap.</summary>
    public void RealParty(ShinyForge.Services.ThreeDS.Game3DS g, int[] battleOrder, bool inBattle = true)
    {
        var near = new byte[0x2000 + 260];
        for (int i = 0; i < Party.Length; i++)
        {
            var pk = Party[inBattle ? battleOrder[i] : i];
            var b = new byte[pk.SIZE_PARTY];
            pk.WriteEncryptedDataParty(b);
            b.CopyTo(near, 0x1000 + 0xCC + i * 260);
        }
        _mem[g.TrainerTID - 0x1000] = near;
        _mem[_map.Foes - 0x2000] = new byte[0x2000];
        if (inBattle) for (int i = 0; i < Party.Length; i++) Put(_map.Foes - 0x2000, i, Party[i], 0x2000 - 0x1748);
        _mem[_map.Party] = new byte[SosMap.Stride * 6];
        for (int i = 0; i < battleOrder.Length; i++) Put(_map.Party, i, Party[battleOrder[i]]);
        for (int i = 0; i < battleOrder.Length; i++) _order[i] = battleOrder[i];
        Active = battleOrder[0];
    }

    private void Put(uint baseAddr, int slot, PKM pk, int start = 0) { var b = new byte[pk.SIZE_PARTY]; pk.WriteEncryptedDataParty(b); b.AsSpan(0, 232).CopyTo(_mem[baseAddr].AsSpan(start + slot * SosMap.Stride)); }

    // ---- I3DSMemory
    public List<GdbProcess> ListProcesses() => new() { new(56, "momiji", "56 momiji") };
    public int Pid => 56;
    public void Attach(int pid) { }
    public void Detach() { }
    public List<GdbRegion> MemoryRegions() => new();
    public void Dispose() { }
    public byte[] Read(uint address, int length)
    {
        foreach (var (start, data) in _mem)
            if (address >= start && address + length <= start + data.Length)
                return data.AsSpan((int)(address - start), length).ToArray();
        throw new InvalidOperationException($"unmapped 0x{address:X8}");
    }

    // ---- ISosPad
    public void Press(N3DSButton b) { }
    public void Touch(int x, int y) { if (x == _l.FightButton[0] && y == _l.FightButton[1]) _a = true; else _touches.Add((x, y)); }
    public void ReleaseAll() { }

    private bool At((int X, int Y) t, int[] p) => t.X == p[0] && t.Y == p[1];

    /// <summary>The screen: plays out the turn that was just chosen, then shows the command menu again.</summary>
    public Screen7.Reading Screen()
    {
        if (_a && _touches.Count > 0 || _touches.Count >= 3) Resolve();
        else if (_a || _touches.Count > 0) return new(ScreenState.Battle, false, "sim: a menu is open");
        return new(ScreenState.BattleMenu, false, "sim");
    }

    private void Resolve()
    {
        var t = _touches.ToList();
        _touches.Clear();
        if (!_a && t.Count == 3 && At(t[0], _l.PokemonButton) && At(t[2], _l.SwitchIn))
        {
            int pos = Array.FindIndex(_l.PartySlots, p => At(t[1], p));
            Active = _order[pos];
            (_order[0], _order[pos]) = (_order[pos], _order[0]);
            Imprisoned = false;   // it ends when its Pokémon leaves
            Turns.Add("switch " + Active);
        }
        else
        {
            _a = false;
            int mi = Array.FindIndex(_l.Moves, p => At(t[0], p));
            var move = Party[Active].Moves[mi];
            if (move == SosMoves.Imprison)
            {
                if (LoseImprison > 0) { LoseImprison--; Turns.Add("Imprison lost"); goto turnEnd; }
                if (_pp != null) _pp[0x2964 + mi * 14 + 2]--;
                // no target to pick: it works on every foe
                Imprisoned = true;
                Turns.Add(t.Count == 1 ? "Imprison" : "Imprison→?");
                goto turnEnd;
            }
            bool callerLeft = _l.CallerSide == "Left";
            string target = t.Count < 2 ? "none" : At(t[1], _l.FoeLeft) ? (callerLeft ? "caller" : "helper") : At(t[1], _l.FoeRight) ? (callerLeft ? "helper" : "caller") : "?";
            if (HelperOut && target == "none") Untargeted = true;
            if (target == "none") target = HelperOut ? "?" : "caller";
            if (target == "helper" && !HelperOut) target = "caller";   // one wild Pokémon: the game asks nothing, the move goes at it
            Turns.Add($"{GameInfo.Strings.Move[move]}→{target}");
            if (target == "caller")
            {
                if (move == SosChain7.SkillSwap) CallerHarvest = true;
                else if (move == SosChain7.Bestow) CallerLeppa = true;
                else if (move != SosChain7.FalseSwipe) CallerFainted = true;
            }
            if (SosMoves.HitsBothFoes(move) || SosMoves.FaintsUser(move)) CallerFainted = true;
            else if (target == "helper" && HelperOut && move != SosChain7.FalseSwipe)
            {
                if (move == Useless) { }
                else if (Chain == MissAt && !_missed) _missed = true;   // missed once: the helper stays
                else HelperOut = false;
            }
        }
        turnEnd:
        if (Turns.Count >= LoseLeppaAt) CallerLeppa = false;
        if (CallerPp != null && !CallerFainted)
        {
            int k = Enumerable.Range(0, 4).FirstOrDefault(i => CallerPp[i] > 0 && !(Imprisoned && Party[Active].Moves.Contains(_callerMoves[i])), -1);
            if (k < 0) { Struggled = CallerFainted = true; }
            else CallerPp[k]--;
            // like the game: a held Leppa Berry fills a move at 0, also one that was empty before the berry came (one a turn)
            if (CallerLeppa && !Struggled && Array.FindIndex(CallerPp, x => x == 0) is >= 0 and var dry) CallerPp[dry] = 10;
            ShowCallerPp(CallerPp);
        }
        if (!HelperOut && !CallerFainted && NoHelp?.Invoke(this) != true)
        {
            Chain++;
            _mem[_map.Orb][1] = (byte)Math.Min(Chain, 255);   // the game's counter stops at 255
            Put(_map.Foes, SosMap.HelperSlot(Chain), Make(Species.Rattata, 3, new ushort[] { 33, 39, 0, 0 }, HelperAbility?.Invoke(Chain) ?? 55, 0, Chain == ShinyAt));
            HelperOut = true;
        }
    }
}

/// <summary>Memory holding only a battle's move entries, somewhere after 0x30000000.</summary>
sealed class SosPpMem : I3DSMemory
{
    private readonly byte[] _heap = new byte[0x10000];
    public SosPpMem(byte[] entries) => entries.CopyTo(_heap, 0x2964);
    public int Pid => 1;
    public List<GdbProcess> ListProcesses() => new();
    public void Attach(int pid) { }
    public void Detach() { }
    public List<GdbRegion> MemoryRegions() => new();
    public void Dispose() { }
    public byte[] Read(uint address, int length)
    {
        var r = new byte[length];
        long off = address - 0x30000000L;
        for (int i = 0; i < length; i++) if (off + i >= 0 && off + i < _heap.Length) r[i] = _heap[off + i];
        return r;
    }
}

/// <summary>A pretend ShinyForge Link on 127.0.0.1 that can be switched off and on (the 3DS dropping off Wi-Fi).</summary>
sealed class FakeLinkServer : IDisposable
{
    const uint Magic = 0x314C4653;
    private System.Net.Sockets.TcpListener? _l;
    private readonly List<System.Net.Sockets.TcpClient> _clients = new();
    public int Accepted;

    public void Up()
    {
        _l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, ShinyForgeLink.Port);
        _l.Server.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.ReuseAddress, true);
        _l.Start();
        var l = _l;
        _ = Task.Run(() =>
        {
            while (true)
            {
                System.Net.Sockets.TcpClient c;
                try { c = l.AcceptTcpClient(); } catch { return; }
                lock (_clients) _clients.Add(c);
                Interlocked.Increment(ref Accepted);
                _ = Task.Run(() => Serve(c));
            }
        });
    }

    public void Down()
    {
        try { _l?.Stop(); } catch { }
        lock (_clients) { foreach (var c in _clients) try { c.Close(); } catch { } _clients.Clear(); }
    }

    private static void Serve(System.Net.Sockets.TcpClient client)
    {
        try
        {
            var s = client.GetStream();
            byte[] ReadN(int n) { var b = new byte[n]; int got = 0; while (got < n) { var k = s.Read(b, got, n - got); if (k <= 0) throw new IOException("gone"); got += k; } return b; }
            while (true)
            {
                var h = ReadN(16);
                if (BitConverter.ToUInt32(h, 0) != Magic) return;
                var cmd = BitConverter.ToUInt16(h, 4); var seq = BitConverter.ToUInt32(h, 8);
                var p = ReadN(BitConverter.ToInt32(h, 12));
                var o = new List<byte>();
                const ulong um = 0x00040000001B5100;
                switch (cmd)
                {
                    case 0x01: case 0x05:
                        o.AddRange(BitConverter.GetBytes(4u)); o.AddRange(BitConverter.GetBytes(0x0D030200u)); o.AddRange(BitConverter.GetBytes(0x02340000u));
                        o.AddRange(new byte[] { 1, 1, 90, 0 }); o.AddRange(BitConverter.GetBytes(um)); o.AddRange(BitConverter.GetBytes(0x2Bu));
                        o.AddRange(new byte[] { 3, 0, 0, 0 }); o.AddRange(BitConverter.GetBytes(0ul));
                        break;
                    case 0x10:
                        o.AddRange(BitConverter.GetBytes(1u)); o.AddRange(BitConverter.GetBytes(0x2Bu));
                        o.AddRange(System.Text.Encoding.ASCII.GetBytes("momiji\0\0")); o.AddRange(BitConverter.GetBytes(um));
                        break;
                    case 0x11: o.AddRange(new byte[BitConverter.ToInt32(p, 8)]); break;
                }
                var r = new List<byte>();
                r.AddRange(BitConverter.GetBytes(Magic)); r.AddRange(BitConverter.GetBytes(cmd)); r.AddRange(new byte[2]);
                r.AddRange(BitConverter.GetBytes(seq)); r.AddRange(BitConverter.GetBytes(0)); r.AddRange(BitConverter.GetBytes(o.Count)); r.AddRange(o);
                s.Write(r.ToArray());
            }
        }
        catch { }
    }

    public void Dispose() => Down();
}

/// <summary>Memory with one readable area (zeros) and blocks put in it - for finding the Bag.</summary>
sealed class BagMem : I3DSMemory
{
    private readonly uint _start;
    private readonly byte[] _data;
    public BagMem(uint start, int length) { _start = start; _data = new byte[length]; }
    public void Put(uint at, byte[] block) => block.CopyTo(_data, at - _start);
    public int Pid => 56;
    public List<GdbProcess> ListProcesses() => new();
    public void Attach(int pid) { }
    public void Detach() { }
    public List<GdbRegion> MemoryRegions() => new();
    public void Dispose() { }
    public byte[] Read(uint address, int length)
    {
        if (address < _start || address + length > _start + _data.Length) throw new InvalidOperationException($"unmapped 0x{address:X8}");
        return _data.AsSpan((int)(address - _start), length).ToArray();
    }
}

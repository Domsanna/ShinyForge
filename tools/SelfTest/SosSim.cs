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
    public readonly List<string> Turns = new();
    public readonly PKM[] Party;

    /// <summary>A chain already going (the counter as the game shows it, never above 255).</summary>
    public void StartAt(int chain) { Chain = chain; _mem[_map.Orb][1] = (byte)Math.Min(chain, 255); }

    public SosSim(SosLayout l)
    {
        _l = l;
        _mem[_map.Foes] = new byte[SosMap.Stride * 4];
        _mem[_map.Party] = new byte[SosMap.Stride * 6];
        _mem[_map.Orb] = new byte[] { 1, 0 };   // orb byte, then the chain byte (0x300397F8 / F9)
        Party = new PKM[]
        {
            Make(Species.Exeggutor, 100, new ushort[] { SosChain7.SkillSwap, 95, SosChain7.Bestow, 213 }, SosChain7.Harvest, SosChain7.LeppaBerry, false),
            Make(Species.Scyther, 58, new ushort[] { 404, 400, SosChain7.FalseSwipe, 403 }, 68, 0, false),
        };
        for (int i = 0; i < Party.Length; i++) Put(_map.Party, i, Party[i]);
        Put(_map.Foes, 0, Make(Species.Rattata, 2, new ushort[] { 33, 39, 0, 0 }, 82, 0, false));
    }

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

    private void Put(uint baseAddr, int slot, PKM pk) { var b = new byte[pk.SIZE_PARTY]; pk.WriteEncryptedDataParty(b); b.AsSpan(0, 232).CopyTo(_mem[baseAddr].AsSpan(slot * SosMap.Stride)); }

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
            Active = Array.FindIndex(_l.PartySlots, p => At(t[1], p));
            Turns.Add("switch " + Active);
        }
        else
        {
            _a = false;
            int mi = Array.FindIndex(_l.Moves, p => At(t[0], p));
            var move = Party[Active].Moves[mi];
            bool callerLeft = _l.CallerSide == "Left";
            string target = t.Count < 2 ? "none" : At(t[1], _l.FoeLeft) ? (callerLeft ? "caller" : "helper") : At(t[1], _l.FoeRight) ? (callerLeft ? "helper" : "caller") : "?";
            if (HelperOut && target == "none") Untargeted = true;
            if (target == "none") target = HelperOut ? "?" : "caller";
            Turns.Add($"{GameInfo.Strings.Move[move]}→{target}");
            if (target == "caller")
            {
                if (move == SosChain7.SkillSwap) CallerHarvest = true;
                else if (move == SosChain7.Bestow) CallerLeppa = true;
                else if (move != SosChain7.FalseSwipe) CallerFainted = true;
            }
            else if (target == "helper" && HelperOut && move != SosChain7.FalseSwipe)
            {
                if (Chain == MissAt && !_missed) _missed = true;   // missed once: the helper stays
                else HelperOut = false;
            }
        }
        if (!HelperOut && !CallerFainted)
        {
            Chain++;
            _mem[_map.Orb][1] = (byte)Math.Min(Chain, 255);   // the game's counter stops at 255
            Put(_map.Foes, SosMap.HelperSlot(Chain), Make(Species.Rattata, 3, new ushort[] { 33, 39, 0, 0 }, 55, 0, Chain == ShinyAt));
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

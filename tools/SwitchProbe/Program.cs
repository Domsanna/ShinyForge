// SwitchProbe - finds and checks the memory offsets ShinyForge reads on a Switch game, through sys-botbase, using ShinyForge's
// own connection code (WiFi or USB, sys-botbase 2.x or sys-botbase-cpp 3.x).
//
//   SwitchProbe info                                   game, version, sys-botbase, main / heap start
//   SwitchProbe walk  <chain>                          follows a pointer chain hop by hop (never hangs on a broken one)
//   SwitchProbe dump  <chain> [count] [stride]         decodes the Pokémon at the end of a chain (an array: count x stride)
//   SwitchProbe scan  <from> <to> [--species N] [--ec HEX] [--wild] [--out FILE]   every Pokémon in an absolute range
//   SwitchProbe find  [--species N] [--ec HEX] [--wild] [--depth 6] [--nodes 300000] [--roots FROM-TO] [--out FILE]
//                                                      pointer search: every path from the main module to a matching Pokémon,
//                                                      encrypted (as stored) or decrypted (as some battle code keeps them)
//   SwitchProbe refs  <from> <to> --targets A,B,.. [--back 0x2000] [--out FILE]
//                                                      reverse search: every 8-byte value in the range (and in the main module's
//                                                      data, reported as main+X = a chain start) that points at a target or up
//                                                      to --back bytes before it - run it again on the results to climb a level
//   SwitchProbe ptrdump <from> <to> | <A-B,C-D,..> [--out pointers.bin]   snapshot of every pointer in the ranges and in the
//                                                      main module's data (unused 2 MB blocks are skipped)
//   SwitchProbe ptrpath --map pointers.bin --targets A,B [--back 0x800] [--depth 6] [--max 300] [--out FILE]
//                       [--map2 other.bin --targets2 C,D]   keep only chains that ALSO reach C/D in a second snapshot
//                       [--slot 0x1000]     ...or do so with ONE step moved by up to that much (an array/list slot)
//                                                      OFFLINE, seconds: every chain from the main module to a target (the classic
//                                                      pointer scan) - check the results live with "dump"
//   SwitchProbe value <from> <to> --u32 A,B [--context 0x40]   every place a 4-byte value is stored (plain PID / EC ...),
//                                                      with the bytes around it
//   SwitchProbe watch <chain> [count] [stride] [--every S]   dump again every S seconds, printing only changes
//   SwitchProbe awake [--every S]                      taps B every S seconds (default 240) so the Switch never sleeps
//   SwitchProbe tap <button> [times] [--wait ms]       presses a button (A, B, X, Y, L, R, ZL, ZR, PLUS, MINUS, DUP, DDOWN, ...)
//   SwitchProbe stick <LEFT|RIGHT> <x> <y> <ms>        holds a stick (-32767..32767) for ms, then centres it
//   SwitchProbe check <file>                           walks every chain in the file (one per line, as ptrpath prints them)
//                                                      and prints the Pokémon each one reaches now
//   SwitchProbe frame [file.jpg]                       one frame from the capture card
//
// A chain is "0x4734DE8,0x1B0,0x160,0x0": the first value is an offset in the main module, every one but the last is followed.
// Options: --ip, --port (default: ShinyForge's settings). --size 0x158 overrides the Pokémon size.
//
// What it knows about sys-botbase-cpp 3.33 (all learned the hard way on a real Switch):
//  * ONE client at a time - others get RST. Close ShinyForge's encounter viewer first; reconnects are retried.
//  * pointerAll never answers when a chain hits a null pointer -> chains are walked with single reads here.
//  * big or many reads (a 10 MB sweep) jam it until the Switch restarts -> reads are <= 0x4000, multi-reads 10 x 0x500.
//  * unmapped reads answer zeros.
// Long commands tap B every 3 minutes so the Switch doesn't auto-sleep while they run (B never confirms anything).
using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;

var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
var pos = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    if (args[i].StartsWith("--"))
    {
        var k = args[i][2..];
        opts[k] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "1";
    }
    else pos.Add(args[i]);
}
if (pos.Count == 0)
{
    Console.WriteLine("SwitchProbe <command>   (the full list with explanations is at the top of tools/SwitchProbe/Program.cs)\n" +
                      "  info | walk | dump | watch | scan | value | find | refs | ptrdump | ptrpath | check | tap | stick | awake | frame\n" +
                      "  options: --ip --port --size");
    return 1;
}

var cmd = pos[0].ToLowerInvariant();
if (cmd == "frame")
{
    var jpg = CaptureCard.GrabSwitch1();
    if (jpg == null) { Console.Error.WriteLine("No capture card picture."); return 2; }
    var file = pos.Count > 1 ? pos[1] : "frame.jpg";
    File.WriteAllBytes(file, jpg);
    Console.WriteLine(Path.GetFullPath(file));
    return 0;
}

if (cmd == "ptrpath")
{
    PointerMap.Paths(opts);
    return 0;
}

var st = AppSettings.Current;
var ip = opts.GetValueOrDefault("ip", st.SwitchIP);
var port = opts.TryGetValue("port", out var ps) ? int.Parse(ps) : st.SwitchPort;
// "awake" and the long commands press B, so they take the virtual controller; the rest only read
var presses = cmd is "value" or "tap" or "stick" or "awake" or "find" or "watch" or "scan" or "refs" or "ptrdump";
using var probe = new Probe(ip, port, presses);

try
{
    switch (cmd)
    {
        case "info": probe.Info(); break;
        case "walk": probe.Walk(Probe.Chain(pos[1]), print: true); break;
        case "dump": probe.Dump(Probe.Chain(pos[1]), pos.Count > 2 ? Probe.Num(pos[2]) : 1, pos.Count > 3 ? Probe.Num(pos[3]) : 0x150, opts); break;
        case "scan": probe.Scan(Probe.UNum(pos[1]), Probe.UNum(pos[2]), opts); break;
        case "find": probe.Find(opts); break;
        case "tap": for (int n = pos.Count > 2 ? Probe.Num(pos[2]) : 1; n > 0; n--) probe.Tap(pos[1].ToUpperInvariant(), opts.TryGetValue("wait", out var tw) ? int.Parse(tw) : 600); break;
        case "stick": probe.Stick(pos[1], int.Parse(pos[2]), int.Parse(pos[3]), Probe.Num(pos[4])); break;
        case "check": probe.Check(pos[1], opts); break;
        case "ptrdump": probe.PtrDump(pos.Count > 2 ? pos[1] + "-" + pos[2] : pos[1], opts.GetValueOrDefault("out", "pointers.bin")); break;
        case "value": probe.Value(Probe.UNum(pos[1]), Probe.UNum(pos[2]), opts); break;
        case "refs": probe.Refs(Probe.UNum(pos[1]), Probe.UNum(pos[2]), opts); break;
        case "watch": probe.Watch(Probe.Chain(pos[1]), pos.Count > 2 ? Probe.Num(pos[2]) : 1, pos.Count > 3 ? Probe.Num(pos[3]) : 0x150, opts); break;
        case "awake": probe.Awake(opts.TryGetValue("every", out var e) ? int.Parse(e) : 240); break;
        default: Console.Error.WriteLine("Unknown command: " + cmd); return 1;
    }
}
catch (IOException ex) { Console.Error.WriteLine("sys-botbase: " + ex.Message); return 3; }
return 0;

internal sealed class Probe : IDisposable
{
    private readonly string _ip;
    private readonly int _port;
    private readonly bool _controller;
    private SysBotSession _bot = null!;
    private DateTime _lastTap = DateTime.UtcNow;
    private string _title = "";
    public Probe(string ip, int port, bool controller)
    {
        _ip = ip; _port = port; _controller = controller;
        try { File.WriteAllText(BusyFile, Environment.ProcessId.ToString()); } catch { }
        Connect();
    }

    /// <summary>Connects, retrying: sys-botbase-cpp resets a connection made while another client is leaving.</summary>
    private void Connect()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _bot = new SysBotSession(_ip, _port, _controller);
                if (!_bot.Answers(8000)) throw new IOException("connected, but sys-botbase doesn't answer (another program holds it, or it's jammed - restart the Switch)");
                _title = _bot.TitleId() ?? "";
                return;
            }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException && attempt < 5)
            {
                try { _bot?.Dispose(); } catch { }
                Console.Error.WriteLine($"  connect {attempt}: {e.Message} - retrying");
                Thread.Sleep(4000);
            }
        }
    }

    /// <summary>A read with one reconnect when the connection dropped.</summary>
    private T Retry<T>(Func<T> f)
    {
        try { return f(); }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or ObjectDisposedException)
        {
            try { _bot.Dispose(); } catch { }
            Thread.Sleep(3000);
            Connect();
            return f();
        }
    }

    /// <summary>Taps B every 3 minutes during long work so the Switch doesn't auto-sleep.</summary>
    /// <summary>Touched while this works, so a separate keep-awake job (scratch) stays off sys-botbase's only connection.</summary>
    public static readonly string BusyFile = Path.Combine(Path.GetTempPath(), "SwitchProbe.busy");
    private DateTime _lastBusy;

    private void KeepAwake()
    {
        if (DateTime.UtcNow - _lastBusy > TimeSpan.FromSeconds(20))
        {
            try { File.WriteAllText(BusyFile, Environment.ProcessId.ToString()); } catch { }
            _lastBusy = DateTime.UtcNow;
        }
        if (!_controller || DateTime.UtcNow - _lastTap < TimeSpan.FromMinutes(3)) return;
        _bot.Tap("B", 100);
        _lastTap = DateTime.UtcNow;
    }

    public byte[]? Abs(ulong a, int n) { KeepAwake(); return Retry(() => _bot.PeekAbsolute(a, n)); }
    public byte[]? Main(ulong a, int n) { KeepAwake(); return Retry(() => _bot.PeekMain(a, n)); }
    public byte[]? Multi(IReadOnlyList<(ulong, int)> r) { KeepAwake(); return Retry(() => _bot.PeekAbsoluteMulti(r)); }

    public void Info()
    {
        Console.WriteLine($"Switch      {_ip}:{_port}");
        Console.WriteLine($"sys-botbase {_bot.Version()}");
        Console.WriteLine($"title       {(_title == "" ? "(nothing running)" : _title)}  {GameName(_title)}");
        Console.WriteLine($"game        {_bot.GameVersionText()}");
        Console.WriteLine($"main        0x{_bot.MainBase():X}");
        Console.WriteLine($"heap        0x{_bot.HeapBase():X}");
    }

    private static string GameName(string t) => t switch
    {
        "0100A3D008C5C000" => "Scarlet", "01008F6008C5E000" => "Violet",
        "0100ABF008968000" => "Sword", "01008DB008C2C000" => "Shield",
        "0100000011D90000" => "Brilliant Diamond", "010018E011D92000" => "Shining Pearl",
        "01001F5010DFA000" => "Legends: Arceus", "010003F003A34000" => "Let's Go Pikachu", "0100187003A36000" => "Let's Go Eevee",
        _ => "",
    };

    // ---- chains
    public static long[] Chain(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => (long)UNum(x)).ToArray();
    public static ulong UNum(string s) => s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? ulong.Parse(s[2..], NumberStyles.HexNumber) : ulong.Parse(s);
    public static int Num(string s) => (int)UNum(s);

    /// <summary>Follows a chain with single reads (pointerAll hangs sys-botbase-cpp on a null pointer). 0 = broken.</summary>
    public ulong Walk(IReadOnlyList<long> chain, bool print = false)
    {
        if (Main((ulong)chain[0], 8) is not { } first) { if (print) Console.WriteLine("main read failed"); return 0; }
        var a = BinaryPrimitives.ReadUInt64LittleEndian(first);
        if (print) Console.WriteLine($"  [main+0x{chain[0]:X}] -> 0x{a:X}");
        for (int i = 1; i < chain.Count - 1; i++)
        {
            if (a < 0x1000000) { if (print) Console.WriteLine("  broken (null pointer)"); return 0; }
            if (Abs(a + (ulong)chain[i], 8) is not { } next) { if (print) Console.WriteLine("  read failed"); return 0; }
            var n = BinaryPrimitives.ReadUInt64LittleEndian(next);
            if (print) Console.WriteLine($"  [0x{a:X} + 0x{chain[i]:X}] -> 0x{n:X}");
            a = n;
        }
        if (a < 0x1000000) { if (print) Console.WriteLine("  broken (null pointer)"); return 0; }
        var end = a + (ulong)(chain.Count > 1 ? chain[^1] : 0);
        if (print) Console.WriteLine($"  = 0x{end:X}");
        return end;
    }

    // ---- Pokémon
    /// <summary>The stored format of the running game, and its party size (what's read per Pokémon).</summary>
    private (Func<byte[], PKM> Make, int Size) Format(Dictionary<string, string> o)
    {
        var name = GameName(_title);
        (Func<byte[], PKM>, int) f = name switch
        {
            "Sword" or "Shield" => (b => new PK8(b), 0x158),
            "Brilliant Diamond" or "Shining Pearl" => (b => new PB8(b), 0x158),
            "Legends: Arceus" => (b => new PA8(b), 0x178),
            "Let's Go Pikachu" or "Let's Go Eevee" => (b => new PB7(b), 0x104),
            _ => (b => new PK9(b), 0x158),
        };
        if (o.TryGetValue("size", out var s)) f.Item2 = Num(s);
        return f;
    }

    private static PKM? Decode(Func<byte[], PKM> make, byte[] raw)
    {
        if (raw.All(x => x == 0)) return null;
        try
        {
            var pk = make(raw);
            return pk.Species is > 0 and <= (ushort)Species.MAX_COUNT && pk.ChecksumValid ? pk : null;
        }
        catch { return null; }
    }

    public static string Line(PKM pk)
    {
        var form = pk.Form > 0 ? " - " + (FormConverter.GetFormList(pk.Species, GameInfo.Strings.types, GameInfo.Strings.forms, GameInfo.GenderSymbolUnicode, pk.Context).ElementAtOrDefault(pk.Form) ?? $"form {pk.Form}") : "";
        var gender = pk.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" };
        var ot = pk.OriginalTrainerName;
        return $"{(pk.IsShiny ? "★ " : "")}{GameInfo.Strings.Species[pk.Species]}{form}{gender} Lv.{pk.CurrentLevel}  " +
               $"{(ot == "" ? "WILD" : "OT " + ot)}  EC {pk.EncryptionConstant:X8} PID {pk.PID:X8}  IVs {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}";
    }

    public void Dump(long[] chain, int count, int stride, Dictionary<string, string> o)
    {
        var a = Walk(chain, print: true);
        if (a == 0) return;
        var (make, size) = Format(o);
        foreach (var (i, pk) in ReadArray(a, count, stride, size, make))
            Console.WriteLine($"  +0x{i * stride:X3}  {(pk == null ? "-" : Line(pk))}");
    }

    private List<(int, PKM?)> ReadArray(ulong a, int count, int stride, int size, Func<byte[], PKM> make)
    {
        var res = new List<(int, PKM?)>();
        var total = stride * (count - 1) + size;
        var block = new byte[total];
        for (int off = 0; off < total; off += 0x4000)
        {
            var n = Math.Min(0x4000, total - off);
            (Abs(a + (ulong)off, n) ?? new byte[n]).CopyTo(block, off);
        }
        for (int i = 0; i < count; i++) res.Add((i, Decode(make, block.AsSpan(i * stride, size).ToArray())));
        return res;
    }

    public void Watch(long[] chain, int count, int stride, Dictionary<string, string> o)
    {
        var every = o.TryGetValue("every", out var e) ? int.Parse(e) : 2;
        var (make, size) = Format(o);
        var last = "";
        while (true)
        {
            var a = Walk(chain);
            var now = a == 0 ? "  (chain broken)" : string.Join("\n", ReadArray(a, count, stride, size, make).Select(x => $"  +0x{x.Item1 * stride:X3}  {(x.Item2 == null ? "-" : Line(x.Item2))}"));
            if (now != last) { Console.WriteLine($"{DateTime.Now:HH:mm:ss}\n{now}"); last = now; }
            Thread.Sleep(every * 1000);
        }
    }

    /// <summary>
    /// Every Pokémon in an absolute range, read as 10 x 0x500 per request (sys-botbase-cpp handles that for hours; one big read
    /// jams it). ~1 GB in about half an hour over WiFi. Unmapped memory reads as zeros.
    /// </summary>
    public void Scan(ulong from, ulong to, Dictionary<string, string> o)
    {
        var (make, size) = Format(o);
        ushort? species = o.TryGetValue("species", out var sp) ? (ushort)Num(sp) : null;
        uint? ec = o.TryGetValue("ec", out var ecs) ? uint.Parse(ecs.Replace("0x", ""), NumberStyles.HexNumber) : null;
        var wild = o.ContainsKey("wild");
        using var w = o.TryGetValue("out", out var f) ? new StreamWriter(f) { AutoFlush = true } : null;
        const int Piece = 0x500, Pieces = 10, Block = Piece * Pieces;
        var step = (ulong)(Block - size);
        var t = DateTime.UtcNow; var hits = 0; var reads = 0;
        for (var a = from; a < to; a += step)
        {
            var reqs = Enumerable.Range(0, Pieces).Select(i => (a + (ulong)(i * Piece), Piece)).ToList();
            var d = Multi(reqs);
            if (d == null) continue;
            if (++reads % 5000 == 0)
                Console.WriteLine($"  ... 0x{a:X}  {(a - from) * 100.0 / (to - from):0.0}%  {hits} hits  {(DateTime.UtcNow - t).TotalSeconds:0} s");
            if (d.All(x => x == 0)) continue;
            for (int h = 0; h + size <= Block; h += 8)
            {
                if (Match(d, h, size, make, species, ec, wild) is not { } m) continue;
                hits++;
                var line = $"  0x{a + (ulong)h:X}  {m.Kind,-5} {Line(m.Pk)}";
                Console.WriteLine(line);
                w?.WriteLine(line);
            }
        }
        Console.WriteLine($"done: {hits} hits, {(DateTime.UtcNow - t).TotalSeconds:0} s");
    }

    /// <summary>
    /// A Pokémon at d[h..]: encrypted (EC, two zero bytes, checksum of the decrypted words) or already decrypted (the same
    /// checksum over the plain words). Quick LCG check first; PKHeX only builds the ones that pass.
    /// </summary>
    private static (string Kind, PKM Pk)? Match(byte[] d, int h, int size, Func<byte[], PKM> make, ushort? species, uint? ec, bool wild)
    {
        if (d[h + 4] != 0 || d[h + 5] != 0) return null;
        var e = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(h));
        if (e == 0 || (ec != null && e != ec)) return null;
        var chk = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(h + 6));
        const int End = 0x148; // the checksummed part of PK8/PK9/PB8 (PA8 0x168, PB7 0xE8 - checked by PKHeX below)
        var end = size switch { 0x178 => 0x168, 0x104 => 0xE8, _ => End };
        // plain
        uint sum = 0; var nonzero = false;
        for (int i = 8; i < end; i += 2) { var w = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(h + i)); sum += w; nonzero |= w != 0; }
        string? kind = nonzero && (ushort)sum == chk ? "plain" : null;
        if (kind == null)
        {
            uint seed = e; sum = 0; nonzero = false;
            for (int i = 8; i < end; i += 2)
            {
                seed = seed * 0x41C64E6D + 0x6073;
                var w = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(h + i)) ^ (seed >> 16));
                sum += w; nonzero |= w != 0;
            }
            if (!nonzero || (ushort)sum != chk) return null;
            kind = "enc";
        }
        var raw = d.AsSpan(h, Math.Min(size, d.Length - h)).ToArray();
        if (raw.Length < size) Array.Resize(ref raw, size);
        // PKHeX tells encrypted from decrypted data itself (DecryptIfEncrypted), so both go in as they are
        var pk = Decode(make, raw);
        if (pk == null) return null;
        if (species != null && pk.Species != species) return null;
        if (wild && pk.OriginalTrainerName != "") return null;
        return (kind, pk);
    }

    // ---- pointer map (snapshot) for offline path search
    public void PtrDump(string spec, string outFile)
    {
        // "A-B" or "A-B,C-D": pointers INTO all ranges are kept, and all ranges are read
        var user = spec.Split(',').Select(r => r.Split('-')).Select(p => (Lo: UNum(p[0]), Hi: UNum(p[1]))).ToArray();
        var main = _bot.MainBase();
        var ranges = new[] { (Lo: main + 0x4000000, Hi: main + 0x4900000) }.Concat(user).ToArray();
        bool Into(ulong v) { foreach (var (lo, hi) in user) if (v >= lo && v < hi) return true; return false; }
        const ulong Mb2 = 0x200000;
        using var w = new BinaryWriter(File.Create(outFile));
        w.Write(0x50544D50u); w.Write(main); w.Write(main + 0x4000000); w.Write(main + 0x4900000);
        var t = DateTime.UtcNow; long count = 0; var reads = 0;
        const int Piece = 0x500, Pieces = 10, Block = Piece * Pieces;
        long skipped = 0;
        foreach (var (lo, hi) in ranges)
        for (var chunk = lo; chunk < hi; chunk += Mb2)
        {
            var chunkEnd = Math.Min(hi, chunk + Mb2);
            // each 2 MB: 10 samples across it first - all zero = memory not in use, skipped (sys-botbase reads it as zeros)
            if (chunkEnd - chunk == Mb2)
            {
                var c0 = chunk;
                var probe = Multi(Enumerable.Range(0, Pieces).Select(i => (c0 + (ulong)i * (Mb2 / Pieces), Piece)).ToList());
                if (probe != null && probe.All(x => x == 0)) { skipped++; continue; }
            }
            for (var a = chunk; a < chunkEnd; a += Block)
            {
                var d = Multi(Enumerable.Range(0, Pieces).Select(i => (a + (ulong)(i * Piece), Piece)).ToList());
                if (d == null) continue;
                if (++reads % 5000 == 0) Console.WriteLine($"  ... 0x{a:X}  {count} pointers  {skipped * 2} MB skipped  {(DateTime.UtcNow - t).TotalSeconds:0} s");
                for (int h = 0; h < Block; h += 8)
                {
                    var v = BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(h));
                    if (!Into(v)) continue;
                    if (a + (ulong)h >= chunkEnd) break;
                    w.Write(a + (ulong)h); w.Write(v); count++;
                }
            }
        }
        Console.WriteLine($"done: {count} pointers -> {Path.GetFullPath(outFile)}, {(DateTime.UtcNow - t).TotalSeconds:0} s");
    }

    // ---- plain value search
    public void Value(ulong from, ulong to, Dictionary<string, string> o)
    {
        var wanted = o["u32"].Split(',').Select(x => (uint)UNum(x)).ToHashSet();
        var ctx = o.TryGetValue("context", out var c) ? Num(c) : 0x20;
        const int Piece = 0x500, Pieces = 10, Block = Piece * Pieces;
        var t = DateTime.UtcNow; var hits = 0; var reads = 0;
        for (var a = from; a < to; a += Block)
        {
            var d = Multi(Enumerable.Range(0, Pieces).Select(i => (a + (ulong)(i * Piece), Piece)).ToList());
            if (d == null) continue;
            if (++reads % 5000 == 0) Console.WriteLine($"  ... 0x{a:X}  {hits} hits  {(DateTime.UtcNow - t).TotalSeconds:0} s");
            for (int h = 0; h + 4 <= Block; h += 4)
            {
                var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(h));
                if (!wanted.Contains(v)) continue;
                hits++;
                var lo = Math.Max(0, h - ctx); var hi = Math.Min(Block, h + 4 + ctx);
                Console.WriteLine($"  0x{a + (ulong)h:X}  {v:X8}   {Convert.ToHexString(d, lo, hi - lo)}");
            }
        }
        Console.WriteLine($"done: {hits} hits, {(DateTime.UtcNow - t).TotalSeconds:0} s");
    }

    // ---- reverse pointer search
    public void Refs(ulong from, ulong to, Dictionary<string, string> o)
    {
        var targets = o["targets"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(UNum).OrderBy(x => x).ToArray();
        var back = o.TryGetValue("back", out var b) ? UNum(b) : 0x2000;
        using var w = o.TryGetValue("out", out var f) ? new StreamWriter(f) { AutoFlush = true } : null;
        var main = _bot.MainBase();
        var t = DateTime.UtcNow; var hits = 0; var reads = 0;
        const int Piece = 0x500, Pieces = 10, Block = Piece * Pieces;
        void Sweep(ulong lo, ulong hi, bool isMain)
        {
            for (var a = lo; a < hi; a += Block)
            {
                var d = Multi(Enumerable.Range(0, Pieces).Select(i => (a + (ulong)(i * Piece), Piece)).ToList());
                if (d == null) continue;
                if (++reads % 5000 == 0) Console.WriteLine($"  ... 0x{a:X}  {hits} hits  {(DateTime.UtcNow - t).TotalSeconds:0} s");
                for (int h = 0; h < Block; h += 8)
                {
                    var v = BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(h));
                    if (v < 0x1000000) continue;
                    // the nearest target at or after v, within "back"
                    var i = Array.BinarySearch(targets, v);
                    if (i < 0) i = ~i;
                    if (i >= targets.Length || targets[i] - v > back) continue;
                    hits++;
                    var at = a + (ulong)h;
                    var where = isMain ? $"main+0x{at - main:X}" : $"0x{at:X}";
                    var line = $"  {where,-16} -> 0x{v:X}  (+0x{targets[i] - v:X} = target 0x{targets[i]:X})";
                    Console.WriteLine(line);
                    w?.WriteLine(line);
                }
            }
        }
        Sweep(main + 0x4400000, main + 0x4800000, true);
        Sweep(from, to, false);
        Console.WriteLine($"done: {hits} hits, {(DateTime.UtcNow - t).TotalSeconds:0} s");
    }

    // ---- pointer search
    public void Find(Dictionary<string, string> o)
    {
        ushort? species = o.TryGetValue("species", out var sp) ? (ushort)Num(sp) : null;
        uint? ec = o.TryGetValue("ec", out var ecs) ? uint.Parse(ecs.Replace("0x", ""), NumberStyles.HexNumber) : null;
        var wild = o.ContainsKey("wild");
        var depth = o.TryGetValue("depth", out var dd) ? int.Parse(dd) : 6;
        var maxNodes = o.TryGetValue("nodes", out var nn) ? int.Parse(nn) : 300000;
        var roots = o.GetValueOrDefault("roots", "0x4400000-0x4800000").Split('-').Select(UNum).ToArray();
        var outFile = o.GetValueOrDefault("out", "find.jsonl");
        var (make, size) = Format(o);
        const int Node = 0x500, Batch = 10;

        var main = _bot.MainBase();
        const ulong Lo = 0x1000000000, Hi = 0x7F00000000;
        bool IsPtr(ulong v) => v is >= Lo and < Hi && !(v >= main && v < main + 0x10000000) && v % 8 == 0;

        var seen = new HashSet<ulong>();
        var q = new Queue<(ulong Addr, long[] Chain)>();
        for (var off = roots[0]; off < roots[1]; off += 0x4000)
        {
            if (Main(off, 0x4000) is not { } d) continue;
            for (int i = 0; i < d.Length; i += 8)
            {
                var v = BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(i));
                if (IsPtr(v) && seen.Add(v)) q.Enqueue((v, new[] { (long)(off + (ulong)i) }));
            }
        }
        Console.WriteLine($"{q.Count} roots in main+0x{roots[0]:X}-0x{roots[1]:X}; looking for {(species != null ? GameInfo.Strings.Species[species.Value] : "any Pokémon")}{(ec != null ? $" EC {ec:X8}" : "")}{(wild ? " (wild)" : "")}");
        using var w = new StreamWriter(outFile) { AutoFlush = true };
        var nodes = 0; var hits = 0; var t = DateTime.UtcNow;
        while (q.Count > 0 && nodes < maxNodes)
        {
            var batch = new List<(ulong Addr, long[] Chain)>();
            while (batch.Count < Batch && q.Count > 0) batch.Add(q.Dequeue());
            var raw = Multi(batch.Select(b => (b.Addr, Node)).ToList());
            if (raw == null) continue;
            for (int k = 0; k < batch.Count; k++)
            {
                nodes++;
                var (addr, chain) = batch[k];
                var d = raw.AsSpan(k * Node, Node).ToArray();
                for (int h = 0; h + 0x148 <= Node; h += 8)
                {
                    if (Match(d, h, Math.Min(size, Node - h), make, species, ec, wild) is not { } m) continue;
                    hits++;
                    var full = chain.Append(h).ToArray();
                    var text = string.Join(",", full.Select(x => "0x" + x.ToString("X")));
                    Console.WriteLine($"  [{text}]  {m.Kind,-5} {Line(m.Pk)}");
                    w.WriteLine(JsonSerializer.Serialize(new { chain = text, addr = $"0x{addr + (ulong)h:X}", kind = m.Kind, pokemon = Line(m.Pk) }));
                }
                if (chain.Length >= depth) continue;
                for (int o2 = 0; o2 < Node; o2 += 8)
                {
                    var v = BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(o2));
                    if (IsPtr(v) && seen.Add(v)) q.Enqueue((v, chain.Append(o2).ToArray()));
                }
            }
            if (nodes % 20000 < Batch) Console.WriteLine($"  {nodes} nodes, {q.Count} queued, {hits} hits, {(DateTime.UtcNow - t).TotalSeconds:0} s");
        }
        Console.WriteLine($"done: {nodes} nodes, {hits} hits -> {Path.GetFullPath(outFile)}");
    }

    public void Check(string file, Dictionary<string, string> o)
    {
        var (make, size) = Format(o);
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (!line.StartsWith("0x") || !line.Contains(',')) continue;
            var a = Walk(Chain(line));
            var pk = a == 0 ? null : Abs(a, size) is { } d ? Decode(make, d) : null;
            Console.WriteLine($"{line,-48} {(a == 0 ? "broken" : pk == null ? "-" : Line(pk))}");
        }
    }

    public void Tap(string button, int waitMs) { _bot.Tap(button, waitMs); _lastTap = DateTime.UtcNow; }

    public void Stick(string side, int x, int y, int ms)
    {
        var s = side.ToUpperInvariant() is "R" or "RIGHT" ? "RIGHT" : "LEFT";
        _bot.Send($"setStick {s} {x} {y}");
        Thread.Sleep(ms);
        _bot.Send($"setStick {s} 0 0");
        Thread.Sleep(300);
        _lastTap = DateTime.UtcNow;
    }

    public void Awake(int every)
    {
        Console.WriteLine($"Tapping B every {every} s - Ctrl+C to stop.");
        while (true)
        {
            try { _bot.Tap("B", 100); Console.WriteLine($"{DateTime.Now:HH:mm:ss} B"); }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or ObjectDisposedException)
            {
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} {e.Message} - reconnecting");
                try { _bot.Dispose(); } catch { }
                Thread.Sleep(5000);
                try { Connect(); } catch (Exception ex) { Console.WriteLine("  " + ex.Message); }
            }
            Thread.Sleep(every * 1000);
        }
    }

    public void Dispose() { try { _bot.Dispose(); } catch { } }
}

/// <summary>Offline reverse search over a <c>ptrdump</c> snapshot: from the targets back to the main module.</summary>
internal static class PointerMap
{
    public static void Paths(Dictionary<string, string> o)
    {
        var file = o.GetValueOrDefault("map", "pointers.bin");
        var targets = o["targets"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Probe.UNum).ToArray();
        var back = o.TryGetValue("back", out var b) ? Probe.UNum(b) : 0x800;
        var depth = o.TryGetValue("depth", out var d) ? int.Parse(d) : 6;
        var max = o.TryGetValue("max", out var m) ? int.Parse(m) : 300;
        var perLevel = o.TryGetValue("frontier", out var f) ? int.Parse(f) : 2_000_000;

        using var r = new BinaryReader(File.OpenRead(file));
        if (r.ReadUInt32() != 0x50544D50u) throw new InvalidDataException("not a SwitchProbe pointer map");
        var main = r.ReadUInt64(); var mainLo = r.ReadUInt64(); var mainHi = r.ReadUInt64();
        var n = (int)((r.BaseStream.Length - 28) / 16);
        var addrs = new ulong[n]; var vals = new ulong[n];
        for (int i = 0; i < n; i++) { addrs[i] = r.ReadUInt64(); vals[i] = r.ReadUInt64(); }
        Array.Sort(vals, addrs);
        Console.WriteLine($"{n} pointers, main 0x{main:X}");

        var found = new List<string>();
        // seen per target: one target's route must not hide another's through a shared object (several copies of the
        // opponent are targets at once, and the right one is usually not the first found)
        var seen = new HashSet<(ulong, int)>(targets.Select((t, k) => (t, k)));
        // frontier: address -> which target, and the offsets after it (the rest of the chain)
        var frontier = targets.Select((t, k) => (Addr: t, K: k, Tail: new List<long>())).ToList();
        for (int level = 1; level <= depth && frontier.Count > 0 && found.Count < max; level++)
        {
            var next = new List<(ulong Addr, int K, List<long> Tail)>();
            foreach (var (t, k, tail) in frontier)
            {
                // pointers whose value is in [t - back, t]
                var lo = t >= back ? t - back : 0;
                var i = Array.BinarySearch(vals, lo);
                if (i < 0) i = ~i;
                else while (i > 0 && vals[i - 1] == lo) i--;
                for (; i < n && vals[i] <= t; i++)
                {
                    var a = addrs[i];
                    var chainTail = new List<long>(tail.Count + 1) { (long)(t - vals[i]) };
                    chainTail.AddRange(tail);
                    if (a >= mainLo && a < mainHi)
                    {
                        var chain = new List<long> { (long)(a - main) };
                        chain.AddRange(chainTail);
                        found.Add(string.Join(",", chain.Select(x => "0x" + x.ToString("X"))));
                        if (found.Count >= max) break;
                        continue;
                    }
                    if (next.Count < perLevel && seen.Add((a, k))) next.Add((a, k, chainTail));
                }
                if (found.Count >= max) break;
            }
            Console.WriteLine($"  level {level}: {found.Count} chains so far, {next.Count} addresses to climb from");
            frontier = next;
        }
        var chains = found.Distinct().OrderBy(c => c.Count(ch => ch == ',')).ThenBy(c => c).ToList();
        // a second snapshot (another battle, another opponent): keep only the chains that reach one of ITS targets too -
        // the classic way to tell the real path from the hundreds that only lead to a leftover copy
        if (o.TryGetValue("map2", out var map2File))
        {
            var targets2 = o["targets2"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Probe.UNum).ToHashSet();
            var (main2, mem2) = LoadMap(map2File);
            var kept = new List<string>();
            foreach (var c in chains)
            {
                var parts = c.Split(',').Select(x => (long)Probe.UNum(x)).ToArray();
                if (!mem2.TryGetValue(main2 + (ulong)parts[0], out var a)) continue;
                var ok = true;
                for (int i = 1; i < parts.Length - 1 && ok; i++) ok = mem2.TryGetValue(a + (ulong)parts[i], out a);
                if (ok && targets2.Contains(a + (ulong)parts[^1])) kept.Add(c);
            }
            Console.WriteLine($"{kept.Count} of {chains.Count} chains reach a target in the second snapshot too");
            // --slot W: also accept chains where ONE step differs by up to W bytes in the second snapshot (an array or list
            // whose slot changes from battle to battle); printed as "step i: X -> Y"
            if (kept.Count == 0 && o.TryGetValue("slot", out var slotW))
            {
                var width = (long)Probe.UNum(slotW);
                bool Reach(long[] parts, int at, long alt)
                {
                    if (!mem2.TryGetValue(main2 + (ulong)(at == 0 ? alt : parts[0]), out var a)) return false;
                    for (int i = 1; i < parts.Length - 1; i++)
                        if (!mem2.TryGetValue(a + (ulong)(i == at ? alt : parts[i]), out a)) return false;
                    return targets2.Contains(a + (ulong)(at == parts.Length - 1 ? alt : parts[^1]));
                }
                foreach (var c in chains)
                {
                    var parts = c.Split(',').Select(x => (long)Probe.UNum(x)).ToArray();
                    for (int at = 1; at < parts.Length; at++)
                        for (long alt = Math.Max(0, parts[at] - width); alt <= parts[at] + width; alt += 8)
                            if (alt != parts[at] && Reach(parts, at, alt)) kept.Add($"{c}   (step {at}: 0x{parts[at]:X} -> 0x{alt:X})");
                }
                Console.WriteLine($"{kept.Count} chains reach it with one step changed (up to 0x{width:X})");
            }
            chains = kept;
        }
        using var w = o.TryGetValue("out", out var of) ? new StreamWriter(of) : null;
        foreach (var c in chains) { if (w == null) Console.WriteLine("  " + c); else w.WriteLine(c); }
        if (w != null) Console.WriteLine($"{chains.Count} chains -> {Path.GetFullPath(of!)}");
    }

    /// <summary>A snapshot as address -> pointer value (only the pointers it holds; anything else reads as "not a pointer").</summary>
    private static (ulong Main, Dictionary<ulong, ulong> Mem) LoadMap(string file)
    {
        using var r = new BinaryReader(File.OpenRead(file));
        if (r.ReadUInt32() != 0x50544D50u) throw new InvalidDataException("not a SwitchProbe pointer map");
        var main = r.ReadUInt64(); r.ReadUInt64(); r.ReadUInt64();
        var n = (int)((r.BaseStream.Length - 28) / 16);
        var mem = new Dictionary<ulong, ulong>(n);
        for (int i = 0; i < n; i++) mem[r.ReadUInt64()] = r.ReadUInt64();
        return (main, mem);
    }
}

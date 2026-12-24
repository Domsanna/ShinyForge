using System.Buffers.Binary;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services.EventTrade;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.Services.Extract;

/// <summary>
/// The party and boxes of the Pokémon game running on a Switch with custom firmware, read through sys-botbase. Read only: it never
/// presses a button and never writes. Every slot must be a Pokémon with a valid checksum, so a wrong address can only find nothing.
/// Box addresses: SysBot.NET (kwsch) and PKHeX-Plugins' LiveHeX (architdate, santacrab2); FireRed / LeafGreen: Lusamine.
/// </summary>
internal static class SwitchBoxes
{
    /// <summary>sys-botbase-cpp has a small fixed memory: reads stay at 16 KB.</summary>
    private const int Chunk = 0x4000;

    /// <summary>The game update whose memory layout is known, or null when the game has only one.</summary>
    public static string? NeededUpdate(Game g) => g.Id switch
    {
        "sw_lgp" or "sw_lge" => "1.0.2",
        "sw_frlg_fr" or "sw_frlg_lg" => null,
        _ => TradeGames.For(g.Versions[0]).GameVersion,
    };

    public static string[] TitleIds(Game g) => g.SwitchTitleIds ?? g.Id switch
    {
        "sw_lgp" => new[] { "010003F003A34000" },
        "sw_lge" => new[] { "0100187003A36000" },
        _ => TradeGames.TitleIds(g.Versions[0]),
    };

    public static ExtractResult Read(Game game, string ip, int port, Action<string>? say, CancellationToken ct)
    {
        using var bot = new SysBotSession(ip, port, controller: false);
        var title = bot.TitleId() ?? throw new InvalidOperationException($"No game is running on the Switch. Open Pokémon {game.Title} and load your save first.");
        if (!TitleIds(game).Contains(title, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Pokémon {game.Title} isn't the game running on the Switch ({SwitchGameLauncher.GameName(title)} is). Open it and load your save first.");
        if (NeededUpdate(game) is { } need && bot.GameVersionText() is { Length: > 0 } has && has != need)
            throw new InvalidOperationException($"Pokémon {game.Title} is on update {has}, and ShinyForge only knows where update {need} keeps your Pokémon." +
                                                " Nothing was read or saved.");
        var r = new Reader(bot, say, ct);
        var result = game.Id switch
        {
            "sw_lgp" or "sw_lge" => r.LetsGo(),
            "sw_sword" or "sw_shield" => r.SwordShield(),
            "sw_bd" => r.Bdsp(0x4C64DC0),
            "sw_sp" => r.Bdsp(0x4E7BE98),
            "sw_pla" => r.Arceus(),
            "sw_scarlet" or "sw_violet" => r.ScarletViolet(),
            "sw_za" => r.Za(),
            "sw_frlg_fr" or "sw_frlg_lg" => r.FireRedLeafGreen(title),
            _ => throw new InvalidOperationException($"ShinyForge can't read Pokémon {game.Title}'s boxes."),
        };
        // the game was closed or changed while it was read: what came back can't be trusted
        if (bot.TitleId() is not { } still || !still.Equals(title, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"Pokémon {game.Title} was closed while it was being read. Nothing was saved - open it and try again.");
        return result;
    }

    private static T? Try<T>(Func<T> make) where T : PKM
    {
        try { return make() is { Species: > 0 } pk && pk.Species <= (ushort)Species.MAX_COUNT && pk.ChecksumValid && pk.CurrentLevel is > 0 and <= 100 ? pk : null; }
        catch { return null; }
    }

    /// <summary>A Gen 8 / 9 Pokémon at <paramref name="at"/>, encrypted or not: sanity word 0 and a right checksum. Its encryption constant can be 0 (some transferred and gift Pokémon).</summary>
    private static PKM? At(byte[] d, int at, int stored, Func<byte[], PKM> make)
    {
        if (at < 0 || at + stored > d.Length || d[at + 4] != 0 || d[at + 5] != 0 || !d.AsSpan(at, 0x40).ContainsAnyExcept((byte)0)) return null;
        return Try(() => make(d.AsSpan(at, stored).ToArray()));
    }

    /// <summary>
    /// The party in a piece of save data: the games keep six party slots and right behind them how many are used. Both must
    /// agree, so a daycare, a rental team or a leftover Pokémon isn't taken for the party.
    /// </summary>
    internal static List<PKM>? FindParty(byte[] d, int stored, int slot, Func<byte[], PKM> make) => FindParty(d, stored, slot, make, out _);

    internal static List<PKM>? FindParty(byte[] d, int stored, int slot, Func<byte[], PKM> make, out int at)
    {
        for (at = 0; at + 6 * slot < d.Length; at += 4)
        {
            int n = d[at + 6 * slot];
            if (n is < 1 or > 6 || At(d, at, stored, make) is not { } first) continue;
            var party = new List<PKM> { first };
            for (var i = 1; i < 6 && At(d, at + i * slot, stored, make) is { } pk; i++) party.Add(pk);
            if (party.Count == n) return party;
        }
        return null;
    }

    private sealed class Reader
    {
        private readonly SysBotSession _bot;
        private readonly Action<string>? _say;
        private readonly CancellationToken _ct;
        public Reader(SysBotSession bot, Action<string>? say, CancellationToken ct) => (_bot, _say, _ct) = (bot, say, ct);

        private ulong Walk(params long[] chain) => SwitchEncounters.Walk(_bot, chain);

        /// <summary><paramref name="total"/> bytes in small reads. A piece that can't be read stops everything: half a box list is never saved as if it were all.</summary>
        private byte[] Big(Func<int, int, byte[]?> peek, int total, string what)
        {
            var all = new byte[total];
            for (var off = 0; off < total; off += Chunk)
            {
                _ct.ThrowIfCancellationRequested();
                _say?.Invoke($"Reading {what} ({off * 100L / total}%)...");
                var n = Math.Min(Chunk, total - off);
                (peek(off, n) ?? peek(off, n) ?? throw new IOException("sys-botbase couldn't read the game's memory. Is your save loaded (past the title screen)?")).CopyTo(all, off);
            }
            return all;
        }

        private byte[] Heap(uint at, int size, string what) => Big((o, n) => _bot.Peek(at + (uint)o, n), size, what);
        private byte[] Abs(ulong at, int size, string what) => Big((o, n) => _bot.PeekAbsolute(at + (ulong)o, n), size, what);

        private ulong Boxes(params long[] chain) => Walk(chain) is var a and not 0 ? a
            : throw new IOException("Couldn't find the boxes in the game's memory. Is your save loaded (past the title screen)?");

        private static List<BoxSlot> Slots(byte[] d, int perBox, int stride, int stored, Func<byte[], PKM> make)
        {
            var list = new List<BoxSlot>();
            for (var i = 0; (i + 1) * stride <= d.Length; i++)
                if (At(d, i * stride, stored, make) is { } pk) list.Add(new BoxSlot(i / perBox, i % perBox, pk));
            return list;
        }

        private static ExtractResult Result(List<PKM>? party, List<BoxSlot> boxes, params string[] notes)
        {
            // the same Pokémon in the party and a box is a leftover of moving it: the box it's in now counts
            var boxed = boxes.Select(b => InspectedTracker.Identity(b.Pokemon)).ToHashSet();
            var first = (party ?? new()).Where(p => !boxed.Contains(InspectedTracker.Identity(p))).DistinctBy(InspectedTracker.Identity)
                .Select((p, i) => new BoxSlot(-1, i, p));
            return new(first.Concat(boxes).ToList(), notes.Where(n => n.Length > 0).ToList());
        }

        // ---- Let's Go: the party's Pokémon are in the box list too (the game only marks which ones are with you)
        public ExtractResult LetsGo()
        {
            const int stored = 0xE8, gap = 0x70, tail = 0x1C, stride = stored + gap + tail + 0x10C;
            var d = Heap(0x533675B0, 1000 * stride, "your Pokémon Box");
            var list = new List<BoxSlot>();
            for (var i = 0; i < 1000; i++)
            {
                // a slot is the stored Pokémon, a gap, then its stats
                var raw = new byte[stored + tail];
                Array.Copy(d, i * stride, raw, 0, stored);
                Array.Copy(d, i * stride + stored + gap, raw, stored, tail);
                if (At(raw, 0, raw.Length, b => new PB7(b)) is { } pk) list.Add(new BoxSlot(i / 25, i % 25, pk));
            }
            return new(list, new() { "In Let's Go your party is part of the Pokémon Box, so it's included there." });
        }

        // ---- Sword / Shield
        public ExtractResult SwordShield()
        {
            const uint box = 0x45075880, saveStart = 0x45067A98;
            const int stride = 0x158, stored = 0x148, size = 32 * 30 * stride;
            var boxes = Slots(Heap(box, size, "your boxes"), 30, stride, stored, b => new PK8(b));
            // where the party sits isn't published: it's in the same save data as the boxes, right after or before them
            var party = FindParty(Heap(box + size, 0x4000, "your party"), stored, stride, b => new PK8(b))
                        ?? FindParty(Heap(saveStart, (int)(box - saveStart), "your party"), stored, stride, b => new PK8(b));
            return Result(party, boxes, party == null ? PokemonExtractor.PartyNotFound : "");
        }

        // ---- Brilliant Diamond / Shining Pearl: every slot is an object of its own
        public ExtractResult Bdsp(long save)
        {
            const int stored = 0x148;
            var party = new List<PKM>();
            for (var i = 0; i < 6; i++)
            {
                var a = Walk(save, 0xB8, 0x10, 0x808, 0x10, 0x20 + 8 * i, 0x20, 0x18, 0x20);
                if (a == 0 || _bot.PeekAbsolute(a, stored) is not { } d || At(d, 0, stored, b => new PB8(b)) is not { } pk) break;
                party.Add(pk);
            }
            var list = Abs(Boxes(save, 0xB8, 0x10, 0xA0, 0x20), 40 * 8, "your boxes");
            var boxes = new List<BoxSlot>();
            for (var b = 0; b < 40; b++)
            {
                _ct.ThrowIfCancellationRequested();
                _say?.Invoke($"Reading box {b + 1} of 40...");
                var box = BinaryPrimitives.ReadUInt64LittleEndian(list.AsSpan(b * 8));
                if (box < 0x1000000) continue;
                var slots = _bot.PeekAbsolute(box + 0x20, 30 * 8) ?? throw new IOException($"sys-botbase couldn't read box {b + 1}.");
                var at = Enumerable.Range(0, 30).Select(s => (Slot: s, Address: BinaryPrimitives.ReadUInt64LittleEndian(slots.AsSpan(s * 8))))
                    .Where(x => x.Address >= 0x1000000).Select(x => (x.Slot, Address: x.Address + 0x20)).ToList();
                foreach (var ten in at.Chunk(10))
                {
                    var data = _bot.PeekAbsoluteMulti(ten.Select(t => (t.Address, stored)).ToList());
                    for (var i = 0; i < ten.Length; i++)
                    {
                        var d = data?.AsSpan(i * stored, stored).ToArray() ?? _bot.PeekAbsolute(ten[i].Address, stored)
                                ?? throw new IOException($"sys-botbase couldn't read box {b + 1}.");
                        if (At(d, 0, stored, x => new PB8(x)) is { } pk) boxes.Add(new BoxSlot(b, ten[i].Slot, pk));
                    }
                }
            }
            return Result(party, boxes, party.Count == 0 ? PokemonExtractor.PartyNotFound : "");
        }

        // ---- Legends: Arceus
        public ExtractResult Arceus()
        {
            const int stored = 0x168, partySlot = 0x178;
            var boxes = Slots(Abs(Boxes(0x42BA6B0, 0x1F0, 0x68), 32 * 30 * stored, "your pastures"), 30, stored, stored, b => new PA8(b));
            // the save's parts hang side by side on one object (pastures at +1F0, trainer at +218); which one is the party isn't published
            List<PKM>? party = null;
            _say?.Invoke("Looking for your party...");
            var save = Walk(0x42BA6B0, 0);
            for (var part = 0x1B0; save != 0 && party == null && part <= 0x2A0; part += 8)
            {
                _ct.ThrowIfCancellationRequested();
                if (part == 0x1F0 || _bot.PeekAbsolute(save + (ulong)part, 8) is not { } p) continue;
                var at = BinaryPrimitives.ReadUInt64LittleEndian(p);
                if (at < 0x1000000 || at % 8 != 0 || at >> 40 != 0) continue;
                if (_bot.PeekAbsolute(at, 0x100 + 6 * partySlot + 8) is { } d)
                    party = FindParty(d, stored, partySlot, b => new PA8(b)) ?? FindParty(d, stored, stored, b => new PA8(b));
            }
            return Result(party, boxes, party == null ? PokemonExtractor.PartyNotFound : "");
        }

        // ---- Scarlet / Violet: boxes live; the party from the save data the game keeps in memory
        public ExtractResult ScarletViolet()
        {
            const uint partyKey = 0x3AA1A9AD;
            const int stride = 0x158, stored = 0x148;
            var boxes = Slots(Abs(Boxes(0x47350D8, 0xD8, 0x8, 0xB8, 0x30, 0x9D0, 0x0), 32 * 30 * stride, "your boxes"), 30, stride, stored, b => new PK9(b));
            List<PKM>? party = null;
            try
            {
                _say?.Invoke("Reading your party...");
                ulong at = 0;
                party = FindParty(SwitchEncounters.ReadSvBlock(_bot, partyKey, ref at), stored, stride, b => new PK9(b));
            }
            catch (IOException e) { AppPaths.Log("Extract: Scarlet/Violet's party: " + e.Message); }
            return Result(party, boxes, party == null ? PokemonExtractor.PartyNotFound
                : "Your party is as of the last time the game saved. Save in the game first if you just changed it.");
        }

        // ---- Legends: Z-A
        public ExtractResult Za()
        {
            const int stride = 0x198, stored = 0x148;
            var boxes = Slots(Abs(Boxes(0x610A710, 0xB0, 0x978, 0x0), 32 * 30 * stride, "your boxes"), 30, stride, stored, b => new PA9(b));
            // the first party slot is known, how far apart the six are isn't: the spacing that shows the most Pokémon
            var best = new List<PKM>();
            _say?.Invoke("Reading your party...");
            void Take(IEnumerable<PKM?> slots)
            {
                var got = slots.TakeWhile(p => p != null).Select(p => p!).DistinctBy(InspectedTracker.Identity).ToList();
                if (got.Count > best.Count) best = got;
            }
            var first = Walk(0x610A710, 0x18, 0x1B0, 0xF0, 0x50, 0x30, 0x0);
            if (first != 0 && _bot.PeekAbsolute(first, 6 * stride) is { } d)
                foreach (var step in new[] { stride, 0x158, stored }) Take(Enumerable.Range(0, 6).Select(i => At(d, i * step, stored, b => new PA9(b))));
            PKM? Slot(ulong a) => a != 0 && _bot.PeekAbsolute(a, stored) is { } s ? At(s, 0, stored, b => new PA9(b)) : null;
            Take(Enumerable.Range(0, 6).Select(i => Slot(Walk(0x610A710, 0x18, 0x1B0, 0xF0, 0x50 + 8 * i, 0x30, 0x0))));
            Take(Enumerable.Range(0, 6).Select(i => Slot(Walk(0x610A710, 0x18, 0x1B0, 0xF0, 0x50, 0x30 + 8 * i, 0x0))));
            return Result(best, boxes, best.Count == 0 ? PokemonExtractor.PartyNotFound
                : $"{best.Count} Pokémon found in your party. If you carry more, put them in a box and read again.");
        }

        // ---- FireRed / LeafGreen: the GBA game's own memory
        public ExtractResult FireRedLeafGreen(string title)
        {
            const int stored = 80, partySlot = 100, count = 14 * 30;
            var japanese = title is "01006FA0233F8000" or "0100F1E0233FA000";
            var p = Heap(japanese ? 0x120C1E0u : 0x120C280u, 6 * partySlot, "your party");
            var party = new List<PKM>();
            for (var i = 0; i < 6 && Gba(p, i * partySlot) is { } pk; i++) party.Add(pk);
            // the game moves the boxes by up to 124 bytes each time the save loads: they are where the most Pokémon line up a slot apart
            const uint from = 0x1211000;
            var d = Heap(from, 0x8C00, "your boxes");
            var found = new List<(int At, PKM Pk)>();
            for (var at = 0; at + stored <= d.Length; at += 4) if (Gba(d, at) is { } pk) found.Add((at, pk));
            var boxes = new List<BoxSlot>();
            if (found.Count > 0)
            {
                var grid = found.GroupBy(f => f.At % stored).OrderByDescending(g => g.Count()).First().ToList();
                int first = grid[0].At, last = grid[^1].At;
                bool Fits(int s) => s <= first && s % stored == first % stored && (last - s) / stored < count;
                // where box 1 begins only decides the box numbers. The game's own pointer to the boxes says it (its place depends on
                // the language, so each is tried and has to fit); else it's the first place in the range the game uses that fits
                int? start = null;
                foreach (var at in new[] { 0xBD68D2E0u, 0xBD68D230u, 0xBD68D240u })
                    if (start == null && _bot.Peek(at, 4) is { } raw && BinaryPrimitives.ReadUInt32LittleEndian(raw) is >= 0x02020000 and < 0x02040000 and var guest)
                        for (var s = (int)(guest - 0x02020000 + 0x1208000 - from); start == null && s <= (int)(guest - 0x02020000 + 0x1208000 - from) + 4; s += 4)
                            if (Fits(s)) start = s;
                for (var s = 0x314; !japanese && start == null && s <= 0x394; s += 4) if (Fits(s)) start = s;
                boxes = grid.Select(f => (Index: (f.At - (start ?? first)) / stored, f.Pk)).Select(f => new BoxSlot(f.Index / 30, f.Index % 30, f.Pk)).ToList();
            }
            return Result(party, boxes, party.Count == 0 ? PokemonExtractor.PartyNotFound : "");
        }

        private static PKM? Gba(byte[] d, int at)
        {
            if (!d.AsSpan(at, 0x30).ContainsAnyExcept((byte)0)) return null;
            return Try(() => new PK3(d.AsSpan(at, 80).ToArray())) is { } pk && pk.Language is > 0 and <= 7 ? pk : null;
        }
    }
}

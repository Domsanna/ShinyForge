using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ShinyForge.Services.ThreeDS;

/// <summary>
/// Runs 3DS Action Replay / Gateway cheat codes from the computer, through ShinyForge Link's memory reads and writes. Same
/// meaning as Luma3DS Rosalina's cheat engine (rosalina/source/menus/cheats.c): offset + data register, 0-2 writes, 3-A
/// conditionals (3 = less than, 4 = greater than, 5 = equal, 6 = not equal; 7-A the 16-bit masked ones), B load offset,
/// C / D1 / D2 loops, D0 end-if, D3 set offset, D4 add to data, D5 set data, D6-D8 store and advance, D9-DB load,
/// DC add to offset. Not supported: the second register set (D?000001 / D?000002), conditional modes (DE) and key codes (DD).
/// </summary>
public static class ActionReplay
{
    /// <summary>Parses "XXXXXXXX YYYYYYYY" lines; anything else (titles in [brackets], comments) is skipped.</summary>
    public static List<ulong> Parse(string text)
    {
        var codes = new List<ulong>();
        foreach (Match m in Regex.Matches(text, @"(?m)^\s*([0-9A-Fa-f]{8})\s+([0-9A-Fa-f]{8})\s*$"))
            codes.Add(ulong.Parse(m.Groups[1].Value, NumberStyles.HexNumber) << 32 | ulong.Parse(m.Groups[2].Value, NumberStyles.HexNumber));
        return codes;
    }

    /// <summary>Runs the codes once. Returns how many writes were made. Throws on a code type it can't run.</summary>
    public static int Run(IReadOnlyList<ulong> codes, Func<uint, int, byte[]> read, Action<uint, byte[]> write)
    {
        uint offset = 0, data = 0, ifStack = 0, storedStack = 0;
        int ifCount = 0, storedIfCount = 0, loopLine = -1, writes = 0, steps = 0;
        uint loopCount = 0;

        uint R32(uint a) => BinaryPrimitives.ReadUInt32LittleEndian(read(a, 4));
        ushort R16(uint a) => BinaryPrimitives.ReadUInt16LittleEndian(read(a, 2));
        byte R8(uint a) => read(a, 1)[0];
        void W(uint a, uint v, int size)
        {
            var b = new byte[size];
            if (size == 4) BinaryPrimitives.WriteUInt32LittleEndian(b, v);
            else if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v);
            else b[0] = (byte)v;
            write(a, b);
            writes++;
        }
        void PushIf(bool skip, bool already)
        {
            ifStack = ifStack << 1 | (skip || already ? 1u : 0u);
            ifCount++;
        }

        for (int i = 0; i < codes.Count; i++)
        {
            if (++steps > 200_000) throw new InvalidOperationException("The cheat loops too long.");
            var arg0 = (uint)(codes[i] >> 32);
            var arg1 = (uint)codes[i];
            if (arg0 == 0 && arg1 == 0) break;
            var skipping = (ifStack & 1) != 0;
            var code = arg0 >> 28;
            var sub = (arg0 >> 24) & 0xF;
            var addr = offset + (arg0 & 0x0FFFFFFF);
            switch (code)
            {
                case 0x0: if (!skipping) W(addr, arg1, 4); break;
                case 0x1: if (!skipping) W(addr, arg1 & 0xFFFF, 2); break;
                case 0x2: if (!skipping) W(addr, arg1 & 0xFF, 1); break;
                case 0x3: PushIf(!(R32(addr) < arg1), skipping); break;
                case 0x4: PushIf(!(R32(addr) > arg1), skipping); break;
                case 0x5: PushIf(!(R32(addr) == arg1), skipping); break;
                case 0x6: PushIf(!(R32(addr) != arg1), skipping); break;
                case >= 0x7 and <= 0xA:
                {
                    var mask = (ushort)~(arg1 >> 16);
                    var v = R16(addr) & mask;
                    var y = arg1 & 0xFFFF;
                    var ok = code switch { 0x7 => v < y, 0x8 => v > y, 0x9 => v == y, _ => v != y };
                    PushIf(!ok, skipping);
                    break;
                }
                case 0xB: if (!skipping) offset = R32(addr); break;
                case 0xC:
                    if (sub != 0) throw Unsupported(arg0, arg1);
                    loopLine = i; loopCount = arg1; storedStack = ifStack; storedIfCount = ifCount;
                    break;
                case 0xD:
                    if ((arg0 & 0x0F) != 0 && sub is >= 3 and <= 0xB) throw Unsupported(arg0, arg1);
                    switch (sub)
                    {
                        case 0x0:
                            if (arg1 == 0)
                            {
                                if (loopLine != -1 && !(ifCount > 0 && ifCount > storedIfCount)) NextLoop(ref i, false);
                                else if (ifCount > 0) { ifStack >>= 1; ifCount--; }
                            }
                            else if (!skipping && arg1 == 1)
                            {
                                loopCount = 0; loopLine = -1;
                                while (++i < codes.Count && codes[i] != 0xD100000000000000 && codes[i] != 0xD200000000000000) { }
                            }
                            break;
                        case 0x1:
                            if (loopCount > 0) { ifStack = storedStack; ifCount = storedIfCount; NextLoop(ref i, false); }
                            break;
                        case 0x2:
                            if (arg1 == 1) { if (!skipping) i = codes.Count; break; }
                            if (loopCount > 0 && NextLoop(ref i, true)) break;
                            data = 0; offset = 0; ifStack = 0; ifCount = 0;
                            break;
                        case 0x3: if (!skipping) offset = arg1; break;
                        case 0x4: if (!skipping) data += arg1; break;
                        case 0x5: if (!skipping) data = arg1; break;
                        case 0x6: if (!skipping) { W(offset + arg1, data, 4); offset += 4; } break;
                        case 0x7: if (!skipping) { W(offset + arg1, data & 0xFFFF, 2); offset += 2; } break;
                        case 0x8: if (!skipping) { W(offset + arg1, data & 0xFF, 1); offset += 1; } break;
                        case 0x9: if (!skipping) data = R32(offset + arg1); break;
                        case 0xA: if (!skipping) data = R16(offset + arg1); break;
                        case 0xB: if (!skipping) data = R8(offset + arg1); break;
                        case 0xC: if (!skipping) offset += arg1; break;
                        default: throw Unsupported(arg0, arg1);
                    }
                    break;
                default: throw Unsupported(arg0, arg1);
            }
        }
        return writes;

        // true = jumped back to the loop start
        bool NextLoop(ref int i, bool resetWhenDone)
        {
            if (loopCount == 0) return false;
            loopCount--;
            if (loopCount > 0 && loopLine != -1) { i = loopLine; return true; }
            loopLine = -1;
            if (resetWhenDone) { data = 0; offset = 0; ifStack = 0; ifCount = 0; }
            return resetWhenDone;
        }
    }

    private static NotSupportedException Unsupported(uint a, uint b) =>
        new($"Cheat line {a:X8} {b:X8} uses a code type ShinyForge doesn't run (use Rosalina's own Cheats menu for it).");
}

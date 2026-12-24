using System.Buffers.Binary;
using PKHeX.Core;
using ShinyForge.Services;

namespace ShinyForge.EncounterBot;

/// <summary>The egg box program for Brilliant Diamond / Shining Pearl, at the Nursery south of Solaceon Town.</summary>
public sealed class EggBoxBotBDSP : PokeRoutineExecutor8BS, IEggGame
{
    private readonly PokeBotHubConfig _c;

    public EggBoxBotBDSP(PokeBotState cfg, PokeBotHub<PK8> hub) : base(cfg)
    {
        _c = hub.Config;
    }

    public string RunName { get; private set; } = "";
    public int Boxes => 40;
    public EggTimings Timings { get; } = new(Scroll: 260, OpenMenu: 2100, ToPokemon: 2600, ToBoxes: 2800, BoxMenu: 500, PickUp: 600, ChangeBox: 1700, LeaveBoxes: 1800);
    public EggBoxSettings Settings => _c.BDSP_Eggs;

    public override async Task MainLoop(CancellationToken token)
    {
        await InitializeHardware(Settings, token).ConfigureAwait(false);
        Config.IterateNextRoutine();
        await EggMemory.Play(this, this, _c.Timings.KeypressTime, async () =>
        {
            var sav = await IdentifyTrainer(token).ConfigureAwait(false);
            RunName = $"{await Connection.GetTitleID(token).ConfigureAwait(false)}-{sav.TID16:00000}{sav.SID16:00000}";
        }, OnDone, token).ConfigureAwait(false);
    }

    public override async Task HardStop()
    {
        await SetStick(SwitchStick.LEFT, 0, 0, 100, CancellationToken.None).ConfigureAwait(false);
        await CleanExit(Settings, CancellationToken.None).ConfigureAwait(false);
    }

    // ---- every slot is an object of its own, reached through pointers from the save data
    private long[] Save(params long[] rest) => Offsets.EggSeedPointer.Take(3).Concat(rest).ToArray();
    private ulong Walk(long[] chain) => Connection.Use(s => SwitchEncounters.Walk(s, chain));
    private byte[] At(ulong address, int size) => Connection.Strict(s => s.PeekAbsolute(address, size));

    private List<byte[]> Many(IReadOnlyList<ulong> addresses, int size)
    {
        var list = new List<byte[]>();
        foreach (var ten in addresses.Chunk(10))
        {
            var all = Connection.Use(s => s.PeekAbsoluteMulti(ten.Select(a => (a, size)).ToList()));
            for (var i = 0; i < ten.Length; i++) list.Add(all?.AsSpan(i * size, size).ToArray() ?? At(ten[i], size));
        }
        return list;
    }

    private static ulong[] Pointers(byte[] d) => Enumerable.Range(0, d.Length / 8).Select(i => BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(i * 8))).ToArray();
    private static bool Good(ulong p) => p >= 0x1000000;

    /// <summary>One step along six (or fewer) pointers at once; null when one of them leads nowhere.</summary>
    private ulong[]? Follow(ulong[] from, ulong offset)
    {
        var next = Many(from.Select(p => p + offset).ToList(), 8).Select(b => Pointers(b)[0]).ToArray();
        return next.All(Good) ? next : null;
    }

    public Task<List<PKM>> ReadParty(CancellationToken token) => EggMemory.Settled(() =>
    {
        var array = Walk(Save(0x808, 0x10, 0x20));
        if (array == 0) return null;
        // slots the game never used may not exist yet
        var members = Pointers(At(array, 6 * 8)).TakeWhile(Good).ToArray();
        if (members.Length == 0 || Follow(members, 0x20) is not { } core || Follow(core, 0x18) is not { } data) return null;
        var party = new List<PKM>();
        foreach (var d in Many(data.Select(p => p + 0x20).ToList(), EggMemory.Stored))
        {
            if (!EggMemory.Slot(d, 0, b => new PB8(b), out var pk)) return null;
            if (pk == null) break;
            party.Add(pk);
        }
        return party.Count > 0 ? party : null;
    }, "your party", token);

    public Task<PKM?[]> ReadBox(int box, CancellationToken token) => EggMemory.Settled(() =>
    {
        var list = Walk(Save(0xA0, 0x20 + 8 * box));
        if (list == 0) return null;
        var at = Pointers(At(list, 8))[0];
        if (!Good(at)) return null;
        var slots = Pointers(At(at + 0x20, 30 * 8));
        var used = Enumerable.Range(0, 30).Where(i => Good(slots[i])).ToList();
        var data = Many(used.Select(i => slots[i] + 0x20).ToList(), EggMemory.Stored);
        var result = new PKM?[30];
        for (var i = 0; i < used.Count; i++)
            if (!EggMemory.Slot(data[i], 0, b => new PB8(b), out result[used[i]])) return null;
        return result;
    }, $"box {box + 1}", token);

    /// <summary>Not known for this game: the program finds out from what it takes out of the open box.</summary>
    public Task<int?> CurrentBox(CancellationToken token) => Task.FromResult((int?)null);

    public Task<bool?> EggReady(CancellationToken token) => Task.FromResult<bool?>(null);

    public Task<bool> InOverworld(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var at = Walk(Offsets.SceneIDPointer.ToArray());
        return Task.FromResult(at != 0 && At(at, 1)[0] == BasePokeDataOffsetsBS.SceneID_Field);
    }

    public Task<bool> CheatIsWriting(CancellationToken token)
    {
        (Func<byte[]?>, Action<byte[]>) Place(IReadOnlyList<long> chain, int size)
        {
            var at = Walk(chain.ToArray());
            return (() => at == 0 ? null : At(at, size), b => Connection.Use(s => { s.PokeAbsolute(at, b); return true; }));
        }
        return EggMemory.Rewrites(new[] { Place(Offsets.EggSeedPointer, 8), Place(Offsets.EggStepPointer, 4) }, token);
    }

    private int _count;
    public void Hatched(PKM pk)
    {
        EncounterLog.AppendCsv(_c.Folder.EncounterLogFile, "BDSP", ++_count, pk, Log);
        OnEncountered(pk);
    }
    public void KeptShiny(PKM pk) => OnKept(pk);
}

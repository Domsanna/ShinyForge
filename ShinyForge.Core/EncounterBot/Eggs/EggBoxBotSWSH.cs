using PKHeX.Core;
using ShinyForge.Services;
using ShinyForge.Services.Extract;
using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>The egg box program for Sword / Shield, at the Route 5 Nursery, and the Alcremie forms bot, which moves Pokémon the same way.</summary>
public sealed class EggBoxBotSWSH : PokeRoutineExecutor8, IEggGame, IAlcremieGame
{
    private const uint BoxStart = 0x45075880;
    private const int Stride = 0x158, BoxSize = 30 * Stride;

    private readonly PokeBotHubConfig _c;
    private readonly EggInput _in;

    /// <param name="evolve">the Alcremie forms bot instead of the egg boxes</param>
    public EggBoxBotSWSH(PokeBotState cfg, PokeBotHub<PK8> hub, bool evolve = false) : base(cfg)
    {
        Forms = evolve ? hub.Config.SWSH_Alcremie : null;
        _c = hub.Config;
        _in = new EggInput(this, 0);
    }

    public string RunName { get; private set; } = "";
    public int Boxes => 32;
    public EggTimings Timings { get; } = new(Scroll: 260, OpenMenu: 1200, ToPokemon: 2600, ToBoxes: 2600, BoxMenu: 500, PickUp: 800, ChangeBox: 900, LeaveBoxes: 1500);
    public EggBoxSettings Settings => _c.SWSH_Eggs;
    public AlcremieSettings? Forms { get; }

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

    private byte[] Heap(uint at, int size) => Connection.Strict(s => s.Peek(at, size));

    // The party in the game's save data (behind the boxes) only changes when the game saves. The live one is an object of its own
    // (found in Sword 1.3.2, two ways to it): six pointers to Pokémon and how many are used.
    private static readonly (uint Root, uint Field)[] PartyPaths = { (0x28ED6C8, 0x390), (0x2961D08, 0x3D8) };
    private const int PartySlots = 0x58, PokemonData = 0x58, DataBehind = 0xD0;

    private byte[] At(ulong at, int size) => Connection.Strict(s => s.PeekAbsolute(at, size));

    public Task<List<PKM>> ReadParty(CancellationToken token) => EggMemory.Settled(() => PartyAt(PartyPaths[0]) ?? PartyAt(PartyPaths[1]), "your party", token);

    private List<PKM>? PartyAt((uint Root, uint Field) path)
    {
        // an address outside the heap means that this isn't the way to it (the game's memory starts far above 32 bits)
        static bool Bad(ulong p) => p >> 32 == 0 || p >> 40 != 0 || p % 8 != 0;
        var root = BitConverter.ToUInt64(Connection.Strict(s => s.PeekMain(path.Root, 8)));
        if (Bad(root)) return null;
        var at = BitConverter.ToUInt64(At(root + path.Field, 8));
        if (Bad(at)) return null;
        var slots = At(at + PartySlots, 6 * 8 + 4);
        var n = BitConverter.ToInt32(slots, 6 * 8);
        if (n is < 1 or > 6) return null;
        var party = new List<PKM>();
        for (var i = 0; i < n; i++)
        {
            var pokemon = BitConverter.ToUInt64(slots, 8 * i);
            if (Bad(pokemon)) return null;
            var d = At(pokemon, DataBehind + EggMemory.Stored);
            var data = BitConverter.ToUInt64(d, PokemonData);
            if (Bad(data)) return null;
            d = data == pokemon + DataBehind ? d[DataBehind..] : At(data, EggMemory.Stored);
            if (!EggMemory.Slot(d, 0, b => new PK8(b), out var pk) || pk == null) return null;
            party.Add(pk);
        }
        return party;
    }

    public Task<PKM?[]> ReadBox(int box, CancellationToken token) => EggMemory.Settled(() =>
    {
        var d = Heap(BoxStart + (uint)(box * BoxSize), BoxSize);
        var slots = new PKM?[30];
        for (var i = 0; i < 30; i++)
            if (!EggMemory.Slot(d, i * Stride, b => new PK8(b), out slots[i])) return null;
        return slots;
    }, $"box {box + 1}", token);

    public async Task GiveInBox(int box, int slot, PKM expected, int item, CancellationToken token)
    {
        var at = BoxStart + (uint)(box * BoxSize + slot * Stride);
        // read again right before writing: only this Pokémon, exactly as it is, with another item
        if ((await ReadBox(box, token).ConfigureAwait(false))[slot] is not PK8 pk || EggSession.Key(pk) != EggSession.Key(expected))
            throw new EggStopException($"Box {box + 1}, slot {slot + 1} doesn't hold the Milcery any more. Nothing was changed. Press Start again.");
        pk.HeldItem = item;
        pk.RefreshChecksum();
        var data = new byte[EggMemory.Stored];
        pk.WriteEncryptedDataStored(data);
        Connection.Poke(at, data);
        await EggInput.Wait(300, token).ConfigureAwait(false);
    }

    // 1.3.2: medicine, balls, battle items, berries, other items, (TMs), treasures - as in the save, entries of four bytes
    private const uint Bag = 0x45067A98;
    private static readonly (int Tab, int At, int Max)[] Pouches = { (0, 0, 60), (1, 0xF0, 30), (2, 0x168, 20), (3, 0x1B8, 80), (4, 0x2F8, 550), (6, 0xED8, 20) };

    public List<(int Item, int Count)>[] ReadBag()
    {
        var d = Heap(Bag, 0xED8 + 20 * 4);
        var tabs = Enumerable.Range(0, 9).Select(_ => new List<(int, int)>()).ToArray();
        foreach (var (tab, at, max) in Pouches)
            for (var i = 0; i < max; i++)
            {
                var v = BitConverter.ToUInt32(d, at + 4 * i);
                var (item, count) = ((int)(v & 0x7FFF), (int)(v >> 15 & 0x7FFF));
                if (item == 0) break;
                if (count > 0) tabs[tab].Add((item, count));
            }
        return tabs;
    }

    public async Task<bool> SetClock(DateTime local, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var to = new DateTimeOffset(local).ToUnixTimeSeconds();
        if (!Connection.Use(s => s.SetTime(to))) return false;
        await EggInput.Wait(500, token).ConfigureAwait(false);
        return Connection.Use(s => s.GetTime()) is { } now && Math.Abs(now - to) < 60;
    }

    public Task<int?> CurrentBox(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int box = Heap(PokeDataOffsets.CurrentBoxOffset, 1)[0];
        return Task.FromResult(box < Boxes ? box : (int?)null);
    }

    public Task<bool> InOverworld(CancellationToken token) => IsOnOverworld(_c, token);

    /// <summary>The Nursery's code runs once per step, so even with the cheat an egg only turns up after walking.</summary>
    public Task<bool?> EggReady(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult<bool?>(Heap(PokeDataOffsets.GetDaycareEggIsReadyOffset(SwordShieldDaycare.Route5), 1)[0] == 1);
    }

    // 1.3.2: "have 181 steps been walked?" in the Nursery's code (cmp w9, #0xB5), which the usual cheat replaces with nothing (nop)
    private const uint StepCheckSword = 0x1401594, StepCheckShield = 0x14015C4, Nop = 0xD503201F;

    private async Task<uint> Code(uint sword, uint shield, CancellationToken token)
    {
        var at = await Connection.GetTitleID(token).ConfigureAwait(false) == "0100ABF008968000" ? sword : shield;
        return BitConverter.ToUInt32(Connection.Strict(s => s.PeekMain(at, 4)));
    }

    private async Task<bool> StepCheckIsGone(CancellationToken token) => await Code(StepCheckSword, StepCheckShield, token).ConfigureAwait(false) == Nop;

    public async Task<bool> CheatIsWriting(CancellationToken token) => await StepCheckIsGone(token).ConfigureAwait(false) ||
        await EggMemory.Rewrites(new[] { SwordShieldDaycare.Route5, SwordShieldDaycare.WildArea }
            .SelectMany(d => new[] { (PokeDataOffsets.GetDaycareStepCounterOffset(d), 4), (PokeDataOffsets.GetDaycareEggIsReadyOffset(d), 1) })
            .Select(p => ((Func<byte[]?>)(() => Heap(p.Item1, p.Item2)), (Action<byte[]>)(b => Connection.Poke(p.Item1, b)))).ToList(), token).ConfigureAwait(false);

    /// <summary>
    /// Sys-EncounterBot's walk beside the Nursery's counter: up-left, then up-right a little longer. The counter holds the
    /// character in place, so it can go on for hours. B gets through what a hatching egg shows and never talks to anyone.
    /// </summary>
    public async Task WalkLap(CancellationToken token)
    {
        await _in.Walk(-19000, 19000, 500, token, B).ConfigureAwait(false);
        await _in.Walk(19000, 19000, 550, token, B).ConfigureAwait(false);
    }

    /// <summary>Up-right along the wall for longer than a lap ever goes left: the lady is in the way at the end of it.</summary>
    public Task BackToNursery(CancellationToken token) => _in.Walk(19000, 19000, 2000, token);

    private int _count;
    public void Hatched(PKM pk)
    {
        EncounterLog.AppendCsv(_c.Folder.EncounterLogFile, "SWSH", ++_count, pk, Log);
        OnEncountered(pk);
    }
    public void KeptShiny(PKM pk) => OnKept(pk);
}

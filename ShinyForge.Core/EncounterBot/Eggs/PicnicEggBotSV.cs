using System.ComponentModel;
using System.Diagnostics;
using PKHeX.Core;
using ShinyForge.Services;
using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>The Scarlet / Violet picnic egg bot's choices.</summary>
public sealed class PicnicEggSettings
{
    private const string Collecting = nameof(Collecting);
    public override string ToString() => "Picnic egg settings";

    [Category(Collecting), Description("Stop after this many eggs. 0 = go on until every box is full. Try 10 first.")]
    public int MaxEggs { get; set; }

    [Category(Collecting), Description("How long to wait for new eggs after the basket was emptied, in seconds. 1 is meant for the instant egg mod. Raise it if the basket is often still empty.")]
    public int WaitForEggs { get; set; } = 1;
}

/// <summary>
/// Scarlet / Violet with the instant egg mod: stands at a picnic's basket, takes the eggs out, closes the basket so the game fills
/// it again, and opens it once more, until every box is full or enough are there. The button order is EncounterBotEggSV's
/// (Eppin's SysBot fork). It writes nothing to the game's memory, and hatches, releases and saves nothing.
/// </summary>
public class PicnicEggBotSV : PokeRoutineExecutorBase
{
    // game update 4.0.0; the same places the trade bot and Extract Pokémon use
    private static readonly long[] BoxStart = { 0x47350D8, 0xD8, 0x8, 0xB8, 0x30, 0x9D0, 0x0 };
    private static readonly long[] MyStatus = { 0x47350D8, 0xD8, 0x8, 0xB8, 0x0, 0x40 };
    private const int BoxCount = 32, Slots = 30, Stride = 0x158;
    /// <summary>A basket holds this many eggs.</summary>
    private const int Basket = 10;
    /// <summary>So many A presses in a row without a new egg: the basket is empty.</summary>
    private const int EmptyAfter = 15;

    protected readonly PokeBotHubConfig _c;
    private readonly PKM?[][] _boxes = Enumerable.Range(0, BoxCount).Select(_ => new PKM?[Slots]).ToArray();
    private EggSession _s = null!;

    // what the Shiny Minior bot does differently
    /// <summary>Keeps this bot's unfinished run apart from the other's.</summary>
    protected virtual string RunName => "";
    protected virtual int MaxEggs => Math.Max(0, _c.SV_Eggs.MaxEggs);
    protected virtual int WaitForEggs => _c.SV_Eggs.WaitForEggs;
    /// <summary>Everything the bot looks for is in the boxes.</summary>
    protected virtual bool FoundAll => false;
    protected virtual void BeforeCollecting() { }
    protected virtual void NoteEgg(PKM egg, int box, int slot)
    {
        if (egg.IsShiny) Log($"A SHINY egg: {SpeciesName.GetSpeciesName(egg.Species, (int)LanguageID.English)} in box {box + 1}, slot {slot + 1}.");
    }

    /// <summary>Added to the line that comes every minute.</summary>
    protected virtual string Progress(int eggs) => "";
    /// <summary>What the bot did; also says whether the run is over (else the next Start goes on with it).</summary>
    protected virtual (string Text, bool Over) Finish(int eggs)
    {
        var shiny = Mine().Count(p => p.IsShiny);
        return ($"Finished: {eggs} eggs collected{(shiny > 0 ? $", {shiny} of them shiny" : "")}. The game is NOT saved yet: end the picnic and save it yourself.", true);
    }

    /// <summary>The find was announced already, so the end isn't announced again.</summary>
    protected bool Announced;
    protected void SaveRun() => _s.Save();

    public PicnicEggBotSV(PokeBotState cfg, PokeBotHubConfig config) : base(cfg) => _c = config;

    public override async Task MainLoop(CancellationToken token)
    {
        try
        {
            Connection.Use(s => s.NoDelay = true);      // a release must not wait for the press before it to be confirmed
            await DetachController(token).ConfigureAwait(false);
            await SetDeviceType(HidDeviceType.FullKey3, token).ConfigureAwait(false);
            Config.IterateNextRoutine();
            var sav = Trainer();
            InitSaveData(sav);
            _s = EggSession.Open($"{await Connection.GetTitleID(token).ConfigureAwait(false)}-{sav.TID16:00000}{sav.SID16:00000}{RunName}");
            var summary = await Run(token).ConfigureAwait(false);
            Log(summary);
            if (!Announced) OnDone(summary);
        }
        finally
        {
            try { await HardStop().ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or ObjectDisposedException) { }
        }
    }

    public override Task HardStop() => DetachController(CancellationToken.None);

    private async Task<string> Run(CancellationToken token)
    {
        await ReadBoxes(token).ConfigureAwait(false);
        if (Full && !FoundAll) throw new EggStopException("Every box is full already, so there's no room for eggs. Free some boxes, then press Start.");
        // a stopped run whose eggs are all gone (hatched and released, closed without saving...) is over
        if (_s.Before.Count > 0 && Count == 0) _s.Restart();
        if (_s.Before.Count == 0)
        {
            _s.Before = _boxes.SelectMany(b => b).OfType<PKM>().Select(EggSession.Key).ToHashSet();
            Log($"{_s.Before.Count} Pokémon and eggs are in your boxes already. They stay as they are.");
            _s.Before.Add(0);       // no Pokémon: marks a run that began with empty boxes
            _s.Save();
        }
        else Log($"Going on collecting: {Count} eggs so far.");
        BeforeCollecting();
        await Collect(token).ConfigureAwait(false);
        var (text, over) = Finish(_s.Collected);
        _s.Done = over;
        _s.Save();
        return text;
    }

    private async Task Collect(CancellationToken token)
    {
        var max = MaxEggs;
        var refill = Math.Clamp(WaitForEggs, 1, 600) * 1000;
        var input = new EggInput(this, _c.Timings.KeypressTime);
        Log($"Checking the basket until {(max > 0 ? $"there are {max} eggs" : "every box is full")}.");
        var (start, count) = (Count, Count);
        int? filling = null;        // the box the game puts the eggs in: the one that's open in the PC, so not always the first with room
        var (all, quiet, said, saidCount) = (Stopwatch.StartNew(), Stopwatch.StartNew(), Stopwatch.StartNew(), count);
        // two full tries, however long one takes, and at least half a minute
        var patience = TimeSpan.FromMilliseconds((30_000 + 2 * refill) * EggInput.Speed);
        var emptyBaskets = 0;
        bool Enough() => max > 0 && count >= max || FoundAll || Full;
        async Task<int> NewEggs()
        {
            var n = 0;
            if (filling is { } f)
            {
                _boxes[f] = await ReadBox(f, token).ConfigureAwait(false);
                n = NoteEggs(f);
            }
            else
            {
                await ReadBoxes(token).ConfigureAwait(false);
                for (var b = 0; b < BoxCount; b++)
                    if (NoteEggs(b) is > 0 and var here) (n, filling) = (n + here, b);
            }
            if (filling is { } full && _boxes[full].All(p => p != null)) filling = null;
            return n;
        }
        while (!Enough())
        {
            var (taken, nothing) = (0, 0);
            while (taken < Basket && nothing < EmptyAfter && !Enough())
            {
                await input.Press(A, 100, token).ConfigureAwait(false);
                var now = await NewEggs().ConfigureAwait(false);
                if (now == 0) { nothing++; continue; }
                (taken, nothing, count) = (taken + now, 0, count + now);
            }
            if (taken == 0 && filling != null)
            {
                // before the basket counts as empty: the game may have gone on to another box
                filling = null;
                taken = await NewEggs().ConfigureAwait(false);
                count += taken;
            }
            if (taken > 0) { (_s.Collected, emptyBaskets) = (count, 0); quiet.Restart(); _s.Save(); }
            else emptyBaskets++;
            // B ends the talk and closes the basket; only then the game puts new eggs in it
            await input.Press(B, 50, token, 20).ConfigureAwait(false);
            if (Enough()) break;
            if (emptyBaskets >= 2 && quiet.Elapsed > patience)
                throw new EggStopException($"No egg came in for a while ({count} collected so far). Check that the instant egg mod is on the SD card, that the picnic is open, that you stand " +
                    "right in front of the basket, that two Pokémon in your party can have an egg together, and that Send to Boxes is Automatic in the game's options. " +
                    "Then press Start: it goes on from here.");
            if (said.Elapsed > TimeSpan.FromMinutes(1))
            {
                Log($"{count} eggs collected ({count - saidCount} in the last minute).{Progress(count)}");
                saidCount = count;
                said.Restart();
            }
            await EggInput.Wait(refill, token).ConfigureAwait(false);
        }
        _s.Collected = count;
        _s.Save();
        if (!FoundAll) Log(max > 0 && count >= max ? $"{count} eggs collected, as set." : $"Every box is full: {count} eggs collected.");
        if (count > start) Log($"That took {all.Elapsed.TotalSeconds / (count - start):0.0} seconds per egg.");
    }

    private bool Full => _boxes.All(b => b.All(p => p != null));
    /// <summary>Everything in the boxes, with its box and slot (from 0).</summary>
    protected IEnumerable<(PKM Pk, int Box, int Slot)> InBoxes() =>
        _boxes.SelectMany((b, box) => b.Select((p, slot) => (p, box, slot))).Where(x => x.p != null).Select(x => (x.p!, x.box, x.slot));
    protected IEnumerable<PKM> Mine() => _boxes.SelectMany(b => b).OfType<PKM>().Where(_s.IsMine);
    private int Count => Mine().Count();

    /// <summary>Notes the new eggs in a box and says how many there are.</summary>
    private int NoteEggs(int box)
    {
        var n = 0;
        for (var i = 0; i < Slots; i++)
        {
            if (_boxes[box][i] is not { IsEgg: true } egg || _s.Before.Contains(EggSession.Key(egg)) || !_s.Mine.Add(EggSession.Key(egg))) continue;
            n++;
            NoteEgg(egg, box, i);
        }
        return n;
    }

    // ---------------------------------------------------------------- memory
    private SAV9SV Trainer()
    {
        var sav = new SAV9SV();
        var at = Connection.Use(s => SwitchEncounters.Walk(s, MyStatus));
        if (at != 0) Connection.Strict(s => s.PeekAbsolute(at, 0x68)).AsSpan(0, Math.Min(0x68, sav.MyStatus.Data.Length)).CopyTo(sav.MyStatus.Data);
        if (at == 0 || string.IsNullOrWhiteSpace(sav.OT) || sav.OT.Length > 12 || sav.OT.Any(char.IsControl))
            throw new EggStopException("Couldn't find your trainer in the game's memory. Load your save and start a picnic first.");
        return sav;
    }

    private async Task ReadBoxes(CancellationToken token)
    {
        for (var b = 0; b < BoxCount; b++) _boxes[b] = await ReadBox(b, token).ConfigureAwait(false);
    }

    /// <summary>One box in one read of 0x2850 bytes (more than 0x4000 at once can freeze sys-botbase).</summary>
    private Task<PKM?[]> ReadBox(int box, CancellationToken token) => EggMemory.Settled(() =>
    {
        var at = Connection.Use(s => SwitchEncounters.Walk(s, BoxStart));
        if (at == 0) return null;
        var d = Connection.Strict(s => s.PeekAbsolute(at + (ulong)(box * Slots * Stride), Slots * Stride));
        var result = new PKM?[Slots];
        for (var i = 0; i < Slots; i++)
            if (!EggMemory.Slot(d, i * Stride, b => new PK9(b), out result[i])) return null;
        return result;
    }, $"box {box + 1}", token);
}

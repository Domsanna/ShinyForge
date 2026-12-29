using System.Diagnostics;
using PKHeX.Core;
using ShinyForge.Services;
using static ShinyForge.EncounterBot.SwitchButton;

namespace ShinyForge.EncounterBot;

/// <summary>
/// Shiny Antique Sinistea from a Crown Tundra den (Sword / Shield 1.3.2). The den's seed says which day is shiny; the days are
/// skipped with the Switch's clock over WiFi. Three days before it the game is saved, and the last three days are repeated until
/// the raid is an Antique one. Then the game is saved again, and the raid is fought until the Pokémon is caught.
/// Skipping by clock and reading the dens: after Koi-3088's DenBot (ForkBot.NET, AGPL-3.0).
/// </summary>
public sealed class AntiqueDenBot : PokeRoutineExecutor8
{
    private const long DaySeconds = 86_400;
    private readonly PokeBotHubConfig _c;
    private readonly EggInput _in;
    private readonly EggBoxBotSWSH _boxes;      // knows where the party and the boxes are
    private AntiqueDenSession _s = null!;
    private long _time;
    private int _slips, _passed;
    private bool _clockWorks;
    /// <summary>The save to go back to was made or found in this run. If it's gone then, something else saves the game meanwhile.</summary>
    private bool _saveSeen;

    public AntiqueDenBot(PokeBotState cfg, PokeBotHub<PK8> hub) : base(cfg)
    {
        _c = hub.Config;
        _in = new EggInput(this, 0);
        _boxes = new EggBoxBotSWSH(cfg, hub);
    }

    private AntiqueDenSettings Settings => _c.SWSH_AntiqueDen;
    /// <summary>One raid rolled three days ahead = one encounter.</summary>
    public override bool CountsItself => true;

    public override async Task MainLoop(CancellationToken token)
    {
        var goal = Math.Max(1, Settings.HowMany);
        try
        {
            Connection.Use(s => s.NoDelay = true);
            if (Connection.Use(s => s.Version()) is { } v && !SysBotBaseInstaller.IsCpp(v))
                throw new InvalidOperationException($"This bot changes the Switch's clock, which needs sys-botbase 3 or newer. Your Switch has {v}.");
            await InitializeHardware(Settings, token).ConfigureAwait(false);
            Config.IterateNextRoutine();
            var sav = await IdentifyTrainer(token).ConfigureAwait(false);
            _s = AntiqueDenSession.Open($"{await Connection.GetTitleID(token).ConfigureAwait(false)}-{sav.TID16:00000}{sav.SID16:00000}");
            _time = Connection.Use(s => s.GetTime()) ?? throw new InvalidOperationException(ClockHelp);
            if (_s.Caught > 0 || _s.SavedSeed != 0) Log($"Going on with the hunt: {_s.Caught} of {goal} caught.");

            if (_s.InRaid) await FinishRaid(token).ConfigureAwait(false);
            else
            {
                await ToField(token).ConfigureAwait(false);
                await CheckPlace(token).ConfigureAwait(false);
            }
            while (_s.Caught < goal)
            {
                if (!await FindRaid(token).ConfigureAwait(false)) continue;
                if (!Settings.FightAndCatch)
                {
                    var ready = $"A shiny Antique {AntiqueDens.Antique(Den())} raid is in front of you and the game is saved. Catch it, then press Start again ({_s.Caught} of {goal} caught).";
                    Log(ready);
                    OnDone(ready);
                    return;
                }
                await FinishRaid(token).ConfigureAwait(false);
            }
            _s.Done = true;
            _s.Save();
            var summary = $"Finished: {_s.Caught} shiny Antique {(_s.Caught == 1 ? "Pokémon" : "ones")} caught, and the game is saved.";
            Log(summary);
            OnDone(summary);
        }
        finally
        {
            try
            {
                Connection.Use(s => s.SetTime(DateTimeOffset.Now.ToUnixTimeSeconds()));
                await HardStop().ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or ObjectDisposedException) { }
        }
    }

    public override async Task HardStop() => await CleanExit(Settings, CancellationToken.None).ConfigureAwait(false);

    private const string ClockHelp = "The Switch's clock couldn't be changed. Turn on Synchronize Clock via Internet in System Settings > System > Date and Time, " +
                                     "and connect the Switch to the internet. Then press Start again.";

    // ------------------------------------------------------------------ memory
    private DenState Den() => Den(Settings.Den);
    private DenState Den(AntiqueDenPlace p) => DenState.From(Connection.Strict(s => s.Peek(AntiqueDens.Offset(p), DenState.Size)));
    private Dictionary<AntiqueDenPlace, DenState> AllDens() => Enum.GetValues<AntiqueDenPlace>().ToDictionary(p => p, Den);
    private Task<bool> InField(CancellationToken token) => IsOnOverworld(_c, token);

    /// <summary>Every shiny Antique one in the party and the boxes.</summary>
    private async Task<List<PKM>> Antiques(CancellationToken token)
    {
        var all = (await _boxes.ReadParty(token).ConfigureAwait(false)).ToList();
        for (var i = 0; i < _boxes.Boxes; i++) all.AddRange((await _boxes.ReadBox(i, token).ConfigureAwait(false)).OfType<PKM>());
        return all.Where(p => p.IsShiny && AntiqueDens.IsAntique(p)).ToList();
    }

    // ------------------------------------------------------------------ the field, saving, restarting
    /// <summary>
    /// Closes whatever is open. Only B, and now and then A for "Stop searching?" and "Quit?": seven times B gets out of every menu
    /// before that. A battle is fought to its end when <paramref name="fight"/> is set.
    /// </summary>
    private async Task ToField(CancellationToken token, bool fight = false)
    {
        for (var i = 1; i <= 60; i++)
        {
            if (await InField(token).ConfigureAwait(false))
            {
                await EggInput.Wait(600, token).ConfigureAwait(false);
                if (await InField(token).ConfigureAwait(false)) return;
            }
            if (await IsInBattle(token).ConfigureAwait(false) && fight)
            {
                await Battle(token).ConfigureAwait(false);
                return;
            }
            if (await IsInBattle(token).ConfigureAwait(false)) throw new InvalidOperationException("The game is in a battle. Finish it, stand in front of the den and press Start again.");
            await _in.Press(i % 8 == 0 ? A : B, 900, token).ConfigureAwait(false);
        }
        throw new InvalidOperationException("The bot couldn't get back to the overworld. Stand in front of the den and press Start again.");
    }

    private async Task SaveGame(CancellationToken token)
    {
        for (var i = 0; i < 3; i++)
        {
            await ToField(token).ConfigureAwait(false);
            await _in.Press(X, 1800, token).ConfigureAwait(false);
            if (await InField(token).ConfigureAwait(false)) continue;      // the menu didn't open
            await _in.Press(R, 2000, token).ConfigureAwait(false);
            await _in.Press(A, 4500, token).ConfigureAwait(false);
            for (var j = 0; j < 20 && !await InField(token).ConfigureAwait(false); j++) await EggInput.Wait(500, token).ConfigureAwait(false);
            if (await InField(token).ConfigureAwait(false)) return;
        }
        throw new InvalidOperationException("The game couldn't be saved. Stand in front of the den and press Start again.");
    }

    /// <summary>Whether a game is running, as the Switch itself says.</summary>
    private Task<bool> Running(CancellationToken token) => GameRuns(token);

    /// <summary>Waits until the player can walk, and looks often: an A that's pressed later would already do something there.</summary>
    private async Task<bool> FieldWithin(int ms, CancellationToken token)
    {
        for (var i = 0; i < ms; i += 100)
        {
            if (await InField(token).ConfigureAwait(false)) return true;
            await EggInput.Wait(100, token).ConfigureAwait(false);
        }
        return await InField(token).ConfigureAwait(false);
    }

    /// <summary>Closes the game without saving and loads the last save, with the clock back at the time it was made.</summary>
    private async Task Reload(CancellationToken token)
    {
        await QuitGame(token).ConfigureAwait(false);
        SetClock(_s.SavedTime);
        await LoadGame(token).ConfigureAwait(false);
    }

    /// <summary>
    /// Closes the game, and goes on only once it's closed. On a real Switch (2026-12-29) the game stayed open: X opened its menu,
    /// and every A after that did something in the Bag. The first press after the controller connects can get lost, so that's a B
    /// now. When X takes the player out of the overworld, HOME didn't arrive, and A isn't pressed.
    /// </summary>
    private async Task QuitGame(CancellationToken token)
    {
        for (var i = 0; i < 6; i++)
        {
            if (!await Running(token).ConfigureAwait(false)) return;
            await ToField(token).ConfigureAwait(false);
            await _in.Press(B, 700, token).ConfigureAwait(false);
            await _in.Press(HOME, 2000 + _c.Timings.ExtraTimeReturnHome, token).ConfigureAwait(false);
            var still = await InField(token).ConfigureAwait(false);     // the game is only paused, so this doesn't change on the HOME menu
            await _in.Press(X, 1800, token).ConfigureAwait(false);
            if (still && !await InField(token).ConfigureAwait(false))
            {
                Log("The HOME button didn't work. Closing the menu and trying again.");
                continue;
            }
            await _in.Press(A, 1000, token).ConfigureAwait(false);
            for (var j = 0; j < 40; j++)
            {
                if (!await Running(token).ConfigureAwait(false))
                {
                    await EggInput.Wait(2500 + _c.Timings.ExtraTimeCloseGame, token).ConfigureAwait(false);
                    return;
                }
                await EggInput.Wait(500, token).ConfigureAwait(false);
            }
            Log("The game is still open. Trying to close it again.");
        }
        throw new InvalidOperationException("The bot couldn't close the game. Close it yourself without saving, open it, load your save and press Start again: the hunt goes on where it was.");
    }

    /// <summary>Opens the closed game and loads the save. Never A twice in a row once it runs: B closes what an A too many opened.</summary>
    private async Task LoadGame(CancellationToken token)
    {
        const string help = "The game didn't load again. Open it, load your save and press Start again: the hunt goes on where it was.";
        await OpenClosedGame(_c.Timings, token, b => _in.Press(b, 0, token)).ConfigureAwait(false);
        var there = await FieldWithin(12_000 + _c.Timings.ExtraTimeLoadGame, token).ConfigureAwait(false);
        for (var i = 0; i < 120 && !there; i++)
        {
            await _in.Press(i % 2 == 0 ? A : B, 0, token).ConfigureAwait(false);
            there = await FieldWithin(1000, token).ConfigureAwait(false);
        }
        if (!there) throw new InvalidOperationException(help);
        await ToField(token).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ days
    private void SetClock(long to)
    {
        for (var i = 0; !Connection.Use(s => s.SetTime(to)); i++)
        {
            Connection.Use(s => s.GetTime() ?? throw new IOException("The Switch doesn't answer."));     // a dropped connection isn't a refused clock
            if (i == 2) throw new InvalidOperationException(ClockHelp);
        }
        _time = to;
    }

    private static readonly long Zone = (long)TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now).TotalSeconds;

    /// <summary>Noon of the next day, so that midnight never comes by itself and each step is one day. Past 2059 it starts over in 2001.</summary>
    private static long NextNoon(long t)
    {
        var next = ((t + Zone) / DaySeconds + 1) * DaySeconds + DaySeconds / 2 - Zone;
        return DateTimeOffset.FromUnixTimeSeconds(next).Year < 2059 ? next : new DateTimeOffset(2001, 1, 1, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
    }

    /// <summary>
    /// One day further: the den's new seed, and whether the game took its time. On a real Switch the days didn't count right after
    /// a Wishing Piece, and later all at once and more than were skipped (2026-12-23). So a den that doesn't follow gets time
    /// before the next day, instead of more days that would all be counted later.
    /// </summary>
    private async Task<(ulong Seed, bool Late)> NextDay(ulong seed, CancellationToken token)
    {
        async Task<bool> Changes(int times, int wait, bool press)
        {
            for (var i = 0; i < times; i++)
            {
                if (press) await _in.Press(B, wait, token).ConfigureAwait(false);
                else await EggInput.Wait(wait, token).ConfigureAwait(false);
                if (Den().Seed != seed) return true;
            }
            return false;
        }

        var start = _time;
        for (var i = 0; i < 5; i++)
        {
            token.ThrowIfCancellationRequested();
            SetClock(NextNoon(_time));
            var moved = await Changes(25, 120, false).ConfigureAwait(false);
            var late = i > 0 || !moved;
            if (!moved)
            {
                if (i == 0) Log("The den doesn't follow the clock yet. Giving the game some time.");
                moved = await Changes(10, 900, true).ConfigureAwait(false);
            }
            if (!moved && i > 0)
            {
                // the real run's days were counted some time after the clock had gone back
                var day = _time;
                SetClock(start - DaySeconds);
                moved = await Changes(40, 120, false).ConfigureAwait(false);
                _time = day;
            }
            if (!moved) continue;
            _clockWorks = true;
            return (late ? await Settled(token).ConfigureAwait(false) : Den().Seed, late);
        }
        throw new InvalidOperationException(_clockWorks
            ? "The den stopped following the days, though the Switch's clock works. Open and close the game's menu, stand in front of the den and press Start again. If it happens again, please report it with the log."
            : "The den doesn't change when the day does. " + ClockHelp);
    }

    /// <summary>The den's seed once it has stayed the same for a while: days that are counted late come one after the other.</summary>
    private async Task<ulong> Settled(CancellationToken token)
    {
        var seed = Den().Seed;
        for (var (same, all) = (0, 0); same < 12 && all < 200; all++)
        {
            await EggInput.Wait(150, token).ConfigureAwait(false);
            var now = Den().Seed;
            same = now == seed ? same + 1 : 0;
            seed = now;
        }
        return seed;
    }

    /// <summary>
    /// Goes on day by day until the den has this seed. Each day is seen in the den before the next one. False = the game counted
    /// more days than were skipped, and the den is past it.
    /// </summary>
    private async Task<bool> SkipTo(ulong target, int days, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var (seed, left, total) = (Den().Seed, days, days);
        while (left > 0)
        {
            (seed, _) = await NextDay(seed, token).ConfigureAwait(false);
            var before = left;
            left = AntiqueDens.DaysBetween(seed, target, left);
            if (left == 0 && await Settled(token).ConfigureAwait(false) != target) left = -1;
            if (left < 0) return false;
            if (left > 0 && left / 250 != before / 250)
                Log($"{left:N0} days to go, about {Math.Max(1, clock.Elapsed.TotalMinutes / (total - left) * left):0} minutes.");
        }
        return true;
    }

    /// <summary>The den went past the day it should stop at. Once can happen; again and again it would never stop at the right one.</summary>
    private void Passed(string next)
    {
        Log("The game counted more days than the bot skipped. " + next);
        if (++_passed >= 6)
            throw new InvalidOperationException("The game keeps counting more days than the bot skips, so it can't stop at the shiny raid. Leave the Switch alone while the bot runs. If it happens again, please report it with the log.");
    }

    // ------------------------------------------------------------------ the den
    /// <summary>
    /// One day further, the den has Watts to collect: that shows that the clock works and which den this is, before hours of
    /// skipping. A den without a beam gets a Wishing Piece instead.
    /// </summary>
    private async Task CheckPlace(CancellationToken token)
    {
        var den = Den();
        // a save to go back to is from this hunt: the place was checked then
        if (_s.SavedSeed != 0 && AntiqueDens.DaysBetween(_s.SavedSeed, den.Seed, AntiqueDens.Locked) >= 0) return;
        _s.Forget();
        Log("Going one day ahead to check the Switch's clock and the den.");
        await NextDay(den.Seed, token).ConfigureAwait(false);
        if (Den().Active) await CollectWatts(token).ConfigureAwait(false);
    }

    /// <summary>Collects the den's Watts. The one of the three dens that changes is the one in front of the player.</summary>
    private async Task CollectWatts(CancellationToken token)
    {
        await ToField(token).ConfigureAwait(false);
        var was = AllDens();
        if (was[Settings.Den].WattsTaken) return;
        for (var i = 0; i < 4; i++)
        {
            await _in.Press(A, 1100, token).ConfigureAwait(false);
            var taken = AllDens().Where(d => d.Value.WattsTaken && !was[d.Key].WattsTaken).Select(d => (AntiqueDenPlace?)d.Key).FirstOrDefault();
            if (taken is not { } here) continue;
            await ToField(token).ConfigureAwait(false);
            if (here != Settings.Den) Log($"This is the den at {AntiqueDens.Name(here)}, not the one at {AntiqueDens.Name(Settings.Den)}. Using this one.");
            Settings.Den = here;
            return;
        }
        await ToField(token).ConfigureAwait(false);
        throw new InvalidOperationException($"You aren't in front of the den at {AntiqueDens.Name(Settings.Den)}, or its Watts couldn't be collected. " +
                                            "Stand right in front of it and press Start again. The guide shows where the three dens are.");
    }

    /// <summary>A beam for a den without one. The game saves by itself. False = it didn't work (no Wishing Piece?).</summary>
    private async Task<bool> ThrowWishingPiece(CancellationToken token)
    {
        if (!Settings.UseWishingPieces) return false;
        await ToField(token).ConfigureAwait(false);
        Log("The den has no beam: throwing in a Wishing Piece.");
        var was = AllDens();
        for (var i = 0; i < 8; i++)
        {
            await _in.Press(A, 1300, token).ConfigureAwait(false);
            var lit = AllDens().Where(d => d.Value.Active && !was[d.Key].Active).Select(d => (AntiqueDenPlace?)d.Key).FirstOrDefault();
            if (lit is not { } here) continue;
            await EggInput.Wait(3000, token).ConfigureAwait(false);
            await ToField(token).ConfigureAwait(false);
            Settings.Den = here;
            _s.Forget();
            _s.Save();
            // before the days are counted out: does the den follow the clock again?
            await NextDay(Den().Seed, token).ConfigureAwait(false);
            return true;
        }
        await ToField(token).ConfigureAwait(false);
        return false;
    }

    /// <summary>
    /// Goes to the next shiny raid and repeats the last three days until it's an Antique one, then saves in front of it.
    /// False = something changed (a new seed): look again.
    /// </summary>
    private async Task<bool> FindRaid(CancellationToken token)
    {
        var den = Den();
        if (_s.SavedSeed == 0 || AntiqueDens.DaysBetween(_s.SavedSeed, den.Seed, AntiqueDens.Locked) < 0)
        {
            _s.Forget();
            if (!den.Active)
            {
                if (await ThrowWishingPiece(token).ConfigureAwait(false)) return false;
                Log("The den has no beam and got no Wishing Piece. Going on: it can light up by itself.");
            }
            var days = AntiqueDens.DaysToShiny(den.Seed, AntiqueDens.Locked);
            _s.Target = AntiqueDens.Later(den.Seed, days);
            Log($"The next shiny raid at {AntiqueDens.Name(Settings.Den)} is {days:N0} days away. Skipping to three days before it.");
            var stop = AntiqueDens.Later(_s.Target, -AntiqueDens.Locked);
            if (!await SkipTo(stop, days - AntiqueDens.Locked, token).ConfigureAwait(false))
            {
                Passed("Looking for the next shiny raid.");
                return false;
            }
            await SaveGame(token).ConfigureAwait(false);
            if (Den().Seed != stop) throw new InvalidOperationException("The day changed while the game was being saved. Press Start again.");
            (_s.SavedSeed, _s.SavedTime) = (stop, _time);
            _s.Save();
            _saveSeen = true;
            _passed = 0;
            Log("Three days before the shiny raid, and saved. Now rolling for the Antique Form.");
        }
        else if (den.Seed != _s.SavedSeed && !await BackToSave(token).ConfigureAwait(false)) return false;

        var seen = new HashSet<(int, int, int)>();
        var dark = 0;
        for (var n = 1; ; n++)
        {
            if (!await SkipTo(_s.Target, AntiqueDens.Locked, token).ConfigureAwait(false))
            {
                Passed("Going back to the save.");
                if (!await BackToSave(token).ConfigureAwait(false)) return false;
                continue;
            }
            _passed = 0;
            den = Den();
            OnCounted();
            var antique = AntiqueDens.Antique(den);
            if (Wanted(antique))
            {
                Log($"Raid {n}: shiny Antique {antique}, {den.Stars + 1} stars! Saving in front of it.");
                await CollectWatts(token).ConfigureAwait(false);
                await SaveGame(token).ConfigureAwait(false);
                _s.Before = (await Antiques(token).ConfigureAwait(false)).Select(EggSession.Key).ToHashSet();
                (_s.SavedSeed, _s.SavedTime, _s.InRaid) = (den.Seed, _time, true);
                _s.Save();
                _saveSeen = true;
                return true;
            }
            dark = den.Active ? 0 : dark + 1;
            seen.Add((den.Stars, den.Roll, den.Type));
            Log($"Raid {n}: " + (den.Active ? $"{den.Stars + 1} stars, {(den.Rare ? "purple beam" : "normal beam")}, not Antique." : "the den has no beam."));
            if (n == 8 && seen.Count == 1 && dark == 0)
                throw new InvalidOperationException("The game makes the same raid every time, so rolling for the Antique Form doesn't work here. Please report this with the log.");
            if (!await BackToSave(token).ConfigureAwait(false)) return false;
            if (dark < 12) continue;
            // the den stays dark: a new beam means a new seed, so a new shiny day has to be found
            if (await ThrowWishingPiece(token).ConfigureAwait(false)) return false;
            throw new InvalidOperationException("The den doesn't light up. Get a Wishing Piece (they're sold for Watts in the Wild Area), then press Start again.");
        }
    }

    /// <summary>Restarts from the bot's save. False = the save is from an earlier run and isn't there any more: the hunt starts over from here.</summary>
    private async Task<bool> BackToSave(CancellationToken token)
    {
        await Reload(token).ConfigureAwait(false);
        if (Den().Seed == _s.SavedSeed) return _saveSeen = true;
        // once can be bad luck; twice means that the save isn't the bot's
        Log("The save isn't where the bot saved. Trying once more.");
        if (++_slips < 2) { await Reload(token).ConfigureAwait(false); if (Den().Seed == _s.SavedSeed) return _saveSeen = true; }
        if (!_saveSeen)
        {
            await StartOver(token).ConfigureAwait(false);
            return false;
        }
        _s.Forget();
        _s.Save();
        throw new InvalidOperationException("The game was saved by something else than the bot. Turn Autosave off in the game's options, then press Start again.");
    }

    /// <summary>Another bot or the player saved since the last run (2026-12-29: the egg bot). That raid is gone, so the next one is looked for.</summary>
    private async Task StartOver(CancellationToken token, string why = "The raid from the last run isn't in your save any more: the game was saved since.")
    {
        Log(why + " Looking for the next shiny raid.");
        _s.Forget();
        _s.Save();
        _slips = 0;
        await ToField(token).ConfigureAwait(false);
        await CheckPlace(token).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ the raid
    /// <summary>
    /// Fights the saved raid until the Pokémon is caught. A lost raid or a failed catch starts over from the save. Also returns
    /// when the raid is from an earlier run and isn't in the save any more.
    /// </summary>
    private async Task FinishRaid(CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            // the connection dropped or the bot was stopped in the raid, or a menu is open
            await ToField(token, fight: true).ConfigureAwait(false);
            if (await CountCatch(token).ConfigureAwait(false)) return;
            var den = Den();
            var ready = den.Active && den.Seed == _s.SavedSeed && AntiqueDens.Antique(den) != Species.None;
            if (!ready)
            {
                Log("Not caught. Going back to the save in front of the raid.");
                var earlier = !_saveSeen;
                if (!await BackToSave(token).ConfigureAwait(false)) return;
                den = Den();
                if (!den.Active || AntiqueDens.Antique(den) == Species.None)
                {
                    if (earlier)
                    {
                        await StartOver(token).ConfigureAwait(false);
                        return;
                    }
                    _s.Forget();
                    _s.Save();
                    throw new InvalidOperationException("The shiny raid isn't in the save any more. Turn Autosave off in the game's options, then press Start again.");
                }
            }
            if (!Wanted(AntiqueDens.Antique(den)))
            {
                await StartOver(token, $"The raid from the last run is a {AntiqueDens.Antique(den)}, and Polteageist Too is off.").ConfigureAwait(false);
                return;
            }
            if (!Settings.FightAndCatch) return;
            if (attempt == 10)
                throw new InvalidOperationException("The raid couldn't be won and caught in 10 tries. It's saved in front of you: put a stronger Pokémon first in your party, or catch it yourself, then press Start again.");
            Log($"Starting the raid{(attempt > 0 ? $" (try {attempt + 1})" : "")}.");
            if (await EnterRaid(attempt % 2 == 1, token).ConfigureAwait(false)) await Battle(token).ConfigureAwait(false);
            else await ToField(token).ConfigureAwait(false);
        }
    }

    /// <summary>Into the raid with the computer's trainers: Don't Invite Others, or (every second try) Invite Others and Ready.</summary>
    private async Task<bool> EnterRaid(bool invite, CancellationToken token)
    {
        await ToField(token).ConfigureAwait(false);
        for (var i = 0; i < 3 && await InField(token).ConfigureAwait(false); i++) await _in.Press(A, 4500, token).ConfigureAwait(false);
        if (await InField(token).ConfigureAwait(false)) return false;
        if (invite)
        {
            await _in.Press(A, 6000, token).ConfigureAwait(false);
            await _in.Press(DUP, 800, token).ConfigureAwait(false);
        }
        else await _in.Press(DDOWN, 600, token).ConfigureAwait(false);
        for (var i = 0; i < 40; i++)
        {
            if (await IsInBattle(token).ConfigureAwait(false)) return true;
            if (i > 2 && await InField(token).ConfigureAwait(false)) return false;
            await _in.Press(A, 1400, token).ConfigureAwait(false);
        }
        return await IsInBattle(token).ConfigureAwait(false);
    }

    /// <summary>
    /// All four moves are used in turn: when the battle asks for a choice, the next one is picked (<see cref="ChooseMove"/>). Else A
    /// goes on, catches and picks the ball. When the choice is never seen, another move is tried every two minutes (blind, so a press down can hit "Pokémon" there). Afterwards B, as
    /// soon as the Pokémon is there: A in front of the empty den would throw in a Wishing Piece. When nothing happens for long after
    /// the fight, mostly B too: an A too many can have opened the den or a menu.
    /// </summary>
    private async Task Battle(CancellationToken token)
    {
        var (all, move, said) = (Stopwatch.StartNew(), Stopwatch.StartNew(), Stopwatch.StartNew());
        var after = Stopwatch.StartNew();
        var (over, caught) = (0, false);
        var limit = TimeSpan.FromMinutes(25 * Math.Max(EggInput.Speed, 0.05));
        (_picture, _wasReady, _menuSeen) = (true, true, false);
        var pressed = Stopwatch.StartNew();
        while (all.Elapsed < limit)
        {
            if (await InField(token).ConfigureAwait(false))
            {
                await EggInput.Wait(700, token).ConfigureAwait(false);
                if (await InField(token).ConfigureAwait(false)) return;
                continue;
            }
            var fighting = await IsInBattle(token).ConfigureAwait(false);
            over = fighting ? 0 : over + 1;
            if (fighting) after.Restart();
            if (over > 0 && !caught)
                caught = (await _boxes.ReadParty(token).ConfigureAwait(false)).Any(IsNew) ||
                         await _boxes.CurrentBox(token).ConfigureAwait(false) is { } box && (await _boxes.ReadBox(box, token).ConfigureAwait(false)).Any(p => p != null && IsNew(p));
            if (said.Elapsed.TotalMinutes > 1) { Log(fighting ? "The raid is still going on." : "Waiting for the raid to end."); said.Restart(); }
            if (fighting && await MenuOpen(token).ConfigureAwait(false) is { } entry)
            {
                if (await ChooseMove(entry, token).ConfigureAwait(false)) move.Restart();
                continue;
            }
            if (fighting && move.Elapsed.TotalSeconds > 120 * EggInput.Speed)
            {
                await _in.Press(B, 150, token, 8).ConfigureAwait(false);
                await _in.Press(A, 500, token).ConfigureAwait(false);
                await Down(RaidMenu.Steps(_choice++), token).ConfigureAwait(false);
                move.Restart();
            }
            else if (fighting && (_picture || _menuSeen) && pressed.Elapsed.TotalMilliseconds < 5000 * EggInput.Speed)
            {
                // an A just as the menu opens picks the same move again, so not too often
                await EggInput.Wait(200, token).ConfigureAwait(false);
                continue;
            }
            var back = caught || after.Elapsed.TotalSeconds > 45 * EggInput.Speed && over % 8 != 0;
            if (!back && await InField(token).ConfigureAwait(false)) continue;
            pressed.Restart();
            await _in.Press(back ? B : A, fighting && (_picture || _menuSeen) ? 100 : 450, token).ConfigureAwait(false);
        }
        throw new InvalidOperationException("The raid didn't end within 25 minutes. The shiny raid is saved: finish it or restart the game, then press Start again.");
    }

    /// <summary>The Switch's screen from the capture card, if there is one (the self test has its own).</summary>
    internal Func<byte[]?> Picture { get; set; } = CaptureCard.GrabSwitch1;
    private static readonly byte[] MenuReady = { 0, 0, 0, 255 };
    private bool _picture, _wasReady, _menuSeen;
    private int _choice;

    /// <summary>
    /// The entry selected in Fight / Pokémon / Bag / Run while the battle waits for a choice, else null. From the capture card's
    /// picture. Without a card from the game's memory, where only the moment it opens counts: this place is known from wild battles,
    /// and if it said "open" all through a raid, a press down could hit "Don't catch".
    /// </summary>
    private async Task<int?> MenuOpen(CancellationToken token)
    {
        if (_picture)
        {
            var jpg = await Task.Run(Picture, token).ConfigureAwait(false);
            if (jpg != null)
            {
                var entry = Images.DecodeScreen(jpg) is { } img ? RaidMenu.Selected(img) : null;
                _menuSeen |= entry != null;
                return entry;
            }
            _picture = false;       // for this battle
        }
        var ready = await MenuInMemory(token).ConfigureAwait(false);
        var opened = ready && !_wasReady;
        _wasReady = ready;
        if (!opened) return null;
        _menuSeen = true;
        return 0;
    }

    private async Task<bool> MenuInMemory(CancellationToken token)
    {
        for (var i = 0; i < 2; i++)     // it flickers
        {
            if (i > 0) await EggInput.Wait(100, token).ConfigureAwait(false);
            if (!(await Connection.ReadBytesAsync(PokeDataOffsets.BattleMenuOffset, 4, token).ConfigureAwait(false)).SequenceEqual(MenuReady)) return false;
        }
        return true;
    }

    /// <summary>
    /// Fight, then the next of the four moves. A move that can't be used (disabled, no PP) brings the menu back at once, and the next
    /// one is tried. False when Fight didn't open.
    /// </summary>
    private async Task<bool> ChooseMove(int entry, CancellationToken token)
    {
        if (entry > 0)
        {
            await _in.Press(DUP, 250, token, entry).ConfigureAwait(false);
            return false;
        }
        await _in.Press(A, 700, token).ConfigureAwait(false);
        // still the menu: that A got lost, and a press down would go to Pokémon or the Bag
        for (var i = 0; _picture ? await MenuOpen(token).ConfigureAwait(false) != null : await MenuInMemory(token).ConfigureAwait(false); i++)
        {
            if (i == 5) { _wasReady = false; return false; }
            await EggInput.Wait(200, token).ConfigureAwait(false);
        }
        await Down(RaidMenu.Steps(_choice++), token).ConfigureAwait(false);
        await _in.Press(A, 1500, token).ConfigureAwait(false);
        _wasReady = false;
        return true;
    }

    private Task Down(int steps, CancellationToken token) => _in.Press(steps < 0 ? DUP : DDOWN, 250, token, Math.Abs(steps));

    private bool Wanted(Species s) => s == Species.Sinistea || s == Species.Polteageist && Settings.PolteageistToo;

    /// <summary>
    /// A catch of this hunt. Only a Pokémon the hunt is for: on 2026-12-29 a hunt left from days before took a Polteageist that was
    /// caught in the meantime for its own, with Polteageist Too off.
    /// </summary>
    private bool IsNew(PKM pk) => pk.IsShiny && AntiqueDens.IsAntique(pk) && Wanted((Species)pk.Species) && !_s.Before.Contains(EggSession.Key(pk));

    /// <summary>Counts the new shiny Antique one and saves the game. False = it isn't there.</summary>
    private async Task<bool> CountCatch(CancellationToken token)
    {
        if ((await Antiques(token).ConfigureAwait(false)).FirstOrDefault(IsNew) is not { } pk) return false;
        await SaveGame(token).ConfigureAwait(false);
        _s.Caught++;
        _s.Before.Add(EggSession.Key(pk));
        _s.Forget();
        _s.Save();
        var goal = Math.Max(1, Settings.HowMany);
        Log($"Caught a shiny Antique {(Species)pk.Species} ({_s.Caught} of {goal}), and saved.");
        EncounterLog.AppendCsv(_c.Folder.EncounterLogFile, "SWSH", _s.Caught, pk, Log);
        OnEncountered(pk);
        if (_s.Caught >= goal) OnFound(pk, null); else OnKept(pk);
        return true;
    }
}

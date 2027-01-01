using Avalonia.Controls;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>
/// SOS chaining on Sun / Moon / Ultra Sun / Ultra Moon. The Hunt tab holds a short card (what's being hunted, the chain
/// while it runs, and the button to the SOS hunt window); the window holds the target, the party, the pre-start check and
/// the live chain panel. The chain itself runs here, on the game page, so it carries on when the window is closed.
/// </summary>
public partial class GamePage
{
    private CancellationTokenSource? _sos;
    private SosChain7? _sosBot;
    private SosHuntWindow? _sosWindow;

    /// <summary>The running chain (null when none) - the window reads its live numbers.</summary>
    internal SosChain7? SosBot => _sosBot;
    internal bool SosRunning => _sos != null;
    /// <summary>Every line the SOS bot says (the window shows them in its own log).</summary>
    internal event Action<string>? SosSaid;
    /// <summary>The chain started or ended.</summary>
    internal event Action? SosChanged;
    private Action<string> _sosSay = _ => { };

    private Control BuildSosChain(Action<string> say)
    {
        _sosSay = line => { say(line); SosSaid?.Invoke(line); };
        var summary = Skin.T("", 13, Skin.Text);
        var status = Skin.T("", 13, Skin.Good);
        var open = new FancyButton("Open SOS hunt", Skin.GlyphSparkle, Skin.Accent);
        var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
        void Refresh()
        {
            var setup = SosHuntSetup.Load(_game.Id);
            summary.Text = "Looking for: " + setup.Target.Describe() + (setup.Party.Count > 0 ? $"  •  party of {setup.Party.Count(p => p.Species > 0)} entered" : "  •  no party entered yet");
            stop.IsEnabled = SosRunning;
            status.Text = _sosBot is { } b && SosRunning ? $"● SOS chain running - chain {b.Chain:N0}, {b.Helpers:N0} helpers" : "";
        }
        Refresh();
        SosChanged += () => Dialogs.Ui(Refresh);
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => { if (SosRunning) Refresh(); };
        // the page is kept while its chain runs and shown again later: the numbers go on then
        AttachedToVisualTree += (_, _) => { Refresh(); timer.Start(); };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        open.Click += (_, _) => OpenSosWindow(Refresh);
        stop.Click += (_, _) => StopSos();
        return Skin.Column(4, Skin.Section("SOS chaining (Harvest + Leppa)", 14),
            Info("Chains wild Pokémon calling for help until your target appears. Set the target, your party and its moves in the SOS hunt " +
                 "window, check everything with its pre-start check, then start the chain there."),
            summary, status, Skin.Wrap(open, stop));
    }

    private void OpenSosWindow(Action onClosed)
    {
        if (_sosWindow != null) { _sosWindow.Activate(); return; }
        _ = Ensure3DSCapture();   // the SOS bot watches both screens
        _sosWindow = new SosHuntWindow(this, _game);
        _sosWindow.Closed += (_, _) => { _sosWindow = null; onClosed(); };
        _sosWindow.Show(Dialogs.Owner(this)!);
    }

    /// <summary>The SOS options from what the window holds.</summary>
    private SosOptions SosOptionsFor(SosHuntSetup setup, string ip, string? shots) => new()
    {
        Host = ip,
        DoSetup = setup.DoSetup,
        UseOrb = setup.UseOrb,
        RestorePp = setup.RestorePp,
        RestoreHp = setup.RestoreHp,
        // -1 = Auto: the planner picks from the caller in battle and the party in the game
        KoMove = setup.KoMove >= 0 ? setup.KnockOutMove() : -1,
        SwiperSlot = setup.SwiperSlot >= 0 ? setup.Swiper() : -1,
        UseImprison = setup.UseImprison,
        ImprisonSlot = setup.ImprisonSlot >= 0 ? setup.Imprisoner() : -1,
        ImprisonKoMoves = setup.ImprisonKoMoves,
        KnockerSlot = setup.KnockerSlot, KnockerKoMoves = setup.KnockerKoMoves,
        MaxChain = setup.MaxChain,
        LowItems = setup.LowItems,
        Target = setup.Target,
        Party = setup.Party.Where(p => p.Species > 0).Any() ? setup.Party : null,
        Layout = SosLayout.Load(),
        ResumeFile = Path.Combine(AppPaths.DataDir, $"sos_resume_{_game.Id}.json"),   // a stopped chain goes on where it was
        Bottom = Capture3DS.Bottom,
        Top = Capture3DS.Top,
        // the screens are grabbed now (19 ms) and written to disk in the background, so a picture never slows a tap
        SaveScreen = shots == null ? null : step =>
        {
            var bottom = Capture3DS.Bottom();
            var top = step.StartsWith("trace/") ? null : Capture3DS.Top();
            _ = Task.Run(() =>
            {
                try { bottom?.SavePng(Path.Combine(shots, step + ".png")); top?.SavePng(Path.Combine(shots, step + "-top.png")); } catch { }
            });
        },
    };

    /// <summary>Why the 3DS can't be used for a look right now (the Link answers one program at a time), or null.</summary>
    internal string? SosBusy() =>
        SosRunning ? "The SOS chain is running - the 3DS is busy with it." :
        _hunt3ds != null ? "The 3DS hunt is running on this game - stop it first." : null;

    /// <summary>Connects for a moment (no button is pressed) and runs <paramref name="look"/> on the game, for the pre-start
    /// check and "Fill from my 3DS". Null (with the reason said) when the 3DS couldn't be reached.</summary>
    internal async Task<T?> WithSosLook<T>(Control owner, SosHuntSetup setup, Func<SosChain7, T> look, Action<string> say) where T : class
    {
        if (SosBusy() is { } busy) { say(busy); return null; }
        var ip = await IpPrompt.GetChecked3DS(owner);
        if (ip == null) return null;
        return await Task.Run(() =>
        {
            var bot = new SosChain7(SosOptionsFor(setup, ip, null));
            bot.Log += say;
            try { bot.Connect(_game.Id); return look(bot); }
            catch (Exception e) { say("Couldn't read the game: " + e.Message); return null; }
            finally { bot.Close(); }
        });
    }

    /// <summary>
    /// Starts the chain: 3DS Capture, the pre-start check (<paramref name="confirm"/> decides about its problems), then the
    /// chain on its own thread. False when it didn't start.
    /// </summary>
    internal async Task<bool> StartSos(Control owner, SosHuntSetup setup, Func<List<SosChain7.CheckLine>, Task<bool>> confirm)
    {
        var say = _sosSay;
        if (SosBusy() is { } busy) { say(busy); return false; }
        var ip = await IpPrompt.GetChecked3DS(owner);
        if (ip == null) return false;
        if (!Capture3DS.Available)
        {
            // the SOS bot watches the screen to know when to pick a move: open 3DS Capture for the user
            say("Opening 3DS Capture...");
            if (!await Launch3DSCapture()) { say("The SOS chain needs 3DS Capture - install it / plug in the 3DS capture board, then start again."); return false; }
            for (int i = 0; i < 40 && !Capture3DS.Available; i++) await Task.Delay(500);
            if (!Capture3DS.Available) { say("3DS Capture didn't show the 3DS within 20 s - check the 3DS is on and plugged in by USB, then start again."); return false; }
            await Task.Delay(1500);
        }
        if (Capture3DS.Bottom() == null)
        {
            say("3DS Capture shows only the top screen - turn on its bottom screen window too (the bot needs both), then start again.");
            return false;
        }
        var shots = Path.Combine(AppPaths.DataDir, "sos_screens");
        Directory.CreateDirectory(shots);
        // pictures before / after every tap of this run (replaced each run)
        var trace = Path.Combine(shots, "trace");
        try { if (Directory.Exists(trace)) Directory.Delete(trace, true); } catch { }
        Directory.CreateDirectory(trace);

        var bot = new SosChain7(SosOptionsFor(setup, ip, shots));
        string? ended = null;   // why the chain ended, for the notification
        bot.Log += t => { if (t.StartsWith("Stopped: ")) ended = t["Stopped: ".Length..]; say(t); };
        bot.Warning += w => HealthMonitor.Report($"SOS chain ({_game.Title})", HealthState.Warning, w);
        bot.LowItem += m => NotifyService.Send("SOS chain: items running out", $"{_game.Title}: {m} The chain goes on until they're gone.", important: false);
        bot.Encounter += (pk, isStop) =>
        {
            if (!isStop) return;
            var name = SpeciesName.GetSpeciesName(pk.Species, 2);
            OnFound(name, pk.IsShiny);
            // the hunt is over: the Hunts page finishes the game's active hunt (its timer stops, the shiny is noted)
            if (HuntProfiles.OnFound(HuntProfiles.BotGroup(_game), name, pk.IsShiny) is { } hunt)
                Dialogs.Ui(() => Status($"★ Hunt \"{hunt.Name}\" finished: shiny {name} at chain {bot.Chain} after {HuntProfiles.Format(hunt.Time)} of hunting."));
            if (AppSettings.Current.NotifyShiny)
                NotifyService.Send((pk.IsShiny ? "✨ Shiny " : "Found ") + name + " in the SOS chain!",
                    $"{_game.Title}: {name} at chain {bot.Chain}. The bot stopped - the game is waiting in the battle.", important: true);
        };

        // connect and check before the first tap
        List<SosChain7.CheckLine>? lines;
        try
        {
            lines = await Task.Run(() => { bot.Connect(_game.Id); return bot.PreCheck(); });
        }
        catch (Exception e) { say("Couldn't start: " + e.Message); bot.Close(); return false; }
        if (lines.Any(l => l.Level > 0) && !await confirm(lines)) { say("Not started."); bot.Close(); return false; }

        _sos = new CancellationTokenSource();
        _sosBot = bot;
        var token = _sos.Token;
        Interlocked.Increment(ref _3dsHunts);
        HuntProfiles.SetHunting(_game.Id, true, "the SOS chain bot", setup.Target.Species > 0 ? SpeciesName.GetSpeciesName((ushort)setup.Target.Species, 2) : null);   // the Hunts page sees the chain (its timer runs, its encounters count)
        StartClipBuffer();   // Settings → Shiny clips: the last minute is saved when the shiny appears
        // the phone remote and the stream overlay follow the chain
        Func<string, string> remote = what => what == "stop" ? (StopSos() ? "Stopping the SOS chain." : "The SOS chain isn't running.") : "The phone remote can only stop the SOS chain.";
        WebServer.RemoteAction = remote;
        WebServer.RemoteStatus = () => $"SOS chain ({_game.Title}): " + (SosRunning ? $"chain {bot.Chain:N0}, {bot.Helpers:N0} helpers" : "stopped");
        WebServer.SosLive = () => SosRunning ? LiveInfo(bot, setup) : null;
        SosChanged?.Invoke();
        _ = Task.Run(() =>
        {
            bool found = false;
            try { found = bot.Run(token); }
            catch (Exception ex) { ended = ex.Message; say("SOS chain stopped: " + ex.Message); }
            finally
            {
                say($"SOS chain ended at {bot.Chain} ({bot.Helpers} helper(s) seen). Log: {Path.Combine(AppPaths.DataDir, "3ds_sos_chain.csv")}");
                // the chain ended by itself (the caller fainted, the 3DS stopped answering...): nobody may be looking
                if (!found && !token.IsCancellationRequested)
                    NotifyService.Send("SOS chain ended", $"{_game.Title}: it stopped at chain {bot.Chain} without finding your target: {ended ?? "see the log."}", important: true);
                bot.Close();
                _sos = null;
                Interlocked.Decrement(ref _3dsHunts);
                HuntProfiles.SetHunting(_game.Id, false);
                WebServer.ReleaseRemote(remote);
                WebServer.SosLive = null;
                SosChanged?.Invoke();
                // stop the clip buffer a little later, so a shiny clip being saved still gets its last seconds
                _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => Dialogs.Ui(() =>
                {
                    if (_sos != null) return;
                    if (_disposed) HealthMonitor.Unregister(SosClipsKey);   // the page was left during the chain: its buffer ends with it
                    if (_hunt3ds == null) _clips.Stop();
                }));
            }
        });
        return true;
    }

    internal bool StopSos()
    {
        if (_sos == null) return false;
        _sos.Cancel();
        _sosSay("Stopping the SOS chain...");
        return true;
    }

    private SosLiveInfo LiveInfo(SosChain7 bot, SosHuntSetup setup)
    {
        var last = bot.Recent.LastOrDefault();
        var perHour = bot.SecondsPerCall is { } s && s > 0 ? (int)Math.Round(3600 / s) : 0;
        var running = DateTime.Now - bot.StartedAt;
        return new SosLiveInfo(_game.Title, bot.Chain, SosOdds.OneIn(bot.BonusChain, bot.ShinyCharm), SosOdds.PerfectIvs(bot.BonusChain),
            SosOdds.HiddenAbilityPercent(bot.BonusChain), bot.Helpers, perHour, setup.Target.Describe(),
            last == null ? "" : $"{(last.Pokemon.IsShiny ? "★ " : "")}{SpeciesName.GetSpeciesName(last.Pokemon.Species, 2)}", last?.Pokemon.Species ?? 0,
            $"{(int)running.TotalHours}h {running.Minutes:00}m");
    }
}

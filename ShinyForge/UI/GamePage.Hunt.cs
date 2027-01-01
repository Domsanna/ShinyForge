using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>The game page: starting, watching and stopping a shiny hunt (Switch and 3DS).</summary>
public sealed partial class GamePage
{
    private Card BuildHuntCard()
    {
        var card = new Card(Skin.GlyphSparkle, "Shiny Hunt (automatic)", plain: true);
        var profile3ds = Games3DS.All.FirstOrDefault(g => g.ShinyForgeId == _game.Id);
        if (profile3ds != null) { Build3DSHunt(card, profile3ds); return card; }
        if (EncounterBotService.RoutinesFor(_game).Count > 0) { BuildEncounterBotHunt(card); return card; }
        var options = HuntService.OptionsFor(_game);
        if (options.Count == 0)
        {
            card.Body.Children.Add(Info(HuntService.UnsupportedReason(_game)));
            AddHuntRow(card, [], []);
            return card;
        }
        var radios = new List<RadioButton>();
        foreach (var o in options)
        {
            var rb = new RadioButton { Content = Skin.T(o.Title, 13.5, Skin.Text, FontWeight.SemiBold), Tag = o.Key, GroupName = "bot-" + _game.Id, IsChecked = radios.Count == 0 || _gs.HuntBot == o.Key };
            radios.Add(rb);
            card.Body.Children.Add(rb);
            var d = Info(o.Description);
            d.Margin = new Thickness(28, 0, 0, 4);
            card.Body.Children.Add(d);
        }
        var start = new FancyButton("Start hunting", Skin.GlyphPlay, Skin.Accent);
        var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed);
        start.Click += async (_, _) =>
        {
            // Shiny failsafe first - opening / loading the game below presses buttons too
            if (!await ConfirmHeldFind()) return;
            if (!await SysBotCurrent()) return;
            var key = radios.First(r => r.IsChecked == true).Tag as string ?? "";
            if (key == "python" && !await EnsureDependency("Python 3")) return;
            if (key == "python" && !await EnsurePythonPackages()) return;
            if (key == "sysbot" && !await EnsureDependency("SysBot.exe")) return;
            if (!await IpPrompt.EnsureSwitch(this)) return;
            // The game must be open (FireRed / LeafGreen: with the save loaded - the hunter decides its mode from where you stand).
            // SysBot.exe too: started without the game it stops at once ("Title ID ... Disconnecting").
            if ((key == "python" || key == "sysbot") && !await EnsureGameOpen()) return;
            await StartHuntNow(key, heldFindConfirmed: true);
        };
        stop.Click += (_, _) => { HuntService.StopPythonHunt(); _clips.Stop(); RefreshHuntStatus(); Status("Python hunter stopped."); };
        var primary = new List<FancyButton> { start };
        if (options.Any(o => o.Key == "python")) primary.Add(stop);
        var more = new List<FancyButton>();
        if (_game.Bot == BotKind.FrlgSwitch)
        {
            var opts = new FancyButton("Hunt options", Skin.GlyphSettings, Skin.PanelHi);
            opts.Click += async (_, _) => { await new HuntOptionsWindow(_game, rngAvailable: true).ShowDialog(Dialogs.Owner(this)!); RefreshHuntStatus(); };
            primary.Add(opts);
            var pause = new FancyButton("Pause / Resume", Skin.GlyphStop, Skin.PanelHi);
            pause.Click += (_, _) =>
            {
                HuntService.SetPaused(!HuntService.IsPaused);
                Status(HuntService.IsPaused ? "Python hunter will pause after the current attempt." : "Python hunter resumed.");
                RefreshHuntStatus();
            };
            var stats = new FancyButton("Statistics", Skin.GlyphInfo, Skin.PanelHi);
            stats.Click += (_, _) => new HuntStatsWindow("Python").Show(Dialogs.Owner(this)!);
            more.Add(pause);
            more.Add(stats);
        }
        else if (_game.Bot is BotKind.SysBotLGPE or BotKind.SysBotSWSH or BotKind.SysBotBDSP)
        {
            // SysBot.exe games: which Pokémon to stop on (written into SysBot's stop conditions when the hunt starts)
            var targets = new FancyButton("Stop targets", Skin.GlyphSettings, Skin.PanelHi);
            targets.Click += async (_, _) => await new HuntOptionsWindow(_game, rngAvailable: false, targetsOnly: true).ShowDialog(Dialogs.Owner(this)!);
            primary.Add(targets);
        }
        more.Add(ShinyClipsButton());
        AddHuntRow(card, primary, more);
        _huntStatus = Info("", Skin.Good);
        card.Body.Children.Add(_huntStatus);
        return card;
    }

    // ---------------------------------------------------------------- hunt profiles + timer
    private TextBlock? _profileLabel;

    /// <summary>
    /// The hunt's buttons: the main ones in a row, the rest (plus Hunt profiles and the Encounter viewer) under More, then the
    /// game's active hunt with its timer. With no main buttons (no bot), Hunt profiles and the viewer show on their own.
    /// </summary>
    private void AddHuntRow(Card card, IEnumerable<FancyButton> primary, IEnumerable<FancyButton> more)
    {
        _profileLabel = Info("", Skin.Gold);
        var profiles = new FancyButton("Hunt profiles", Skin.GlyphSparkle, Skin.PanelHi);
        profiles.Click += (_, _) => HuntsPage.ShowWindow(this, _game.Id);
        // everything about the wild Pokémon in front of you (Antique Sinistea, Artisan Poltchageist, shiny, IVs...)
        var viewer = new FancyButton("Encounter viewer", Skin.GlyphInfo, Skin.PanelHi);
        viewer.Click += async (_, _) => await OpenEncounterViewer();
        // before a hunt: every place in THIS game to get the Pokémon (the first stop target is shown first)
        var find = new FancyButton("Where to find it", WhereToFindWindow.GlyphMap, Skin.PanelHi) { IsVisible = _game.Versions.Length > 0 && !_game.AutomationOnly };
        find.Click += (_, _) =>
        {
            var t = _gs.StopTargets.FirstOrDefault();
            new WhereToFindWindow(_game, t?.Species ?? 0, t?.Form ?? -1).Show(Dialogs.Owner(this)!);
        };
        var main = primary.Append(find).ToArray();
        var row = main.Length == 1 ? Skin.Wrap(find, profiles, viewer) : Skin.Wrap(main.Append(Skin.More(more.Append(profiles).Append(viewer).ToArray())).ToArray<Control>());
        card.Body.Children.Add(row);
        card.Body.Children.Add(_profileLabel);
        RefreshProfileLabel();
        _poll.Tick += (_, _) => RefreshProfileLabel();
    }

    private async Task OpenEncounterViewer()
    {
        if (EncounterReader.Unsupported(_game) is { } why) { await Dialogs.Info(this, why, "Encounter viewer"); return; }
        if (_game.Platform == Platform.Switch)
        {
            if (!await IpPrompt.EnsureSwitch(this)) return;
            var s = AppSettings.Current;
            new EncounterViewerWindow(_game, () => EncounterReader.Open(_game, s.SwitchIP, s.SwitchPort, "")).Show(Dialogs.Owner(this)!);
            return;
        }
        if (await IpPrompt.GetChecked3DS(this) is not { } ip) return;
        new EncounterViewerWindow(_game, () => EncounterReader.Open(_game, "", 0, ip)).Show(Dialogs.Owner(this)!);
    }

    private void RefreshProfileLabel()
    {
        if (_profileLabel == null) return;
        var p = HuntProfiles.ActiveFor(_game);
        // games sharing a bot share one active hunt: another game's hunt is never shown as this game's
        var text = p == null
            ? "No active hunt yet - one starts by itself when the bot hunts (More → Hunt profiles)."
            : p.GameId != _game.Id
            ? $"No active hunt for {_game.Title} - one starts by itself when the bot hunts {_game.Title}. " +
              $"(The bot's active hunt is \"{p.Name}\" in {p.GameTitle}.)"
            : $"⏱ {p.Name}: {HuntProfiles.Format(p.Time)} hunting" + (p.Started is { } s ? $" since {s:yyyy-MM-dd}" : "") +
              (p.TimerRunning ? " - timer running" : "");
        if (_profileLabel.Text != text) _profileLabel.Text = text;
    }

    // ---------------------------------------------------------------- 3DS hunting (Luma3DS)
    private CancellationTokenSource? _hunt3ds;

    /// <summary>ShinyForge is closing: stops the 3DS hunt and gives it a few seconds to let go of the 3DS.</summary>
    private readonly List<DateTime> _3dsRestarts = new();

    /// <summary>At most 3 automatic 3DS hunt restarts an hour (a real problem shouldn't loop forever).</summary>
    private bool Auto3dsRestartAllowed()
    {
        lock (_3dsRestarts)
        {
            _3dsRestarts.RemoveAll(t => (DateTime.Now - t).TotalHours > 1);
            if (_3dsRestarts.Count >= 3) return false;
            _3dsRestarts.Add(DateTime.Now);
            return true;
        }
    }

    private void Stop3DSHuntAndWait()
    {
        _hunt3ds?.Cancel();
        for (int i = 0; i < 50 && _hunt3ds != null; i++) Thread.Sleep(100);
    }
    private DateTime _last3dsActivity = DateTime.Now;
    private Bot3DS? _bot3ds;
    private static int _3dsHunts;
    /// <summary>Is a 3DS hunt running on any game page (for keep-awake)?</summary>
    public static bool Any3DSHunt => _3dsHunts > 0;

    private void Build3DSHunt(Card card, Game3DS profile)
    {
        card.Body.Children.Add(Info("Controls your 3DS over WiFi with ShinyForge Link (or Rosalina's debugger), logs every encounter and stops on a shiny."));
        var mode = Skin.Combo(new[] { "Auto (detects static vs. wild)", "Soft reset (static / legendary)", "Wild encounters (walk + run)" }, null, 330);
        var axis = Skin.Combo(new[] { "Left / Right", "Up / Down", "My taught movement" }, null, 200);
        // remembered per game
        mode.SelectedIndex = Math.Clamp(_gs.Hunt3DSMode, 0, 2);
        axis.SelectedIndex = _gs.Hunt3DSWalkTaught ? 2 : _gs.Hunt3DSWalkVertical ? 1 : 0;
        mode.SelectionChanged += (_, _) => { if (mode.SelectedIndex >= 0) { _gs.Hunt3DSMode = mode.SelectedIndex; AppSettings.Current.Save(); } };
        axis.SelectionChanged += (_, _) =>
        {
            if (axis.SelectedIndex < 0) return;
            _gs.Hunt3DSWalkVertical = axis.SelectedIndex == 1;
            _gs.Hunt3DSWalkTaught = axis.SelectedIndex == 2;
            AppSettings.Current.Save();
        };
        card.Body.Children.Add(Skin.Row(Skin.T("Mode", 13, Skin.Text, wrap: false), mode));
        card.Body.Children.Add(Skin.Row(Skin.T("Walk", 13, Skin.Text, wrap: false), axis));
        var log = Skin.LogBox(150);
        void Say(string s) => Dialogs.Ui(() => Skin.Append(log, $"[{DateTime.Now:HH:mm:ss}] {s}"));

        // ---- Teach movement: the user walks the character on the real 3DS, the Link records it, the hunt replays it
        var taughtInfo = Skin.T("", 12, Skin.Muted);
        void ShowTaught()
        {
            var m = TaughtMovement.Load(profile.ShinyForgeId);
            taughtInfo.Text = m is { HasMovement: true }
                ? "Taught movement: " + m.Describe() + "."
                : "No taught movement yet. Press Teach movement, walk your character around the grass / cave / water on the 3DS, then press Stop teaching.";
        }
        ShowTaught();
        var teach = new FancyButton("Teach movement", Skin.GlyphPlay, Skin.PanelHi);
        var forget = new FancyButton("Forget it", Skin.GlyphStop, Skin.PanelHi);
        ShinyForgeLink? teachLink = null;
        CancellationTokenSource? teachWatch = null;
        var teachTrace = new List<(long Ms, PathPoint P)>();
        teach.Click += async (_, _) =>
        {
            if (teachLink == null)
            {
                if (_hunt3ds != null) { Say("Stop the hunt first, then teach the movement."); return; }
                var ip = await IpPrompt.GetChecked3DS(this);
                if (ip == null) return;
                teach.IsEnabled = false;
                var err = await Task.Run(() =>
                {
                    var link = ShinyForgeLink.TryConnectShared(ip, 2500);
                    if (link == null) return "Teaching needs ShinyForge Link running on the 3DS (3DS controller window → set it up).";
                    try
                    {
                        if (!link.CanRecord) { link.Dispose(); return "The ShinyForge Link on the 3DS is too old to record - copy the new files to the SD card (3DS controller window), restart the 3DS and run the launcher again."; }
                        if (link.FindHidPage(0) is not { } hid) { link.Dispose(); return "Couldn't find the game's controls in memory - is a game running on the 3DS?"; }
                        // the character's position is followed while the user walks, so the hunt can steer along the path:
                        // nothing is pressed for the user - the character is found by watching which one walks with their stick
                        var game = Games3DS.All.FirstOrDefault(g => g.ShinyForgeId == profile.ShinyForgeId);
                        var pid = link.Status().GamePid;
                        link.StartRecording(hid, 120_000);
                        teachLink = link;
                        lock (teachTrace) teachTrace.Clear();
                        if (game is { Gen: 7, Gb: null } && pid > 0)
                        {
                            var mem = new LinkMemory(link);
                            mem.Attach((int)pid);
                            var watch = teachWatch = new CancellationTokenSource();
                            var clock = System.Diagnostics.Stopwatch.StartNew();
                            _ = Task.Run(() =>
                            {
                                try
                                {
                                    var found = PlayerPosition.Watch(mem, game, hid, clock, watch.Token, Say);
                                    if (found == null)
                                    {
                                        if (!watch.IsCancellationRequested)
                                            Say("Couldn't tell which character is yours from memory - the movement is still recorded, but replayed without steering.");
                                        return;
                                    }
                                    lock (teachTrace) teachTrace.AddRange(found.Value.Trace);
                                    Say("Found your character - its path is being followed. Keep walking.");
                                    while (!watch.IsCancellationRequested)
                                    {
                                        try
                                        {
                                            if (PlayerPosition.Read(mem, game) is { } pos) lock (teachTrace) teachTrace.Add((clock.ElapsedMilliseconds, pos));
                                        }
                                        catch { }
                                        Thread.Sleep(100);
                                    }
                                }
                                catch (Exception ex) { Say("Stopped following the character's position: " + ex.Message); }
                            });
                        }
                        return null;
                    }
                    catch (Exception ex) { link.Dispose(); return "Couldn't start recording: " + ex.Message; }
                });
                teach.IsEnabled = true;
                if (err != null) { Say(err); return; }
                teach.Text = "Stop teaching";
                Say("Recording - nothing will be pressed for you. Stand still for a second, then walk the character on the 3DS: around the grass, cave or water where it should hunt, ending where you started " +
                    "(a loop or there-and-back works best). Use the circle pad; hold B to run. Then press Stop teaching (2 minutes at most).");
            }
            else
            {
                var link = teachLink;
                teachLink = null;
                teachWatch?.Cancel();
                teachWatch = null;
                teach.Text = "Teach movement";
                var result = await Task.Run(() =>
                {
                    try
                    {
                        var rec = link.StopRecording();
                        var m = TaughtMovement.From(rec, profile.ShinyForgeId);
                        List<(long Ms, PathPoint P)> trace;
                        lock (teachTrace) trace = teachTrace.ToList();
                        m.AddTrace(rec, trace);
                        if (!m.HasMovement) return "Nothing was recorded - the circle pad didn't move. (The D-pad isn't used: in Sun / Moon it opens the map.)";
                        m.Save();
                        return "Learned " + m.Describe() + (rec.BufferFull ? " (stopped early: the recording was full)" : "") + ". Pick \"My taught movement\" under Walk to hunt with it." +
                               (m.HasPath ? " The hunt steers along this path by the player's position and brings the player back if anything pushes them off it."
                                          : " (The player's position couldn't be read, so the hunt replays the stick instead.)");
                    }
                    catch (Exception ex) { return "Couldn't finish recording: " + ex.Message; }
                    finally { link.Dispose(); }
                });
                Say(result);
                ShowTaught();
            }
        };
        forget.Click += (_, _) => { TaughtMovement.Delete(profile.ShinyForgeId); ShowTaught(); Say("Forgot the taught movement."); };
        var teachRow = Skin.Column(4, Skin.Section("Taught movement", 14), Skin.Wrap(teach, forget), taughtInfo);
        var start = new FancyButton("Start hunting", Skin.GlyphPlay, Skin.Accent);
        var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
        var test = new FancyButton("Test connection", Skin.GlyphWifi, Skin.PanelHi);

        test.Click += async (_, _) =>
        {
            var ip = await IpPrompt.GetChecked3DS(this);
            if (ip == null) return;
            Say($"Testing {ip}...");
            await Task.Run(() =>
            {
                var bot = new Bot3DS(new Bot3DSOptions { Host = ip });
                bot.Log += Say;
                try
                {
                    var g = bot.Connect(profile.ShinyForgeId);
                    var pk = bot.ReadWild();
                    Say(pk == null ? "Connected. No wild Pokémon in memory right now." : "Last/current wild Pokémon:\n" + Bot3DS.Format(pk));
                    if (g.ShinyForgeId != profile.ShinyForgeId) Say($"Note: the 3DS is running {g.Name}, not {_game.Title}.");
                }
                catch (Exception ex) { Say("Connection test failed: " + ex.Message); }
                finally { bot.Close(); }
            });
        };

        async Task StartHunt()
        {
            if (_hunt3ds != null) { Say("A 3DS hunt is already running on this game - stop it first."); return; }
            if (!await SysBotCurrent()) return;
            var ip = await IpPrompt.GetChecked3DS(this);
            if (ip == null) return;
            await Ensure3DSCapture();   // the hunt watches the screens (Gen 7) and saves shiny clips from them
            var options = new Bot3DSOptions
            {
                Host = ip,
                Mode = mode.SelectedIndex switch { 1 => Hunt3DSMode.StaticSoftReset, 2 => Hunt3DSMode.WildWalking, _ => Hunt3DSMode.Auto },
                WalkHorizontal = axis.SelectedIndex != 1,
                Movement = axis.SelectedIndex == 2 ? TaughtMovement.Load(profile.ShinyForgeId) : null,
                StopRule = StopRuleFor3DS(_game),
            };
            if (axis.SelectedIndex == 2 && options.Movement is not { HasMovement: true })
                Say("No taught movement for this game yet - walking left / right. Use Teach movement first.");
            if (profile.Gen == 7) Say(Capture3DS.Available
                ? "3DS Capture is open: the hunt watches the screen to run away safely and close the map."
                : "Tip: open 3DS Capture (top and bottom windows) so the hunt can watch the screen while running away.");
            _bot3ds = new Bot3DS(options);
            _bot3ds.Log += s => { _last3dsActivity = DateTime.Now; Say(s); };
            _bot3ds.Warning += w => HealthMonitor.Report($"3DS hunt ({_game.Title})", HealthState.Warning, w);
            _bot3ds.Encounter += (pk, isStop) =>
            {
                if (!isStop) return;
                var name = SpeciesName.GetSpeciesName(pk.Species, 2);
                OnFound(name, pk.IsShiny);
                if (HuntProfiles.OnFound(HuntProfiles.BotGroup(_game), name, pk.IsShiny) is { } hunt)
                    Dialogs.Ui(() => Status($"★ Hunt \"{hunt.Name}\" finished: shiny {name} after {HuntProfiles.Format(hunt.Time)} of hunting."));
                if (AppSettings.Current.NotifyShiny)
                    NotifyService.Send((pk.IsShiny ? "✨ Shiny " : "Found ") + name + " on the 3DS!",
                        $"{_game.Title}: {name} Lv.{pk.CurrentLevel}, {(Nature)pk.Nature}, IVs {pk.IV_HP + pk.IV_ATK + pk.IV_DEF + pk.IV_SPA + pk.IV_SPD + pk.IV_SPE}/186. " +
                        "The bot stopped - the game is waiting in the battle.", important: true);
            };
            Func<string, string> remote = what =>
            {
                if (what != "stop") return "The phone remote can only stop the 3DS bot.";
                _hunt3ds?.Cancel();
                return "Stopping the 3DS hunt.";
            };
            WebServer.RemoteAction = remote;
            WebServer.RemoteStatus = () => $"3DS bot ({_game.Title}): " + (_hunt3ds != null ? "hunting" : "stopped");
            StartClipBuffer();
            _hunt3ds = new CancellationTokenSource();
            var token = _hunt3ds.Token;
            _last3dsActivity = DateTime.Now;
            start.IsEnabled = false; stop.IsEnabled = true;
            Interlocked.Increment(ref _3dsHunts);
            HuntProfiles.Set3DSHunting(_game.Id, true);
            var bot = _bot3ds;
            _ = Task.Run(() =>
            {
                Exception? failure = null;
                try { bot.Connect(profile.ShinyForgeId); bot.Run(token); }
                catch (Exception ex) { failure = ex; Say("Stopped: " + ex.Message); }
                finally
                {
                    bot.Close();
                    _hunt3ds = null;
                    Interlocked.Decrement(ref _3dsHunts);
                    HuntProfiles.Set3DSHunting(_game.Id, false);
                    WebServer.ReleaseRemote(remote);
                    Dialogs.Ui(() => { start.IsEnabled = true; stop.IsEnabled = false; });
                    StopClipsSoon();
                }
                // Lost the 3DS and it no longer answers at that IP: ask for its new address and restart.
                if (failure is IOException or System.Net.Sockets.SocketException or TimeoutException ||
                    failure?.InnerException is IOException or System.Net.Sockets.SocketException)
                {
                    HealthMonitor.Report($"3DS hunt ({_game.Title})", HealthState.Error, "Lost the connection to the 3DS: " + failure!.Message);
                    var reachable = IpPrompt.Reachable3DS(AppSettings.Current.ThreeDSIP);
                    // a dropped Wi-Fi link to a 3DS that still answers: start the hunt again by itself (a few times an hour)
                    // instead of leaving it stopped until someone notices (GitHub issue #4)
                    if (reachable && !token.IsCancellationRequested && Auto3dsRestartAllowed())
                    {
                        Say("Lost the connection to the 3DS, but it still answers - starting the hunt again in 15 s...");
                        AppPaths.Log($"3DS hunt ({_game.Title}): connection lost ({failure.Message}) - restarting automatically.");
                        Thread.Sleep(15_000);
                        Dialogs.Ui(async () => { if (_hunt3ds == null && !_disposed) await StartHunt(); });
                    }
                    else if (!reachable)
                        Dialogs.Ui(async () =>
                        {
                            if (await IpPrompt.Ask(this, $"Lost the connection to the 3DS at {AppSettings.Current.ThreeDSIP}. Its IP address may have changed.") != null)
                                await StartHunt();
                        });
                }
            });
        }
        start.Click += async (_, _) => await StartHunt();
        stop.Click += (_, _) => { _hunt3ds?.Cancel(); Say("Stopping..."); };
        var rules = new FancyButton("Stop rules", Skin.GlyphSettings, Skin.PanelHi);
        rules.Click += async (_, _) => await new HuntOptionsWindow(_game, rngAvailable: false).ShowDialog(Dialogs.Owner(this)!);
        var stats = new FancyButton("Statistics", Skin.GlyphInfo, Skin.PanelHi);
        stats.Click += (_, _) => new HuntStatsWindow(_game.Title).Show(Dialogs.Owner(this)!);
        AddHuntRow(card, [start, stop, rules], [test, stats, ShinyClipsButton()]);
        card.Body.Children.Add(teachRow);
        if (GiftTarget.PartnerCapPikachu.GameIds.Contains(profile.ShinyForgeId)) card.Body.Children.Add(BuildPartnerCap(profile, Say));
        if (profile.Gen == 7 && profile.Gb == null) card.Body.Children.Add(BuildSosChain(Say));
        card.Body.Children.Add(Skin.Section("Bot log", 14));
        card.Body.Children.Add(log);
        card.Body.Children.Add(Info($"Encounters are logged to {Path.Combine(AppPaths.DataDir, "3ds_encounters.csv")}"));
    }

    /// <summary>The stop rules from Hunt options, as a check for the 3DS bot (null = shinies only).</summary>
    private static Func<PKM, string?>? StopRuleFor3DS(Game game)
    {
        var o = AppSettings.Current.Hunt;
        var targets = AppSettings.Current.For(game.Id).StopTargets.ToList();
        // the shared nature / IV rules don't apply to Gen 1 / 2 (no natures; DVs instead of IVs): only the stop targets there
        var rules = game.Gen >= 3 && o.HasStopRules;
        if (!rules && targets.Count == 0) return null;
        return pk =>
        {
            var checks = new List<(string Name, bool Ok)>();
            if (targets.Count > 0)
            {
                var hit = targets.FirstOrDefault(t => StopTargets.Matches(t, pk));
                checks.Add((hit != null ? StopTargets.Describe(game, hit) : "a stop target", hit != null));
            }
            var nature = ((Nature)pk.Nature).ToString();
            if (rules && o.StopNatures.Count > 0) checks.Add(("nature " + nature, o.StopNatures.Contains(nature, StringComparer.OrdinalIgnoreCase)));
            var ivs = new Dictionary<string, int> { ["HP"] = pk.IV_HP, ["Atk"] = pk.IV_ATK, ["Def"] = pk.IV_DEF, ["SpA"] = pk.IV_SPA, ["SpD"] = pk.IV_SPD, ["Spe"] = pk.IV_SPE };
            if (rules && o.MinIvTotal > 0) checks.Add(($"IV total {ivs.Values.Sum()}", ivs.Values.Sum() >= o.MinIvTotal));
            if (rules) foreach (var (k, v) in o.MinIvs.Where(kv => kv.Value > 0)) checks.Add(($"{k} IV {ivs[k]}", ivs[k] >= v));
            var hits = checks.Where(c => c.Ok).Select(c => c.Name).ToList();
            var match = o.RequireAll ? hits.Count == checks.Count && checks.Count > 0 : hits.Count > 0;
            return match ? "matches your stop rules (" + string.Join(", ", hits) + ")" : null;
        };
    }

    /// <summary>Pokémon Automation runs a program for this game now (checked every 2 s): the page keeps the shiny-clip buffer
    /// going from the game's capture source, and stays alive in the background while it does.</summary>
    private volatile bool _paHunting;
    private bool _paLooking;

    private void WatchPokemonAutomation()
    {
        if (!_game.IsSwitch || _paLooking) return;
        _paLooking = true;
        _ = Task.Run(() =>
        {
            bool now;
            try { now = PokemonAutomation.RunningGame()?.Id == _game.Id; } catch { now = false; }
            Dialogs.Ui(() =>
            {
                _paLooking = false;
                if (_disposed) return;
                var was = _paHunting;
                _paHunting = now;
                if (now && !_clips.Running) StartClipBuffer();
                // stopped: a little later, so a clip being saved still gets its last seconds
                if (was && !now)
                    _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => Dialogs.Ui(() =>
                    {
                        if (!_paHunting && _hunt3ds == null && !SosRunning && !HuntService.IsPythonHuntRunning()) _clips.Stop();
                    }));
            });
        });
    }

    /// <summary>Pokémon Automation reported a shiny in this game: save the shiny clip (the program doesn't name the Pokémon -
    /// the active hunt's target names the file, else "Pokemon").</summary>
    public void PaShiny(string what)
    {
        var target = HuntProfiles.All.FirstOrDefault(p => p.Game?.Id == _game.Id && p.Target.Length > 0
                                                       && (p.State == HuntState.Active || p.Finished is { } f && (DateTime.Now - f).TotalMinutes < 30))?.Target;
        AppPaths.Log($"Pokémon Automation shiny in {_game.Title} ({what}): saving the shiny clip");
        OnFound(target ?? "Pokemon", true);
    }

    private void RefreshHuntStatus()
    {
        WatchPokemonAutomation();
        if (_game.Bot != BotKind.FrlgSwitch) return;
        _ = Task.Run(() =>
        {
            var running = HuntService.IsPythonHuntRunning();
            var o = AppSettings.Current.Hunt;
            var extras = new List<string>();
            if (o.RngEnabled) extras.Add("RNG manipulation ON");
            if (o.AutoCatch != "off") extras.Add("auto-catch " + (o.AutoCatch == "all" ? "everything" : "non-legendary"));
            if (_gs.StopTargets.Count > 0) extras.Add($"{_gs.StopTargets.Count} stop target(s)");
            if (o.HasStopRules) extras.Add("extra stop rules");
            if (_clips.Running) extras.Add("shiny clip buffer");
            Dialogs.Ui(() => _huntStatus.Text = (running ? (HuntService.IsPaused ? "⏸ Python hunter is PAUSED" : "● Python hunter is running") : "") +
                                               (extras.Count > 0 ? $"{(running ? "  •  " : "")}{string.Join(", ", extras)}" : ""));
            if (!running && _clips.Running && _hunt3ds == null && !_paHunting) Dialogs.Ui(() => _clips.Stop());
        });
    }

    /// <summary>Where this game's shiny clips are saved: "Shiny clips" in the game's folder (GameFolders).</summary>
    private string ShinyClipsFolder =>
        Path.Combine(GameFolders.For(_game), GameFolders.ShinyClips);

    /// <summary>Hunt tab: opens the folder the shiny clips are saved in (made first if no clip was saved yet).</summary>
    private FancyButton ShinyClipsButton()
    {
        var b = new FancyButton("Shiny clips", Skin.GlyphFolder, Skin.PanelHi);
        b.Click += async (_, _) =>
        {
            var folder = ShinyClipsFolder;
            try
            {
                Directory.CreateDirectory(folder);
                OsInfo.OpenFolder(folder);
                Status("Shiny clips folder: " + folder);
            }
            catch (Exception ex) { await Dialogs.Info(this, $"Couldn't open {folder}:\n\n{ex.Message}", "Shiny clips"); }
        };
        return b;
    }

    private bool _checkingCard;

    /// <summary>A hunt ended: the clip buffer stops a little later, so a shiny clip being saved still gets its last seconds -
    /// unless another hunt on this page needs it by then.</summary>
    private void StopClipsSoon() =>
        _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => Dialogs.Ui(() =>
        {
            if (_hunt3ds == null && !SosRunning && !_paHunting && EncounterBotService.RunningGame?.Id != _game.Id) _clips.Stop();
        }));

    /// <summary>Starts the rolling clip buffer from this game's capture source (Record tab) - unless already recording.</summary>
    private async void StartClipBuffer()
    {
        if (!AppSettings.Current.ShinyClips || _recorder.IsRecording || _clips.Running || _checkingCard) return;
        var source = Sel(_source) ?? _gs.VideoSource;
        if (string.IsNullOrWhiteSpace(source) || source.StartsWith("(")) return;
        // a capture card is asked once which cheap picture format it gives (a second or two, off the window's thread)
        _checkingCard = true;
        try { await Task.Run(() => RecordingService.CheckCard(source, 30)); }
        catch (Exception e) { AppPaths.Log("Capture card check: " + e.Message); }
        finally { _checkingCard = false; }
        if (!AppSettings.Current.ShinyClips || _recorder.IsRecording || _clips.Running) return;
        try { _clips.Start(CaptureSpec(source), _game.Id, ShinyClipsFolder); }
        catch (Exception e) { AppPaths.Log("Shiny clip buffer: " + e.Message); return; }
        if (_clips.Running) Status("Shiny clip buffer running - the last " + AppSettings.Current.ShinyClipSeconds + " s are saved when a shiny appears.");
    }

    /// <summary>Something was found: save the clip (or point at the running recording).</summary>
    private void OnFound(string species, bool shiny)
    {
        _recorder.AddMoment(species, shiny);
        Dialogs.Ui(() => Status($"{(shiny ? "★ Shiny " : "Found ")}{species}! {(_recorder.IsRecording ? "It's in the current recording." : "")}"));
        if (_clips.Running)
            _ = Task.Run(async () =>
            {
                // a non-shiny stop target isn't called "Shiny"; a name that already says "Shiny ..." doesn't get it twice
                var name = species.StartsWith("Shiny ", StringComparison.Ordinal) ? species[6..] : species;
                var clip = await _clips.SaveClipAsync((shiny ? "Shiny_" : "Found_") + name);
                if (clip == null) return;
                Dialogs.Ui(() => Status("Clip saved: " + clip));
                if (AppSettings.Current.NotifyShiny)
                    NotifyService.Send($"🎬 Clip: {(shiny ? "shiny " : "")}{name}", Path.GetFileName(clip), videoPath: clip);
            });
        else if (AppSettings.Current.ShinyClips && !_recorder.IsRecording)
        {
            // say why there's no clip instead of saying nothing
            var why = _clips.WaitingForWindow is { } w ? $"the \"{w}\" window wasn't open"
                    : _clips.LastError is { } e ? "the clip buffer had stopped: " + e
                    : "the clip buffer wasn't running";
            AppPaths.Log($"No shiny clip for {species}: {why}");
            Dialogs.Ui(() => Status($"No clip saved for {species}: {why}."));
        }
    }
}

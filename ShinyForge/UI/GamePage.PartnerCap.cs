using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>
/// Ultra Sun / Ultra Moon: the Partner Cap Pikachu QR gift hunt. The Hunt tab shows the QR code (all four regions), how
/// to set the game up, and Start / Stop; the bot (<see cref="Bot3DS"/> in gift mode) presses A at the deliveryman, checks
/// the Pikachu in the party and soft resets until it's shiny. It uses the page's 3DS hunt slot, so only one 3DS hunt runs.
/// </summary>
public partial class GamePage
{
    private static readonly (string Label, string File)[] PartnerCapQrs =
    {
        ("North America / Europe / Australia", "NA-PAL.png"),
        ("Japan", "JPN.png"),
        ("Korea", "KOR.png"),
        ("Hong Kong / Taiwan", "HKTW.png"),
    };

    private int _giftTries;

    private Control BuildPartnerCap(Game3DS profile, Action<string> say)
    {
        var gift = GiftTarget.PartnerCapPikachu;
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "ThreeDS", "PartnerCapQR");

        // ---- the QR code: shown big and sharp (the file is small - scaled without smoothing), white border to scan well
        var qr = new Image { Width = 264, Height = 264, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(qr, BitmapInterpolationMode.None);
        var qrBox = new Border
        {
            Background = Brushes.White, Padding = new Thickness(16), CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Left, Child = qr,
        };
        var region = Skin.Combo(PartnerCapQrs.Select(q => q.Label), null, 280);
        region.SelectedIndex = Math.Clamp(_gs.PartnerCapQrRegion, 0, PartnerCapQrs.Length - 1);
        void ShowQr()
        {
            var path = Path.Combine(folder, PartnerCapQrs[Math.Max(0, region.SelectedIndex)].File);
            try { qr.Source = File.Exists(path) ? new Bitmap(path) : null; } catch { qr.Source = null; }
            if (qr.Source == null) say("The Partner Cap Pikachu QR code is missing from the ShinyForge folder - reinstall ShinyForge to get it back.");
        }
        ShowQr();
        region.SelectionChanged += (_, _) =>
        {
            if (region.SelectedIndex < 0) return;
            _gs.PartnerCapQrRegion = region.SelectedIndex;
            AppSettings.Current.Save();
            ShowQr();
        };
        var qrColumn = Skin.Column(6, qrBox, Skin.Row(Skin.T("Region of your game", 12, Skin.Muted, wrap: false), region),
            Skin.Small("Pick the region your game cartridge / download is from. If the game doesn't take the code, try another region."));

        // ---- how to set it up
        var steps = new[]
        {
            "Play Pokémon Ultra Sun or Ultra Moon up to Akala Island (the second island) - the QR gift can be scanned from there on.",
            "Open the QR Scanner in the game (touch-screen menu → QR Scanner → Scan QR Code) and point the 3DS's outer camera at the QR code here. " +
                "Turn the screen brightness up if it won't read.",
            "The game says a gift is waiting for you. A deliveryman (a man in an orange uniform) comes to hand it over - DON'T take the Pikachu yet.",
            "Make room in your party: 5 Pokémon or fewer (the bot reads the Pikachu from your party).",
            "Stand right in front of the deliveryman, facing him, with no text box open (talking to him is what hands over the gift).",
            "Save the game there (X → Save). Every try goes back to this save.",
            "3DS on and connected (ShinyForge Link running, same Wi-Fi as this PC). Optional: open 3DS Capture so a shiny clip can be saved.",
            "Press Start. The bot presses A to take the gift, checks it, and soft resets (L + R + Start + Select) until it's shiny.",
        };
        var stepList = new StackPanel { Spacing = 4 };
        for (int i = 0; i < steps.Length; i++)
            stepList.Children.Add(Skin.T($"{i + 1}.  {steps[i]}", 13, Skin.Text));
        var stepsBox = new Border
        {
            Background = Skin.B(Skin.Panel), CornerRadius = new CornerRadius(8), Padding = new Thickness(12),
            Child = Skin.Column(6, Skin.H2("How to set up the hunt"), stepList,
                Skin.Small("When it's shiny the bot stops with the Pikachu in your party - SAVE THE GAME straight away to keep it. " +
                           "Odds: 1 in 4,096 per try (the Shiny Charm doesn't change gifts). The gift's shiny lock only blocks trainers " +
                           "whose shiny value (TSV) is 1009; the bot checks yours before it starts.")),
        };

        // ---- start / stop
        var status = Skin.T("", 13, Skin.Good);
        var start = new FancyButton("Start Partner Cap Pikachu hunt", Skin.GlyphPlay, Skin.Accent);
        var stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
        void Refresh()
        {
            var running = _giftHunt;
            start.IsEnabled = !running;
            stop.IsEnabled = running;
            status.Text = running ? $"● Hunting Partner Cap Pikachu - {_giftTries:N0} tr{(_giftTries == 1 ? "y" : "ies")} so far" : "";
        }
        start.Click += async (_, _) =>
        {
            start.IsEnabled = false;
            if (!await StartGiftHunt(profile, gift, say, () => Dialogs.Ui(Refresh))) start.IsEnabled = !_giftHunt;
            Refresh();
        };
        stop.Click += (_, _) => { _hunt3ds?.Cancel(); say("Stopping the Partner Cap Pikachu hunt..."); };
        Refresh();

        var top = new WrapPanel { Orientation = Orientation.Horizontal };
        qrColumn.Margin = new Thickness(0, 0, 18, 8);
        stepsBox.MaxWidth = 620;
        stepsBox.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(qrColumn);
        top.Children.Add(stepsBox);
        return Skin.Column(6, Skin.Section("Partner Cap Pikachu (QR code gift)", 14),
            Info("Shiny hunts the Partner Cap Pikachu from the \"I Choose You!\" movie QR code: soft resets at the deliveryman " +
                 "until it's shiny. Scan the QR code below with your game, set up as the steps say, then press Start."),
            top, Skin.Wrap(start, stop), status);
    }

    private volatile bool _giftHunt;

    /// <summary>Connects, checks the game (right game, TSV, room in the party), then runs the gift hunt on its own thread.</summary>
    private async Task<bool> StartGiftHunt(Game3DS profile, GiftTarget gift, Action<string> say, Action changed)
    {
        if (_hunt3ds != null) { say("A 3DS hunt is already running on this game - stop it first."); return false; }
        if (SosRunning) { say("The SOS chain is running - stop it first."); return false; }
        var ip = await IpPrompt.GetChecked3DS(this);
        if (ip == null) return false;
        await Ensure3DSCapture();   // shiny clips come from 3DS Capture
        var bot = new Bot3DS(new Bot3DSOptions { Host = ip, Mode = Hunt3DSMode.GiftSoftReset, Gift = gift });
        bot.Log += s => { _last3dsActivity = DateTime.Now; say(s); };
        bot.Warning += w => HealthMonitor.Report($"3DS hunt ({_game.Title})", HealthState.Warning, w);

        // connect and check before anything is pressed
        List<Bot3DS.GiftCheck> checks;
        try { checks = await Task.Run(() => { bot.Connect(profile.ShinyForgeId); return bot.GiftPreCheck(gift); }); }
        catch (Exception e) { say("Couldn't start: " + e.Message); bot.Close(); return false; }
        foreach (var c in checks) say((c.Blocking ? "✖ " : "✔ ") + c.Text);
        if (checks.Any(c => c.Blocking)) { say("Not started - fix the ✖ line(s) above, then press Start again."); bot.Close(); return false; }

        _giftTries = 0;
        bot.Encounter += (pk, isStop) =>
        {
            _giftTries++;
            changed();
            if (!isStop) return;
            var name = gift.Name;
            OnFound(name, pk.IsShiny);
            if (HuntProfiles.OnFound(HuntProfiles.BotGroup(_game), name, pk.IsShiny) is { } hunt)
                Dialogs.Ui(() => Status($"★ Hunt \"{hunt.Name}\" finished: shiny {name} after {_giftTries:N0} tries ({HuntProfiles.Format(hunt.Time)})."));
            if (AppSettings.Current.NotifyShiny)
                NotifyService.Send((pk.IsShiny ? "✨ Shiny " : "Found ") + name + "!",
                    $"{_game.Title}: {name} after {_giftTries:N0} tries, {(Nature)pk.Nature}. The bot stopped - SAVE THE GAME now to keep it.", important: true);
        };
        Func<string, string> remote = what =>
        {
            if (what != "stop") return "The phone remote can only stop the 3DS bot.";
            _hunt3ds?.Cancel();
            return "Stopping the Partner Cap Pikachu hunt.";
        };
        WebServer.RemoteAction = remote;
        WebServer.RemoteStatus = () => $"Partner Cap Pikachu hunt ({_game.Title}): " + (_giftHunt ? $"{_giftTries:N0} tries" : "stopped");
        StartClipBuffer();
        _hunt3ds = new CancellationTokenSource();
        var token = _hunt3ds.Token;
        _last3dsActivity = DateTime.Now;
        _giftHunt = true;
        Interlocked.Increment(ref _3dsHunts);
        HuntProfiles.SetHunting(_game.Id, true, "the 3DS gift bot", gift.Name);
        changed();
        _ = Task.Run(() =>
        {
            try { bot.Run(token); }
            catch (Exception ex) { say("Stopped: " + ex.Message); }
            finally
            {
                say($"Partner Cap Pikachu hunt ended after {_giftTries:N0} tr{(_giftTries == 1 ? "y" : "ies")}. Log: {Path.Combine(AppPaths.DataDir, "3ds_encounters.csv")}");
                bot.Close();
                _hunt3ds = null;
                _giftHunt = false;
                Interlocked.Decrement(ref _3dsHunts);
                HuntProfiles.SetHunting(_game.Id, false);
                WebServer.ReleaseRemote(remote);
                changed();
                // a little later, so a shiny clip being saved still gets its last seconds
                _ = Task.Delay(TimeSpan.FromSeconds(15)).ContinueWith(_ => Dialogs.Ui(() => { if (_hunt3ds == null && !SosRunning) _clips.Stop(); }));
            }
        });
        return true;
    }
}

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.ThreeDS;

namespace ShinyForge.UI;

/// <summary>
/// "Set up Streamlabs scenes": makes one Streamlabs scene per console (Game Boy … Switch 2) with the game fitted into the
/// console frame. Streamlabs Desktop has to be open; the Switch capture devices are chosen here. (Streamlabs is Windows-only.)
/// </summary>
public sealed class StreamlabsSetupWindow : Window
{
    private const string Skip = "(skip - no capture device for this Switch)";
    private readonly LogView _log = Skin.LogBox(120);

    public StreamlabsSetupWindow(IReadOnlyList<string> videoDevices)
    {
        Title = "ShinyForge - Streamlabs console scenes";
        Icon = App.Icon;
        Width = 660; SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = Skin.B(Skin.Panel);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var devices = new List<string> { Skip };
        devices.AddRange(videoDevices);
        var (guess1, guess2) = StreamlabsService.GuessDevices(videoDevices);
        var sw1 = Skin.Combo(devices, guess1 != null && devices.Contains(guess1) ? guess1 : Skip, 600);
        var sw2 = Skin.Combo(devices, guess2 != null && devices.Contains(guess2) ? guess2 : Skip, 600);
        var go = new FancyButton("Create scenes", Skin.GlyphCheck, Skin.Accent);
        var close = new FancyButton("Close", "", Skin.PanelHi);
        close.Click += (_, _) => Close();
        go.Click += async (_, _) =>
        {
            if (!await EnsureStreamlabsOpen()) return;
            var d1 = sw1.SelectedItem as string is { } a && a != Skip ? a : null;
            var d2 = sw2.SelectedItem as string is { } b && b != Skip ? b : null;
            go.IsEnabled = false;
            _log.Clear();
            _log.Append("Working...");
            try
            {
                // the console pictures come from ShinyForge's GitHub page when this computer doesn't have them yet
                var got = await FramesDownloadService.EnsureAsync(s => Dialogs.Ui(() => _log.Append(s)));
                _log.Append("Setting up the scenes and checking every window fits...");
                var report = await Task.Run(() => { using var sl = StreamlabsService.Connect(); return sl.SetUpAndVerify(d1, d2); });
                if (got != null) report.Insert(0, got);
                foreach (var line in report) _log.Append(line);
                _log.Append("Done - the scenes are in Streamlabs now.");
                AppPaths.Log("Streamlabs scenes: " + string.Join(" | ", report));
            }
            catch (Exception ex) { _log.Append("Couldn't set up the scenes: " + ex.Message); AppPaths.Log("Streamlabs scenes failed: " + ex); }
            finally { go.IsEnabled = true; }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(22, 18), Spacing = 6,
            Children =
            {
                Skin.Small("Game Boy, Game Boy Color, Game Boy Advance, Nintendo DS, 3DS, Switch 1 and Switch 2 - each with the game fitted into the " +
                           "console picture. Scenes that already exist are updated, not duplicated, and the capture sources you already have are reused. " +
                           "Afterwards every window is checked to fit its frame."),
                Skin.T("Switch 1 capture device", 13), sw1,
                Skin.T("Switch 2 capture device", 13), sw2,
                Skin.Small("A Switch scene that already shows a capture card keeps it."),
                _log,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { go, close } },
            },
        };
        Skin.Frame(this, Skin.GlyphRecord, "Streamlabs console scenes", "Create the console scenes in Streamlabs");
        if (!ConsoleFrames.AllPresent)
            _log.Append($"Some console pictures aren't in {ConsoleFrames.Folder} yet - \"Create scenes\" downloads them from ShinyForge's GitHub page first.");
    }

    /// <summary>Streamlabs must be running for its API; offers to start it and waits until it answers.</summary>
    private async Task<bool> EnsureStreamlabsOpen()
    {
        if (StreamlabsService.IsOpen) return true;
        var exe = DependencyService.PathOf("Streamlabs Desktop");
        if (exe == null) { _log.Append("Streamlabs Desktop isn't installed (Tools & Updates can install it)."); return false; }
        if (!await Dialogs.YesNo(this, "Streamlabs Desktop isn't open. Start it now?", "Streamlabs")) return false;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe)! });
        _log.Append("Starting Streamlabs Desktop...");
        for (var i = 0; i < 90 && !StreamlabsService.IsOpen; i++) await Task.Delay(1000);
        if (!StreamlabsService.IsOpen) { _log.Append("Streamlabs didn't start in time - open it and try again."); return false; }
        await Task.Delay(5000); // let it load the scene collection
        return true;
    }
}

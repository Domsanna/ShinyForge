using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// Scarlet / Violet: choose the pattern wild Scatterbug, Spewpa and Vivillon have, and / or add a living dex of every pattern.
/// Makes an edited copy of the save (<see cref="VivillonForms"/>); the save itself is never changed.
/// </summary>
public sealed class VivillonWindow : Window
{
    private readonly Game _game;
    private string? _path;
    private SAV9SV? _sav;
    private readonly TextBlock _saveLine = Skin.T("", 13, Skin.Text);
    private readonly List<RadioButton> _patterns = new();
    private readonly RadioButton _leave = new() { GroupName = "vivillon-pattern", IsChecked = true, Content = Skin.T("Leave it as it is", 13, Skin.Text, wrap: false) };
    private readonly CheckBox _dex = Skin.Check("Add a living dex: one Vivillon of every pattern", false);
    private readonly CheckBox _full = Skin.Check("Scatterbug and Spewpa of every pattern too", false);
    private readonly CheckBox _shiny = Skin.Check("Shiny", false);
    private readonly TextBlock _room = Skin.MutedText("");
    private readonly TextBlock _status = Skin.T("", 13, Skin.Text);
    private readonly FancyButton _make = new("Make an edited copy", Skin.GlyphSave, Skin.Accent);
    private readonly FancyButton _files = new("Save the living dex as .pk9 files", Skin.GlyphFolder, Skin.PanelHi);
    private bool _busy;

    public VivillonWindow(Game game, string? savePath)
    {
        _game = game;
        Title = "ShinyForge - Vivillon patterns";
        Icon = App.Icon;
        Width = 860; Height = 940;
        MinWidth = 640; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Skin.B(Skin.Bg);

        var body = new StackPanel { Margin = new Thickness(20, 16), Spacing = 8 };
        var other = new FancyButton("Choose another save", Skin.GlyphFolder, Skin.PanelHi);
        other.Click += async (_, _) =>
        {
            if (_busy || await Dialogs.PickFile(this, $"A Pokémon {game.Title} save (main)", Path.GetDirectoryName(_path)) is not { } f) return;
            Load(f);
        };
        body.Children.Add(_saveLine);
        body.Children.Add(Skin.Wrap(other));

        body.Children.Add(Skin.Section("Pattern in the wild", 10));
        body.Children.Add(Skin.MutedText("Wild Scatterbug, Spewpa and Vivillon have this pattern, as if a postcard was just sent from Pokémon GO. It lasts about 24 hours, then they are Fancy again. No Pokémon GO account needed."));
        body.Children.Add(_leave);
        var grid = new WrapPanel();
        for (var i = 0; i < VivillonForms.WildPatterns; i++)
        {
            var b = new RadioButton
            {
                GroupName = "vivillon-pattern", Width = 128, Margin = new Thickness(0, 2),
                Content = new StackPanel
                {
                    Children =
                    {
                        new Image { Source = App.LoadBitmap(VivillonForms.Picture(i)), Width = 60, Height = 60, HorizontalAlignment = HorizontalAlignment.Left },
                        Skin.T(VivillonForms.Names[i], 12.5, Skin.Text, wrap: false),
                    },
                },
            };
            b.IsCheckedChanged += (_, _) => Refresh();
            _patterns.Add(b);
            grid.Children.Add(b);
        }
        body.Children.Add(grid);

        body.Children.Add(Skin.Section("Living dex", 10));
        body.Children.Add(_dex);
        body.Children.Add(Skin.Wrap(_full, _shiny));
        body.Children.Add(_room);
        body.Children.Add(Skin.MutedText("The Poké Ball pattern is the official 2014 gift: always a Vivillon and never shiny. PKHeX marks it as missing a Pokémon HOME tracker, " +
                                         "because only HOME can give it one. These Pokémon are made by PKHeX, not caught: HOME or online play may refuse them."));
        foreach (var c in new[] { _dex, _full, _shiny }) c.IsCheckedChanged += (_, _) => Refresh();

        _make.Click += async (_, _) => await MakeCopy();
        _files.Click += async (_, _) => await MakeFiles();
        var close = new FancyButton("Close", "", Skin.PanelHi);
        close.Click += (_, _) => Close();
        var bar = Skin.Bar(Skin.Column(8, _status, Skin.Wrap(_make, _files, close)));
        DockPanel.SetDock(bar, Dock.Bottom);
        Content = new DockPanel { Children = { bar, new ScrollViewer { Content = body } } };
        Skin.Frame(this, Skin.GlyphSparkle, "Vivillon patterns", $"Pokémon {game.Title} - makes an edited copy, your own save is never changed");
        Load(savePath);
    }

    /// <summary>The pattern to set; null = leave it. The save's own can be chosen too: that starts its 24 hours again.</summary>
    private byte? Chosen => _patterns.FindIndex(b => b.IsChecked == true) is var i and >= 0 ? (byte)i : null;
    private VivillonForms.Dex Dex => new(_full.IsChecked == true, _shiny.IsChecked == true);

    private void Load(string? path)
    {
        _status.Text = "";
        try
        {
            _sav = path == null ? null : VivillonForms.Read(path);
            _path = path;
        }
        catch (Exception ex)
        {
            Say(ex.Message, Skin.Warn);   // keep the save that was open
            return;
        }
        if (_sav == null) _saveLine.Text = $"No Pokémon {_game.Title} save found yet. Choose the save file (main) from a Checkpoint or JKSV backup.";
        else
        {
            var now = VivillonForms.Current(_sav);
            _saveLine.Text = $"Save: {_path}\nTrainer {_sav.OT}  •  Pokémon {(_sav.Version == GameVersion.SL ? "Scarlet" : "Violet")}  •  " +
                             (now is { } n ? $"pattern now: {VivillonForms.Names[n]}" : "no postcard pattern active, so wild ones are Fancy");
        }
        Refresh();
    }

    private void Refresh()
    {
        var dex = _dex.IsChecked == true;
        _full.IsEnabled = _shiny.IsEnabled = dex;
        var need = VivillonForms.DexCount(Dex.FullLine);
        var fits = _sav != null && VivillonForms.EmptySlots(_sav) >= need;
        _room.Text = !dex || _sav == null ? "Only empty box slots are used. Nothing in your boxes is replaced."
            : fits ? $"{need} Pokémon, in {VivillonForms.Where(_sav, VivillonForms.FindRoom(_sav, need)!)}. Nothing in your boxes is replaced."
            : $"{need} Pokémon need {need} empty box slots, and this save has {VivillonForms.EmptySlots(_sav)}. Make room in the game, or save them as .pk9 files.";
        _make.IsEnabled = !_busy && _sav != null && (dex ? fits : Chosen != null);
        _files.IsEnabled = !_busy && _sav != null && dex;
    }

    private void Say(string text, Avalonia.Media.Color color) { _status.Text = text; _status.Foreground = Skin.B(color); }

    private async Task Work(Func<Task> work)
    {
        _busy = true;
        Refresh();
        Say("Working...", Skin.Muted);
        try { await work(); }
        catch (Exception ex) { AppPaths.Log("Vivillon patterns: " + ex); Say("✘ " + ex.Message, Skin.Bad); }
        _busy = false;
        Refresh();
    }

    private Task MakeCopy() => Work(async () =>
    {
        var (path, pattern, dex) = (_path!, Chosen, _dex.IsChecked == true ? Dex : null);
        var r = await Task.Run(() => VivillonForms.SaveCopy(_game, path, pattern, dex));
        var what = string.Join(" and ", new[] { pattern is { } p ? $"the {VivillonForms.Names[p]} pattern" : null, r.Added > 0 ? $"{r.Added} Pokémon in {r.Boxes}" : null }.OfType<string>());
        Say($"✔ Edited copy made, with {what}. Your own save wasn't changed.", Skin.Good);
        var folder = Path.GetDirectoryName(r.Path)!;
        if (await Dialogs.Show(this,
                $"The edited copy has {what}:\n{folder}\n\n" +
                "To play with it:\n" +
                "  1. Close the game and back up your save with Checkpoint or JKSV. Keep that backup.\n" +
                "  2. Copy the files from this folder into a new backup folder of the game on the SD card.\n" +
                "  3. Restore that backup with Checkpoint or JKSV, then open the game.\n\n" +
                "Anything you did in the game after this save was made isn't in the copy." +
                (pattern != null ? " The pattern counts from now, and the game goes back to Fancy after about 24 hours, so restore it soon." : ""),
                "Vivillon patterns", "Open folder", Dialogs.Ok) == "Open folder")
            OsInfo.OpenFolder(folder);
    });

    private async Task MakeFiles()
    {
        if (await Dialogs.PickFolder(this, "Folder for the .pk9 files") is not { } folder) return;
        await Work(async () =>
        {
            var (path, dex) = (_path!, Dex);
            var n = await Task.Run(() => VivillonForms.SaveFiles(path, dex, folder));
            Say($"✔ {n} .pk9 files saved in {folder}.", Skin.Good);
        });
    }
}

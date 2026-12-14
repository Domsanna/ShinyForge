using Avalonia;
using Avalonia.Controls;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// FullDex for one DS / GBA game: install it, play the game in it, and use the save it writes (on this computer, a Switch SD
/// card in a card reader, or read from FullDex on the Switch over WiFi) for the Collection Tracker, DexTracker and the
/// Pokémon HOME export.
/// </summary>
public sealed class FullDexWindow : Window
{
    private readonly Game _game;
    private readonly Action<FoundSave> _use;
    private readonly TextBlock _app = Skin.T(""), _rom = Skin.Small(""), _status = Skin.T("", 12, Skin.Accent2);
    private readonly ListBox _saves = new() { Height = 170, Background = Skin.B(Skin.PanelHi) };
    private readonly FancyButton _install = new("Install FullDex", Skin.GlyphDownload, Skin.Accent);
    private readonly FancyButton _choose = new("Choose FullDex program...", Skin.GlyphFolder, Skin.PanelHi);
    private readonly FancyButton _play;
    private readonly FancyButton _roms = new("Open ROMs folder", Skin.GlyphFolder, Skin.PanelHi);
    private readonly FancyButton _useSave = new("Use this save", Skin.GlyphCheck, Skin.Accent);
    private readonly FancyButton _refresh = new("Look again", Skin.GlyphSync, Skin.PanelHi);
    private readonly FancyButton _switch = new("Read from FullDex on my Switch (WiFi)", Skin.GlyphWifi, Skin.PanelHi);
    private readonly FancyButton _openSaves = new("Open saves folder", Skin.GlyphFolder, Skin.PanelHi);
    private List<FoundSave> _found = new();
    private bool _busy;

    public FullDexWindow(Game game, Action<FoundSave> use)
    {
        _game = game;
        _use = use;
        _play = new FancyButton($"Play {game.Title} in FullDex", Skin.GlyphPlay, Skin.Accent);
        Title = $"ShinyForge - FullDex (Pokémon {game.Title})";
        Icon = App.Icon;
        Width = 840; Height = 680;
        MinWidth = 700; MinHeight = 480;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        static TextBlock Head(string t) { var h = Skin.H2(t); h.Margin = new Thickness(0, 12, 0, 4); return h; }
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 6,
                Children =
                {
                    Skin.Small("FullDex (mamesj/fulldex) plays the DS games Diamond to White 2 and the GBA games Ruby to LeafGreen in widescreen at 60 fps " +
                               "(melonDS and mGBA inside), on a PC, a Mac, Linux, Android, iPhone and the Switch. You bring your own ROMs - neither program " +
                               "comes with any. ShinyForge installs and starts it and reads the save it writes; it never changes FullDex or its saves."),
                    Head("FullDex"), _app, Skin.Wrap(_install, _choose), Skin.Wrap(_play, _roms), _rom,
                    Head($"Pokémon {game.Title} saves from FullDex"),
                    Skin.Small("Found in FullDex's saves folder, on a Switch SD card in this computer (/switch/pokemon-ds-wide/saves) and in saves read from " +
                               "the Switch. \"Use this save\" makes it this game's save for its Collection tab, DexTracker and the Pokémon HOME export - " +
                               "the tracker updates when FullDex saves again (turn automatic monitoring on)."),
                    _saves, Skin.Wrap(_useSave, _refresh, _openSaves), Skin.Wrap(_switch), _status,
                },
            },
        };
        Skin.Frame(this, Skin.GlyphPlay, "FullDex", $"Pokémon {game.Title} in widescreen, and its saves");

        _install.Click += async (_, _) => await Install();
        _choose.Click += async (_, _) => await ChooseProgram();
        _play.Click += (_, _) => Play();
        _roms.Click += (_, _) =>
        {
            if (FullDexService.RomsFolder() is not { } r) return;
            Directory.CreateDirectory(r);
            OsInfo.OpenFolder(r);
        };
        _useSave.Click += (_, _) => UseSelected();
        _saves.DoubleTapped += (_, _) => UseSelected();
        _refresh.Click += (_, _) => Look(null);
        _openSaves.Click += (_, _) =>
        {
            var p = _saves.SelectedIndex >= 0 && _saves.SelectedIndex < _found.Count ? Path.GetDirectoryName(_found[_saves.SelectedIndex].Path)
                  : FullDexService.SaveFolders().FirstOrDefault();
            if (p != null) OsInfo.OpenFolder(p);
            else _status.Text = "No FullDex saves folder yet - FullDex makes it the first time it starts.";
        };
        _switch.Click += async (_, _) => await ReadFromSwitch();
        Opened += (_, _) => Look(null);
    }

    private void SetStatus(string text, Avalonia.Media.Color color)
    {
        _status.Text = text;
        _status.Foreground = Skin.B(color);
    }

    /// <summary>Looks for FullDex, the ROM and the saves again; <paramref name="keep"/> = a result line to keep showing first.</summary>
    private async void Look(string? keep)
    {
        if (_busy) return;
        _busy = true;
        if (keep == null) SetStatus("Looking for FullDex and its saves...", Skin.Accent2);
        try
        {
            var r = await Task.Run(() =>
            {
                var app = FullDexService.FindApp();
                var folders = FullDexService.SaveFolders(app);
                return (App: app, Version: FullDexService.InstalledVersion(app), Roms: FullDexService.RomsFolder(app),
                        Rom: FullDexService.RomsFor(_game, FullDexService.RomsFolder(app)), Saves: FullDexService.FindSaves(_game, folders),
                        Unread: FullDexService.FindUnreadSaves(_game, folders), RomNamed: FullDexService.FindRomNamedSaves(_game, FullDexService.RomFolders(app)));
            });
            _app.Foreground = Skin.B(r.App != null ? Skin.Good : Skin.Warn);
            _app.Text = r.App != null
                ? $"✔ FullDex{(r.Version != null ? " " + r.Version : "")} - {r.App}\n    It updates itself when it starts."
                : "FullDex isn't installed - Install FullDex downloads it from its GitHub releases (checked against its SHA-256 checksums), or choose a copy you already have.";
            _install.IsVisible = r.App == null;
            _play.IsEnabled = _roms.IsEnabled = r.App != null;
            _rom.Foreground = Skin.B(r.Rom.Count > 0 ? Skin.Muted : Skin.Warn);
            _rom.Text = r.App == null ? ""
                : r.Rom.Count > 0 ? $"ROM: {string.Join(", ", r.Rom.Select(Path.GetFileName))}  ({r.Roms})"
                : $"No Pokémon {_game.Title} ROM in FullDex's ROMs folder yet ({r.Roms}) - put your own dump there. FullDex opens on its game list until then.";
            // FullDex's own saves first, then the ones named after the ROM (another emulator's - FullDex doesn't play those)
            _found = r.Saves.Concat(r.RomNamed.Saves).ToList();
            _saves.ItemsSource = r.Saves.Select(s =>
            {
                var lang = FullDexService.LanguageOfSave(Path.GetFileName(s.Path));
                return $"{Path.GetFileName(s.Path)}{(lang.Length > 0 ? $" ({lang})" : "")}  -  {s.Save.OT}, {s.Save.PlayedHours}h {s.Save.PlayedMinutes:00}m, " +
                       $"saved {File.GetLastWriteTime(s.Path):yyyy-MM-dd HH:mm}  -  {Path.GetDirectoryName(s.Path)}";
            }).Concat(r.RomNamed.Saves.Select(s =>
                $"{Path.GetFileName(s.Path)} (named after the ROM - not the one FullDex plays)  -  {s.Save.OT}, {s.Save.PlayedHours}h {s.Save.PlayedMinutes:00}m, " +
                $"saved {File.GetLastWriteTime(s.Path):yyyy-MM-dd HH:mm}  -  {Path.GetDirectoryName(s.Path)}")).ToList();
            if (_found.Count > 0) _saves.SelectedIndex = 0;
            _useSave.IsEnabled = _found.Count > 0;
            var unread = r.Unread.Count == 0 ? ""
                : $"\n{string.Join(", ", r.Unread.Select(u => $"{Path.GetFileName(u)} ({Path.GetFileName(Path.GetDirectoryName(u))})"))}: no saved game in it yet - " +
                  "the game was started but not saved. Save in the game (its own Save, not a FullDex save state), then look again.";
            var text = (keep != null ? keep + "\n" : "") + (r.Saves.Count > 0
                ? $"{r.Saves.Count} FullDex save(s) of Pokémon {_game.Title} found (newest first)."
                : r.Unread.Count > 0 ? $"No readable FullDex save of Pokémon {_game.Title} yet."
                : $"No FullDex save of Pokémon {_game.Title} found yet - FullDex writes one when you save in the game.")
                + (r.RomNamed.Saves.Count > 0 ? $" {r.RomNamed.Saves.Count} save(s) named after the ROM." : "");
            var warning = FullDexService.NotPlayingWarning(_game, r.Saves, r.Unread, r.RomNamed.Saves);
            text += warning != null ? "\n" + warning : unread;
            SetStatus(text, warning != null || (r.Saves.Count == 0 && r.Unread.Count > 0) ? Skin.Warn : Skin.Accent2);
        }
        catch (Exception e) { SetStatus("Couldn't look for FullDex: " + e.Message, Skin.Warn); }
        finally { _busy = false; }
    }

    private async Task Install()
    {
        _install.IsEnabled = false;
        try { SetStatus("✔ " + await FullDexService.Install(s => Dialogs.Ui(() => _status.Text = s)), Skin.Good); }
        catch (Exception ex)
        {
            AppPaths.Log("FullDex install failed: " + ex);
            SetStatus("FullDex wasn't installed: " + ex.Message, Skin.Bad);
        }
        finally
        {
            _install.IsEnabled = true;
            Look(null);
        }
    }

    private async Task ChooseProgram()
    {
        var file = await Dialogs.PickFile(this, "Choose FullDex (Pokemon Fulldex)", null,
            OsInfo.IsWindows ? ("FullDex", new[] { "Pokemon Fulldex.exe", "*.exe" }) : ("FullDex", new[] { "*" }));
        if (file == null) return;
        AppSettings.Current.FullDexPath = file;
        AppSettings.Current.Save();
        Look(null);
    }

    private void Play()
    {
        try
        {
            FullDexService.Launch(_game);
            SetStatus($"FullDex started on Pokémon {_game.Title}. Save in the game, then \"Look again\" here (or let the tracker's monitoring pick it up).", Skin.Good);
        }
        catch (Exception ex) { SetStatus("Couldn't start FullDex: " + ex.Message, Skin.Bad); }
    }

    private void UseSelected()
    {
        if (_saves.SelectedIndex < 0 || _saves.SelectedIndex >= _found.Count) return;
        var s = _found[_saves.SelectedIndex];
        _use(s);
        SetStatus($"✔ {Path.GetFileName(s.Path)} is now Pokémon {_game.Title}'s save in ShinyForge.", Skin.Good);
    }

    private async Task ReadFromSwitch()
    {
        var ip = await IpPrompt.GetOrAskSwitch(this);
        if (ip == null) return;
        _switch.IsEnabled = false;
        string? result = null;
        try
        {
            while (true)
            {
                SetStatus($"Connecting to the Switch at {ip} (FTP)...", Skin.Accent2);
                var host = ip;
                if (await Task.Run(() => ConsoleSdService.FindPort(host)) is { } port)
                {
                    var r = await Task.Run(() => FullDexService.CopyFromSwitch(host, port, _game, s => Dialogs.Ui(() => _status.Text = s)));
                    result = r.Saves + r.RomSaves > 0
                        ? $"✔ Copied {r.Saves} FullDex save file(s)" + (r.RomSaves > 0 ? $" and {r.RomSaves} save(s) named after the ROM" : "") +
                          $" of Pokémon {_game.Title} from the Switch (nothing on the Switch was changed)."
                        : $"FullDex is on the Switch, but it has no save of Pokémon {_game.Title} yet.";
                    SetStatus(result, r.Saves + r.RomSaves > 0 ? Skin.Good : Skin.Warn);
                    break;
                }
                var answer = await Dialogs.Show(this, ConsoleSdService.HowToTurnOn(true, ip), "ShinyForge - read FullDex's saves from the Switch",
                    "Try again", "Enter a different IP address", Dialogs.Cancel);
                if (answer is null or Dialogs.Cancel) { _status.Text = ""; return; }
                if (answer == "Enter a different IP address" && (ip = await IpPrompt.AskSwitch(this)) == null) { _status.Text = ""; return; }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("FullDex Switch read failed: " + ex);
            SetStatus("Couldn't read FullDex's saves from the Switch: " + ex.Message, Skin.Bad);
            return;
        }
        finally { _switch.IsEnabled = true; }
        Look(result);
    }
}

using Avalonia;
using Avalonia.Controls;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// mGBA for one Game Boy / Game Boy Color game: finds the game's ROMs in the ROMs folders by their header, reads the save
/// mGBA keeps beside each (on this computer, a Switch SD card in a card reader, or from the Switch over WiFi) and makes it
/// this game's save for the Collection Tracker, DexTracker and the Pokémon HOME export.
/// </summary>
public sealed class MgbaWindow : Window
{
    private readonly Game _game;
    private readonly Action<FoundSave> _use;
    private readonly TextBlock _folders = Skin.Small(""), _roms = Skin.Small(""), _status = Skin.T("", 12, Skin.Accent2);
    private readonly ListBox _saves = new() { Height = 170, Background = Skin.B(Skin.PanelHi) };
    private readonly FancyButton _choose = new("Choose ROMs folder...", Skin.GlyphFolder, Skin.PanelHi);
    private readonly FancyButton _openRoms = new("Open ROMs folder", Skin.GlyphFolder, Skin.PanelHi);
    private readonly FancyButton _useSave = new("Use this save", Skin.GlyphCheck, Skin.Accent);
    private readonly FancyButton _refresh = new("Look again", Skin.GlyphSync, Skin.PanelHi);
    private readonly FancyButton _openSave = new("Open save's folder", Skin.GlyphFolder, Skin.PanelHi);
    private readonly FancyButton _switch = new("Read from mGBA on my Switch (WiFi)", Skin.GlyphWifi, Skin.PanelHi);
    private List<FoundSave> _found = new();
    private List<string> _romFolders = new();
    private bool _busy;

    public MgbaWindow(Game game, Action<FoundSave> use)
    {
        _game = game;
        _use = use;
        Title = $"ShinyForge - mGBA (Pokémon {game.Title})";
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
                    Skin.Small("mGBA (mgba.io) plays the Game Boy and Game Boy Color games - on the Switch as homebrew, and on a PC. It keeps each game's " +
                               "save beside its ROM under the ROM's name (Pokemon Crystal.gbc → Pokemon Crystal.sav). ShinyForge finds the ROMs, tells the " +
                               "games apart by the ROM's header and reads the save beside each - it never changes your ROMs or saves. You bring your own ROMs."),
                    Head("ROMs folders"), _folders, Skin.Wrap(_choose, _openRoms), _roms,
                    Head($"Pokémon {game.Title} saves from mGBA"),
                    Skin.Small("\"Use this save\" makes it this game's save for its Collection tab, DexTracker and the Pokémon HOME export. On the Switch, " +
                               "open ftpd (or Checkpoint's FTP server) and read the saves over WiFi: the ROMs folders there are FullDex's " +
                               "(/switch/pokemon-ds-wide/roms), mGBA's own folder and /roms."),
                    _saves, Skin.Wrap(_useSave, _refresh, _openSave), Skin.Wrap(_switch), _status,
                },
            },
        };
        Skin.Frame(this, Skin.GlyphPlay, "mGBA", $"Pokémon {game.Title} on mGBA, and its saves");

        _choose.Click += async (_, _) => await ChooseFolder();
        _openRoms.Click += (_, _) =>
        {
            if (_romFolders.FirstOrDefault() is { } f) OsInfo.OpenFolder(f);
            else SetStatus("No ROMs folder yet - choose the folder with your Game Boy ROMs.", Skin.Warn);
        };
        _useSave.Click += (_, _) => UseSelected();
        _saves.DoubleTapped += (_, _) => UseSelected();
        _refresh.Click += (_, _) => Look(null);
        _openSave.Click += (_, _) =>
        {
            if (_saves.SelectedIndex >= 0 && _saves.SelectedIndex < _found.Count) OsInfo.OpenFolder(Path.GetDirectoryName(_found[_saves.SelectedIndex].Path)!);
        };
        _switch.Click += async (_, _) => await ReadFromSwitch();
        Opened += (_, _) => Look(null);
    }

    private void SetStatus(string text, Avalonia.Media.Color color)
    {
        _status.Text = text;
        _status.Foreground = Skin.B(color);
    }

    /// <summary>Looks for the ROMs and saves again; <paramref name="keep"/> = a result line to keep showing first.</summary>
    private async void Look(string? keep)
    {
        if (_busy) return;
        _busy = true;
        if (keep == null) SetStatus("Looking for the ROMs and their saves...", Skin.Accent2);
        try
        {
            var r = await Task.Run(() =>
            {
                var folders = MgbaService.RomFolders();
                return (Folders: folders, Roms: MgbaService.RomsFor(_game, folders), Saves: MgbaService.FindSaves(_game, folders),
                        Unread: MgbaService.FindUnreadSaves(_game, folders));
            });
            _romFolders = r.Folders;
            _folders.Text = r.Folders.Count > 0
                ? "Searched: " + string.Join("   •   ", r.Folders)
                : "No ROMs folder found on this computer - choose the folder with your Game Boy ROMs, or read the saves from the Switch.";
            _folders.Foreground = Skin.B(r.Folders.Count > 0 ? Skin.Muted : Skin.Warn);
            _openRoms.IsEnabled = r.Folders.Count > 0;
            _roms.Text = r.Roms.Count == 0 ? $"No Pokémon {_game.Title} ROM in these folders."
                : "ROM: " + string.Join(", ", r.Roms.Select(x => Path.GetFileName(x.Rom) + (File.Exists(x.SavePath) ? "" : " (no save beside it yet)")));
            _found = r.Saves;
            _saves.ItemsSource = r.Saves.Select(s =>
                $"{Path.GetFileName(s.Path)}  -  {s.Save.OT}, {s.Save.PlayedHours}h {s.Save.PlayedMinutes:00}m, saved {File.GetLastWriteTime(s.Path):yyyy-MM-dd HH:mm}  -  " +
                (Path.GetDirectoryName(Path.GetDirectoryName(s.Path)) is { } up && Path.GetFullPath(up).Equals(Path.GetFullPath(MgbaService.SwitchCopyDir), StringComparison.OrdinalIgnoreCase)
                    ? "read from the Switch" : Path.GetDirectoryName(s.Path))).ToList();
            if (_found.Count > 0) _saves.SelectedIndex = 0;
            _useSave.IsEnabled = _openSave.IsEnabled = _found.Count > 0;
            var unread = r.Unread.Count == 0 ? ""
                : $"\n{string.Join(", ", r.Unread.Select(Path.GetFileName))}: not a save PKHeX can read - a game started but never saved in the game?";
            var text = (keep != null ? keep + "\n" : "") + (r.Saves.Count > 0
                ? $"{r.Saves.Count} save(s) of Pokémon {_game.Title} found (newest first)."
                : $"No save of Pokémon {_game.Title} found yet.") + unread;
            SetStatus(text, r.Saves.Count == 0 && r.Unread.Count > 0 ? Skin.Warn : Skin.Accent2);
        }
        catch (Exception e) { SetStatus("Couldn't look for the ROMs: " + e.Message, Skin.Warn); }
        finally { _busy = false; }
    }

    private async Task ChooseFolder()
    {
        var folder = await Dialogs.PickFolder(this, "The folder with your Game Boy ROMs (and mGBA's saves beside them)", AppSettings.Current.MgbaRomsFolder);
        if (folder == null) return;
        AppSettings.Current.MgbaRomsFolder = folder;
        AppSettings.Current.Save();
        Look(null);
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
                    var r = await Task.Run(() => MgbaService.CopyFromSwitch(host, port, _game, s => Dialogs.Ui(() => _status.Text = s)));
                    result = r.Saves > 0
                        ? $"✔ Copied {r.Saves} save file(s) of Pokémon {_game.Title} from the Switch ({r.Roms} Game Boy ROM(s) checked; nothing on the Switch was changed)."
                        : $"No save of Pokémon {_game.Title} beside a ROM on the Switch ({r.Roms} Game Boy ROM(s) with a save found).";
                    SetStatus(result, r.Saves > 0 ? Skin.Good : Skin.Warn);
                    break;
                }
                var answer = await Dialogs.Show(this, ConsoleSdService.HowToTurnOn(true, ip), "ShinyForge - read mGBA's saves from the Switch",
                    "Try again", "Enter a different IP address", Dialogs.Cancel);
                if (answer is null or Dialogs.Cancel) { _status.Text = ""; return; }
                if (answer == "Enter a different IP address" && (ip = await IpPrompt.AskSwitch(this)) == null) { _status.Text = ""; return; }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("mGBA Switch read failed: " + ex);
            SetStatus("Couldn't read the saves from the Switch: " + ex.Message, Skin.Bad);
            return;
        }
        finally { _switch.IsEnabled = true; }
        Look(result);
    }
}

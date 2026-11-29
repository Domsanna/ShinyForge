using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// FullDex for one DS / GBA game: install it, play the game in it, and use the save it writes (on this PC, a Switch SD
/// card in a card reader, or read from FullDex on the Switch over WiFi) for the Collection Tracker, DexTracker and the
/// Pokémon HOME export.
/// </summary>
public sealed class FullDexForm : Form
{
    private readonly Game _game;
    private readonly Action<FoundSave> _use;
    private readonly Label _app = Theme.Label("", Theme.Body, Theme.Text, false);
    private readonly Label _rom = Theme.Label("", Theme.Small, Theme.Muted, false);
    private readonly ListBox _saves = new() { Width = 760, Height = 150, IntegralHeight = false };
    private readonly Label _status = Theme.Label("", Theme.Small, Theme.Accent2, false);
    private readonly FancyButton _install = new("Install FullDex", Theme.GlyphDownload, Theme.Accent);
    private readonly FancyButton _choose = new("Choose FullDex program...", Theme.GlyphFolder, Theme.PanelHi);
    private readonly FancyButton _play;
    private readonly FancyButton _roms = new("Open ROMs folder", Theme.GlyphFolder, Theme.PanelHi);
    private readonly FancyButton _useSave = new("Use this save", Theme.GlyphCheck, Theme.Accent);
    private readonly FancyButton _refresh = new("Look again", Theme.GlyphSync, Theme.PanelHi);
    private readonly FancyButton _switch = new("Read from FullDex on my Switch (WiFi)", Theme.GlyphWifi, Theme.PanelHi);
    private readonly FancyButton _openSaves = new("Open saves folder", Theme.GlyphFolder, Theme.PanelHi);
    private List<FoundSave> _found = new();
    private bool _busy;

    public FullDexForm(Game game, Action<FoundSave> use)
    {
        _game = game;
        _use = use;
        _play = new FancyButton($"Play {game.Title} in FullDex", Theme.GlyphPlay, Theme.Accent);
        Text = $"ShinyForge - FullDex (Pokémon {game.Title})";
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        Size = new Size(840, 640);
        MinimumSize = new Size(700, 480);
        StartPosition = FormStartPosition.CenterParent;
        Load += (_, _) =>
        {
            var wa = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, wa.Width), Math.Min(Height, wa.Height));
            Location = new Point(Math.Clamp(Left, wa.Left, wa.Right - Width), Math.Clamp(Top, wa.Top, wa.Bottom - Height));
        };
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16), BackColor = Theme.Bg };
        Label Head(string t) { var l = Theme.Label(t, Theme.H2, Theme.Text); l.Margin = new Padding(0, 12, 0, 4); return l; }
        Label Note(string t, int h)
        {
            var l = Theme.Label(t, Theme.Small, Theme.Muted, false);
            l.Width = 770; l.Height = h;
            return l;
        }
        FlowLayoutPanel Line(params Control[] cs)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(780, 0), BackColor = Theme.Bg, Margin = new Padding(0, 2, 0, 2) };
            p.Controls.AddRange(cs);
            return p;
        }

        body.Controls.Add(Note(
            "FullDex (mamesj/fulldex) plays the DS games Diamond to White 2 and the GBA games Ruby to LeafGreen in widescreen at 60 fps " +
            "(melonDS and mGBA inside), on a PC, a Mac, Linux, Android, iPhone and the Switch. You bring your own ROMs - neither program " +
            "comes with any. ShinyForge installs and starts it and reads the save it writes; it never changes FullDex or its saves.", 52));
        body.Controls.Add(Head("FullDex"));
        _app.Width = 770; _app.Height = 40;
        body.Controls.Add(_app);
        body.Controls.Add(Line(_install, _choose));
        body.Controls.Add(Line(_play, _roms));
        _rom.Width = 770; _rom.Height = 36;
        body.Controls.Add(_rom);

        body.Controls.Add(Head($"Pokémon {game.Title} saves from FullDex"));
        body.Controls.Add(Note(
            "Found in FullDex's saves folder, on a Switch SD card in this PC (/switch/pokemon-ds-wide/saves) and in saves read from " +
            "the Switch. \"Use this save\" makes it this game's save for the Collection Tracker, DexTracker and the Pokémon HOME export - " +
            "the tracker updates when FullDex saves again (turn automatic monitoring on).", 52));
        _saves.BackColor = Theme.PanelHi; _saves.ForeColor = Theme.Text; _saves.BorderStyle = BorderStyle.None;
        body.Controls.Add(_saves);
        body.Controls.Add(Line(_useSave, _refresh, _openSaves));
        body.Controls.Add(Line(_switch));
        _status.Width = 770; _status.Height = 80;
        body.Controls.Add(_status);
        body.Controls.Add(new Panel { Width = 10, Height = 20, BackColor = Theme.Bg });   // room below the last line when scrolled
        Controls.Add(body);

        _install.Click += async (_, _) => await Install();
        _choose.Click += (_, _) => ChooseProgram();
        _play.Click += (_, _) => Play();
        _roms.Click += (_, _) =>
        {
            var r = FullDexService.RomsFolder();
            if (r == null) return;
            Directory.CreateDirectory(r);
            OsInfo.OpenFolder(r);
        };
        _useSave.Click += (_, _) => UseSelected();
        _saves.DoubleClick += (_, _) => UseSelected();
        _refresh.Click += (_, _) => Refresh();
        _openSaves.Click += (_, _) =>
        {
            var p = _saves.SelectedIndex >= 0 && _saves.SelectedIndex < _found.Count ? Path.GetDirectoryName(_found[_saves.SelectedIndex].Path)
                  : FullDexService.SaveFolders().FirstOrDefault();
            if (p != null) OsInfo.OpenFolder(p);
            else _status.Text = "No FullDex saves folder yet - FullDex makes it the first time it starts.";
        };
        _switch.Click += async (_, _) => await ReadFromSwitch();
        Shown += (_, _) => Refresh();
    }

    private new void Refresh() => Refresh(null);

    /// <summary>Looks for FullDex, the ROM and the saves again; <paramref name="keep"/> = a result line to keep showing first.</summary>
    private void Refresh(string? keep)
    {
        if (_busy) return;
        _busy = true;
        if (keep == null) _status.Text = "Looking for FullDex and its saves...";
        Task.Run(() =>
        {
            var app = FullDexService.FindApp();
            return (App: app, Version: FullDexService.InstalledVersion(app), Roms: FullDexService.RomsFolder(app),
                    Rom: FullDexService.RomsFor(_game, FullDexService.RomsFolder(app)), Saves: FullDexService.FindSaves(_game, FullDexService.SaveFolders(app)),
                    Unread: FullDexService.FindUnreadSaves(_game, FullDexService.SaveFolders(app)));
        }).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                _busy = false;
                if (t.IsFaulted)
                {
                    _status.ForeColor = Theme.Warn;
                    _status.Text = "Couldn't look for FullDex: " + t.Exception!.GetBaseException().Message;
                    return;
                }
                var r = t.Result;
                _app.ForeColor = r.App != null ? Theme.Good : Theme.Warn;
                _app.Text = r.App != null
                    ? $"✔ FullDex{(r.Version != null ? " " + r.Version : "")} - {r.App}\n    It updates itself when it starts."
                    : "FullDex isn't installed - Install FullDex downloads it from its GitHub releases (checked against its SHA-256 checksums), or choose a copy you already have.";
                _install.Visible = r.App == null;
                _play.Enabled = _roms.Enabled = r.App != null;
                _rom.ForeColor = r.Rom.Count > 0 ? Theme.Muted : Theme.Warn;
                _rom.Text = r.App == null ? ""
                    : r.Rom.Count > 0 ? $"ROM: {string.Join(", ", r.Rom.Select(Path.GetFileName))}  ({r.Roms})"
                    : $"No Pokémon {_game.Title} ROM in FullDex's ROMs folder yet ({r.Roms}) - put your own dump there. FullDex opens on its game list until then.";
                _found = r.Saves;
                _saves.Items.Clear();
                foreach (var s in r.Saves)
                {
                    var lang = FullDexService.LanguageOfSave(Path.GetFileName(s.Path));
                    _saves.Items.Add($"{Path.GetFileName(s.Path)}{(lang.Length > 0 ? $" ({lang})" : "")}  -  {s.Save.OT}, {s.Save.PlayedHours}h {s.Save.PlayedMinutes:00}m, " +
                                     $"saved {File.GetLastWriteTime(s.Path):yyyy-MM-dd HH:mm}  -  {Path.GetDirectoryName(s.Path)}");
                }
                if (_saves.Items.Count > 0) _saves.SelectedIndex = 0;
                _useSave.Enabled = _saves.Items.Count > 0;
                var unread = r.Unread.Count == 0 ? ""
                    : $"\n{string.Join(", ", r.Unread.Select(u => $"{Path.GetFileName(u)} ({Path.GetFileName(Path.GetDirectoryName(u))})"))}: no saved game in it yet - " +
                      "the game was started but not saved. Save in the game (its own Save, not a FullDex save state), then look again.";
                _status.ForeColor = r.Saves.Count == 0 && r.Unread.Count > 0 ? Theme.Warn : keep != null ? _status.ForeColor : Theme.Accent2;
                _status.Text = (keep != null ? keep + "\n" : "") + (r.Saves.Count > 0
                    ? $"{r.Saves.Count} FullDex save(s) of Pokémon {_game.Title} found (newest first)."
                    : r.Unread.Count > 0 ? $"No readable FullDex save of Pokémon {_game.Title} yet."
                    : $"No FullDex save of Pokémon {_game.Title} found yet - FullDex writes one when you save in the game.") + unread;
            });
        });
    }

    private async Task Install()
    {
        _install.Enabled = false;
        try
        {
            var msg = await FullDexService.Install(s => BeginInvoke(() => _status.Text = s));
            _status.ForeColor = Theme.Good;
            _status.Text = "✔ " + msg;
        }
        catch (Exception ex)
        {
            AppPaths.Log("FullDex install failed: " + ex);
            _status.ForeColor = Theme.Bad;
            _status.Text = "FullDex wasn't installed: " + ex.Message;
        }
        finally
        {
            _install.Enabled = true;
            Refresh();
        }
    }

    private void ChooseProgram()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Choose FullDex (Pokemon Fulldex.exe)",
            Filter = OsInfo.IsWindows ? "FullDex|Pokemon Fulldex.exe;*.exe|All files|*.*" : "All files|*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        AppSettings.Current.FullDexPath = dlg.FileName;
        AppSettings.Current.Save();
        Refresh();
    }

    private void Play()
    {
        try
        {
            FullDexService.Launch(_game);
            _status.ForeColor = Theme.Good;
            _status.Text = $"FullDex started on Pokémon {_game.Title}. Save in the game, then \"Look again\" here (or let the tracker's monitoring pick it up).";
        }
        catch (Exception ex)
        {
            _status.ForeColor = Theme.Bad;
            _status.Text = "Couldn't start FullDex: " + ex.Message;
        }
    }

    private void UseSelected()
    {
        if (_saves.SelectedIndex < 0 || _saves.SelectedIndex >= _found.Count) return;
        var s = _found[_saves.SelectedIndex];
        _use(s);
        _status.ForeColor = Theme.Good;
        _status.Text = $"✔ {Path.GetFileName(s.Path)} is now Pokémon {_game.Title}'s save in ShinyForge.";
    }

    private async Task ReadFromSwitch()
    {
        var ip = IpPrompt.GetOrAskSwitch(this);
        if (ip == null) return;
        _switch.Enabled = false;
        string? result = null;
        try
        {
            while (true)
            {
                _status.ForeColor = Theme.Accent2;
                _status.Text = $"Connecting to the Switch at {ip} (FTP)...";
                var host = ip;
                var port = await Task.Run(() => ConsoleSdService.FindPort(host));
                if (port != null)
                {
                    var p = port.Value;
                    var r = await Task.Run(() => FullDexService.CopyFromSwitch(host, p, _game, s => BeginInvoke(() => _status.Text = s)));
                    _status.ForeColor = r.Saves > 0 ? Theme.Good : Theme.Warn;
                    result = r.Saves > 0
                        ? $"✔ Copied {r.Saves} save file(s) of Pokémon {_game.Title} from FullDex on the Switch (nothing on the Switch was changed)."
                        : $"FullDex is on the Switch, but it has no save of Pokémon {_game.Title} yet.";
                    _status.Text = result;
                    break;
                }
                var answer = MessageBox.Show(this, ConsoleSdService.HowToTurnOn(true, ip) + "\n\nYes = try again    No = enter a different IP address",
                    "ShinyForge - read FullDex's saves from the Switch", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
                if (answer == DialogResult.Cancel) { _status.Text = ""; return; }
                if (answer == DialogResult.No && (ip = IpPrompt.AskSwitch(this)) == null) { _status.Text = ""; return; }
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("FullDex Switch read failed: " + ex);
            _status.ForeColor = Theme.Bad;
            _status.Text = "Couldn't read FullDex's saves from the Switch: " + ex.Message;
            return;
        }
        finally { _switch.Enabled = true; }
        Refresh(result);
    }
}

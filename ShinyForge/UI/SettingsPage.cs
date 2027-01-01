using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// Settings (a sidebar page), one section at a time. Every change is saved by itself a moment later - a typed box when you
/// leave it or press Enter, so a half-typed folder or IP is never used.
/// </summary>
public sealed class SettingsPage : UserControl
{
    /// <summary>The section shown last (while ShinyForge runs).</summary>
    private static int _lastSection;
    private readonly AppSettings s = AppSettings.Current;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly TextBlock _saved = Skin.MutedText("Changes are saved as you make them.");
    private readonly List<(NavItem Item, StackPanel Body)> _sections = new();
    private readonly ScrollViewer _view = new();
    /// <summary>Takes over what is typed in a box that still has the cursor (leaving the page).</summary>
    private readonly List<Action> _commits = new();
    private StackPanel _body = null!;
    private bool _nightlyWas;

    public SettingsPage()
    {
        _nightlyWas = s.PkhexNightly;
        _saveTimer.Tick += (_, _) => SaveNow();

        Section(Skin.GlyphGame, "Consoles");
        Text("Switch IP address", () => s.SwitchIP, v => s.SwitchIP = v, "The modded Switch running sys-botbase. Asked the first time a tool needs it.");
        Number("sys-botbase port", () => s.SwitchPort, v => s.SwitchPort = v, 1, 65535);
        {
            // the capture card that shows the Switch 1 (screenshots when sys-botbase-cpp can't take them, the phone remote)
            const string auto = "Automatic (the card the Switch games record from)";
            var cards = new List<string> { auto };
            cards.AddRange(CaptureCard.Devices());
            if (s.SwitchScreenDevice.Length > 0 && !cards.Contains(s.SwitchScreenDevice)) cards.Add(s.SwitchScreenDevice);
            var pick = Skin.Combo(cards, s.SwitchScreenDevice.Length > 0 ? s.SwitchScreenDevice : auto, 420);
            pick.SelectionChanged += (_, _) => { s.SwitchScreenDevice = pick.SelectedItem as string is { } v && v != auto ? v : ""; Changed(); };
            Field("Switch screen capture card", pick,
                "Where Switch screenshots come from when sys-botbase-cpp can't take them (it has too little memory while a game runs), and the phone remote's picture.");
        }
        Text("3DS IP address", () => s.ThreeDSIP, v => s.ThreeDSIP = v, "Shown in Rosalina's menu. ShinyForge asks again only if the 3DS stops answering there.");

        Section(Skin.GlyphFolder, "Folders");
        Text("Games folder", () => GameFolders.Root, v => s.GamesRoot = v,
            "One folder per game holding everything ShinyForge keeps for it: Save files (drop the game's save there), Save backups, HOME exports, " +
            "Received and Inspected Pokémon, Pokédex trade, Recordings, Shiny clips and Collection tracker. Choosing another folder doesn't move what's already in this one.", folder: true);
        Text("Pokédex spreadsheets", () => s.SpreadsheetRoot, v => s.SpreadsheetRoot = v, "The folder with the Gen 1 ... Gen 9 tracker workbooks.", folder: true);
        Text("Event files", () => s.EventFilesRoot, v => s.EventFilesRoot = v,
            "Wonder cards from Project Pokémon's Event Gallery, one folder per game. The trade bot gives them out next to PKHeX's own events; ShinyForge keeps them " +
            $"up to date with its update checks. Restart ShinyForge after changing it. Blank = {Services.EventTrade.EventFiles.DefaultRoot}", folder: true);
        Text("Console frame pictures", () => s.ConsoleFramesFolder, v => s.ConsoleFramesFolder = v,
            "PNG console pictures with see-through screens, drawn around recordings. Blank = Desktop/Console Frames.", folder: true);
        Text("Checkpoint folder", () => s.CheckpointFolder, v => s.CheckpointFolder = v,
            "A copy of the SD card (or its Checkpoint / saves folder) on this computer. Blank = search the SD card.", folder: true);
        const string keysHelp = "The keys dumped from your own Switch (Lockpick_RCM). The trade bot and pokeldn's wireless trades use them for the local " +
                                "wireless encryption. Only the path is remembered - the file is never copied or uploaded. ";
        TextBlock? keysLine = null;
        keysLine = Text("Switch prod.keys", () => s.ProdKeysPath, v =>
            {
                s.ProdKeysPath = v;
                // pokeldn's own app reads its settings.json - keep it pointing at the same file
                if (v.Length > 0 && File.Exists(v)) try { PokeldnService.SetKeysPath(v); } catch { }
                if (keysLine != null) keysLine.Text = keysHelp + KeysNote(v);
            }, keysHelp + KeysNote(s.ProdKeysPath), file: true);
        Text("Backup Tools folder", () => AppPaths.BackupToolsDir, _ => { }, "Programs not found on this computer are looked for here (open it from Tools & Updates).", readOnly: true);

        Section(Skin.GlyphTools, "Programs");
        _body.Children.Add(Note("Leave a box blank and ShinyForge finds the program itself (or uses the one it installed)."));
        Text("FFmpeg", () => s.FfmpegPath, v => s.FfmpegPath = v, file: true);
        if (OsInfo.IsWindows)
        {
            Text("PKHeX.exe", () => s.PKHeXPath, v => s.PKHeXPath = v, file: true);
            Text("3DS Capture program", () => s.Capture3DSPath, v => s.Capture3DSPath = v, file: true);
            Bool("Open 3DS Capture by itself for 3DS games and their hunts", () => s.AutoOpen3DSCapture, v => s.AutoOpen3DSCapture = v);
            Text("Streamlabs Desktop", () => s.StreamlabsPath, v => s.StreamlabsPath = v, file: true);
            Text("SysBot.exe", () => s.SysBotPath, v => s.SysBotPath = v, file: true);
        }
        Text("pokeldn", () => s.PokeldnPath, v => s.PokeldnPath = v, file: true);
        Text("Python hunting bot folder", () => s.PythonBotFolder, v => s.PythonBotFolder = v, "Blank or missing = the hunter that ships with ShinyForge.", folder: true);

        Section(Skin.GlyphDownload, "Updates");
        Bool("Check for updates at start and every hour", () => s.CheckUpdatesOnStart, v => s.CheckUpdatesOnStart = v);
        Bool("Use PKHeX nightly builds (untested)", () => s.PkhexNightly, v => s.PkhexNightly = v,
            "PKHeX's newest code from its GitHub page, built every few hours, instead of its tested releases - it knows brand-new " +
            "events a few days sooner. It can have bugs that make ShinyForge call a Pokémon legal or illegal wrongly. Each build is " +
            "checked against ShinyForge first and used from the next start; turning this off goes back to the built-in PKHeX at the " +
            "next start." + (PkhexLibrary.NightlyStatus() is { Length: > 0 } ns ? " " + ns : ""));

        Section(Skin.GlyphBell, "Notifications");
        Text("Discord webhook URL", () => s.DiscordWebhookUrl, v => s.DiscordWebhookUrl = v, "Discord: channel settings → Integrations → Webhooks → New Webhook → Copy URL, and paste it here.");
        Bool("Discord: @everyone on a shiny", () => s.DiscordMentionEveryone, v => s.DiscordMentionEveryone = v);
        Text("ntfy topic (phone push)", () => s.NtfyTopic, v => s.NtfyTopic = v,
            "Free phone push: install the 'ntfy' app (Android / iPhone), subscribe to a topic name only you know (e.g. shinyforge-7f3k2q) and type the same name here.");
        Text("ntfy server", () => s.NtfyServer, v => s.NtfyServer = v);
        Bool("Notify when a shiny (or a stop rule) is found", () => s.NotifyShiny, v => s.NotifyShiny = v);
        Bool("Notify about problems (system check)", () => s.NotifyProblems, v => s.NotifyProblems = v);
        Bool("Notify about warnings too", () => s.NotifyWarnings, v => s.NotifyWarnings = v);
        var test = new FancyButton("Send a test notification", Skin.GlyphBell, Skin.PanelHi);
        test.Click += async (_, _) =>
        {
            SaveNow();
            var r = await NotifyService.SendAsync("ShinyForge test", "Notifications are working! ✨", important: false);
            await Dialogs.Info(this, r, "Test notification");
        };
        Actions(test);

        Section(Skin.GlyphSave, "Backups");
        Bool("Automatic backups", () => s.AutoBackups, v => s.AutoBackups = v, "Copies saves and tracker spreadsheets (Data/Backups) before ShinyForge reads or changes them.");
        Number("Backups to keep per save file", () => s.BackupsToKeepSaves, v => s.BackupsToKeepSaves = v, 1, 500);
        Number("Backups to keep per spreadsheet", () => s.BackupsToKeepSheets, v => s.BackupsToKeepSheets = v, 1, 50, "Spreadsheets are big (up to ~235 MB each) - keep this small.");
        Bool("Keep the computer awake while hunting or recording", () => s.KeepAwake, v => s.KeepAwake = v);
        var backups = new FancyButton("See and restore backups", Skin.GlyphSave, Skin.PanelHi);
        backups.Click += async (_, _) => await new BackupsWindow().ShowDialog(Dialogs.Owner(this)!);
        Actions(backups);

        Section(Skin.GlyphSync, "Performance");
        {
            // what encodes the videos and how busy the processor is, refreshed while the page is open
            var now = Note(PcOptimizer.StatusLine());
            _body.Children.Add(now);
            var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            tick.Tick += (_, _) => now.Text = PcOptimizer.StatusLine();
            AttachedToVisualTree += (_, _) => tick.Start();
            DetachedFromVisualTree += (_, _) => tick.Stop();
            var optimize = new FancyButton("Check my PC for optimizations", Skin.GlyphTools, Skin.PanelHi);
            optimize.Click += async (_, _) =>
            {
                PcOptimizer.Answer(true);
                await MainWindow.RunOptimizeCheck(this);
                now.Text = PcOptimizer.StatusLine();
            };
            Actions(optimize);
        }
        Bool("Encode videos on the graphics card", () => s.GpuEncoding, v => { s.GpuEncoding = v; VideoEncoder.Reload(); },
            "Shiny clips and recordings are encoded by the graphics card (NVIDIA, Intel or AMD) when it can, which takes far less processor time. " +
            "Off, or when the card can't, the processor does it (x264). Clips and recordings started after the change use it.");
        Bool("Warn me when the processor is busy", () => s.WarnHighCpu, v => s.WarnHighCpu = v,
            "A warning on Home when your PC's processor stays at 75% or more for a minute (and a sound at 90%), with what uses it and how to lower it.");

        Section(Skin.GlyphRecord, "Shiny clips");
        Bool("Save a clip of every shiny", () => s.ShinyClips, v => s.ShinyClips = v,
            "While a hunt runs, the capture device chosen on the game's Record tab is recorded in a short rolling buffer; when a shiny appears it's saved as a video.");
        Number("Clip length (seconds)", () => s.ShinyClipSeconds, v => s.ShinyClipSeconds = v, 20, 300);
        var clips = new FancyButton("Open the shiny clips folder", Skin.GlyphFolder, Skin.PanelHi);
        clips.Click += async (_, _) =>
        {
            // each game keeps its clips in its own folder (ShinyForge Games\Pokemon <game>\Shiny clips); older clips are in
            // the data folder. One folder: open it. Several: pick one from a menu.
            var found = ShinyClipService.SavedFolders();
            if (found.Count == 0)
            {
                await Dialogs.Info(this, "No shiny clip has been saved yet.\n\nEach game's clips go in its own \"Shiny clips\" folder inside " +
                                         $"{GameFolders.Root}\\Pokemon <game> - the games folder opens now.", "Shiny clips");
                try { Directory.CreateDirectory(GameFolders.Root); OsInfo.OpenFolder(GameFolders.Root); } catch { }
                return;
            }
            if (found.Count == 1) { OsInfo.OpenFolder(found[0].Folder); return; }
            var menu = new ContextMenu
            {
                ItemsSource = found.Select(f =>
                {
                    var item = new MenuItem { Header = $"{f.Name}  ({f.Count} clip{(f.Count == 1 ? "" : "s")})" };
                    item.Click += (_, _) => OsInfo.OpenFolder(f.Folder);
                    return item;
                }).ToList(),
            };
            clips.ContextMenu = menu;
            menu.Open(clips);
        };
        Actions(clips);

        Section(Skin.GlyphWifi, "Stream & phone");
        Bool("Stream overlay", () => s.OverlayEnabled, v => s.OverlayEnabled = v,
            "OBS/Streamlabs: add a 'Browser Source' with the overlay address (below), or 'Text (read from file)' sources from Data/Overlay.");
        Bool("Phone remote (home network)", () => s.RemoteEnabled, v => s.RemoteEnabled = v, "Control and watch the hunt from your phone's browser on the same WiFi, protected by the PIN.");
        Number("Port", () => s.WebPort, v => s.WebPort = v, 1024, 65535);
        Text("Remote PIN", () => WebServer.Pin, v => s.RemotePin = v);
        var links = new FancyButton("Show the overlay and remote addresses", Skin.GlyphWifi, Skin.PanelHi);
        links.Click += async (_, _) =>
        {
            SaveNow();
            await Dialogs.Info(this, $"Stream overlay (OBS/Streamlabs → Browser Source, 520 x 140):\n{WebServer.OverlayUrl}\nText files for Text sources: {WebServer.OverlayDir}\n\n" +
                                     $"Phone remote (open on your phone, same WiFi):\n{WebServer.RemoteUrl}\n\n" +
                                     (s.OverlayEnabled || s.RemoteEnabled ? "" : "Both are switched OFF - turn them on above first.\n\n") + "Select the text to copy the addresses.", "Overlay / remote");
        };
        Actions(links);

        Section(Skin.GlyphUsb, "Portable copy");
        _body.Children.Add(Note("A copy of ShinyForge that runs from a flash drive or an external SSD and keeps its settings and data there. " +
                                "Your current settings go with it."));
        var portable = new FancyButton("Create a portable copy", Skin.GlyphUsb, Skin.PanelHi);
        portable.Click += async (_, _) => await CreatePortableCopy();
        Actions(portable);

        // ---- layout: the sections on the left, the chosen one on the right
        var nav = new StackPanel { Spacing = 2, Width = 190, Margin = new Thickness(0, 0, 28, 0) };
        for (var i = 0; i < _sections.Count; i++)
        {
            var n = i;
            _sections[i].Item.Click += () => Select(n);
            nav.Children.Add(_sections[i].Item);
        }
        DockPanel.SetDock(nav, Dock.Left);
        var header = Skin.PageHeader("Settings", _saved);
        header.Margin = new Thickness(32, 26, 32, 14);
        DockPanel.SetDock(header, Dock.Top);
        nav.Margin = new Thickness(22, 0, 20, 20);
        Content = new DockPanel { Children = { header, nav, _view } };
        Select(Math.Min(_lastSection, _sections.Count - 1));
        // leaving the page (or closing ShinyForge) takes over the box being typed in and saves what's waiting
        DetachedFromVisualTree += (_, _) =>
        {
            foreach (var c in _commits) c();
            if (_saveTimer.IsEnabled) SaveNow();
        };
    }

    public int SectionCount => _sections.Count;

    public void Select(int i)
    {
        _lastSection = i;
        for (var n = 0; n < _sections.Count; n++) _sections[n].Item.Selected = n == i;
        _view.Content = _sections[i].Body;
        _view.Offset = default;
    }

    // ================================================================ building the sections
    private void Section(string glyph, string name)
    {
        _body = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 32, 30), MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left };
        var title = Skin.H2(name);
        title.FontSize = 18;
        title.Margin = new Thickness(0, 4, 0, 16);
        _body.Children.Add(title);
        _sections.Add((new NavItem(glyph, name), _body));
    }

    /// <summary>The prod.keys line's status: the file in use and whether it holds the keys pokeldn needs.</summary>
    private static string KeysNote(string chosen)
    {
        try
        {
            if (chosen.Length > 0 && !File.Exists(chosen)) return "That file doesn't exist any more - choose it again.";
            if (PokeldnService.FindKeys() is not { } keys) return "Not chosen yet.";
            var missing = PokeldnService.MissingKeys(keys);
            var where = chosen.Length > 0 ? "" : $"Blank = the one pokeldn already knows: {keys}. ";
            return where + (missing.Count == 0 ? "It holds every key pokeldn needs." : $"It lacks {string.Join(", ", missing)}.");
        }
        catch { return ""; }
    }

    private static TextBlock Note(string text)
    {
        var t = Skin.MutedText(text);
        t.Margin = new Thickness(0, 0, 0, 16);
        return t;
    }

    /// <summary>One setting: its name on the left, the box (and a line about it) on the right.</summary>
    private TextBlock? Field(string label, Control input, string? help = null)
    {
        TextBlock? h = null;
        var name = Skin.T(label, 13, Skin.Text, wrap: true);
        name.Width = 210;
        name.Margin = new Thickness(0, 7, 18, 0);
        name.VerticalAlignment = VerticalAlignment.Top;
        if (input is not Grid) input.HorizontalAlignment = HorizontalAlignment.Left;   // a box made with Skin.Field narrows with the window
        var right = new StackPanel { Spacing = 5, Children = { input } };
        if (help != null) { h = Skin.Small(help); h.MaxWidth = 560; h.HorizontalAlignment = HorizontalAlignment.Left; right.Children.Add(h); }
        DockPanel.SetDock(name, Dock.Left);
        _body.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 16), Children = { name, right } });
        return h;
    }

    private void Actions(params Control[] buttons)
    {
        var row = Skin.Wrap(buttons);
        row.Margin = new Thickness(228, 2, 0, 16);
        _body.Children.Add(row);
    }

    private TextBlock? Text(string label, Func<string> get, Action<string> set, string? help = null, bool folder = false, bool file = false, bool readOnly = false)
    {
        var box = Skin.Input(get(), 420);
        box.IsReadOnly = readOnly;
        FancyButton? browse = null;
        if (!readOnly)
        {
            var last = (box.Text ?? "").Trim();
            void Commit()
            {
                var v = (box.Text ?? "").Trim();
                if (v == last) return;
                last = v;
                set(v);
                Changed();
            }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
            _commits.Add(Commit);
            if (folder || file)
            {
                browse = new FancyButton("Browse", Skin.GlyphFolder, Skin.PanelHi);
                browse.Click += async (_, _) =>
                {
                    var picked = folder ? await Dialogs.PickFolder(this, label, box.Text) : await Dialogs.PickFile(this, label, string.IsNullOrWhiteSpace(box.Text) ? null : Path.GetDirectoryName(box.Text.Trim()));
                    if (picked == null) return;
                    box.Text = picked;
                    Commit();
                };
            }
        }
        return Field(label, browse == null ? Skin.Field(null, box) : Skin.Field(null, box, browse), help);
    }

    private void Number(string label, Func<int> get, Action<int> set, int min, int max, string? help = null)
    {
        var n = Skin.Number(min, max, get(), 140);
        n.ValueChanged += (_, _) => { set((int)(n.Value ?? min)); Changed(); };
        Field(label, n, help);
    }

    private void Bool(string label, Func<bool> get, Action<bool> set, string? help = null)
    {
        var t = new ToggleSwitch { IsChecked = get(), OnContent = null, OffContent = null, Margin = new Thickness(0, -2, 0, 0) };
        t.IsCheckedChanged += (_, _) => { set(t.IsChecked == true); Changed(); };
        Field(label, t, help);
    }

    // ================================================================ saving
    /// <summary>A setting changed: saved a moment later (several quick changes are saved once).</summary>
    private void Changed()
    {
        _saved.Text = "Saving...";
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        s.Save();
        if (s.PkhexNightly && !_nightlyWas) DependencyService.UpdateNightlyInBackground();
        _nightlyWas = s.PkhexNightly;
        GameSaveFolders.EnsureAll();
        if (AppPaths.FindPythonBotFolder(s.PythonBotFolder) is { } bot)
            try { HuntService.SyncBotConfig(bot, s.SwitchIP, s.SwitchPort); HuntService.WriteBotOverrides(bot); } catch { }
        WebServer.Apply();
        _saved.Text = $"Saved at {DateTime.Now:HH:mm:ss}. Changes are saved as you make them.";
    }

    /// <summary>A copy that runs from a flash drive / external SSD and keeps its settings there (portable.flag next to the program).</summary>
    private async Task CreatePortableCopy()
    {
        if (await Dialogs.PickFolder(this, "Choose the drive/folder for the portable copy (e.g. your flash drive)") is not { } folder) return;
        SaveNow();
        var dest = Path.Combine(folder, "ShinyForge Portable");
        try
        {
            // macOS: copy the whole ShinyForge.app bundle; elsewhere the program folder.
            var appBundle = OsInfo.IsMac ? Path.GetFullPath(Path.Combine(AppPaths.AppDir, "..", "..")) : null;
            var src = appBundle ?? AppPaths.AppDir;
            var target = appBundle != null ? Path.Combine(dest, Path.GetFileName(appBundle.TrimEnd(Path.DirectorySeparatorChar))) : dest;
            await Task.Run(() =>
            {
                foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).ToList())   // listed first: the copy may be inside this folder
                {
                    if (file.StartsWith(dest + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    var rel = Path.GetRelativePath(src, file);
                    if (rel.StartsWith("Data" + Path.DirectorySeparatorChar) || rel == "portable.flag") continue;
                    var t = Path.Combine(target, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(t)!);
                    File.Copy(file, t, true);
                    if (!OsInfo.IsWindows) File.SetUnixFileMode(t, File.GetUnixFileMode(file));
                }
            });
            File.WriteAllText(Path.Combine(dest, "portable.flag"), "ShinyForge portable mode: settings and data are stored in the Data folder next to the program.");
            Directory.CreateDirectory(Path.Combine(dest, "Data"));
            if (File.Exists(AppPaths.SettingsFile)) File.Copy(AppPaths.SettingsFile, Path.Combine(dest, "Data", "settings.json"), true);
            await Dialogs.Info(this, $"Portable copy created:\n{dest}\n\nStart ShinyForge from there.");
            OsInfo.OpenFolder(dest);
        }
        catch (Exception e) { await Dialogs.Info(this, e.Message, "Portable copy"); }
    }
}

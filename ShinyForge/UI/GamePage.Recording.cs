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

/// <summary>The game page: recording the hunt and saving shiny clips.</summary>
public sealed partial class GamePage
{
    /// <summary>The Record tab's labels, one width so the boxes line up.</summary>
    private static TextBlock Label(string t) { var l = Skin.T(t, 13, Skin.Text, wrap: false); l.MinWidth = 50; return l; }

    private Card BuildRecordCard()
    {
        var card = new Card(Skin.GlyphRecord, "Record Gameplay", Skin.Bad, plain: true);
        card.Body.Children.Add(Info("Records continuously, split into numbered files with no gap between them."));
        _recStatus = Info("Looking for capture devices...");
        _recFolder = Skin.Input(string.IsNullOrWhiteSpace(_gs.RecordingFolder) ? DefaultRecordings : _gs.RecordingFolder, 330);
        _segments = Skin.Combo(new[] { "5", "10", "15", "20", "30" }, _gs.SegmentMinutes.ToString(), 100);
        // Video / Audio get their lists when the capture devices are found (below)
        var sourceRow = new ContentControl();
        var audioRow = new ContentControl();
        card.Body.Children.Add(sourceRow);
        card.Body.Children.Add(audioRow);
        var frames = ConsoleFrames.For(_game.Platform).ToList();
        // automatically the game's console (Switch games: Switch 1 or Switch 2 from the capture card)
        string FrameName(ConsoleFrame f) => f.Label + " frame" + (ConsoleFrames.Exists(f) ? "" : " (picture missing)");
        _overlayKeys = new List<string> { ConsoleFrames.Auto };
        _overlayKeys.AddRange(frames.Select(f => f.Key));
        _overlayKeys.Add(ConsoleFrames.None);
        var overlayNames = new List<string> { _game.IsSwitch ? "Automatic: Switch 1 or Switch 2 frame (from the capture card)"
            : "Automatic: " + (ConsoleFrames.Pick(ConsoleFrames.Auto, _game.Platform, "") is { } auto ? FrameName(auto) : "no frame") };
        overlayNames.AddRange(frames.Select(FrameName));
        overlayNames.Add("No frame");
        _overlay = Skin.Combo(overlayNames, overlayNames[Math.Max(0, _overlayKeys.IndexOf(_gs.Overlay))], 420);
        card.Body.Children.Add(Skin.Field(Label("Frame"), _overlay));
        _crop = new CheckBox { Content = "Cut the black border around DS / Game Boy pictures", IsChecked = _gs.CropToGame };
        // each choice is kept as soon as it's made (it used to be saved only when a recording started)
        _crop.IsCheckedChanged += (_, _) => { _gs.CropToGame = _crop.IsChecked == true; AppSettings.Current.Save(); };
        _overlay.SelectionChanged += (_, _) => { if (_overlay.SelectedIndex >= 0) { _gs.Overlay = _overlayKeys[_overlay.SelectedIndex]; AppSettings.Current.Save(); } };
        _segments.SelectionChanged += (_, _) => { if (int.TryParse(Sel(_segments), out var m)) { _gs.SegmentMinutes = m; AppSettings.Current.Save(); } };
        if (!_game.IsSwitch && _game.Platform != Platform.N3DS) card.Body.Children.Add(_crop);
        card.Body.Children.Add(Skin.Row(Skin.T("Segment length (minutes)", 13, Skin.Text, wrap: false), _segments));
        var browse = new FancyButton("Browse", Skin.GlyphFolder, Skin.PanelHi);
        browse.Click += async (_, _) => { if (await Dialogs.PickFolder(this, "Where should recordings be saved?", _recFolder.Text) is { } f) _recFolder.Text = f; };
        card.Body.Children.Add(Skin.Field(Label("Folder"), _recFolder, browse));
        _recButton = new FancyButton("Start recording", Skin.GlyphRecord, Skin.StopRed);
        _recButton.Click += async (_, _) => await ToggleRecording();
        if (_game.IsSwitch && AppSettings.Current.SwitchUsb)
        {
            // USB needs the Switch out of the dock: the capture card gets no picture
            _recButton.IsEnabled = false;
            card.Body.Children.Add(Info("Recording is off while sys-botbase uses USB (the Switch is out of the dock, so the capture card has no picture). " +
                                        "Console tools tab → sys-botbase → Use WiFi.", Skin.Warn));
        }
        var open = new FancyButton("Open folder", Skin.GlyphFolder, Skin.PanelHi);
        open.Click += (_, _) => { if (Directory.Exists(_recFolder.Text)) OsInfo.OpenFolder(_recFolder.Text!); };
        var buttons = Skin.Wrap(_recButton, open);
        if (OsInfo.IsWindows)
        {
            // one Streamlabs scene per console, each with the game fitted into the console's frame (Streamlabs is Windows-only)
            var streamlabs = new FancyButton("Streamlabs scenes", Skin.GlyphSettings, Skin.PanelHi);
            streamlabs.Click += async (_, _) => await new StreamlabsSetupWindow(CaptureCard.Devices()).ShowDialog(Dialogs.Owner(this)!);
            buttons.Children.Add(streamlabs);
        }
        if (!_game.IsSwitch && OsInfo.IsWindows)
        {
            var launch = new FancyButton("Open 3DS Capture", Skin.GlyphUsb, Skin.PanelHi);
            launch.Click += async (_, _) => await Launch3DSCapture();
            buttons.Children.Add(launch);
        }
        card.Body.Children.Add(buttons);
        card.Body.Children.Add(_recStatus);

        // Capture devices are listed by ffmpeg in the background (it can take a moment).
        _ = Task.Run(RecordingService.ListDevices).ContinueWith(t => Dialogs.Ui(() =>
        {
            var (video, audio) = t.IsFaulted ? (new List<string>(), new List<string>()) : t.Result;
            var sources = new List<string>();
            if (OsInfo.IsWindows && !_game.IsSwitch) sources.Add(RecordingService.HasTwoScreens(_game.Platform) ? RecordingService.Both3DS : RecordingService.Top3DS);
            sources.AddRange(OsInfo.IsWindows ? video.Select(v => RecordingService.DevicePrefix + v) : video);
            if (OsInfo.IsWindows && _game.IsSwitch) sources.Add(RecordingService.StreamlabsWindow);
            if (sources.Count == 0) sources.Add("(no capture device found - install FFmpeg and plug in the capture card)");
            var def = !string.IsNullOrEmpty(_gs.VideoSource) && sources.Contains(_gs.VideoSource) ? _gs.VideoSource
                : sources.FirstOrDefault(s => s.Contains("Capture", StringComparison.OrdinalIgnoreCase) && !s.Contains("screen", StringComparison.OrdinalIgnoreCase)) ?? sources[0];
            _source = Skin.Combo(sources, def, 420);
            var audios = new List<string> { RecordingService.NoAudio };
            if (OsInfo.IsWindows && !_game.IsSwitch) audios.Add(RecordingService.AppAudio3DS);
            audios.AddRange(audio);
            var defAudio = !string.IsNullOrEmpty(_gs.AudioDevice) && audios.Contains(_gs.AudioDevice) ? _gs.AudioDevice : RecordingService.DefaultAudio(def, audios);
            _audio = Skin.Combo(audios, defAudio, 420);
            _source.SelectionChanged += (_, _) =>
            {
                _audio.SelectedItem = RecordingService.DefaultAudio(Sel(_source) ?? "", audios);
                if (Sel(_source) is { } v && !v.StartsWith("(")) { _gs.VideoSource = v; AppSettings.Current.Save(); }
            };
            _audio.SelectionChanged += (_, _) => { if (Sel(_audio) is { } a) { _gs.AudioDevice = a; AppSettings.Current.Save(); } };
            sourceRow.Content = Skin.Field(Label("Video"), _source);
            audioRow.Content = Skin.Field(Label("Audio"), _audio);
            _recStatus.Text = "Not recording.";
        }));
        return card;
    }

    private ComboBox? _overlay;
    private CheckBox _crop = null!;
    private List<string> _overlayKeys = new();

    /// <summary>What the Record tab is set to: source, sound, console frame.</summary>
    private RecordingService.CaptureSpec CaptureSpec(string source)
    {
        var overlay = _overlay == null ? _gs.Overlay : _overlayKeys[Math.Max(0, _overlay.SelectedIndex)];
        return new RecordingService.CaptureSpec(source, Sel(_audio) ?? RecordingService.NoAudio, _game.Platform, overlay, _crop?.IsChecked ?? _gs.CropToGame);
    }

    /// <summary>
    /// Is the hardware for <paramref name="what"/> there? If not: what's missing, then Check again / Open anyway (detection
    /// can't know every device) / Cancel. True = go ahead.
    /// </summary>
    private async Task<bool> EquipmentReady(string what, Func<bool> present, string missing)
    {
        while (!present())
        {
            var r = await Dialogs.Show(this, missing, what, "Check again", "Open anyway", Dialogs.Cancel);
            if (r == "Open anyway") return true;
            if (r != "Check again") return false;
        }
        return true;
    }

    /// <summary>Pokémon Automation needs a capture card and a microcontroller (or sys-botbase on a modded Switch).</summary>
    private async Task<bool> PaEquipmentReady()
    {
        var s = AppSettings.Current;
        return await EquipmentReady("Pokémon Automation", () => Equipment.VideoSources().Count > 0,
                   "No capture card was found. Pokémon Automation watches the game through a capture card - connect it (and the Switch dock).")
               && await EquipmentReady("Pokémon Automation", () => Equipment.Microcontroller() != false || HealthMonitor.SwitchReachable(1500),
                   "No controller for Pokémon Automation was found: plug in its microcontroller (ESP32-S3, Raspberry Pi Pico W... with their firmware), " +
                   $"or turn on the modded Switch so sys-botbase answers at {s.SwitchIP}.");
    }

    /// <summary>The Python hunter's packages (OpenCV, NumPy, PyYAML, mss): offers to install the missing ones with pip.</summary>
    private async Task<bool> EnsurePythonPackages()
    {
        var python = DependencyService.PathOf("Python 3");
        var botDir = AppPaths.FindPythonBotFolder(AppSettings.Current.PythonBotFolder);
        if (python == null || botDir == null) return true; // reported by the hunt start itself
        Status("Checking the Python hunter's packages...");
        var missing = await DependencyService.MissingPythonPackages(python);
        Status("");
        if (missing is not { Count: > 0 }) return true;
        if (!await Dialogs.YesNo(this, $"The Python hunter needs these Python packages: {string.Join(", ", missing)}.\n\nInstall them now (pip)?", "Python hunter")) return false;
        Status("Installing Python packages...");
        var result = await DependencyService.InstallPythonPackages(python, botDir);
        missing = await DependencyService.MissingPythonPackages(python);
        Status(missing is { Count: 0 } ? "Python packages installed." : result);
        if (missing is { Count: > 0 })
        {
            await Dialogs.Info(this, $"These packages still aren't installed: {string.Join(", ", missing)}.\n\npip said: {result}", "Python hunter");
            return false;
        }
        return true;
    }

    /// <summary>
    /// Opens 3DS Capture once it's installed AND a capture board is plugged in (or the user chooses to open it anyway - not every
    /// board can be recognised). False = not opened.
    /// </summary>
    private static bool CaptureRunning() => System.Diagnostics.Process.GetProcessesByName("3ds_capture").Length > 0;

    /// <summary>A 3DS game's page opened: 3DS Capture is opened by itself (Settings, on by default), so the 3DS tools can see
    /// the screens. Quiet - only when it's installed and the capture board is plugged in; nothing is asked.</summary>
    private void Auto3DSCaptureQuiet()
    {
        if (_game.Platform != Platform.N3DS || !OsInfo.IsWindows || !AppSettings.Current.AutoOpen3DSCapture) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (CaptureRunning() || Equipment.ThreeDSCaptureBoard() != true) return;
                if (DependencyService.PathOf("3DS Capture") is not { } cap || !File.Exists(cap)) return;
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cap) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(cap)! });
                AppPaths.Log($"Opened 3DS Capture for {_game.Title}.");
            }
            catch (Exception e) { AppPaths.Log("3DS Capture (auto): " + e.Message); }
        });
    }

    /// <summary>A 3DS tool is starting (a hunt, the SOS hunt window): 3DS Capture is opened if it isn't (Settings, on by
    /// default) - offering to install it and asking for the capture board when they're missing.</summary>
    private async Task Ensure3DSCapture()
    {
        if (_game.Platform != Platform.N3DS || !OsInfo.IsWindows || !AppSettings.Current.AutoOpen3DSCapture) return;
        if (Capture3DS.Available || CaptureRunning()) return;
        await Launch3DSCapture();
    }

    private async Task<bool> Launch3DSCapture()
    {
        if (!await EnsureDependency("3DS Capture")) return false;
        var cap = DependencyService.PathOf("3DS Capture");
        if (cap == null) return false;
        if (CaptureRunning()) return true; // already open
        if (!await EquipmentReady("3DS Capture", () => Equipment.ThreeDSCaptureBoard() != false,
                "No 3DS capture board is plugged in. Connect the 3DS (with its capture board) to this computer by USB and turn it on.")) return false;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(cap) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(cap)! });
        return true;
    }

    private async Task ToggleRecording()
    {
        if (_recorder.IsRecording)
        {
            _recorder.Stop();
            _recButton.Text = "Start recording";
            return;
        }
        if (!await EnsureDependency("FFmpeg")) return;
        if (_game.IsSwitch && OsInfo.IsWindows && !await EnsureDependency("Streamlabs Desktop")) return;
        if (_source == null || (Sel(_source) ?? "").StartsWith("(")) { await Dialogs.Info(this, "No capture device was found. Install FFmpeg, plug in the capture card, then open this game again.", "Recording"); return; }
        if (string.IsNullOrWhiteSpace(_recFolder.Text)) _recFolder.Text = DefaultRecordings;
        if (SamePath(_recFolder.Text!, DefaultRecordings)) Directory.CreateDirectory(DefaultRecordings);
        if (!Directory.Exists(_recFolder.Text))
        {
            if (await Dialogs.PickFolder(this, "Choose the folder for the recordings (files are numbered automatically)", _recFolder.Text) is not { } f) return;
            _recFolder.Text = f;
        }
        // Recording is the user's own: it never checks, opens or presses anything on the console (hunts do that).
        var source = Sel(_source) ?? "";
        if (source.Contains("3DS Capture")) { if (!await Launch3DSCapture()) return; await Task.Delay(1500); }
        else if (source.StartsWith(RecordingService.DevicePrefix))
        {
            var device = source[RecordingService.DevicePrefix.Length..];
            if (!await EquipmentReady("Record Gameplay", () => Equipment.VideoSources().Contains(device),
                    $"The capture device \"{device}\" isn't connected. Plug in the capture card (and the console), or choose another video source.")) return;
        }
        _gs.RecordingFolder = SamePath(_recFolder.Text!, DefaultRecordings) ? "" : _recFolder.Text!;   // blank = the game's own Recordings folder
        _gs.SegmentMinutes = int.Parse(Sel(_segments) ?? "10");
        _gs.VideoSource = source;
        _gs.AudioDevice = Sel(_audio) ?? "";
        var spec = CaptureSpec(source);
        _gs.Overlay = spec.Overlay;
        _gs.CropToGame = spec.CropToGame;
        AppSettings.Current.Save();
        _recButton.IsEnabled = false;
        try
        {
            // a missing console picture is downloaded first, so the recording (and Streamlabs) get their frame
            if (ConsoleFrames.Pick(spec.Overlay, spec.Platform, spec.Source) is { } want && !ConsoleFrames.Exists(want))
                try { await FramesDownloadService.EnsureAsync(s => Dialogs.Ui(() => _recStatus.Text = s)); }
                catch (Exception e) { AppPaths.Log("Console frames download: " + e.Message); _recStatus.Text = "Couldn't download the console frame pictures: " + e.Message; }
            if (OsInfo.IsWindows && !await PrepareStreamlabs(spec)) return;
        }
        finally { _recButton.IsEnabled = true; }
        try
        {
            _clips.Stop(); // the recording has everything; a cheap card can't be opened twice anyway
            await Task.Run(() => RecordingService.CheckCard(spec.Source, 60));
            _recorder.Start(spec, _recFolder.Text!, _gs.SegmentMinutes);   // RecordingFolder is blank for the game's own folder
            _recButton.Text = "Stop recording";
            _ = ConfirmRecording();
        }
        catch (Exception ex) { await Dialogs.Info(this, ex.Message, "Recording"); }
    }

    /// <summary>
    /// Start recording (Windows): opens Streamlabs Desktop (if it isn't open) and shows the scene of the game's console. ShinyForge's
    /// own recording carries the console frame itself, so a missing scene only matters when the Streamlabs window is what's
    /// recorded. Never touches the console or the game. False = the user cancelled.
    /// </summary>
    private async Task<bool> PrepareStreamlabs(RecordingService.CaptureSpec spec)
    {
        var recordsStreamlabs = RecordingService.IsStreamlabs(spec.Source);
        var exe = DependencyService.PathOf("Streamlabs Desktop");
        if (!StreamlabsService.IsOpen && exe != null)
        {
            _recStatus.Text = "Opening Streamlabs Desktop...";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            for (var i = 0; i < 90 && !StreamlabsService.IsOpen; i++) await Task.Delay(1000);
            if (StreamlabsService.IsOpen) await Task.Delay(3000); // its scenes finish loading after the API pipe appears
        }
        var frame = ConsoleFrames.Pick(spec.Overlay, spec.Platform, spec.Source);
        string? scene = null;
        if (StreamlabsService.IsOpen && frame != null)
            try
            {
                scene = await Task.Run(() =>
                {
                    using var sl = StreamlabsService.Connect();
                    if (sl.ShowConsoleScene(frame.Key) is { } shown) return shown;
                    // no scene for this console yet: make the console scenes (frames fitted and checked), then show it
                    if (!ConsoleFrames.Exists(frame)) return null;
                    Dialogs.Ui(() => _recStatus.Text = $"Making the Streamlabs {frame.Label} scene and checking it fits...");
                    var (d1, d2) = StreamlabsService.GuessDevices(CaptureCard.Devices());
                    AppPaths.Log("Streamlabs scenes (automatic): " + string.Join(" | ", sl.SetUpAndVerify(d1, d2)));
                    return sl.ShowConsoleScene(frame.Key);
                });
            }
            catch (Exception e) { AppPaths.Log("Streamlabs scene: " + e.Message); }
        _streamlabsNote = scene != null ? $"Streamlabs shows the {scene} scene."
            : !StreamlabsService.IsOpen ? "Streamlabs Desktop didn't open."
            : frame == null ? "" : $"Streamlabs has no {frame.Label} scene (\"Streamlabs scenes\" button makes it).";
        if (scene != null || !recordsStreamlabs) return true;
        return await Dialogs.YesNo(this, _streamlabsNote + " The Streamlabs window is the video source, so the recording won't have the console frame.\n\nRecord anyway?", "Record Gameplay");
    }

    private string _streamlabsNote = "";

    /// <summary>After Start: checks the file is really being written and says so (or why not) on the Record tab.</summary>
    private async Task ConfirmRecording()
    {
        FileInfo? file = null;
        for (var i = 0; i < 20 && file == null && _recorder.IsRecording; i++)
        {
            await Task.Delay(1000);
            file = _recorder.WrittenFile();
        }
        if (file != null)
        {
            _recStatus.Text = $"● Recording into {file.Name} ({file.Length / 1024:N0} KB so far). {_streamlabsNote}".Trim();
            return;
        }
        if (!_recorder.Wanted) return; // the user pressed Stop meanwhile
        _recorder.Stop();
        _recButton.Text = "Start recording";
        var why = _recorder.LastError ?? "FFmpeg didn't write any video.";
        _recStatus.Text = "Not recording: " + why;
        await Dialogs.Info(this, "The recording didn't start:\n\n" + why + "\n\nCheck that the capture card is plugged in and the console is on, " +
                                 "then press Start recording again. (ShinyForge's log has FFmpeg's full output.)", "Record Gameplay");
    }

    /// <summary>The game's own Recordings folder (GameFolders) - used while no other folder is chosen.</summary>
    private string DefaultRecordings => Path.Combine(GameFolders.For(_game), GameFolders.Recordings);

    private static bool SamePath(string a, string b)
    {
        try { return Path.GetFullPath(a).TrimEnd('\\', '/').Equals(Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
}

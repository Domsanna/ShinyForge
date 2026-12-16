using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.Achievements;
using ShinyForge.Services.Emulator;

namespace ShinyForge.UI;

/// <summary>
/// The game page's Play tab (the Game Boy, Game Boy Advance and DS games): the user's ROM and save, checked to be this game's and
/// remembered, played in ShinyForge's emulator (RetroArch) signed in to RetroAchievements; the save is updated when it closes.
/// </summary>
public sealed partial class GamePage
{
    private TextBlock _playRom = null!, _playSave = null!, _playRa = null!, _playEmu = null!, _playStatus = null!;
    private FancyButton _playButton = null!, _raSign = null!;
    private CancellationTokenSource? _playing;

    private Card BuildPlayCard()
    {
        var card = new Card(Skin.GlyphPlay, "Play", plain: true);
        var s = AppSettings.Current;
        card.Body.Children.Add(Info($"Play Pokémon {_game.Title} on this PC in ShinyForge's emulator (RetroArch, the emulator RetroAchievements recommends) " +
                                    "with your own ROM and save. Achievements unlock on your RetroAchievements account while you play. " +
                                    "Your save file is updated when you close the emulator (a backup is kept every time); the ROM is never changed."));

        _playRom = Info("", Skin.Text);
        var findRom = new FancyButton("Find my ROM", Skin.GlyphSync, Skin.PanelHi);
        findRom.Click += async (_, _) => await FindRom(quiet: false);
        var pickRom = new FancyButton("Choose the ROM file...", Skin.GlyphFolder, Skin.PanelHi);
        pickRom.Click += async (_, _) => await PickRom();
        var folder = new FancyButton("Open the ROM and save folder", Skin.GlyphFolder, Skin.PanelHi);
        folder.Click += (_, _) => OsInfo.OpenFolder(RetroArchService.RomAndSaveFolder(_game));
        card.Body.Children.Add(Skin.Section("The game (your ROM)", 14));
        card.Body.Children.Add(Skin.Small($"Easiest: put the ROM and its save in this game's \"{GameFolders.RomAndSave}\" folder ({GameFolders.Name(_game)} in your ShinyForge Games folder) - " +
                                          "Find looks there first. Files anywhere else work too, and ShinyForge remembers where they were."));
        card.Body.Children.Add(_playRom);
        card.Body.Children.Add(Skin.Wrap(findRom, pickRom, folder));

        _playSave = Info("", Skin.Text);
        var findSave = new FancyButton("Find my save", Skin.GlyphSync, Skin.PanelHi);
        findSave.Click += async (_, _) => await FindSave(quiet: false);
        var pickSave = new FancyButton("Choose the save file...", Skin.GlyphFolder, Skin.PanelHi);
        pickSave.Click += async (_, _) => await PickSave();
        var newGame = new FancyButton("Start a new game", Skin.GlyphPlay, Skin.PanelHi);
        newGame.Click += async (_, _) => await NewGameSave();
        var openSave = new FancyButton("Open the save's folder", Skin.GlyphFolder, Skin.PanelHi);
        openSave.Click += (_, _) =>
        {
            if (File.Exists(_gs.EmuSavePath)) OsInfo.OpenFolder(Path.GetDirectoryName(_gs.EmuSavePath)!);
        };
        var backups = new FancyButton("Save backups", Skin.GlyphFolder, Skin.PanelHi);
        backups.Click += (_, _) => OsInfo.OpenFolder(Directory.CreateDirectory(Path.Combine(RetroArchService.WorkDir, _game.Id, "Backups")).FullName);
        card.Body.Children.Add(Skin.Section("Your save", 14));
        card.Body.Children.Add(_playSave);
        card.Body.Children.Add(Skin.Wrap(findSave, pickSave, newGame, openSave, backups));

        _playRa = Info("", Skin.Text);
        _raSign = new FancyButton("Sign in", Skin.GlyphCheck, Skin.PanelHi);
        _raSign.Click += async (_, _) =>
        {
            if (s.RaEmuToken.Length > 0)
            {
                s.RaEmuUser = ""; s.RaEmuToken = ""; s.Save();
                ShowPlayState();
                return;
            }
            await RaEmulatorSignIn.Ask(this);
            ShowPlayState();
        };
        var hardcore = Skin.Check("Hardcore mode (full points; in-game saves work, save states and rewind don't)", s.RaHardcore);
        hardcore.IsCheckedChanged += (_, _) => { s.RaHardcore = hardcore.IsChecked == true; s.Save(); };
        var raPage = new FancyButton("My RetroAchievements page", Skin.GlyphGame, Skin.PanelHi);
        raPage.Click += (_, _) => Browser.Open(RetroAchievements.Site + "/user/" + Uri.EscapeDataString(s.RaEmuUser.Length > 0 ? s.RaEmuUser : s.RaUser));
        card.Body.Children.Add(Skin.Section("RetroAchievements", 14));
        card.Body.Children.Add(_playRa);
        card.Body.Children.Add(Skin.Wrap(_raSign, raPage));
        card.Body.Children.Add(hardcore);

        var console = RetroArchService.ConsoleOf(_game)!;
        card.Body.Children.Add(Skin.Section("Controllers", 14));
        card.Body.Children.Add(Info("Any controller works - Xbox, PlayStation, Switch Pro, 8BitDo and most USB / Bluetooth pads. Connect it before pressing Play " +
                                    "and RetroArch sets it up by itself, laid out like the real console (B at the bottom, A on the right). " +
                                    "Press both sticks in together (L3 + R3) for RetroArch's menu (to quit, or to change the buttons)." +
                                    (console.Core == "melondsds" ? " DS touch screen: the mouse is the stylus, or move the pointer with the right stick and press the right stick in (R3) to tap." : "")));
        card.Body.Children.Add(Skin.Small("Keyboard: arrows = D-pad, X = A, Z = B, " + (console.Core switch { "gambatte" => "", "mgba" => "Q / W = L / R, ", _ => "S = X, A = Y, Q / W = L / R, " }) +
                                          "Enter = START, Right Shift = SELECT, Esc twice = quit."));

        _playEmu = Skin.Small("");
        _playButton = new FancyButton("Play", Skin.GlyphPlay, Skin.Accent);
        _playButton.Click += async (_, _) => await Play();
        _playStatus = Info("", Skin.Accent2);
        card.Body.Children.Add(Skin.Section("Play", 14));
        card.Body.Children.Add(Skin.Wrap(_playButton));
        card.Body.Children.Add(_playStatus);
        card.Body.Children.Add(_playEmu);

        ShowPlayState();
        // the files found before are checked again; missing ones are looked for once (quietly)
        AttachedToVisualTree += async (_, _) =>
        {
            ShowPlayState();
            if (!File.Exists(_gs.EmuRomPath)) await FindRom(quiet: true);
            if (!File.Exists(_gs.EmuSavePath)) await FindSave(quiet: true);
        };
        return card;
    }

    private void PlayStatus(string text, Color color)
    {
        _playStatus.Text = text;
        _playStatus.Foreground = Skin.B(color);
    }

    /// <summary>Shows the remembered ROM / save (checked again), the sign-in and whether the emulator is installed.</summary>
    private void ShowPlayState()
    {
        var s = AppSettings.Current;
        if (File.Exists(_gs.EmuRomPath))
        {
            var r = RetroArchService.CheckRom(_game, _gs.EmuRomPath);
            _playRom.Text = (r.Ok ? "✔ " : "✖ ") + r.Message + "\n" + _gs.EmuRomPath;
            _playRom.Foreground = Skin.B(r.Ok ? Skin.Good : Skin.Bad);
        }
        else
        {
            _playRom.Text = _gs.EmuRomPath.Length > 0 ? "The ROM isn't where it was (" + _gs.EmuRomPath + ") - find it again." : $"No ROM chosen yet. You bring your own ROM ({string.Join(" / ", RetroArchService.ConsoleOf(_game)!.RomExtensions)}).";
            _playRom.Foreground = Skin.B(Skin.Muted);
        }
        if (File.Exists(_gs.EmuSavePath))
        {
            var c = RetroArchService.CheckSave(_game, _gs.EmuSavePath);
            _playSave.Text = (c.Ok ? "✔ " : "✖ ") + c.Message + "\n" + _gs.EmuSavePath;
            _playSave.Foreground = Skin.B(c.Ok ? Skin.Good : Skin.Bad);
        }
        else
        {
            _playSave.Text = _gs.EmuSavePath.Length > 0 ? "The save isn't where it was (" + _gs.EmuSavePath + ") - find it again." : "No save chosen yet - find yours, or start a new game.";
            _playSave.Foreground = Skin.B(Skin.Muted);
        }
        if (s.RaEmuToken.Length > 0)
        {
            var other = s.RaUser.Length > 0 && !s.RaUser.Equals(s.RaEmuUser, StringComparison.OrdinalIgnoreCase);
            _playRa.Text = $"✔ The emulator is signed in as {s.RaEmuUser}." + (other
                ? $"\n⚠ The Achievements page follows {s.RaUser} - pop-ups only come for that account. Sign in with the same account in both."
                : s.RaUser.Length == 0 ? "\nTip: link the same account on the Achievements page too, for pop-ups and your progress in ShinyForge." : "");
            _playRa.Foreground = Skin.B(other ? Skin.Warn : Skin.Good);
            _raSign.Text = "Sign out";
        }
        else
        {
            _playRa.Text = "Not signed in - the game plays, but no achievements unlock. Sign in with your RetroAchievements account.";
            _playRa.Foreground = Skin.B(Skin.Warn);
            _raSign.Text = "Sign in";
        }
        _playEmu.Text = RetroArchService.Installed(_game)
            ? $"Emulator: RetroArch {RetroArchService.Version} with the {RetroArchService.CoreTitle(_game)} core, in ShinyForge's Tools folder."
            : RetroArchService.Exe != null
                ? $"Emulator: RetroArch {RetroArchService.Version}; its {RetroArchService.CoreTitle(_game)} core ({RetroArchService.ConsoleOf(_game)!.Name}, a few MB) is downloaded the first time you press Play."
                : $"Emulator: RetroArch {RetroArchService.Version} with the {RetroArchService.CoreTitle(_game)} core is downloaded from libretro's server (about {RetroArchService.ArchiveSize / 1048576} MB) the first time you press Play.";
        _playButton.IsEnabled = _playing == null;
    }

    // ------------------------------------------------------------------ the ROM
    private void UseRom(string path)
    {
        _gs.EmuRomPath = path;
        RetroArchService.RememberFolder(AppSettings.Current.EmuRomFolders, path);
        AppSettings.Current.Save();
    }

    private async Task FindRom(bool quiet)
    {
        if (!quiet) PlayStatus($"Looking for your Pokémon {_game.Title} ROM...", Skin.Accent2);
        var found = await Task.Run(() => RetroArchService.FindRoms(_game));
        if (found.Count == 0)
        {
            if (!quiet) PlayStatus($"No Pokémon {_game.Title} ROM found in your ROMs folders, Downloads, Documents or Desktop - choose the file instead.", Skin.Warn);
            return;
        }
        var pick = found.Count == 1 || quiet ? found.FirstOrDefault(r => r.Path.Equals(_gs.EmuRomPath, StringComparison.OrdinalIgnoreCase)) ?? found[0]
            : await PlayFilePicker.Pick(this, $"Pokémon {_game.Title} ROMs found", found.Select(r => (r.Path, r.Message)).ToList()) is { } i ? found[i] : null;
        if (pick == null) { PlayStatus("", Skin.Muted); return; }
        UseRom(pick.Path);
        if (!quiet) PlayStatus($"✔ Using {Path.GetFileName(pick.Path)}" + (found.Count > 1 ? $" ({found.Count} found)." : "."), Skin.Good);
        // its save beside it (mGBA / most emulators keep it there under the ROM's name)
        if (!File.Exists(_gs.EmuSavePath)) await FindSave(quiet: true);
        ShowPlayState();
    }

    private async Task PickRom()
    {
        var start = AppSettings.Current.EmuRomFolders.FirstOrDefault(Directory.Exists);
        var file = await Dialogs.PickFile(this, $"Your Pokémon {_game.Title} ROM", start, ($"{RetroArchService.ConsoleOf(_game)!.Name} ROMs", RetroArchService.ConsoleOf(_game)!.RomExtensions.Select(e => "*" + e).ToArray()));
        if (file == null) return;
        var r = RetroArchService.CheckRom(_game, file);
        if (!r.Ok) { PlayStatus("✖ " + r.Message, Skin.Bad); return; }
        UseRom(file);
        PlayStatus($"✔ Using {Path.GetFileName(file)}.", Skin.Good);
        if (!File.Exists(_gs.EmuSavePath)) await FindSave(quiet: true);
        ShowPlayState();
    }

    // ------------------------------------------------------------------ the save
    private void UseSave(string path)
    {
        _gs.EmuSavePath = path;
        RetroArchService.RememberFolder(AppSettings.Current.EmuSaveFolders, path);
        AppSettings.Current.Save();
    }

    private async Task FindSave(bool quiet)
    {
        if (!quiet) PlayStatus($"Looking for your Pokémon {_game.Title} saves...", Skin.Accent2);
        var rom = File.Exists(_gs.EmuRomPath) ? _gs.EmuRomPath : null;
        var found = await Task.Run(() => RetroArchService.FindSaves(_game, rom));
        if (found.Count == 0)
        {
            if (!quiet) PlayStatus($"No Pokémon {_game.Title} save found - choose the file, or start a new game.", Skin.Warn);
            return;
        }
        if (quiet)
        {
            // on its own only when there's no doubt: a save beside the ROM under its name, or the only one found
            var beside = rom == null ? null : found.FirstOrDefault(c => Path.GetDirectoryName(c.Path)!.Equals(Path.GetDirectoryName(rom), StringComparison.OrdinalIgnoreCase)
                                                                      && Path.GetFileNameWithoutExtension(c.Path).Equals(Path.GetFileNameWithoutExtension(rom), StringComparison.OrdinalIgnoreCase));
            var only = beside ?? (found.Count == 1 ? found[0] : null);
            if (only != null) { UseSave(only.Path); ShowPlayState(); }
            return;
        }
        var i = await PlayFilePicker.Pick(this, $"Pokémon {_game.Title} saves found (newest first)",
            found.Select(c => (c.Path, $"{c.Message.Replace(" ✓", "")}, saved {File.GetLastWriteTime(c.Path):yyyy-MM-dd HH:mm}")).ToList());
        if (i is not { } n) { PlayStatus("", Skin.Muted); return; }
        UseSave(found[n].Path);
        PlayStatus($"✔ Using {Path.GetFileName(found[n].Path)}.", Skin.Good);
        ShowPlayState();
    }

    private async Task PickSave()
    {
        var start = AppSettings.Current.EmuSaveFolders.FirstOrDefault(Directory.Exists) ?? GameSaveFolders.For(_game);
        var file = await Dialogs.PickFile(this, $"Your Pokémon {_game.Title} save", start, ("Saves", new[] { "*.sav", "*.srm", "*.dat", "*.dsv", "*.sa1", "*.bak" }));
        if (file == null) return;
        var c = RetroArchService.CheckSave(_game, file);
        if (!c.Ok) { PlayStatus("✖ " + c.Message, Skin.Bad); return; }
        UseSave(file);
        PlayStatus($"✔ Using {Path.GetFileName(file)}.", Skin.Good);
        ShowPlayState();
    }

    private async Task NewGameSave()
    {
        var path = Path.Combine(GameSaveFolders.For(_game), $"Pokemon {_game.Title}.sav");
        if (File.Exists(path) && RetroArchService.CheckSave(_game, path).Save != null &&
            !await Dialogs.YesNo(this, $"{path} already holds a save. Use it for the new game anyway? (Its progress is kept in the emulator's backups first.)", "Start a new game"))
            return;
        if (File.Exists(path) && RetroArchService.CheckSave(_game, path).Save != null) { RetroArchService.Backup(_game, path, "before-new-game"); File.Delete(path); }
        UseSave(RetroArchService.NewSavePath(_game));
        PlayStatus($"✔ A new game starts in {_gs.EmuSavePath}.", Skin.Good);
        ShowPlayState();
    }

    // ------------------------------------------------------------------ playing
    private async Task Play()
    {
        var s = AppSettings.Current;
        var rom = RetroArchService.CheckRom(_game, _gs.EmuRomPath);
        if (!File.Exists(_gs.EmuRomPath) || !rom.Ok) { PlayStatus("Choose your ROM first (Find my ROM / Choose the ROM file).", Skin.Warn); return; }
        if (!File.Exists(_gs.EmuSavePath) || !RetroArchService.CheckSave(_game, _gs.EmuSavePath).Ok)
        {
            PlayStatus("Choose your save first (Find my save / Choose the save file), or Start a new game.", Skin.Warn);
            return;
        }
        // the RetroAchievements sign-in: still good? (a token stops working when the password is changed)
        if (s.RaEmuToken.Length > 0)
        {
            PlayStatus("Checking the RetroAchievements sign-in...", Skin.Accent2);
            if (await RetroAchievements.CheckEmulatorLoginAsync(s.RaEmuUser, s.RaEmuToken) is { } problem && !problem.Contains("answered 5") && !problem.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            {
                s.RaEmuToken = ""; s.Save();
                ShowPlayState();
                PlayStatus("RetroAchievements didn't accept the saved sign-in (" + problem + ") - sign in again.", Skin.Warn);
                await RaEmulatorSignIn.Ask(this);
                ShowPlayState();
            }
        }
        if (s.RaEmuToken.Length == 0)
        {
            var a = await Dialogs.Show(this, "The emulator isn't signed in to RetroAchievements, so no achievements would unlock. Sign in first?",
                "Play", "Sign in", "Play without achievements", Dialogs.Cancel);
            if (a is null or Dialogs.Cancel) { PlayStatus("", Skin.Muted); return; }
            if (a == "Sign in") { await RaEmulatorSignIn.Ask(this); ShowPlayState(); if (s.RaEmuToken.Length == 0) { PlayStatus("Not signed in - not started.", Skin.Warn); return; } }
        }
        _playing = new CancellationTokenSource();
        _playButton.IsEnabled = false;
        try
        {
            if (!RetroArchService.Installed(_game))
            {
                // RetroArch itself is a big download, asked about once; a console's core (a few MB) just comes along
                if (RetroArchService.Exe == null &&
                    !await Dialogs.YesNo(this, $"ShinyForge downloads its emulator once: RetroArch {RetroArchService.Version} (about {RetroArchService.ArchiveSize / 1048576} MB) " +
                                               $"and its {RetroArchService.CoreTitle(_game)} core ({RetroArchService.ConsoleOf(_game)!.Name}) from libretro's server (buildbot.libretro.com) into its Tools folder. Download now?", "Play"))
                { PlayStatus("", Skin.Muted); return; }
                await RetroArchService.InstallAsync(_game, t => Dialogs.Ui(() => PlayStatus(t, Skin.Accent2)), _playing.Token);
                ShowPlayState();
            }
            var result = await RetroArchService.PlayAsync(_game, _gs.EmuRomPath, _gs.EmuSavePath, t => Dialogs.Ui(() => PlayStatus(t, Skin.Accent2)), _playing.Token);
            PlayStatus(result.Message, result.SaveChanged ? Skin.Good : Skin.Muted);
            // new unlocks show up now (pop-ups), not a minute later
            _ = RetroAchievements.PollNowAsync();
        }
        catch (OperationCanceledException) { PlayStatus("Stopped.", Skin.Muted); }
        catch (Exception e)
        {
            AppPaths.Log("Emulator: " + e);
            PlayStatus("Couldn't play: " + e.Message, Skin.Bad);
        }
        finally
        {
            _playing = null;
            ShowPlayState();
        }
    }
}

/// <summary>A list of files found (ROMs or saves) to choose one from.</summary>
public sealed class PlayFilePicker : Window
{
    private readonly Table _list = new(("File", 230), ("What it is", 330), ("Folder", 320));
    private int? _chosen;

    public static async Task<int?> Pick(Control owner, string title, List<(string Path, string What)> files)
    {
        var w = new PlayFilePicker(title, files);
        if (Dialogs.Owner(owner) is { } o) await w.ShowDialog(o); else w.Show();
        return w._chosen;
    }

    private PlayFilePicker(string title, List<(string Path, string What)> files)
    {
        Title = "ShinyForge - " + title;
        Icon = App.Icon;
        Width = 940; Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Skin.B(Skin.Bg);
        for (var i = 0; i < files.Count; i++)
            _list.Add(i, Skin.Text, Path.GetFileName(files[i].Path), files[i].What, Path.GetDirectoryName(files[i].Path) ?? "");
        var use = new FancyButton("Use this one", Skin.GlyphCheck, Skin.Accent);
        var cancel = new FancyButton("Cancel", "", Skin.PanelHi);
        use.Click += (_, _) => { _chosen = _list.SelectedTag as int?; Close(); };
        cancel.Click += (_, _) => Close();
        _list.DoubleClicked += t => { _chosen = t as int?; Close(); };
        var bottom = Skin.Bar(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, use } });
        DockPanel.SetDock(bottom, Dock.Bottom);
        _list.Margin = new Thickness(16, 14, 16, 12);
        Content = new DockPanel { Children = { bottom, _list } };
        Skin.Frame(this, Skin.GlyphFolder, title, "ShinyForge remembers the one you choose (and where it was) for next time.");
    }
}

/// <summary>
/// Signs ShinyForge's emulator in to RetroAchievements: the password goes to RetroAchievements once, and only the login
/// token it gives back is kept (the same thing RetroArch keeps when you sign in there).
/// </summary>
public sealed class RaEmulatorSignIn : Window
{
    public static async Task Ask(Control owner)
    {
        var w = new RaEmulatorSignIn();
        if (Dialogs.Owner(owner) is { } o) await w.ShowDialog(o); else w.Show();
    }

    private RaEmulatorSignIn()
    {
        Title = "RetroAchievements sign-in for the emulator";
        Icon = App.Icon;
        Width = 560; SizeToContent = SizeToContent.Height;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var s = AppSettings.Current;
        var user = Skin.Input(s.RaEmuUser.Length > 0 ? s.RaEmuUser : s.RaUser, 320);
        var pass = Skin.Input("", 320);
        pass.PasswordChar = '•';
        var msg = Skin.Small("");
        var signIn = new FancyButton("Sign in", Skin.GlyphCheck, Skin.Accent);
        var join = new FancyButton("Create an account", Skin.GlyphGame, Skin.PanelHi);
        join.Click += (_, _) => Browser.Open(RetroAchievements.SignUpUrl);
        signIn.Click += async (_, _) =>
        {
            var u = (user.Text ?? "").Trim();
            var p = pass.Text ?? "";
            if (u.Length == 0 || p.Length == 0) { msg.Text = "Enter your user name and password."; msg.Foreground = Skin.B(Skin.Warn); return; }
            signIn.IsEnabled = false;
            msg.Text = "Signing in with RetroAchievements...";
            msg.Foreground = Skin.B(Skin.Muted);
            try
            {
                var (name, token) = await RetroAchievements.EmulatorLoginAsync(u, p);
                s.RaEmuUser = name;
                s.RaEmuToken = token;
                s.Save();
                AppPaths.Log($"Emulator: signed in to RetroAchievements as {name}");
                Close();
            }
            catch (Exception e) { msg.Text = e.Message; msg.Foreground = Skin.B(Skin.Bad); }
            finally { pass.Text = ""; signIn.IsEnabled = true; }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 10,
            Children =
            {
                Skin.H2("Sign the emulator in to RetroAchievements"),
                Skin.T("Achievements only unlock while the emulator is signed in to your RetroAchievements account. Your password is sent " +
                       "to RetroAchievements once; ShinyForge keeps only the login token it gives back (like RetroArch does), never the password.", 13, Skin.Text),
                Skin.Field(Skin.T("User name", 13, Skin.Text), user),
                Skin.Field(Skin.T("Password", 13, Skin.Text), pass),
                msg,
                Skin.Wrap(signIn, join),
            },
        };
    }
}

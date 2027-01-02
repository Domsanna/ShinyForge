using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PKHeX.Core;

namespace BadEggFixer;

/// <summary>Open a save, see its Bad Eggs, choose what happens to each, save.</summary>
public sealed class MainWindow : Window
{
    private readonly StackPanel _body = new() { Spacing = 10 };
    private readonly Button _open = new() { Content = "Open a save file…" };
    private readonly Button _fix = new() { Content = "Fix this save file", Classes = { "accent" }, IsEnabled = false };
    private readonly Button _copy = new() { Content = "Save a fixed copy…", IsEnabled = false };
    private SaveDoctor? _save;
    private string _path = "";
    private bool _busy;

    /// <summary>Not next to the save: backup tools copy everything in a save's folder to the console.</summary>
    private static string BackupFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Bad Egg Fixer", "Backups");

    public MainWindow(string? file, string? screenshot)
    {
        Title = "Bad Egg Fixer";
        Width = 860; Height = 680; MinWidth = 600; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Look.Bg);
        if (typeof(MainWindow).Assembly.GetManifestResourceStream("icon.png") is { } icon) Icon = new WindowIcon(icon);

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(_open, Dock.Right);
        top.Children.Add(_open);
        top.Children.Add(Look.Label("Bad Egg Fixer", 22, weight: FontWeight.SemiBold));
        var bottom = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0),
            Children = { _copy, _fix },
        };
        var all = new DockPanel { Margin = new Thickness(22, 18) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        all.Children.Add(top);
        all.Children.Add(bottom);
        all.Children.Add(new ScrollViewer { Content = _body, Padding = new Thickness(0, 0, 14, 0) });
        Content = all;

        _open.Click += async (_, _) => await PickFile();
        _fix.Click += async (_, _) => await SaveOver();
        _copy.Click += async (_, _) => await SaveCopy();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path) await OpenFile(path);
        });

        ShowStart();
        Opened += async (_, _) =>
        {
            if (file != null) await OpenFile(file);
            if (screenshot == null) return;
            await Task.Delay(500);
            Dispatcher.UIThread.RunJobs();
            using var picture = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
            picture.Render(this);
            picture.Save(screenshot, new PngBitmapEncoderOptions());
            Close();
        };
    }

    private void ShowStart()
    {
        _body.Children.Clear();
        _body.Children.Add(new Border
        {
            BorderBrush = new SolidColorBrush(Look.Border), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Padding = new Thickness(30, 60),
            Background = new SolidColorBrush(Look.Panel),
            Child = new StackPanel
            {
                Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    Center(Look.Label("Drop a Pokémon save file here", 19, weight: FontWeight.SemiBold)),
                    Center(Look.Label("or use \"Open a save file…\" above", 13, Look.Muted)),
                },
            },
        });
        _body.Children.Add(Look.Label("Works with Ruby and Sapphire up to Legends: Z-A. Your file isn't changed until you press \"Fix this save file\", and a backup is made first.", 12.5, Look.Muted));
        static TextBlock Center(TextBlock t) { t.TextAlignment = TextAlignment.Center; return t; }
    }

    // ------------------------------------------------------------ opening

    private async Task PickFile()
    {
        if (_busy) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a Pokémon save file", AllowMultiple = false });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await OpenFile(path);
    }

    private async Task OpenFile(string path)
    {
        if (_busy) return;
        await Busy(async () =>
        {
            _save = null;
            _body.Children.Clear();
            _body.Children.Add(Look.Label("Checking…", 15, Look.Muted));
            try
            {
                var save = await Task.Run(() => SaveDoctor.Open(path));
                (_save, _path) = (save, path);
                if (save == null)
                    Message(Look.Bad, "This isn't a Pokémon save file this program can read", $"{Path.GetFileName(path)}\n\n" +
                        "Pick the game's own save: for example \"main\" (3DS and Switch), \"SaveData.bin\" (Brilliant Diamond and Shining Pearl), \"savedata.bin\" (Let's Go) or a .sav file. A changed game (ROM hack) may not open.");
                else ShowSave(save);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message(Look.Bad, "The file can't be opened", e.Message); }
            catch (Exception e) { Message(Look.Bad, "Something in this file couldn't be read", e.Message + "\n\nYour file is unchanged."); }
        });
    }

    private void Message(Color color, string title, string text)
    {
        _body.Children.Clear();
        _body.Children.Add(Note(color, title, text));
    }

    private static Border Note(Color color, string title, string text) => Look.Box(new StackPanel
    {
        Spacing = 4, Children = { Look.Label(title, 15, color, FontWeight.SemiBold), Look.Label(text) },
    }, color);

    // ------------------------------------------------------------ the results

    private void ShowSave(SaveDoctor d)
    {
        _body.Children.Clear();
        var s = d.Save;
        _body.Children.Add(Look.Box(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                Look.Label($"{GameName(s)}  ·  Trainer {s.OT}", 15, weight: FontWeight.SemiBold),
                Look.Label(_path, 12, Look.Muted),
            },
        }));

        if (!d.CanHaveBadEggs)
        {
            _body.Children.Add(Note(Look.Good, "This game has no Bad Eggs",
                "Generation 1 and 2, Stadium, Colosseum and XD don't store a checksum with each Pokémon, so they can't turn one into a Bad Egg. There's nothing to fix here."));
            return;
        }
        if (d.BadEggs.Count == 0)
        {
            _body.Children.Add(Note(Look.Good, "No Bad Eggs found", $"All {d.Checked} Pokémon in the party and the boxes are fine, and so are the empty slots."));
            return;
        }

        if (d.LooksLikeRomHack)
        {
            foreach (var e in d.BadEggs) e.Fix = Fix.Leave;
            _body.Children.Add(Note(Look.Warn, "Be careful with this one",
                "More than half of the Pokémon look like Bad Eggs. That usually means a changed game (ROM hack) that stores them in its own way, and fixing them would do harm. Everything is set to \"Leave it\"."));
        }
        if (!s.ChecksumsValid)
            _body.Children.Add(Note(Look.Warn, "The save file itself is damaged too", "Its own checksum is wrong. It's corrected when you save, but something else in the file may be damaged."));

        var count = d.BadEggs.Count;
        _body.Children.Add(Look.Label(count == 1 ? "1 Bad Egg found" : $"{count} Bad Eggs found", 17, Look.Warn, FontWeight.SemiBold));
        var empties = d.BadEggs.Where(e => e.IsEmptySlot && e.BoxIndex >= 0).ToArray();
        foreach (var e in d.BadEggs.Except(empties)) _body.Children.Add(Row([e]));
        if (empties.Length > 0) _body.Children.Add(Row(empties)); // there can be hundreds of these: one row
    }

    private Border Row(IReadOnlyList<BadEgg> eggs)
    {
        var egg = eggs[0];
        var (title, color) = egg switch
        {
            { IsEmptySlot: true } => (eggs.Count == 1 ? "Empty slot" : $"{eggs.Count} empty slots", Look.Good),
            { Repair.Certainty: Certainty.Confirmed } => (Describe(egg.Repair.Pokemon!), Look.Good),
            { Repair.Certainty: Certainty.Likely } => (Describe(egg.Repair.Pokemon!), Look.Good),
            { Repair.Certainty: Certainty.Unsure } => (Describe(egg.Repair.Pokemon!), Look.Warn),
            _ => ("Can't be restored", Look.Bad),
        };
        var choices = new List<(Fix Fix, string Text)>();
        if (egg.CanRestore) choices.Add((Fix.Restore, "Restore it"));
        choices.Add((Fix.Remove, egg.IsEmptySlot ? "Clean up" : "Remove it"));
        choices.Add((Fix.Leave, "Leave it"));
        var choice = new ComboBox { ItemsSource = choices.Select(c => c.Text).ToArray(), SelectedIndex = choices.FindIndex(c => c.Fix == egg.Fix), Width = 130, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex < 0) return;
            foreach (var e in eggs) e.Fix = choices[choice.SelectedIndex].Fix;
            UpdateButtons();
        };

        var where = string.Join("; ", eggs.Take(4).Select(e => e.Where)) + (eggs.Count > 4 ? $" and {eggs.Count - 4} more" : "");
        var dock = new DockPanel();
        DockPanel.SetDock(choice, Dock.Right);
        dock.Children.Add(choice);
        dock.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children = { Look.Label(where, 12, Look.Muted), Look.Label(title, 15, color, FontWeight.SemiBold), Look.Label($"{egg.Reason}. {egg.Repair.Note}", 12.5) },
        });
        return Look.Box(dock);
    }

    private static string Describe(PKM pk)
    {
        var names = GameInfo.GetStrings("en").Species;
        var name = pk.Species < names.Count ? names[pk.Species] : $"#{pk.Species}";
        if (pk.IsEgg) return $"Egg ({name})";
        var nick = pk.IsNicknamed ? $" \"{pk.Nickname}\"" : "";
        return $"{(pk.IsShiny ? "Shiny " : "")}{name}{nick}, level {pk.CurrentLevel}, from {pk.OriginalTrainerName}";
    }

    private static string GameName(SaveFile s) => s switch
    {
        SAV3RSBox => "Pokémon Box: Ruby & Sapphire", SAV4BR => "Pokémon Battle Revolution", SAV4Ranch => "My Pokémon Ranch",
        SAV3Colosseum => "Pokémon Colosseum", SAV3XD => "Pokémon XD", SAV3RS => "Pokémon Ruby / Sapphire", SAV3E => "Pokémon Emerald", SAV3FRLG => "Pokémon FireRed / LeafGreen",
        SAV4DP => "Pokémon Diamond / Pearl", SAV4Pt => "Pokémon Platinum",
        _ => s.Version switch
        {
            GameVersion.HG => "Pokémon HeartGold", GameVersion.SS => "Pokémon SoulSilver", GameVersion.B => "Pokémon Black", GameVersion.W => "Pokémon White",
            GameVersion.B2 => "Pokémon Black 2", GameVersion.W2 => "Pokémon White 2", GameVersion.X => "Pokémon X", GameVersion.Y => "Pokémon Y",
            GameVersion.OR => "Pokémon Omega Ruby", GameVersion.AS => "Pokémon Alpha Sapphire", GameVersion.SN => "Pokémon Sun", GameVersion.MN => "Pokémon Moon",
            GameVersion.US => "Pokémon Ultra Sun", GameVersion.UM => "Pokémon Ultra Moon", GameVersion.GP => "Pokémon: Let's Go, Pikachu!", GameVersion.GE => "Pokémon: Let's Go, Eevee!",
            GameVersion.SW => "Pokémon Sword", GameVersion.SH => "Pokémon Shield", GameVersion.BD => "Pokémon Brilliant Diamond", GameVersion.SP => "Pokémon Shining Pearl",
            GameVersion.PLA => "Pokémon Legends: Arceus", GameVersion.SL => "Pokémon Scarlet", GameVersion.VL => "Pokémon Violet", GameVersion.ZA => "Pokémon Legends: Z-A",
            _ => $"Pokémon, Generation {s.Generation}",
        },
    };

    // ------------------------------------------------------------ saving

    private void UpdateButtons()
    {
        _open.IsEnabled = !_busy;
        _fix.IsEnabled = _copy.IsEnabled = !_busy && _save != null && _save.BadEggs.Any(e => e.Fix != Fix.Leave);
    }

    private async Task Busy(Func<Task> work)
    {
        _busy = true;
        UpdateButtons();
        try { await work(); }
        finally { _busy = false; UpdateButtons(); }
    }

    private Task SaveOver() => Save(async bytes =>
    {
        if (!_save!.IsUnchangedOnDisk) throw new FixException("The file has changed since you opened it. Open it again, so nothing gets lost.");
        var folder = Path.Combine(BackupFolder, DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, Path.GetFileName(_path));
        File.Copy(_path, backup);
        await File.WriteAllBytesAsync(_path, bytes);
        return (_path, $"The save from before is in\n{backup}");
    });

    private async Task SaveCopy()
    {
        var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a fixed copy", SuggestedFileName = Path.GetFileName(_path), ShowOverwritePrompt = true,
        });
        if (picked?.TryGetLocalPath() is not { } path) return;
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase)) { await SaveOver(); return; } // with a backup
        await Save(async bytes => { await File.WriteAllBytesAsync(path, bytes); return (path, "The file you opened is unchanged."); });
    }

    private Task Save(Func<byte[], Task<(string Path, string Note)>> write) => Busy(async () =>
    {
        var save = _save!;
        int restored = save.BadEggs.Count(e => e.Fix == Fix.Restore), removed = save.BadEggs.Count(e => e.Fix == Fix.Remove && !e.IsEmptySlot),
            cleaned = save.BadEggs.Count(e => e.Fix == Fix.Remove && e.IsEmptySlot), left = save.BadEggs.Count(e => e.Fix == Fix.Leave);
        try
        {
            var bytes = await Task.Run(save.Apply);
            var (path, note) = await write(bytes);
            _save = null;
            string[] done = [Count(restored, "Pokémon restored", "Pokémon restored"), Count(removed, "Bad Egg removed", "Bad Eggs removed"),
                Count(cleaned, "empty slot cleaned up", "empty slots cleaned up"), Count(left, "Bad Egg left as it was", "Bad Eggs left as they were")];
            Message(Look.Good, "Your save file is fixed", $"{string.Join(", ", done.Where(t => t.Length > 0))}.\n\nSaved as\n{path}\n\n{note}\n\nPut the file back on your console or in your emulator, then look at the party and the boxes in the game.");
        }
        catch (Exception e) when (e is FixException or IOException or UnauthorizedAccessException) { Problem(e.Message); }
        catch (Exception e) { Problem($"Something went wrong: {e.Message}"); }

        static string Count(int n, string one, string more) => n == 0 ? "" : $"{n} {(n == 1 ? one : more)}";
        void Problem(string text)
        {
            if (_body.Children.FirstOrDefault()?.Tag is "problem") _body.Children.RemoveAt(0);
            var note = Note(Look.Bad, "Not saved", text);
            note.Tag = "problem";
            _body.Children.Insert(0, note);
            note.BringIntoView();
        }
    });
}

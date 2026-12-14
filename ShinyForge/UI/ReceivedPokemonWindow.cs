using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.EventTrade;
using ShinyForge.Services.HomeSorter;

namespace ShinyForge.UI;

/// <summary>
/// The Pokémon players traded to the bot, one game folder at a time, with everything that decides where each goes in
/// Pokémon HOME: species and dex number, form, gender, shiny, types, Gigantamax / Alpha, origin mark - and its spot in the
/// living dex set up in the HOME Box Sorter. A Pokémon that arrives while the window is open is shown at once.
/// </summary>
public sealed class ReceivedPokemonWindow : Window
{
    private static ReceivedPokemonWindow? _open;

    /// <summary>One window; <paramref name="file"/> = show that Pokémon (a new arrival or a file picked elsewhere).</summary>
    public static void ShowFor(Control? owner, string? file = null)
    {
        if (_open is not { IsVisible: true })
        {
            _open = new ReceivedPokemonWindow();
            if (Dialogs.Owner(owner) is { } o) _open.Show(o); else _open.Show();
        }
        else _open.Activate();
        if (file != null) _open.Select(file);
    }

    private sealed record Item(string Game, string File)
    {
        public override string ToString() => Path.GetFileNameWithoutExtension(File);
    }

    private readonly ComboBox _games;
    private readonly ListBox _list = new() { Background = Skin.B(Skin.PanelHi) };
    private readonly StackPanel _details = new() { Spacing = 6, Margin = new Thickness(18, 14, 18, 18) };
    private readonly TextBlock _count = Skin.Small("");
    private List<Item> _all = new();
    private string? _selected;
    private const string AllGames = "All games";

    private ReceivedPokemonWindow()
    {
        Title = "ShinyForge - Received Pokémon";
        Icon = App.Icon;
        Width = 1180; Height = 820;
        MinWidth = 860; MinHeight = 560;
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _games = Skin.Combo(new[] { AllGames }, AllGames, 300);
        _list.ItemTemplate = new FuncDataTemplate<Item>((it, _) => it == null ? new TextBlock() : new StackPanel
        {
            Margin = new Thickness(2),
            Children =
            {
                Skin.T(it.ToString(), 13.5, Skin.Text, FontWeight.SemiBold, wrap: false),
                Skin.Small($"{it.Game}  ·  {File.GetLastWriteTime(it.File):yyyy-MM-dd HH:mm}"),
            },
        }, supportsRecycling: false);

        var refresh = new FancyButton("Refresh", Skin.GlyphSync, Skin.PanelHi);
        var openFile = new FancyButton("Open a file...", Skin.GlyphFolder, Skin.PanelHi);
        var folder = new FancyButton("Open folder", Skin.GlyphFolder, Skin.PanelHi);
        ToolTip.SetTip(openFile, "Show the details of any PKHeX Pokémon file (.pk9, .pa9, .pk8, .pb8, .pa8, .pb7...).");
        refresh.Click += (_, _) => Reload();
        folder.Click += (_, _) => OsInfo.OpenFolder(_selected != null && File.Exists(_selected) ? Path.GetDirectoryName(_selected)! : GameFolders.Root);
        openFile.Click += async (_, _) =>
        {
            if (await Dialogs.PickFile(this, "Choose a Pokémon file", GameFolders.Root,
                    ("Pokémon files", new[] { "*.pk9", "*.pa9", "*.pk8", "*.pb8", "*.pa8", "*.pb7", "*.pk7", "*.pk6" })) is { } f)
                Show(f);
        };
        _games.SelectionChanged += (_, _) => Fill();
        _list.SelectionChanged += (_, _) => { if (_list.SelectedItem is Item it) Show(it.File); };

        var left = new DockPanel { Margin = new Thickness(16, 16, 6, 16) };
        var top = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Skin.H2("Pokémon traded to the bot"),
                Skin.Small("Each game has its own folder; files are named after the Pokémon. Pick one to see where it goes in HOME."),
                _games, Skin.Wrap(refresh, openFile, folder), _count,
            },
        };
        DockPanel.SetDock(top, Dock.Top);
        left.Children.Add(top);
        left.Children.Add(_list);
        var right = new Border
        {
            Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(6, 16, 16, 16),
            Child = new ScrollViewer { Content = _details },
        };
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("380,*") };
        Grid.SetColumn(right, 1);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;
        Skin.Frame(this, Skin.GlyphFolder, "Received Pokémon", "The Pokémon the trade bot received, with their reports.");

        Action<string> saved = f => Dialogs.Ui(() => { Reload(); Select(f); });
        ReceivedPokemon.Saved += saved;
        Closed += (_, _) => { ReceivedPokemon.Saved -= saved; if (_open == this) _open = null; };

        _details.Children.Add(Skin.MutedText("Pick a Pokémon on the left."));
        // files from before game folders existed are sorted into them first (the trade bot's game decides Scarlet / Violet and so on)
        var hint = Enum.TryParse<PKHeX.Core.GameVersion>(AppSettings.Current.EventTrade.Game, out var g) ? new[] { g } : Array.Empty<PKHeX.Core.GameVersion>();
        try { ReceivedPokemon.Organize(hint); } catch (Exception e) { AppPaths.Log("Received Pokémon: " + e.Message); }
        Reload();
        if (_all.Count > 0) _list.SelectedIndex = 0;
    }

    private void Reload()
    {
        _all = ReceivedPokemon.All().Select(x => new Item(x.Game, x.File)).ToList();
        var want = _games.SelectedItem as string ?? AllGames;
        var games = new[] { AllGames }.Concat(_all.Select(x => x.Game).Distinct().OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)).ToList();
        _games.ItemsSource = games;
        _games.SelectedItem = games.Contains(want) ? want : AllGames;
        Fill();
    }

    private void Fill()
    {
        var game = _games.SelectedItem as string ?? AllGames;
        var shown = game == AllGames ? _all : _all.Where(x => x.Game == game).ToList();
        _list.ItemsSource = shown;
        _count.Text = $"{shown.Count} Pokémon" + (game == AllGames ? $" in {_all.Select(x => x.Game).Distinct().Count()} game folder(s)" : "");
        if (_selected != null && shown.FirstOrDefault(x => SamePath(x.File, _selected)) is { } sel) _list.SelectedItem = sel;
    }

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Selects a received file in the list (switching to All games if needed) and shows it.</summary>
    private void Select(string file)
    {
        if (_all.FirstOrDefault(x => SamePath(x.File, file)) is { } it)
        {
            if (_games.SelectedItem as string != AllGames && _games.SelectedItem as string != it.Game) _games.SelectedItem = AllGames;
            _selected = it.File;
            Fill();
            _list.ScrollIntoView(it);
        }
        Show(file);
    }

    private void Show(string file)
    {
        _selected = file;
        _details.Children.Clear();
        var pk = ReceivedPokemon.Read(file);
        if (pk == null)
        {
            _details.Children.Add(Skin.H2(Path.GetFileName(file)));
            _details.Children.Add(Skin.T("PKHeX can't read this file as a Pokémon.", 13, Skin.Bad));
            return;
        }
        PokemonDetails d;
        try { d = PokemonDetails.Of(pk, AppSettings.Current.HomeSorter); }
        catch (Exception e)
        {
            _details.Children.Add(Skin.T("Couldn't read this Pokémon's details: " + e.Message, 13, Skin.Bad));
            return;
        }
        Render(_details, d, pk, Path.GetFileName(file) + "  ·  " + (Path.GetFileName(Path.GetDirectoryName(file)) ?? ""));
    }

    /// <summary>A Pokémon's details: picture, title and every section as label / value rows (also the Pokémon inspector's report).</summary>
    internal static void Render(StackPanel into, PokemonDetails d, PKHeX.Core.PKM pk, string caption)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        if (d.SpriteSlug is { } slug && HomeVision.References.SpritePng(slug) is { } png)
        {
            try
            {
                head.Children.Add(new Border
                {
                    Background = Skin.B(Skin.PanelHi), CornerRadius = new CornerRadius(10), Padding = new Thickness(6),
                    Child = new Image { Source = new Bitmap(new MemoryStream(png)), Width = 96, Height = 96 },
                });
            }
            catch { /* no picture */ }
        }
        head.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 4,
            Children =
            {
                Skin.T(d.Title + (pk.IsShiny ? "  ★" : ""), 24, pk.IsShiny ? Skin.Gold : Skin.Text, FontWeight.Bold),
                Skin.T(d.Subtitle, 14, Skin.Accent2),
                Skin.Small(caption),
            },
        });
        into.Children.Add(head);

        foreach (var section in d.Sections)
        {
            var h = Skin.H2(section.Title, section == d.Sections[0] ? Skin.Gold : null);
            h.Margin = new Thickness(0, 14, 0, 2);
            into.Children.Add(h);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*") };
            for (var i = 0; i < section.Rows.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var label = Skin.T(section.Rows[i].Label, 13, Skin.Muted);
                var text = section.Rows[i].Value;
                var value = Skin.T(text, 13.5, text.StartsWith('✔') ? Skin.Good : text.StartsWith('✖') ? Skin.Bad : Skin.Text,
                                   section == d.Sections[0] && i == 0 ? FontWeight.SemiBold : FontWeight.Normal);
                label.Margin = value.Margin = new Thickness(0, 3, 10, 3);
                Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
                grid.Children.Add(label); grid.Children.Add(value);
            }
            into.Children.Add(grid);
        }
    }
}

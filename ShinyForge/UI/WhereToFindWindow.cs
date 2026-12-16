using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// "Where do I find it?": pick a Pokémon the game has and a drop-down lists every place to get it in THAT game / version
/// (from PKHeX's encounter data, see <see cref="WhereToFind"/>), so the player can go there before starting the hunt.
/// </summary>
public sealed class WhereToFindWindow : Window
{
    public const string GlyphMap = "\uE707";

    private readonly Game _game;
    private readonly ComboBox _pokemon = Skin.Combo(Array.Empty<string>(), null, 280);
    private readonly ComboBox _form = Skin.Combo(Array.Empty<string>(), null, 200);
    private readonly TextBlock _formLabel = Skin.T("Form:", 13, Skin.Text, wrap: false);
    private readonly ComboBox _places = Skin.Combo(Array.Empty<string>(), null, 620);
    private readonly TextBlock _count = Skin.Small("");
    private readonly StackPanel _details = new() { Spacing = 4 };
    private List<StopTargets.Option> _available = new();
    private List<int> _formKeys = new();
    private List<WhereToFind.Place> _shown = new();
    private int _ask;   // the newest lookup; older answers are dropped

    /// <param name="species">Pokémon to show first (0 = none yet); <paramref name="form"/> -1 = any form.</param>
    public WhereToFindWindow(Game game, ushort species = 0, int form = -1)
    {
        _game = game;
        Title = "ShinyForge - where to find a Pokémon";
        Icon = App.Icon;
        Width = 760; Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _pokemon.IsTextSearchEnabled = true;   // type "Pik" with the list focused to jump to Pikachu
        _pokemon.MaxDropDownHeight = 420;
        _places.MaxDropDownHeight = 420;
        _places.HorizontalAlignment = HorizontalAlignment.Stretch;
        _places.Width = double.NaN;

        var body = new StackPanel { Margin = new Thickness(20, 16), Spacing = 8 };
        body.Children.Add(Skin.MutedText($"Choose the Pokémon you want to hunt. The list below it shows every place you can get it in Pokémon {game.Title} " +
                                         "(wild areas, fixed encounters, gifts, raids, trades, breeding) - go there before you start the hunt."));
        body.Children.Add(Skin.Wrap(Skin.T("Pokémon:", 13, Skin.Text, wrap: false), _pokemon, _formLabel, _form));
        body.Children.Add(Skin.Section("Where to find it", 6));
        body.Children.Add(_places);
        body.Children.Add(_count);
        body.Children.Add(new Border
        {
            Background = Skin.B(Skin.PanelHi), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Margin = new Thickness(0, 6, 0, 0),
            Child = _details,
        });
        var close = new FancyButton("Close", "", Skin.PanelHi);
        close.Click += (_, _) => Close();
        var bar = Skin.Bar(Skin.Wrap(close));
        DockPanel.SetDock(bar, Dock.Bottom);
        Content = new DockPanel { Children = { bar, new ScrollViewer { Content = body } } };
        Skin.Frame(this, GlyphMap, "Where to find a Pokémon", $"Pokémon {game.Title} - every place to get it in this game");

        _formLabel.IsVisible = _form.IsVisible = false;
        _pokemon.PlaceholderText = "Loading the Pokémon of this game...";
        _pokemon.IsEnabled = false;
        _pokemon.SelectionChanged += (_, _) => { FillForms(); Lookup(); };
        _form.SelectionChanged += (_, _) => Lookup();
        _places.SelectionChanged += (_, _) => ShowDetails();
        ShowMessage("Choose a Pokémon above.");
        Opened += async (_, _) =>
        {
            // the first time for a game this asks PKHeX about every species (a few seconds), then it's kept on disk
            _available = await Task.Run(() => StopTargets.Available(game));
            _pokemon.ItemsSource = _available.Select(Label).ToList();
            _pokemon.PlaceholderText = "Choose a Pokémon";
            _pokemon.IsEnabled = true;
            var start = _available.FindIndex(o => o.Species == species);
            if (start >= 0)
            {
                _pokemon.SelectedIndex = start;
                if (form >= 0 && _formKeys.IndexOf(form) is var fi and >= 0) _form.SelectedIndex = fi;
            }
            else _pokemon.Focus();
        };
    }

    /// <summary>"Pikachu (#025)" - the name first, so typing the name jumps to it.</summary>
    private static string Label(StopTargets.Option o) => $"{o.Name} (#{o.Species:000})";

    private StopTargets.Option? Chosen => _pokemon.SelectedIndex >= 0 && _pokemon.SelectedIndex < _available.Count ? _available[_pokemon.SelectedIndex] : null;

    private void FillForms()
    {
        var names = new List<string> { "Any form" };
        _formKeys = new List<int> { -1 };
        if (Chosen is { Forms.Length: > 1 } o)
            for (var f = 0; f < o.Forms.Length; f++)
                if (o.Forms[f].Length > 0) { names.Add(o.Forms[f]); _formKeys.Add(f); }
        _form.ItemsSource = names;
        _form.SelectedIndex = 0;
        _formLabel.IsVisible = _form.IsVisible = names.Count > 2;   // just one real form: nothing to choose
    }

    private async void Lookup()
    {
        if (Chosen is not { } o) return;
        var form = _form.SelectedIndex > 0 && _form.SelectedIndex < _formKeys.Count ? _formKeys[_form.SelectedIndex] : -1;
        var ask = ++_ask;
        _places.ItemsSource = null;
        _count.Text = "Looking it up...";
        List<WhereToFind.Place> places;
        try { places = await Task.Run(() => WhereToFind.For(_game, o.Species, form)); }
        catch (Exception e)
        {
            AppPaths.Log("Where to find: " + e.Message);
            places = new();
        }
        if (ask != _ask) return;
        _shown = places;
        _places.ItemsSource = places.Select(p => p.ToString()).ToList();
        _places.SelectedIndex = places.Count > 0 ? 0 : -1;
        _count.Text = places.Count switch
        {
            0 => "",
            1 => "1 place in this game.",
            _ => $"{places.Count} places in this game - open the list to see them all.",
        };
        if (places.Count == 0)
            ShowMessage($"ShinyForge doesn't know a place to get {o.Name} in Pokémon {_game.Title} itself. It may only come from an event, " +
                        "from another game (trade or Pokémon HOME), or by evolving a Pokémon you got some other way.");
    }

    private void ShowDetails()
    {
        if (_places.SelectedIndex < 0 || _places.SelectedIndex >= _shown.Count) return;
        var p = _shown[_places.SelectedIndex];
        _details.Children.Clear();
        _details.Children.Add(Skin.T(p.Location, 17, Skin.Text, FontWeight.SemiBold));
        _details.Children.Add(Skin.T(char.ToUpper(p.How[0]) + p.How[1..] + (p.LevelMin > 0 ? $"  •  {p.Levels}" : ""), 13, Skin.Text));
        if (p.Catch != null)
            _details.Children.Add(Skin.T($"{Chosen?.Name} itself isn't found here: {p.Catch}.", 13, Skin.Gold));
        var tip = p.How switch
        {
            var h when h.StartsWith("fixed", StringComparison.Ordinal) => "A one-off Pokémon standing in the world: save in front of it before you start a reset hunt.",
            var h when h.StartsWith("wild", StringComparison.Ordinal) => "Random encounters: stand in the right spot (grass, water...) when the hunt starts.",
            "gift" => "Someone gives it to you: save right before you receive it, then soft-reset hunt it.",
            "hatch from an Egg" => "Leave a parent at the Day Care / Nursery (or a picnic in Scarlet / Violet) and hatch Eggs.",
            _ => null,
        };
        if (tip != null) _details.Children.Add(Skin.MutedText(tip));
    }

    private void ShowMessage(string text)
    {
        _details.Children.Clear();
        _details.Children.Add(Skin.MutedText(text));
    }
}

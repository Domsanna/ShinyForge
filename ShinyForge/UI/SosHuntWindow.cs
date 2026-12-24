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

/// <summary>
/// The SOS hunt window (Sun / Moon / Ultra Sun / Ultra Moon): what you're hunting (Pokémon, shiny or not, gender, IVs,
/// nature, ability), your party and its moves in the game's order, the pre-start check, and the chain live - chain, odds,
/// helpers, items left and the last Pokémon met. Everything is kept per game (sos_hunts.json). The chain runs on the game
/// page, so closing this window doesn't stop it.
/// </summary>
public sealed class SosHuntWindow : Window
{
    private const int LastSpecies = 807, LastMove = 728, LastAbility = 233;   // Gen 7
    private static readonly string[] Natures = Enumerable.Range(0, 25).Select(i => ((Nature)i).ToString()).ToArray();

    private readonly GamePage _page;
    private readonly Game _game;
    private readonly SosHuntSetup _setup;

    // target
    private readonly AutoCompleteBox _species;
    private readonly ComboBox _shiny, _gender, _nature;
    private readonly NumericUpDown[] _ivs = new NumericUpDown[6];
    private readonly NumericUpDown _perfect;
    private readonly CheckBox _hidden, _anyShiny;
    // party
    private readonly AutoCompleteBox[] _partySpecies = new AutoCompleteBox[6];
    private readonly AutoCompleteBox[,] _moves = new AutoCompleteBox[6, 4];
    private readonly AutoCompleteBox[] _abilities = new AutoCompleteBox[6];
    private readonly TextBlock _planText = Skin.T("", 13, Skin.Text);
    private readonly StackPanel _planNotes = new() { Spacing = 3 };
    private readonly ComboBox _swiper, _ko;
    private readonly List<int> _swiperSlots = new();
    // the plan editor (Edit the plan): every choice of the plan in one place, and who knocks out helpers
    private readonly StackPanel _planEditor = new() { Spacing = 6, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _planTitle = Skin.T("", 13, Skin.Text);
    private readonly ComboBox _knocker;
    private readonly List<int> _knockerSlots = new();
    private readonly WrapPanel _knockerMoves = new() { ItemSpacing = 12, LineSpacing = 4 };
    private readonly TextBlock _knockerNote = Skin.Small("");
    private int _knockerShownFor = -2;
    // Imprison
    private readonly CheckBox _useImprison;
    private readonly ComboBox _imprisoner;
    private readonly List<int> _impSlots = new();
    private readonly WrapPanel _impMoves = new() { ItemSpacing = 12, LineSpacing = 4 };
    private readonly TextBlock _impNote = Skin.Small("");
    private int _impShownFor = -2;
    // options
    private readonly CheckBox _doSetup, _orb, _pp, _hp;
    private readonly ComboBox _maxChain;
    private readonly NumericUpDown _lowItems;
    // check + live
    private readonly StackPanel _checkList = new() { Spacing = 4 };
    private readonly TextBlock _chain = new(), _odds = new(), _ivsNow = new(), _haNow = new(), _helpers = new(), _perCall = new(), _running = new();
    private readonly TextBlock _items = Skin.T("", 13, Skin.Text);
    private readonly StackPanel _recent = new() { Spacing = 2 };
    private readonly LogView _log = Skin.LogBox(170);
    private readonly FancyButton _start, _stop, _check, _fill;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private static readonly string[] SpeciesNames = Enumerable.Range(1, LastSpecies).Select(i => SpeciesName.GetSpeciesName((ushort)i, 2)).ToArray();
    private static readonly string[] MoveNames = Enumerable.Range(1, LastMove).Select(i => GameInfo.Strings.Move[i]).ToArray();
    private static readonly string[] AbilityNames = Enumerable.Range(1, LastAbility).Select(i => GameInfo.Strings.Ability[i]).ToArray();

    internal SosHuntWindow(GamePage page, Game game)
    {
        _page = page;
        _game = game;
        _setup = SosHuntSetup.Load(game.Id);
        Title = $"ShinyForge - SOS hunt ({game.Title})";
        Icon = App.Icon;
        Width = 1240; Height = 900;
        MinWidth = 900; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ---------------------------------------------------------------- what you're hunting
        var left = new StackPanel { Spacing = 4, Margin = new Thickness(18, 6, 12, 18) };
        left.Children.Add(Skin.H2("What are you hunting?"));
        _species = new AutoCompleteBox
        {
            Width = 220, FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 1, ItemsSource = SpeciesNames,
            PlaceholderText = "Any Pokémon (leave empty)", Text = _setup.Target.Species > 0 ? SpeciesName.GetSpeciesName((ushort)_setup.Target.Species, 2) : "",
        };
        _shiny = Skin.Combo(new[] { "Shiny only", "Shiny or not" }, _setup.Target.MustBeShiny ? "Shiny only" : "Shiny or not", 160);
        _gender = Skin.Combo(new[] { "Any gender", "Male", "Female" }, _setup.Target.Gender switch { "male" => "Male", "female" => "Female", _ => "Any gender" }, 140);
        left.Children.Add(Skin.Row(Label("Pokémon"), _species, _shiny, _gender));
        var genderNote = Skin.Small("");
        left.Children.Add(genderNote);
        void UpdateGender()
        {
            var sp = SpeciesOf(_species.Text);
            var info = sp > 0 ? PersonalTable.USUM[sp] : null;
            var fixedGender = info == null ? null : info.Genderless ? "has no gender" : info.OnlyMale ? "is always male" : info.OnlyFemale ? "is always female" : null;
            _gender.IsEnabled = fixedGender == null;
            if (fixedGender != null) _gender.SelectedIndex = 0;
            genderNote.Text = fixedGender != null ? $"{SpeciesName.GetSpeciesName((ushort)sp, 2)} {fixedGender}." : "";
        }
        UpdateGender();
        _species.TextChanged += (_, _) => UpdateGender();
        _species.LostFocus += (_, _) => UpdatePlan();
        left.Children.Add(Skin.Small("Helpers can be other Pokémon than the one calling for help (some call several kinds) - pick the one you want."));

        // the IVs as two rows of three (HP Atk Def / SpA SpD Spe), the way the game's summary pairs them
        var ivGrid = new Grid { Margin = new Thickness(0, 6, 0, 0), RowSpacing = 4, ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        Put(ivGrid, Label("IVs at least"), 0, 0);
        for (int i = 0; i < 6; i++)
        {
            _ivs[i] = Skin.Number(0, 31, _setup.Target.MinIvs[i], 104);
            var l = Skin.T(SosTarget.StatNames[i], 13, Skin.Text, wrap: false);
            l.Margin = new Thickness(12, 0, 6, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            Put(ivGrid, l, i / 3, 1 + i % 3 * 2);
            Put(ivGrid, _ivs[i], i / 3, 2 + i % 3 * 2);
        }
        left.Children.Add(ivGrid);
        _perfect = Skin.Number(0, 6, _setup.Target.PerfectIvs, 96);
        _nature = Skin.Combo(new[] { "Any nature" }.Concat(Natures), _setup.Target.Nature >= 0 ? Natures[_setup.Target.Nature] : "Any nature", 150);
        _hidden = Skin.Check("Hidden Ability only", _setup.Target.HiddenAbility);
        left.Children.Add(Skin.Row(Label("Perfect IVs (31) at least"), _perfect, _nature, _hidden));
        left.Children.Add(Skin.Small("EVs: every wild Pokémon starts with 0 EVs, so there are none to pick - train them after you catch it. " +
                                     "Long chains raise the odds of perfect IVs and the Hidden Ability (shown live on the right)."));
        _anyShiny = Skin.Check("Stop at any shiny, even one that isn't my target", _setup.Target.StopAtAnyShiny);
        _anyShiny.Margin = new Thickness(0, 8, 0, 0);
        left.Children.Add(_anyShiny);
        left.Children.Add(new Border
        {
            Background = Skin.B(40, Skin.Warn), BorderBrush = Skin.B(Skin.Warn), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8), Margin = new Thickness(0, 4, 0, 0),
            Child = Skin.T("⚠ If a shiny appears that doesn't match what you're looking for, it's treated like any other Pokémon: a shiny helper is " +
                           "knocked out and the chain goes on. Tick \"Stop at any shiny\" above to stop for every shiny instead.", 13, Skin.Text),
        });

        // ---------------------------------------------------------------- your party
        left.Children.Add(Spaced(Skin.H2("Your party")));
        left.Children.Add(Skin.Small("Enter your party in the game's order, with each Pokémon's moves in the order the game lists them - the bot taps moves " +
                                     "by their place. Slot 1 leads the battle: the Harvest Pokémon (Exeggutor or Trevenant) holding a Leppa Berry, with " +
                                     "Skill Swap and Bestow (or Trick). Another Pokémon needs False Swipe and a move that knocks a helper out in one hit. " +
                                     "The abilities matter to the plan (Damp stops Self-Destruct and Explosion) - Fill from my 3DS reads them. A Pokémon with Imprison is optional."));
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0), RowSpacing = 4, ColumnSpacing = 6 };
        // the columns share the width the window has (a wide window, wider boxes; the 4th move never cut off)
        grid.ColumnDefinitions.Add(new ColumnDefinition(26, GridUnitType.Pixel));
        grid.ColumnDefinitions.Add(new ColumnDefinition(1.15, GridUnitType.Star) { MinWidth = 110 });
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 96 });
        for (int k = 0; k < 4; k++) grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 96 });
        for (int r = 0; r <= 6; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        string[] heads = { "", "Pokémon", "Ability", "Move 1", "Move 2", "Move 3", "Move 4" };
        for (int c = 0; c < heads.Length; c++) Put(grid, Skin.Small(heads[c]), 0, c);
        for (int slot = 0; slot < 6; slot++)
        {
            var m = slot < _setup.Party.Count ? _setup.Party[slot] : null;
            Put(grid, Skin.T((slot + 1).ToString(), 13, Skin.Muted), slot + 1, 0);
            _partySpecies[slot] = Box(SpeciesNames, m is { Species: > 0 } ? SpeciesName.GetSpeciesName((ushort)m.Species, 2) : "", slot == 0 ? "Harvest Pokémon" : "");
            Put(grid, _partySpecies[slot], slot + 1, 1);
            _partySpecies[slot].LostFocus += (_, _) => UpdatePlan();
            _abilities[slot] = Box(AbilityNames, m is { Ability: > 0 } && m.Ability < GameInfo.Strings.Ability.Count ? GameInfo.Strings.Ability[m.Ability] : "", "");
            _abilities[slot].LostFocus += (_, _) => UpdatePlan();
            Put(grid, _abilities[slot], slot + 1, 2);
            for (int k = 0; k < 4; k++)
            {
                _moves[slot, k] = Box(MoveNames, m != null && m.Moves[k] > 0 ? GameInfo.Strings.Move[m.Moves[k]] : "", "");
                _moves[slot, k].LostFocus += (_, _) => UpdateRoles();
                Put(grid, _moves[slot, k], slot + 1, k + 3);
            }
        }
        left.Children.Add(grid);
        _fill = new FancyButton("Fill from my 3DS", Skin.GlyphDownload, Skin.PanelHi);
        var clear = new FancyButton("Clear the party", "", Skin.PanelHi);
        _fill.Click += async (_, _) => await FillFrom3DS();
        clear.Click += (_, _) =>
        {
            foreach (var b in _partySpecies) b.Text = "";
            foreach (var b in _abilities) b.Text = "";
            foreach (var b in _moves) b.Text = "";
            UpdateRoles();
        };
        left.Children.Add(Skin.Wrap(_fill, clear));
        left.Children.Add(Skin.Small("Fill from my 3DS reads your party from the game (nothing is pressed) - check it, then save it by starting or checking."));
        _swiper = Skin.Combo(Array.Empty<string>(), null, 260);
        _ko = Skin.Combo(Array.Empty<string>(), null, 260);
        _swiper.SelectionChanged += (_, _) => FillKo();
        _ko.SelectionChanged += (_, _) => UpdatePlan();
        _knocker = Skin.Combo(Array.Empty<string>(), null, 260);
        _knocker.SelectionChanged += (_, _) => FillKnockerMoves();
        _planEditor.Children.Add(Skin.Row(Label("False Swipe Pokémon"), _swiper));
        _planEditor.Children.Add(Skin.Row(Label("Its knock-out move"), _ko));
        _planEditor.Children.Add(Skin.Row(Label("Knock out helpers with"), _knocker));
        _planEditor.Children.Add(Skin.Row(Label("Its knock-out moves"), _knockerMoves));
        _planEditor.Children.Add(_knockerNote);

        // Imprison: after False Swipe, the Pokémon that knows Imprison comes in, uses it, then knocks out the helpers itself
        _useImprison = Skin.Check("Use Imprison: once the caller is at 1 HP, switch to the Pokémon that knows Imprison, use it, then knock out " +
                                  "helpers with its other moves (one after another as their PP runs low, then a Max Elixir)", _setup.UseImprison);
        // a long label: wrapped, not cut off at the window's edge
        if (_useImprison.Content is TextBlock label) label.TextWrapping = TextWrapping.Wrap;
        _imprisoner = Skin.Combo(Array.Empty<string>(), null, 260);
        _imprisoner.SelectionChanged += (_, _) => FillImprisonMoves();
        _useImprison.IsCheckedChanged += (_, _) => FillImprisonMoves();
        _planEditor.Children.Add(Spaced(_useImprison));
        _planEditor.Children.Add(Skin.Row(Label("Imprison Pokémon"), _imprisoner));
        _planEditor.Children.Add(Skin.Row(Label("Its knock-out moves"), _impMoves));
        _planEditor.Children.Add(_impNote);
        _doSetup = Skin.Check("Do the Harvest set-up first (Skill Swap, then Bestow / Trick, then switch to the False Swipe Pokémon)", _setup.DoSetup);
        _orb = Skin.Check("When no helper comes, use an Adrenaline Orb (after the first, an Orb has no effect but passes the turn for free)", _setup.UseOrb);
        foreach (var c in new[] { _doSetup, _orb })
        {
            if (c.Content is TextBlock wrap) wrap.TextWrapping = TextWrapping.Wrap;
            _planEditor.Children.Add(c);
        }
        var auto = new FancyButton("Back to Auto", "", Skin.PanelHi);
        auto.Click += (_, _) => ResetPlanToAuto();
        _planEditor.Children.Add(Skin.Wrap(auto));

        // the plan: who does what, worked out from the target and the party (again from the real caller when the hunt starts)
        left.Children.Add(Spaced(Skin.H2("The plan")));
        left.Children.Add(Skin.Small("Worked out from your target and your party. Don't like it? Edit the plan: pick who False Swipes, who knocks " +
                                     "out helpers and with which moves, Imprison, the set-up and the Orbs - the plan changes as you pick. When the " +
                                     "hunt starts, the bot works it out again from the Pokémon really in battle and the party in the game, keeping your picks."));
        var editPlan = new FancyButton("Edit the plan", Skin.GlyphEdit, Skin.PanelHi);
        editPlan.Click += (_, _) =>
        {
            _planEditor.IsVisible = !_planEditor.IsVisible;
            editPlan.Text = _planEditor.IsVisible ? "Done editing" : "Edit the plan";
        };
        var planHead = new DockPanel { Children = { editPlan, _planTitle } };
        DockPanel.SetDock(editPlan, Dock.Right);
        left.Children.Add(new Border { Background = Skin.B(Skin.Panel), CornerRadius = new CornerRadius(8), Padding = new Thickness(10),
                                       Child = new StackPanel { Spacing = 6, Children = { planHead, _planText, _planNotes, _planEditor } } });
        foreach (var c in new[] { _doSetup, _orb }) c.IsCheckedChanged += (_, _) => UpdatePlan();
        UpdateRoles();

        // ---------------------------------------------------------------- options
        left.Children.Add(Spaced(Skin.H2("Options")));
        _pp = Skin.Check("Use a Max Elixir / Elixir when False Swipe or the knock-out moves get low on PP", _setup.RestorePp);
        _hp = Skin.Check("Use a Max Potion when the Pokémon in battle drops to half HP (so it never faints)", _setup.RestoreHp);
        foreach (var c in new[] { _pp, _hp }) { left.Children.Add(c); c.IsCheckedChanged += (_, _) => UpdatePlan(); }
        var chains = new[] { "No limit (until the target)", "31", "50", "70", "100" };
        _maxChain = Skin.Combo(chains, _setup.MaxChain switch { 31 => "31", 50 => "50", 70 => "70", 100 => "100", _ => chains[0] }, 220);
        left.Children.Add(Skin.Row(Label("Stop at chain"), _maxChain));
        _lowItems = Skin.Number(0, 99, _setup.LowItems, 96);
        left.Children.Add(Skin.Row(Label("Warn me (and my phone) when this few items are left"), _lowItems));

        // ---------------------------------------------------------------- pre-start check + live chain
        var right = new StackPanel { Spacing = 4, Margin = new Thickness(12, 6, 18, 18) };
        right.Children.Add(Skin.H2("Pre-start check"));
        right.Children.Add(Skin.Small("Start in a battle with the Pokémon you want to chain, on the \"What will ... do?\" menu. The check reads the battle, your " +
                                      "party, its moves and your Bag (nothing is pressed); Start runs it again first. It's up to you to have the party set " +
                                      "up and enough items for the hunt."));
        _check = new FancyButton("Check now", Skin.GlyphCheck, Skin.PanelHi);
        _check.Click += async (_, _) => await RunCheck();
        right.Children.Add(Skin.Wrap(_check));
        right.Children.Add(new Border { Background = Skin.B(Skin.Panel), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Child = _checkList });
        _checkList.Children.Add(Skin.Small("Not checked yet."));

        right.Children.Add(Spaced(Skin.H2("The chain")));
        var stats = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var (name, t) in new[] { ("Chain", _chain), ("Shiny odds now", _odds), ("Perfect IVs sure", _ivsNow), ("Hidden Ability", _haNow),
                                          ("Helpers this run", _helpers), ("Time per call", _perCall), ("Running", _running) })
            stats.Children.Add(Skin.Stat(name, t));
        right.Children.Add(stats);
        right.Children.Add(Spaced(Skin.Section("Items", 6)));
        right.Children.Add(_items);
        right.Children.Add(Skin.Section("Last Pokémon met", 10));
        right.Children.Add(_recent);
        right.Children.Add(Skin.Section("Log", 10));
        right.Children.Add(_log);

        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,460") };
        var lscroll = new ScrollViewer { Content = left };
        var rscroll = new ScrollViewer { Content = right };
        Grid.SetColumn(rscroll, 1);
        cols.Children.Add(lscroll);
        cols.Children.Add(rscroll);

        _start = new FancyButton("Start SOS chain", Skin.GlyphPlay, Skin.Accent);
        _stop = new FancyButton("Stop", Skin.GlyphStop, Skin.StopRed);
        _start.Click += async (_, _) => await Start();
        _stop.Click += (_, _) => _page.StopSos();
        var bar = Skin.Bar(Skin.Wrap(_start, _stop));
        DockPanel.SetDock(bar, Dock.Bottom);
        Content = new DockPanel { Children = { bar, cols } };
        Skin.Frame(this, Skin.GlyphSparkle, "SOS hunt - " + game.Title,
            "Chains wild Pokémon calling for help until the one you're looking for appears. Closing this window doesn't stop the chain.");

        Action<string> said = line => Dialogs.Ui(() => _log.Append(line));
        Action changed = () => Dialogs.Ui(UpdateLive);
        _page.SosSaid += said;
        _page.SosChanged += changed;
        _timer.Tick += (_, _) => UpdateLive();
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _page.SosSaid -= said;
            _page.SosChanged -= changed;
            Collect().Save(_game.Id);
        };
        UpdateLive();
        UpdatePlan();
    }

    // ---------------------------------------------------------------- building blocks
    private static TextBlock Label(string t) { var l = Skin.T(t, 13, Skin.Text, wrap: false); l.VerticalAlignment = VerticalAlignment.Center; l.MinWidth = 90; return l; }
    private static Control Spaced(Control c) { c.Margin = new Thickness(0, 18, 0, 2); return c; }
    private static void Put(Grid g, Control c, int row, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); g.Children.Add(c); }

    private static AutoCompleteBox Box(string[] items, string text, string placeholder) => new()
    {
        FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 1, ItemsSource = items, Text = text, PlaceholderText = placeholder,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private static int SpeciesOf(string? text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return 0;
        var i = Array.FindIndex(SpeciesNames, n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? -1 : i + 1;
    }

    private static int MoveOf(string? text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return 0;
        var i = Array.FindIndex(MoveNames, n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? -1 : i + 1;
    }

    private static int AbilityOf(string? text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return 0;
        var i = Array.FindIndex(AbilityNames, n => n.Equals(text, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? -1 : i + 1;
    }

    /// <summary>Shows the plan for what the window holds (before a battle: by what the target species learns).</summary>
    private void UpdatePlan()
    {
        // not before the window is built (the option boxes come after the party)
        if (_doSetup == null || _orb == null || _pp == null || _hp == null || _maxChain == null || _lowItems == null) return;
        var setup = Collect();
        var party = Enumerable.Range(0, 6).Select(s => s < setup.Party.Count && setup.Party[s].Species > 0 ? SosPlanMon.From(setup.Party[s]) : null).ToList();
        _planNotes.Children.Clear();
        if (party.All(p => p == null)) { _planText.Text = "Enter your party (or Fill from my 3DS) to see the plan."; return; }
        var plan = SosPlanner.Build(party, new SosPlanCaller { Species = setup.Target.Species }, new SosPlanChoices
        {
            SwiperSlot = setup.SwiperSlot, KoMove = setup.KoMove, DoSetup = setup.DoSetup, UseImprison = setup.UseImprison,
            ImprisonSlot = setup.ImprisonSlot, ImprisonKoMoves = setup.ImprisonKoMoves, UseOrb = setup.UseOrb,
            KnockerSlot = setup.KnockerSlot, KnockerKoMoves = setup.KnockerKoMoves,
            UltraGame = _game.Id is "3ds_usun" or "3ds_umoon",
        });
        _planText.Text = plan.Steps.Count == 0 ? "No plan yet." : string.Join("\n", plan.Steps.Select((t, i) => $"{i + 1}. {t}"));
        _planTitle.Text = PlanEdited(setup) ? "Your plan (edited)" : "Auto plan";
        _planTitle.VerticalAlignment = VerticalAlignment.Center;
        _planTitle.FontWeight = FontWeight.SemiBold;
        foreach (var (level, text) in plan.Notes)
        {
            var (glyph, color) = level switch { 0 => (Skin.GlyphCheck, Skin.Good), 1 => (Skin.GlyphWarn, Skin.Warn), _ => ("\uE711", Skin.Bad) };
            var icon = Skin.Icon(glyph, 13, color);
            icon.Margin = new Thickness(0, 2, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            _planNotes.Children.Add(new DockPanel { Children = { icon, Skin.T(text, 13, level >= 2 ? Skin.Bad : Skin.Text) } });
        }
    }

    /// <summary>The False Swipe choices (slots whose entered moves include it) and the knock-out move choices.</summary>
    private void UpdateRoles()
    {
        var keep = _swiperSlots.Count > 0 && _swiper.SelectedIndex >= 0 && _swiper.SelectedIndex < _swiperSlots.Count ? _swiperSlots[_swiper.SelectedIndex] : _setup.SwiperSlot;
        _swiperSlots.Clear();
        var names = new List<string> { "Auto (the best one for the target)" };
        _swiperSlots.Add(-1);
        for (int s = 0; s < 6; s++)
            if (Enumerable.Range(0, 4).Any(k => MoveOf(_moves[s, k].Text) == SosChain7.FalseSwipe))
            {
                _swiperSlots.Add(s);
                names.Add($"Slot {s + 1}: {(_partySpecies[s].Text is { Length: > 0 } n ? n : "?")}");
            }
        if (names.Count == 1) names[0] = "(no one in the party knows False Swipe)";
        _swiper.ItemsSource = names;
        _swiper.SelectedIndex = Math.Max(0, _swiperSlots.IndexOf(keep));
        FillKo();
    }

    private void FillKo()
    {
        var keep = _ko.SelectedIndex >= 0 && _ko.SelectedItem is string sel && sel.Length > 2 && char.IsDigit(sel[0]) ? sel[0] - '1' : _setup.KoMove;
        var names = new List<string> { "Auto (a move that does damage)" };
        if (_swiperSlots.Count > 0 && _swiper.SelectedIndex >= 0 && _swiper.SelectedIndex < _swiperSlots.Count && _swiperSlots[_swiper.SelectedIndex] >= 0)
        {
            var s = _swiperSlots[_swiper.SelectedIndex];
            for (int k = 0; k < 4; k++)
                if (MoveOf(_moves[s, k].Text) is > 0 and var mv && mv != SosChain7.FalseSwipe) names.Add($"{k + 1}: {GameInfo.Strings.Move[mv]}");
        }
        _ko.ItemsSource = names;
        var at = names.FindIndex(n => n.Length > 2 && n[0] - '1' == keep);
        _ko.SelectedIndex = Math.Max(0, at);
        FillKnockers();
        FillImprisoners();
    }

    /// <summary>Who knocks out helpers: the False Swipe Pokémon, or another party Pokémon with a move that can.</summary>
    private void FillKnockers()
    {
        var keep = _knockerSlots.Count > 0 && _knocker.SelectedIndex >= 0 && _knocker.SelectedIndex < _knockerSlots.Count ? _knockerSlots[_knocker.SelectedIndex] : _setup.KnockerSlot;
        _knockerSlots.Clear();
        var names = new List<string> { "The False Swipe Pokémon" };
        _knockerSlots.Add(-1);
        var swiper = MainSlot();
        for (int s = 0; s < 6; s++)
        {
            if (s == swiper || _partySpecies[s].Text is not { Length: > 0 } n) continue;
            if (!Enumerable.Range(0, 4).Any(k => MoveOf(_moves[s, k].Text) is > 0 and var mv && SosPlanner.CanKnockOut(mv))) continue;
            _knockerSlots.Add(s);
            names.Add($"Slot {s + 1}: {n} (comes in at 1 HP)");
        }
        _knocker.ItemsSource = names;
        _knocker.SelectedIndex = Math.Max(0, _knockerSlots.IndexOf(keep));
        FillKnockerMoves();
    }

    /// <summary>The False Swipe Pokémon the plan uses: the one picked, or the one Auto picks.</summary>
    private int MainSlot()
    {
        if (SwiperSlot() is >= 0 and var picked) return picked;
        int first = Enumerable.Range(0, 6).FirstOrDefault(s => Enumerable.Range(0, 4).Any(k => MoveOf(_moves[s, k].Text) == SosChain7.FalseSwipe), -1);
        if (_doSetup == null || _orb == null) return first;
        try
        {
            var setup = Collect();
            var party = Enumerable.Range(0, 6).Select(s => s < setup.Party.Count && setup.Party[s].Species > 0 ? SosPlanMon.From(setup.Party[s]) : null).ToList();
            var main = SosPlanner.Build(party, new SosPlanCaller { Species = setup.Target.Species }, new SosPlanChoices
            {
                SwiperSlot = -1, DoSetup = setup.DoSetup, UseImprison = setup.UseImprison, ImprisonSlot = setup.ImprisonSlot,
                UseOrb = setup.UseOrb, UltraGame = _game.Id is "3ds_usun" or "3ds_umoon",
            }).Main;
            return main >= 0 ? main : first;
        }
        catch { return first; }
    }

    private int KnockerSlot() => _knockerSlots.Count > 0 && _knocker.SelectedIndex >= 0 && _knocker.SelectedIndex < _knockerSlots.Count ? _knockerSlots[_knocker.SelectedIndex] : -1;

    /// <summary>A tick box per move of the knock-out Pokémon (as for the Imprison Pokémon).</summary>
    private void FillKnockerMoves()
    {
        int slot = KnockerSlot();
        var ticked = _knockerShownFor == slot && _knockerMoves.Children.Count > 0
            ? _knockerMoves.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).ToHashSet()
            : (slot == _setup.KnockerSlot && _setup.KnockerKoMoves is { } saved ? saved.ToHashSet() : null);
        _knockerShownFor = slot;
        _knockerMoves.Children.Clear();
        if (slot < 0)
        {
            _knockerNote.Text = "The False Swipe Pokémon knocks out helpers with its knock-out move (above) and stays in the whole time.";
            UpdatePlan();
            return;
        }
        var notes = new List<string>();
        for (int k = 0; k < 4; k++)
        {
            int mv = MoveOf(_moves[slot, k].Text);
            if (mv <= 0) continue;
            bool can = SosPlanner.CanKnockOut(mv);
            var box = Skin.Check($"{k + 1}: {GameInfo.Strings.Move[mv]}", can && (ticked == null || ticked.Contains(k)));
            box.Tag = k;
            box.IsEnabled = can;
            box.IsCheckedChanged += (_, _) => UpdatePlan();
            if (SosMoves.Danger(mv) is { } danger) notes.Add($"{GameInfo.Strings.Move[mv]} {danger}, so it's never used.");
            _knockerMoves.Children.Add(box);
        }
        notes.Insert(0, "Once the caller is at 1 HP this Pokémon comes in and stays in, knocking out each helper with the ticked moves (the next " +
                        "one when a move's PP runs low or it fails twice). If the caller heals, the False Swipe Pokémon comes back for it. With " +
                        "Imprison in use, the Imprison Pokémon knocks out helpers instead (it has to stay in).");
        _knockerNote.Text = string.Join(" ", notes);
        UpdatePlan();
    }

    /// <summary>True when any choice of the plan isn't Auto.</summary>
    private static bool PlanEdited(SosHuntSetup s) =>
        s.SwiperSlot >= 0 || s.KoMove >= 0 || s.KnockerSlot >= 0 || s.ImprisonSlot >= 0 || !s.UseImprison || !s.DoSetup || !s.UseOrb;

    /// <summary>Every choice of the plan back to Auto.</summary>
    private void ResetPlanToAuto()
    {
        _swiper.SelectedIndex = 0;
        _ko.SelectedIndex = 0;
        _knocker.SelectedIndex = 0;
        _useImprison.IsChecked = true;
        _imprisoner.SelectedIndex = 0;
        _doSetup.IsChecked = true;
        _orb.IsChecked = true;
        UpdatePlan();
    }

    /// <summary>The Imprison choices: slots whose entered moves include Imprison (the swiper too).</summary>
    private void FillImprisoners()
    {
        var keep = _impSlots.Count > 0 && _imprisoner.SelectedIndex >= 0 && _imprisoner.SelectedIndex < _impSlots.Count ? _impSlots[_imprisoner.SelectedIndex] : _setup.ImprisonSlot;
        _impSlots.Clear();
        var names = new List<string> { "Auto (pick a Pokémon here to always use Imprison)" };
        _impSlots.Add(-1);
        for (int s = 0; s < 6; s++)
            if (Enumerable.Range(0, 4).Any(k => MoveOf(_moves[s, k].Text) == SosMoves.Imprison))
            {
                _impSlots.Add(s);
                names.Add($"Slot {s + 1}: {(_partySpecies[s].Text is { Length: > 0 } n ? n : "?")}");
            }
        if (names.Count == 1) names[0] = "(no one in the party knows Imprison)";
        _imprisoner.ItemsSource = names;
        _imprisoner.SelectedIndex = Math.Max(0, _impSlots.IndexOf(keep));
        FillImprisonMoves();
    }

    private int SwiperSlot() => _swiperSlots.Count > 0 && _swiper.SelectedIndex >= 0 && _swiper.SelectedIndex < _swiperSlots.Count ? _swiperSlots[_swiper.SelectedIndex] : -1;
    private int ImprisonSlot() => _impSlots.Count > 0 && _imprisoner.SelectedIndex >= 0 && _imprisoner.SelectedIndex < _impSlots.Count ? _impSlots[_imprisoner.SelectedIndex] : -1;

    /// <summary>A tick box per move of the Imprison Pokémon: ticked = used to knock out helpers, in the order shown. Imprison,
    /// False Swipe and moves that would hit the caller or faint your Pokémon can't be ticked.</summary>
    private void FillImprisonMoves()
    {
        int slot = ImprisonSlot();
        bool on = _useImprison.IsChecked == true;
        _imprisoner.IsEnabled = on && _impSlots.Count > 1;
        // keep what was ticked while the same Pokémon is shown; the saved choice for the saved one (the lists are filled several
        // times while the window opens, at first without a party); every safe move otherwise
        var ticked = _impShownFor == slot && _impMoves.Children.Count > 0
            ? _impMoves.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).ToHashSet()
            : (slot == _setup.ImprisonSlot && _setup.ImprisonKoMoves is { } saved ? saved.ToHashSet() : null);
        _impShownFor = slot;
        _impMoves.Children.Clear();
        if (!on) { _impNote.Text = "Imprison isn't used."; UpdatePlan(); return; }
        if (_impSlots.Count <= 1) { _impNote.Text = "Teach Imprison to a party Pokémon (and enter it above) to use it."; UpdatePlan(); return; }
        if (slot < 0)
        {
            _impNote.Text = "Auto brings in a Pokémon for Imprison only when the caller knows a move that would end the battle (Teleport, Roar, Memento...), " +
                            "nothing else stops it, and that Pokémon knows the move too. A Pokémon that comes in anyway uses Imprison first if it knows it. " +
                            "Pick a Pokémon here to always bring it in and use Imprison.";
            UpdatePlan();
            return;
        }
        if (slot == SwiperSlot())
        {
            _impNote.Text = "The False Swipe Pokémon knows Imprison: it uses it once the caller is at 1 HP and knocks out helpers with the move above.";
            UpdatePlan();
            return;
        }
        var notes = new List<string>();
        for (int k = 0; k < 4; k++)
        {
            int mv = MoveOf(_moves[slot, k].Text);
            if (mv <= 0) continue;
            bool can = SosPlanner.CanKnockOut(mv);
            var box = Skin.Check($"{k + 1}: {GameInfo.Strings.Move[mv]}", can && (ticked == null || ticked.Contains(k)));
            box.Tag = k;
            box.IsEnabled = can;
            if (SosMoves.Danger(mv) is { } danger) notes.Add($"{GameInfo.Strings.Move[mv]} {danger}, so it's never used.");
            _impMoves.Children.Add(box);
        }
        notes.Insert(0, "It uses Imprison first when it comes in, whether a helper is out or not. Untick moves that don't do damage (they'd never knock a helper out). If a move fails to knock a helper out twice, the next one is tried.");
        _impNote.Text = string.Join(" ", notes);
        UpdatePlan();
    }

    /// <summary>What the window holds, as a setup (also saved).</summary>
    private SosHuntSetup Collect()
    {
        var t = new SosTarget
        {
            Species = Math.Max(0, SpeciesOf(_species.Text)),
            MustBeShiny = _shiny.SelectedIndex == 0,
            Gender = _gender.IsEnabled ? _gender.SelectedIndex switch { 1 => "male", 2 => "female", _ => "any" } : "any",
            MinIvs = _ivs.Select(n => (int)(n.Value ?? 0)).ToArray(),
            PerfectIvs = (int)(_perfect.Value ?? 0),
            Nature = _nature.SelectedIndex - 1,
            HiddenAbility = _hidden.IsChecked == true,
            StopAtAnyShiny = _anyShiny.IsChecked == true,
        };
        var party = new List<SosPartyMember>();
        for (int s = 0; s < 6; s++)
            party.Add(new SosPartyMember
            {
                Species = Math.Max(0, SpeciesOf(_partySpecies[s].Text)), Ability = Math.Max(0, AbilityOf(_abilities[s].Text)),
                Moves = Enumerable.Range(0, 4).Select(k => Math.Max(0, MoveOf(_moves[s, k].Text))).ToArray(),
            });
        while (party.Count > 0 && party[^1].Species == 0) party.RemoveAt(party.Count - 1);
        var ko = _ko.SelectedItem is string sel && sel.Length > 2 && char.IsDigit(sel[0]) ? sel[0] - '1' : -1;
        return new SosHuntSetup
        {
            Target = t, Party = party, PlanVersion = 1,
            SwiperSlot = _swiperSlots.Count > 0 && _swiper.SelectedIndex >= 0 && _swiper.SelectedIndex < _swiperSlots.Count ? _swiperSlots[_swiper.SelectedIndex] : -1,
            KoMove = ko,
            UseImprison = _useImprison.IsChecked == true,
            ImprisonSlot = ImprisonSlot(),
            ImprisonKoMoves = _impMoves.Children.Count == 0 ? _setup.ImprisonKoMoves
                            : _impMoves.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).ToArray(),
            KnockerSlot = KnockerSlot(),
            KnockerKoMoves = KnockerSlot() < 0 ? null : _knockerMoves.Children.Count == 0 ? _setup.KnockerKoMoves
                           : _knockerMoves.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).ToArray(),
            DoSetup = _doSetup.IsChecked == true, UseOrb = _orb.IsChecked == true, RestorePp = _pp.IsChecked == true, RestoreHp = _hp.IsChecked == true,
            MaxChain = _maxChain.SelectedIndex switch { 1 => 31, 2 => 50, 3 => 70, 4 => 100, _ => int.MaxValue },
            LowItems = (int)(_lowItems.Value ?? 5),
        };
    }

    /// <summary>Names typed that aren't Pokémon or moves - said before anything is used.</summary>
    private List<string> Typos()
    {
        var bad = new List<string>();
        if (SpeciesOf(_species.Text) < 0) bad.Add($"\"{_species.Text}\" isn't a Pokémon (the target).");
        for (int s = 0; s < 6; s++)
        {
            if (SpeciesOf(_partySpecies[s].Text) < 0) bad.Add($"Slot {s + 1}: \"{_partySpecies[s].Text}\" isn't a Pokémon.");
            if (AbilityOf(_abilities[s].Text) < 0) bad.Add($"Slot {s + 1}: \"{_abilities[s].Text}\" isn't an ability.");
            for (int k = 0; k < 4; k++)
                if (MoveOf(_moves[s, k].Text) < 0) bad.Add($"Slot {s + 1}, move {k + 1}: \"{_moves[s, k].Text}\" isn't a move.");
        }
        if (_useImprison.IsChecked == true && ImprisonSlot() is >= 0 and var imp && imp != SwiperSlot() && _impMoves.Children.Count > 0
            && !_impMoves.Children.OfType<CheckBox>().Any(c => c.IsChecked == true))
            bad.Add("Tick at least one knock-out move for the Imprison Pokémon (or turn Imprison off).");
        return bad;
    }

    // ---------------------------------------------------------------- actions
    private async Task FillFrom3DS()
    {
        var setup = Collect();
        _fill.IsEnabled = false;
        try
        {
            var party = await _page.WithSosLook(this, setup, bot => bot.ReadParty(), line => Dialogs.Ui(() => _log.Append(line)));
            if (party == null) return;
            for (int s = 0; s < 6; s++)
            {
                var m = s < party.Count ? party[s] : null;
                _partySpecies[s].Text = m == null ? "" : SpeciesName.GetSpeciesName((ushort)m.Species, 2);
                _abilities[s].Text = m is { Ability: > 0 } && m.Ability < GameInfo.Strings.Ability.Count ? GameInfo.Strings.Ability[m.Ability] : "";
                for (int k = 0; k < 4; k++) _moves[s, k].Text = m != null && m.Moves[k] > 0 ? GameInfo.Strings.Move[m.Moves[k]] : "";
            }
            UpdateRoles();
            _log.Append($"Read your party from the 3DS: {string.Join(", ", party.Select(p => SpeciesName.GetSpeciesName((ushort)p.Species, 2) + (p.Ability > 0 ? $" ({GameInfo.Strings.Ability[p.Ability]})" : "")))}.");
        }
        finally { _fill.IsEnabled = true; }
    }

    private async Task RunCheck()
    {
        if (Typos() is { Count: > 0 } bad) { await Dialogs.Info(this, string.Join("\n", bad), "SOS hunt"); return; }
        var setup = Collect();
        setup.Save(_game.Id);
        _check.IsEnabled = false;
        _checkList.Children.Clear();
        _checkList.Children.Add(Skin.Small("Checking..."));
        try
        {
            var lines = await _page.WithSosLook(this, setup, bot => bot.PreCheck(), line => Dialogs.Ui(() => _log.Append(line)));
            ShowCheck(lines);
        }
        finally { _check.IsEnabled = true; }
    }

    private void ShowCheck(List<SosChain7.CheckLine>? lines)
    {
        _checkList.Children.Clear();
        if (lines == null) { _checkList.Children.Add(Skin.T("Couldn't read the game - the 3DS didn't answer (or the check was cancelled).", 13, Skin.Bad)); return; }
        foreach (var l in lines)
        {
            var (glyph, color) = l.Level switch { 0 => (Skin.GlyphCheck, Skin.Good), 1 => (Skin.GlyphWarn, Skin.Warn), _ => ("\uE711", Skin.Bad) };
            var icon = Skin.Icon(glyph, 13, color);
            icon.Margin = new Thickness(0, 2, 8, 0);
            var text = Skin.T(l.Text, 13, l.Level >= 2 ? Skin.Bad : Skin.Text);
            DockPanel.SetDock(icon, Dock.Left);
            _checkList.Children.Add(new DockPanel { Children = { icon, text } });
        }
        var fails = lines.Count(l => l.Level == 2);
        _checkList.Children.Add(Skin.T(fails > 0 ? $"{fails} thing(s) to fix before starting." : lines.Any(l => l.Level == 1) ? "Ready - read the warnings." : "All set - ready to start.",
            13, fails > 0 ? Skin.Bad : Skin.Good, FontWeight.SemiBold));
    }

    private async Task Start()
    {
        if (Typos() is { Count: > 0 } bad) { await Dialogs.Info(this, string.Join("\n", bad), "SOS hunt"); return; }
        var setup = Collect();
        setup.Save(_game.Id);
        _start.IsEnabled = false;
        try
        {
            await _page.StartSos(this, setup, async lines =>
            {
                ShowCheck(lines);
                var fails = lines.Where(l => l.Level == 2).ToList();
                var warns = lines.Where(l => l.Level == 1).ToList();
                var text = (fails.Count > 0 ? "These must be fixed first, or the chain will go wrong:\n• " + string.Join("\n• ", fails.Select(f => f.Text)) + "\n\n" : "") +
                           (warns.Count > 0 ? "Warnings:\n• " + string.Join("\n• ", warns.Select(f => f.Text)) + "\n\n" : "") +
                           (fails.Count > 0 ? "Start anyway?" : "Start the chain?");
                return await Dialogs.Show(this, text, "SOS hunt - pre-start check", fails.Count > 0 ? "Don't start" : "Start", fails.Count > 0 ? "Start anyway" : "Don't start")
                       is "Start" or "Start anyway";
            });
        }
        finally { UpdateLive(); }
    }

    // ---------------------------------------------------------------- live
    private void UpdateLive()
    {
        var running = _page.SosRunning;
        _start.IsEnabled = !running;
        _stop.IsEnabled = running;
        _check.IsEnabled = !running;
        _fill.IsEnabled = !running;
        var bot = _page.SosBot;
        if (bot == null) { foreach (var t in new[] { _chain, _odds, _ivsNow, _haNow, _helpers, _perCall, _running }) t.Text = "-"; return; }
        _chain.Text = bot.Chain.ToString("N0") + (running ? "" : " (ended)");
        _odds.Text = SosOdds.OneIn(bot.BonusChain, bot.ShinyCharm);
        _ivsNow.Text = SosOdds.PerfectIvs(bot.BonusChain).ToString();
        _haNow.Text = SosOdds.HiddenAbilityPercent(bot.BonusChain) + "%";
        _helpers.Text = bot.Helpers.ToString("N0");
        _perCall.Text = bot.SecondsPerCall is { } s ? $"{s:0} s" : "-";
        var r = DateTime.Now - bot.StartedAt;
        _running.Text = running ? $"{(int)r.TotalHours}h {r.Minutes:00}m {r.Seconds:00}s" : "-";
        if (bot.BagCounts is { } bag)
        {
            int C(int item) => bag.GetValueOrDefault(item);
            _items.Text = $"Adrenaline Orbs {C(Bag7.AdrenalineOrb)}   •   Max Elixirs {C(Bag7.MaxElixir)}   •   Elixirs {C(Bag7.Elixir)}   •   Max Potions {C(Bag7.MaxPotion)}" +
                          $"   •   Full Restores {C(Bag7.FullRestore)}   •   Hyper Potions {C(Bag7.HyperPotion)}" +
                          (bot.ShinyCharm ? "\nShiny Charm: yes - counted in the shiny odds." : "\nShiny Charm: none in your Bag, so the shiny odds are without it.") +
                          (bot.UsedItems.Count > 0 ? "\nUsed this run: " + string.Join(", ", bot.UsedItems.Select(kv => $"{kv.Key} {kv.Value}")) : "");
        }
        else _items.Text = "The Bag couldn't be read from the 3DS's memory, so the shiny odds are shown without a Shiny Charm." + (bot.UsedItems.Count > 0 ? "\nUsed this run: " + string.Join(", ", bot.UsedItems.Select(kv => $"{kv.Key} {kv.Value}")) : "");
        var recent = bot.Recent;
        if (_recent.Children.Count != Math.Min(8, recent.Count) || _recent.Tag as DateTime? != recent.LastOrDefault()?.Time)
        {
            _recent.Children.Clear();
            _recent.Tag = recent.LastOrDefault()?.Time;
            foreach (var m in recent.TakeLast(8).Reverse())
            {
                var pk = m.Pokemon;
                var ivs = SosTarget.Ivs(pk);
                var g = pk.Gender switch { 0 => "♂", 1 => "♀", _ => "" };
                var line = $"{m.Time:HH:mm:ss}  #{m.Chain}  {(pk.IsShiny ? "★ " : "")}{SpeciesName.GetSpeciesName(pk.Species, 2)} {g}  Lv.{pk.CurrentLevel}  {(Nature)pk.Nature}  " +
                           $"{GameInfo.Strings.Ability[pk.Ability]}{(pk.AbilityNumber == 4 ? " (HA)" : "")}  IVs {string.Join("/", ivs)}" + (m.Stop ? "  - STOPPED" : pk.IsShiny ? $"  - not the target ({m.Why})" : "");
                _recent.Children.Add(Skin.T(line, 12, m.Stop ? Skin.Gold : pk.IsShiny ? Skin.Warn : Skin.Text));
            }
        }
    }
}

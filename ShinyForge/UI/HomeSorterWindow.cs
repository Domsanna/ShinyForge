using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.HomeSorter;

namespace ShinyForge.UI;

/// <summary>
/// ShinyForge's Pokémon HOME box sorter: every option of Pokémon Automation's "Box Sorter" and "Box Sorter Living Dex"
/// (same names, same defaults), plus marking exclusions, a box range, move checking and the hardware choice. Runs on an
/// unmodded Switch / Switch 2 through a PABotBase2 board (wired Pro Controller) and the capture card.
/// </summary>
public sealed class HomeSorterWindow : Window
{
    private static readonly (string Tag, string Name)[] Languages =
    {
        ("en", "English"), ("ja", "Japanese"), ("es", "Spanish"), ("fr", "French"), ("de", "German"), ("it", "Italian"),
        ("ko", "Korean"), ("zh-Hans", "Chinese (Simplified)"), ("zh-Hant", "Chinese (Traditional)"),
    };

    private readonly HomeSorterOptions _o = AppSettings.Current.HomeSorter;
    private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("380,*"), Margin = new Thickness(16, 8, 16, 16) };
    private readonly Dictionary<string, List<Control>> _groups = new();
    private readonly LogView _log = Skin.LogBox(260);
    private readonly TextBlock _status = Skin.T("Open Pokémon HOME on the console and go to Pokémon (the boxes), then press Start.", 13, Skin.Muted);
    private readonly TextBlock _past = Skin.T("", 13);
    private readonly TextBlock _dexInfo = Skin.T("", 12, Skin.Accent2);
    private readonly FancyButton _start = new("Start", Skin.GlyphPlay, Skin.Accent);
    private readonly FancyButton _stop = new("Stop", Skin.GlyphStop, Skin.StopRed) { IsEnabled = false };
    private readonly StackPanel _rules = new() { Spacing = 4 };
    private CancellationTokenSource? _cts;
    private Task? _run;
    private bool _forgetOnStop, _closeConfirmed;
    private int _row;

    public HomeSorterWindow()
    {
        Title = "ShinyForge - Pokémon HOME Box Sorter";
        Icon = App.Icon;
        Width = 1400; Height = 900;
        MinWidth = 1220; MinHeight = 600;   // the options column is 850 wide; the buttons and live picture need the rest
        Background = Skin.B(Skin.Bg);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (!_o.ImportedFromPa && HomeSorterOptions.ImportFromPokemonAutomation(_o) is { } imported) _status.Text = imported;

        BuildOptions();

        var test = new FancyButton("Check setup", Skin.GlyphInfo, Skin.PanelHi);
        var memory = new FancyButton("What's missing?", Skin.GlyphSparkle, Skin.PanelHi);
        var rename = new FancyButton("Rename empty boxes", Skin.GlyphSync, Skin.PanelHi);
        var nameByContents = new FancyButton("Name boxes by contents", Skin.GlyphSync, Skin.PanelHi);
        var resetNames = new FancyButton("Reset box names", Skin.GlyphSync, Skin.PanelHi);
        ToolTip.SetTip(nameByContents, "Reads each box and names it after what's in it: the species (\"Pikachu\", \"Shiny Pikachu\") or the Pokédex numbers it holds (\"25-151\"). Empty boxes become \"HOME n\".");
        ToolTip.SetTip(resetNames, "Renames every box back to its default name \"HOME n\" (n = its box number), full or empty.");
        var folder = new FancyButton("Files", Skin.GlyphFolder, Skin.PanelHi);
        _start.Click += async (_, _) => await StartRun();
        _stop.Click += async (_, _) => await AskStop();
        test.Click += async (_, _) => await CheckSetup();
        memory.Click += async (_, _) => await CheckFromMemory();
        rename.Click += async (_, _) => await RenameEmptyRun();
        nameByContents.Click += async (_, _) => await NameByContentsRun();
        resetNames.Click += async (_, _) => await ResetNamesRun();
        folder.Click += (_, _) => OsInfo.OpenFolder(HomeSorterRunner.OutputDir);

        var right = new DockPanel { Margin = new Thickness(6, 12, 16, 16) };
        var top = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Skin.Wrap(_start, _stop, memory, test, rename, nameByContents, resetNames, folder),
                new ConsoleScreenView(() => _o.Device.Length > 0 ? _o.Device : CaptureCard.HomeDevice()) { Height = 300 }, // what the console shows, live
                _status, _past,
            },
        };
        DockPanel.SetDock(top, Dock.Top);
        right.Children.Add(top);
        _log.Height = double.NaN;
        _log.Margin = new Thickness(0, 8, 0, 0);
        right.Children.Add(_log);

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("850,*") };
        var left = new ScrollViewer { Content = _grid };
        Grid.SetColumn(right, 1);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;
        Skin.Frame(this, Skin.GlyphLibrary, "Pokémon HOME Box Sorter", "Sorts your HOME boxes or builds a living dex, on an unmodded Switch.");
        ShowPast();
        UpdateVisibility();

        Closing += async (_, e) =>
        {
            if (_cts == null || _closeConfirmed) { Save(); return; }
            e.Cancel = true;
            if (!await Dialogs.YesNo(this, "The sorter is running. Stop it and close?", Title!)) return;
            _cts?.Cancel();
            _closeConfirmed = true;
            Save();
            Close();
        };
        RunningParts.Register(this, () => _cts != null ? "The HOME Box Sorter" : null, () => RunningParts.StopAndWait(_cts, _run));
        Closed += (_, _) => { if (_cts == null) RunningParts.Unregister(this); };
    }

    // ================================================================ options
    private void BuildOptions()
    {
        Heading("Program", null);
        var rule = Skin.T("⚠ " + HomeSorterOptions.Box1Rule, 12, Skin.Warn);
        Span(rule);
        Row("Program:", "Living dex = put one of each Pokémon in a template's order. Box Sorter = sort boxes by your own rules.",
            Combo(new[] { "Box Sorter Living Dex", "Box Sorter" }, _o.Mode == SortMode.LivingDex ? 0 : 1, i => { _o.Mode = i == 0 ? SortMode.LivingDex : SortMode.BoxSorter; UpdateVisibility(); }), null);

        // ---- Living dex (Pokémon Automation's options, in its order)
        Heading("Box Sorter Living Dex", "dex");
        Row("Living Dex Starting Box:", "Box number where the living dex placement begins (1-indexed).", Num(_o.LivingDexStartBox, 2, Slot.MaxBoxes, v => { _o.LivingDexStartBox = v; UpdateVisibility(); }), "dex");
        Row("Reject Box Range Start:", "First box of the range reserved for rejected or overflow Pokémon.", Num(_o.RejectBoxStart, 2, Slot.MaxBoxes, v => { _o.RejectBoxStart = v; UpdateVisibility(); }), "dex");
        Row("Reject Box Range End:", "Last box of the range reserved for rejected or overflow Pokémon.", Num(_o.RejectBoxEnd, 2, Slot.MaxBoxes, v => { _o.RejectBoxEnd = v; UpdateVisibility(); }), "dex");
        var styles = DexTemplates.Styles;
        Row("Living Dex Style:", "The templates Pokémon Automation ships (read from its Resources folder). See its wiki for each style.",
            Combo(styles.Select(s => s.Label).ToArray(), Math.Max(0, Array.FindIndex(styles, s => s.File == _o.LivingDexStyle)), i => { _o.LivingDexStyle = styles[i].File; UpdateVisibility(); }), "dex");
        var custom = Skin.Input(_o.CustomDexFile, 340);
        custom.TextChanged += (_, _) => _o.CustomDexFile = custom.Text ?? "";
        var browse = new FancyButton("...", "", Skin.PanelHi);
        browse.Click += async (_, _) =>
        {
            if (await Dialogs.PickFile(this, "Select a living dex JSON file...", null, ("JSON Files", new[] { "*.json" })) is { } f) custom.Text = f;
        };
        Row("Custom Living Dex File:", "A JSON template in the same format as the files in Resources/PokemonHome/DexTemplates.", Skin.Row(custom, browse), "custom");
        Row("Shiny Dex:", "Enable or disable shiny dex mode.", Check(_o.ShinyDex, v => { _o.ShinyDex = v; UpdateVisibility(); }), "dex");
        Row("Shiny dex placement:", "After the regular dex = first complete the regular living dex, then start the shiny dex in the box right after " +
            "the regular dex's last box (regular ends in box 84, shiny starts in box 85). Shiny only = only shinies, like Pokémon Automation.",
            Combo(new[] { "After the regular dex (next box)", "Shiny only" }, _o.ShinyAfterRegular ? 0 : 1, i => { _o.ShinyAfterRegular = i == 0; UpdateVisibility(); }), "shiny");
        var marks = OriginMarks.All;
        Row("Origin mark:", "Build the living dex from Pokémon with this origin mark only. Only Pokémon that can have the mark get a slot " +
            "(so it needs fewer boxes - see Where it goes); Pokémon with any other origin are moved to the reject boxes.",
            Combo(marks.Select(m => m.Label).ToArray(), Math.Max(0, Array.FindIndex(marks, m => m.Mark == _o.OriginMarkFilter)), i => { _o.OriginMarkFilter = marks[i].Mark; UpdateVisibility(); }), "dex");
        Row("Search all boxes for missing Pokémon:", "When a living dex slot has no fitting Pokémon in the dex and reject boxes, read every other box " +
            "in HOME (all 300 if needed) for one before leaving it empty. Boxes it remembers holding a match go first; it stops when everything is found. " +
            "When your living dex is already sorted, ShinyForge tells you and asks before searching. Anything not found anywhere is listed with the game saves that have it.",
            Check(_o.SearchAllBoxes, v => _o.SearchAllBoxes = v), "dex");
        Row("Where it goes:", "", _dexInfo, "dex");
        var otLangs = new[] { "None" }.Concat(Languages.Select(l => l.Name)).ToArray();
        Row("OT Name Language:", "Language of the OT name you are filtering for. If set to None, OT names will not be read.",
            Combo(otLangs, _o.OtNameLanguage.Length == 0 ? 0 : 1 + Math.Max(0, Array.FindIndex(Languages, l => l.Tag == _o.OtNameLanguage)),
                i => { _o.OtNameLanguage = i == 0 ? "" : Languages[i - 1].Tag; UpdateVisibility(); }), "dex");
        var ot = Skin.Input(_o.OtName, 380);
        ot.PlaceholderText = "Enter OT name here...";
        ot.TextChanged += (_, _) => _o.OtName = ot.Text ?? "";
        Row("OT Name Filter:", "Only keep Pokémon with this OT name in the living dex. Leave blank to accept any OT name.", ot, "ot");

        // ---- Box Sorter (Pokémon Automation's options + the first box)
        Heading("Box Sorter", "sort");
        Row("First Box to Sort:", "ShinyForge goes to this box by itself (Pokémon Automation starts at the box HOME shows).", Num(_o.SortStartBox, 2, Slot.MaxBoxes, v => _o.SortStartBox = v), "sort");
        Row("Number of Boxes to Sort:", "", Num(_o.BoxCount, 1, Slot.MaxBoxes, v => _o.BoxCount = v), "sort");
        Row("Home Language:", "The language HOME shows (natures, abilities and names are read in it).",
            Combo(Languages.Select(l => l.Name).ToArray(), Math.Max(0, Array.FindIndex(Languages, l => l.Tag == _o.HomeLanguage)), i => _o.HomeLanguage = Languages[i].Tag), "sort");
        var addRule = new FancyButton("Add rule", Skin.GlyphCheck, Skin.PanelHi);
        addRule.Click += (_, _) => AddRule(new SortRule(SortCriterion.DexNumber, false));
        foreach (var r in _o.Rules) AddRule(r);
        Row("Sort Order Rules:", "Sort order rules will be applied top to bottom.", Skin.Column(6, _rules, addRule), "sort");
        Row("Shiny Pokémon only:", "Sort only the shiny Pokémon (ShinyForge): they go first, in the order of the rules above. Every Pokémon that isn't shiny goes after them, in the order it was in.",
            Check(_o.ShinyOnly, v => _o.ShinyOnly = v), "sort");

        // ---- shared setup (Pokémon Automation's)
        Heading("Setup", null);
        Row("Capture Card Delay:", "milliseconds - how late the capture card shows what the console does.", Num(_o.VideoDelayMs, 0, 5000, v => _o.VideoDelayMs = v), null);
        Row("Pokémon Home App Delay:", "milliseconds - the wait after each button press. Raise it if HOME misses presses.", Num(_o.GameDelayMs, 0, 5000, v => _o.GameDelayMs = v), null);
        var output = Skin.Input(_o.OutputFile, 380);
        output.TextChanged += (_, _) => _o.OutputFile = string.Concat((output.Text ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        Row("Output File:", "JSON file basename to catalogue box info found by the program.", output, null);
        Row("Dry Run:", "Catalogue and make the sorting plan without moving anything. Check <output file>.json, -sorted.json and -plan.txt.", Check(_o.DryRun, v => _o.DryRun = v), null);
        Row("Notify when finished:", "Phone / Discord notification (ShinyForge's notifications in Settings).", Check(_o.NotifyWhenFinished, v => _o.NotifyWhenFinished = v), null);

        // ---- ShinyForge: exclusions
        Heading("Exclude Pokémon GO Pokémon (ShinyForge)", null);
        Row("Exclude Pokémon GO Pokémon:", "Leave out Pokémon that came from Pokémon GO (the GO origin mark on the summary). They're treated like excluded marked Pokémon below.",
            Check(_o.ExcludeGo, v => _o.ExcludeGo = v), null);
        Heading("Exclude by markings (ShinyForge)", null);
        Span(Skin.T("Pokémon with these markings are left alone. Set each marking to the colour that should exclude a Pokémon.", 12, Skin.Muted));
        for (var i = 0; i < 6; i++)
        {
            var k = i;
            Row($"{Marks.Glyphs[i]}  {Marks.Names[i]}:", "", Combo(new[] { "Not used", "Blue", "Red", "Either colour" }, (int)_o.MarkRules[i], v => _o.MarkRules[k] = (MarkRule)v), null);
        }
        Row("Must have all of them:", "On = only Pokémon with ALL the markings set above are excluded. Off = any one of them is enough.", Check(_o.MarksMustAllMatch, v => _o.MarksMustAllMatch = v), null);
        Row("Excluded Pokémon:", "Marked and (if set) Pokémon GO Pokémon.",
            Combo(new[] { "Stay in their slot (never moved)", "Aren't used, may be moved to the reject boxes" }, (int)_o.Marked, v => _o.Marked = (MarkedBehaviour)v), null);

        // ---- ShinyForge: box names
        Heading("Box names (ShinyForge)", null);
        Row("Rename empty boxes:", "After sorting, every empty box gets the name \"HOME n\" (n = its box number), e.g. an empty box 10 becomes \"HOME 10\". " +
            "Only boxes with a different name are renamed. The name is typed on the Switch keyboard and checked before it's confirmed.",
            Check(_o.RenameEmptyBoxes, v => _o.RenameEmptyBoxes = v), null);
        Row("Name living dex boxes:", "After sorting, name each living dex box after the dex numbers in it, like \"1-30\" or \"Shiny 31-60\".",
            Check(_o.NameDexBoxes, v => _o.NameDexBoxes = v), "dex");

        // ---- ShinyForge: smarter
        Heading("Smarter sorting (ShinyForge)", null);
        Row("Check every move:", "After each swap, read HOME's info bar to make sure the right Pokémon landed. Stops at the first surprise.", Check(_o.VerifyMoves, v => _o.VerifyMoves = v), null);
        Row("Fast re-scan:", "A box that looks exactly as when ShinyForge last read it (the same slots taken, every icon the same) is taken from " +
            "memory with one look instead of opening every summary; only changed slots are read again. Turn it off for one run if you " +
            "changed markings, nicknames or OT details in HOME since the last run (those don't show on the icons).",
            Check(_o.QuickRescan, v => _o.QuickRescan = v), null);
        Row("Pick the best duplicate:", "Living dex: among several fitting Pokémon prefer your OT name, then the lowest level.", Check(_o.PickBestDuplicate, v => _o.PickBestDuplicate = v), "dex");

        // ---- hardware
        Heading("Hardware", null);
        var ports = new[] { "Find it" }.Concat(PaBotBase2.Ports()).ToArray();
        Row("Controller board port:", "ESP32-S3 / Pico W with Pokémon Automation's PABotBase2 firmware, plugged into the console as a wired Pro Controller.",
            Combo(ports, Math.Max(0, Array.IndexOf(ports, _o.ComPort)), i => _o.ComPort = i == 0 ? "" : ports[i]), null);
        var cams = new[] { "Find it" }.Concat(CaptureCard.Devices()).ToArray();
        Row("Capture card:", "The card that shows the console running HOME.",
            Combo(cams, Math.Max(0, Array.IndexOf(cams, _o.Device)), i => _o.Device = i == 0 ? "" : cams[i]), null);
        Row("Keep the console awake:", "The board nudges the right stick a little every few minutes so the Switch / Switch 2 doesn't dim or sleep " +
            "(changes nothing in HOME; in a game the camera may move a tiny bit). Runs while ShinyForge is open.",
            Check(_o.KeepAwake, v => { _o.KeepAwake = v; AppSettings.Current.Save(); ConsoleKeepAwake.Apply(); }), null);
        Row("Nudge every (minutes):", "Shorter than the console's dimming time (a few minutes).",
            Num(_o.KeepAwakeMinutes, 1, 30, v => { _o.KeepAwakeMinutes = v; AppSettings.Current.Save(); ConsoleKeepAwake.Apply(); }), null);
    }

    private static string Label(SortCriterion c) => c switch
    {
        SortCriterion.DexNumber => "Dex Number",
        SortCriterion.Ball => "Ball Type",
        SortCriterion.Gender => "Gender (Male, Female, Genderless)",
        SortCriterion.OriginMark => "Origin Mark",
        SortCriterion.LanguageOfOrigin => "Language of Origin",
        SortCriterion.Marked => "Has markings (ShinyForge)",
        SortCriterion.OtName => "OT Name (ShinyForge)",
        _ => c.ToString(),
    };

    /// <summary>One sort rule: criterion, reverse, up / down / remove.</summary>
    private void AddRule(SortRule r)
    {
        var all = Enum.GetValues<SortCriterion>();
        var crit = Skin.Combo(all.Select(Label), Label(r.Criterion), 260);
        var rev = Skin.Check("Reverse", r.Reverse);
        var up = new FancyButton("↑", "", Skin.PanelHi) { Padding = new Thickness(10, 0) };
        var down = new FancyButton("↓", "", Skin.PanelHi) { Padding = new Thickness(10, 0) };
        var remove = new FancyButton("✕", "", Skin.PanelHi) { Padding = new Thickness(10, 0) };
        var row = Skin.Row(crit, rev, up, down, remove);
        row.Tag = (crit, rev);
        up.Click += (_, _) => Move(row, -1);
        down.Click += (_, _) => Move(row, 1);
        remove.Click += (_, _) => _rules.Children.Remove(row);
        _rules.Children.Add(row);
    }

    private void Move(Control row, int by)
    {
        var i = _rules.Children.IndexOf(row);
        var j = i + by;
        if (i < 0 || j < 0 || j >= _rules.Children.Count) return;
        _rules.Children.RemoveAt(i);
        _rules.Children.Insert(j, row);
    }

    private void ReadRules()
    {
        var all = Enum.GetValues<SortCriterion>();
        _o.Rules = _rules.Children.Select(c => c.Tag).OfType<(ComboBox Crit, CheckBox Rev)>()
            .Where(t => t.Crit.SelectedItem is string)
            .Select(t => new SortRule(all.First(c => Label(c) == (string)t.Crit.SelectedItem!), t.Rev.IsChecked == true)).ToList();
    }

    // ---- layout helpers
    private void Heading(string text, string? group)
    {
        var h = Skin.H2(text);
        h.Margin = new Thickness(0, 14, 0, 4);
        Span(h);
        Track(group, h);
    }

    private void Span(Control c)
    {
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(c, _row);
        Grid.SetColumnSpan(c, 2);
        _grid.Children.Add(c);
        _row++;
    }

    private void Row(string title, string description, Control input, string? group)
    {
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var label = new StackPanel { Margin = new Thickness(0, 6, 12, 6), Children = { Skin.T(title, 13) } };
        if (description.Length > 0) label.Children.Add(Skin.Small(description));
        input.Margin = new Thickness(0, 6);
        input.VerticalAlignment = VerticalAlignment.Top;
        input.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetRow(label, _row);
        Grid.SetRow(input, _row);
        Grid.SetColumn(input, 1);
        _grid.Children.Add(label);
        _grid.Children.Add(input);
        Track(group, label, input);
        _row++;
    }

    private void Track(string? group, params Control[] cs)
    {
        if (group == null) return;
        if (!_groups.TryGetValue(group, out var list)) _groups[group] = list = new();
        list.AddRange(cs);
    }

    private void UpdateVisibility()
    {
        void Show(string g, bool on) { if (_groups.TryGetValue(g, out var l)) foreach (var c in l) c.IsVisible = on; }
        var dex = _o.Mode == SortMode.LivingDex;
        Show("dex", dex);
        Show("sort", !dex);
        Show("custom", dex && _o.LivingDexStyle == "custom");
        Show("ot", dex && _o.OtNameLanguage.Length > 0);
        Show("shiny", dex && _o.ShinyDex);
        var (text, warn) = DexInfo();
        _dexInfo.Text = text;
        _dexInfo.Foreground = Skin.B(warn ? Skin.Warn : Skin.Accent2);
    }

    /// <summary>"Regular dex: boxes 2-52, then shiny dex: boxes 53-103" for the chosen style, and whether it fits.</summary>
    private (string Text, bool Warn) DexInfo()
    {
        try
        {
            if (DexTemplates.PathFor(_o) is not { } path || !File.Exists(path)) return ("The template isn't found (Pokémon Automation's Resources folder).", true);
            var one = DexTemplates.Load(path);
            var origin = "";
            if (_o.OriginMarkFilter.Length > 0)
            {
                var all = one.Count(e => !e.IsEmpty);
                one = one.Where(e => !e.IsEmpty && OriginMarks.CanHave(_o.OriginMarkFilter, e)).ToList();
                origin = $"{OriginMarks.Label(_o.OriginMarkFilter)}: {one.Count} of the {all} Pokémon in this style can have the mark" +
                         (_o.OriginMarkFilter == "go" && !OriginMarks.GoListKnown ? " (GO list not found - counting all)" : "") + ". ";
            }
            var boxes = (one.Count + Slot.PerBox - 1) / Slot.PerBox;
            var a = _o.LivingDexStartBox;
            var noFilter = new HomeSorterOptions { ShinyDex = _o.ShinyDex, ShinyAfterRegular = _o.ShinyAfterRegular }; // "one" is already filtered
            var problems = DexTemplates.BoxProblems(DexTemplates.Layout(one, noFilter).Count, _o);
            var warn = problems.Count > 0 ? "\n⚠ " + string.Join("\n⚠ ", problems) : "";
            if (DexTemplates.ShinyStartBox(one, _o) is { } s)
                return ($"{origin}{one.Count} Pokémon per dex = {boxes} boxes each. Regular dex: boxes {a}-{s - 1}, then shiny dex: boxes {s}-{s + boxes - 1}. Rejects: {_o.RejectBoxStart}-{_o.RejectBoxEnd}.{warn}", problems.Count > 0);
            return ($"{origin}{one.Count} Pokémon = {boxes} boxes. {(_o.ShinyDex ? "Shiny" : "Regular")} dex: boxes {a}-{a + boxes - 1}. Rejects: {_o.RejectBoxStart}-{_o.RejectBoxEnd}.{warn}", problems.Count > 0);
        }
        catch (Exception e) { return (e.Message, true); }
    }

    private static ComboBox Combo(string[] items, int selected, Action<int> changed)
    {
        var c = Skin.Combo(items, items.Length > 0 ? items[Math.Clamp(selected, 0, items.Length - 1)] : null, 380);
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) changed(c.SelectedIndex); };
        return c;
    }

    private static NumericUpDown Num(int value, int min, int max, Action<int> changed)
    {
        // a saved value outside the range (an old "First Box to Sort: 1") would show as the limit but still be used: use the limit
        if (value < min || value > max) changed(value = Math.Clamp(value, min, max));
        var n = Skin.Number(min, max, value);
        n.ValueChanged += (_, _) => { if (n.Value is { } v) changed((int)v); };
        return n;
    }

    private static CheckBox Check(bool value, Action<bool> changed)
    {
        var c = new CheckBox { IsChecked = value };
        c.IsCheckedChanged += (_, _) => changed(c.IsChecked == true);
        return c;
    }

    private void Save()
    {
        ReadRules();
        AppSettings.Current.Save();
    }

    private void ShowPast() => _past.Text = $"Past Runs - Pokémon: {_o.PastPokemon:N0} - Empty Slots: {_o.PastEmpty:N0} - Swaps: {_o.PastSwaps:N0}";

    private void Log(string s) => Dialogs.Ui(() => _log.Append(s));

    private void SetRunning(bool on)
    {
        _start.IsEnabled = !on;
        _stop.IsEnabled = on;
        if (!on && !IsVisible) RunningParts.Unregister(this);   // the window was closed while it ran
    }

    // ================================================================ running
    private async Task AskStop()
    {
        if (_cts == null) return;
        var r = await Dialogs.Show(this,
            "You're stopping the run.\n\nSave what it has done so far (the boxes it read and the swaps it made), so the next Start can continue " +
            "where it left off until the sort is complete?",
            Title!, "Save and stop", "Forget it and stop", "Keep running");
        if (r is null or "Keep running" || _cts == null) return;
        _forgetOnStop = r == "Forget it and stop";
        _cts.Cancel();
        _status.Text = "Stopping after the current step...";
    }

    private async Task StartRun()
    {
        Save();
        if (!_o.DryRun && _o.Mode == SortMode.LivingDex &&
            !await Dialogs.YesNo(this,
                $"The living dex goes in boxes {_o.LivingDexStartBox} and on; Pokémon that don't fit go to boxes {_o.RejectBoxStart}-{_o.RejectBoxEnd}. " +
                "Pokémon in those boxes will be moved.\n\nTip: try Dry Run first to see the plan.\n\nStart sorting?", Title!)) return;
        // a stopped run with these settings: continue it, or start over with a fresh scan
        var resume = false;
        if (HomeSession.Resumable(_o) is { } saved)
        {
            var what = saved.FromDryRun && saved.ScanDone
                ? $"A dry run on {saved.Updated:g} read all {saved.ReadBoxes.Count(b => b != 0)} box(es) with these settings. Use that scan and skip reading " +
                  "the boxes again? (Every swap still checks the Pokémon on screen first.)"
                : $"A run started {saved.Started:g} was stopped before it finished: {saved.ReadBoxes.Count(b => b != 0)} box(es) read" +
                  (saved.SwapsDone > 0 ? $", {saved.SwapsDone} swap(s) done" : "") + ". Continue where it left off? (The boxes it read come from memory.)";
            var r = await Dialogs.Show(this, what, Title!, "Continue", "Start over (fresh scan)", Dialogs.Cancel);
            if (r is null or Dialogs.Cancel) return;
            resume = r == "Continue";
            if (!resume) HomeSession.Forget();
        }
        else if (HomeSession.Load() is { Finished: false } other && other.Key != HomeSession.KeyFor(_o))
        {
            await Dialogs.Info(this, "A stopped run was saved with different settings, so it can't be continued - this run starts with a fresh scan.", Title!);
            HomeSession.Forget();
        }
        _forgetOnStop = false;
        _cts = new CancellationTokenSource();
        SetRunning(true);
        _log.Clear();
        var runner = new HomeSorterRunner(_o, Log, _cts.Token, resume);
        runner.Progress += s => Dialogs.Ui(() => _status.Text = s);
        // a question in the middle of the run ("already sorted - search the other boxes?"): shown here, and sent to the phone
        runner.Ask = q =>
        {
            if (_o.NotifyWhenFinished) NotifyService.Send("Pokémon HOME sorter", "The sorter is waiting for your answer: " + q.Split('\n')[0]);
            return Dispatcher.UIThread.InvokeAsync(() => Dialogs.YesNo(this, q, Title!));
        };
        int pokemon = 0, empty = 0, swaps = 0;
        runner.Stats += (p, e, s) => { pokemon = p; empty = e; swaps = s; Dialogs.Ui(() => _past.Text = $"This run - Pokémon: {p:N0} - Empty Slots: {e:N0} - Swaps: {s:N0}"); };
        string result;
        try
        {
            var run = runner.RunAsync();
            _run = run;
            var plan = await run;
            result = _o.DryRun ? $"Dry run finished: {plan?.Steps.Count} swaps planned." : $"Sorting finished: {runner.Swaps} swaps.";
        }
        catch (OperationCanceledException)
        {
            if (_forgetOnStop) { HomeSession.Forget(); result = $"Stopped after {runner.Swaps} swaps. The next Start begins with a fresh scan."; }
            else result = $"Stopped after {runner.Swaps} swaps. Saved - the next Start can continue where it left off.";
        }
        catch (Exception e)
        {
            result = "Stopped: " + e.Message;
            Log(e.ToString());
            if (IsVisible) await HomeSorterReport.Offer(this, e.Message, runner.LogFile); // log kept; ask to send it to GitHub
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetRunning(false);
        }
        _o.PastPokemon += pokemon; _o.PastEmpty += empty; _o.PastSwaps += swaps;
        AppSettings.Current.Save();
        _status.Text = result;
        Log(result);
        ShowPast();
        if (_o.NotifyWhenFinished) NotifyService.Send("Pokémon HOME sorter", result);
        if (runner.MissingReport is { } missing && IsVisible) await ShowMissing(missing);
    }

    /// <summary>The open living dex spots, where they go and which game saves hold them (the full list is in the file).</summary>
    private async Task ShowMissing(string report)
    {
        var lines = report.Split('\n');
        var shown = string.Join("\n", lines.Take(28)) + (lines.Length > 28 ? $"\n... ({lines.Length - 28} more lines in the list)" : "");
        var file = Path.Combine(HomeSorterRunner.OutputDir, $"{_o.OutputFile}-missing.txt");
        if (await Dialogs.Show(this, shown, "Pokémon HOME - missing Pokémon", "Open the full list", Dialogs.Ok) == "Open the full list" && File.Exists(file))
            OsInfo.Open(file);
    }

    /// <summary>
    /// From the remembered boxes, without the console: already sorted? how many swaps and how long? what's missing, which
    /// other HOME boxes and which game saves hold it?
    /// </summary>
    private async Task CheckFromMemory()
    {
        Save();
        _log.Clear();
        _status.Text = "Checking the remembered boxes...";
        try
        {
            var r = await Task.Run(() => HomeMemoryCheck.Run(_o, s => Dialogs.Ui(() => _status.Text = s)));
            Log(r.Text);
            _status.Text = r.AlreadySorted && r.Missing == 0 && r.FillableFromOtherBoxes == 0 ? "Already sorted - nothing to do."
                : r.AlreadySorted ? "Already sorted" + (r.FillableFromOtherBoxes > 0 ? $" - {r.FillableFromOtherBoxes} open spot(s) can be filled from other boxes." : ".") + (r.Missing > 0 ? $" {r.Missing} Pokémon are missing from HOME." : "")
                : $"{r.Swaps:N0} swap(s) to sort." + (r.Missing > 0 ? $" {r.Missing} Pokémon are missing from HOME." : "");
            var lines = r.Text.Split('\n');
            await Dialogs.Info(this, string.Join("\n", lines.Take(30)) + (lines.Length > 30 ? "\n... (the rest is in the log)" : ""), "Pokémon HOME - what's missing?");
        }
        catch (Exception e) { _status.Text = "Couldn't check: " + e.Message; Log(e.ToString()); }
    }

    /// <summary>Renames every empty box in HOME (all boxes) to "HOME n" - nothing is sorted or moved.</summary>
    private async Task RenameEmptyRun()
    {
        Save();
        if (!await Dialogs.YesNo(this, "Go through all of HOME's boxes and rename every EMPTY box to \"HOME n\" (its box number)?\n\n" +
                "Nothing is moved. Boxes that already have that name are skipped. It takes a few seconds per box.", Title!)) return;
        await RunNaming(r => r.RenameEmptyBoxes(0, HomeSortPlanner.Boxes - 1), n => $"Renamed {n} empty box(es).");
    }

    /// <summary>Names boxes after what's in them (all boxes, or the sorter's box range) - nothing is sorted or moved.</summary>
    private async Task NameByContentsRun()
    {
        Save();
        // the boxes the chosen program works on: the living dex boxes (up to the reject boxes), or the Box Sorter's range
        var dex = _o.Mode == SortMode.LivingDex;
        var (a, b) = dex ? (_o.LivingDexStartBox, _o.RejectBoxStart > _o.LivingDexStartBox ? _o.RejectBoxStart - 1 : HomeSortPlanner.Boxes)
                         : (_o.SortStartBox, _o.SortStartBox + _o.BoxCount - 1);
        int first = Math.Clamp(a, 1, HomeSortPlanner.Boxes), last = Math.Clamp(b, first, HomeSortPlanner.Boxes);
        var range = $"{(dex ? "Living dex boxes" : "Sorted boxes")} {first}-{last}";
        var all = $"All {HomeSortPlanner.Boxes} boxes";
        var pick = await Dialogs.Show(this,
            "Name the boxes after what's in them?\n\n" +
            "• One species in a box: its name, e.g. \"Pikachu\" (\"Shiny Pikachu\" when they're all shiny).\n" +
            "• Several species: the National Dex numbers they span, e.g. \"25-151\" or \"Shiny 1-30\".\n" +
            "• An empty box: \"HOME n\" (its box number).\n\n" +
            "Each box is read like the sorter reads it (a box that hasn't changed since it was last read is quick). Nothing is moved, " +
            $"and boxes that already have the right name are skipped. {range} are the boxes the chosen program (above) works on.",
            Title!, range, all, "Cancel");
        if (pick != range && pick != all) return;
        int from = pick == all ? 0 : first - 1, to = pick == all ? HomeSortPlanner.Boxes - 1 : last - 1;
        await RunNaming(r => r.NameBoxesByContents(from, to), n => $"Named {n} box(es) after what's in them.");
    }

    /// <summary>Renames every box in HOME back to "HOME n" - nothing is sorted or moved.</summary>
    private async Task ResetNamesRun()
    {
        Save();
        if (!await Dialogs.YesNo(this, $"Rename ALL {HomeSortPlanner.Boxes} of HOME's boxes back to their default name \"HOME n\" (n = the box number), " +
                "full boxes too? Every name you gave a box is replaced.\n\n" +
                "Nothing is moved. Boxes that already have that name are skipped. It takes a few seconds per box.", Title!)) return;
        await RunNaming(r => r.ResetBoxNames(0, HomeSortPlanner.Boxes - 1), n => $"Reset {n} box name(s) to \"HOME n\".");
    }

    /// <summary>Runs one of the box-naming jobs with the Stop button, status line and error report of a sort.</summary>
    private async Task RunNaming(Func<HomeSorterRunner, Task<int>> job, Func<int, string> done)
    {
        _cts = new CancellationTokenSource();
        SetRunning(true);
        _log.Clear();
        var runner = new HomeSorterRunner(_o, Log, _cts.Token);
        runner.Progress += s => Dialogs.Ui(() => _status.Text = s);
        string result;
        try
        {
            var run = job(runner);
            _run = run;
            result = done(await run);
        }
        catch (OperationCanceledException) { result = "Stopped."; }
        catch (Exception e)
        {
            result = "Stopped: " + e.Message;
            if (IsVisible) await HomeSorterReport.Offer(this, e.Message, runner.LogFile);
        }
        finally { _cts.Dispose(); _cts = null; SetRunning(false); }
        _status.Text = result;
        Log(result);
    }

    /// <summary>Connects to the board and the capture card and shows what ShinyForge sees - presses no buttons.</summary>
    private async Task CheckSetup()
    {
        Save();
        _log.Clear();
        Log("Checking the setup (no buttons are pressed)...");
        await Task.Run(() =>
        {
            if (!ConsoleKeepAwake.BoardGate.Wait(TimeSpan.FromSeconds(20))) { Log("Controller: busy (the sorter or keep-awake is using it)."); return; }
            try
            {
                var port = _o.ComPort.Length > 0 ? _o.ComPort : PokeldnService.FindBoards().Select(b => b.Port).FirstOrDefault();
                if (port == null) Log("Controller: no ESP32 / Pico board found on a serial port.");
                else
                {
                    using var pad = PaBotBase2.Connect(port, Log);
                    Log($"Controller: {pad.DeviceName} on {port}, firmware {pad.FirmwareVersion}, " +
                        $"mode {(pad.ControllerMode == PaBotBase2.WiredProController ? "wired Pro Controller" : "0x" + pad.ControllerMode.ToString("x"))}, " +
                        $"console {(pad.ConsoleConnected() switch { true => "connected", false => "NOT connected", _ => "unknown" })}.");
                }
            }
            catch (Exception e) { Log("Controller: " + e.Message); }
            finally { ConsoleKeepAwake.BoardGate.Release(); }
            try
            {
                var device = _o.Device.Length > 0 ? _o.Device : CaptureCard.HomeDevice();
                if (device == null) { Log("Capture card: none found."); return; }
                using var cam = CaptureCard.Open(device);
                var f = cam.Grab(_o.VideoDelayMs, 15000);
                if (f == null) { Log(cam.NoPictureReason()); return; }
                Log($"Capture card \"{device}\": {f.Width}x{f.Height}.");
                var counter = HomeVision.ReadBoxCounter(f);
                var cursor = HomeVision.FindCursor(f);
                Log(counter is { } c ? $"HOME box view: box {c.Box + 1} of {c.Total}."
                    : HomeVision.IsDimmed(f) ? "The screen looks dimmed (no input for a while) or HOME isn't on the boxes - press any button on the console and check again. A sort wakes it by itself."
                    : "The box counter (like 12/300) isn't visible - is HOME on the Pokémon boxes?");
                if (cursor is { } k) Log($"Cursor: row {k.Row + 1}, column {k.Col + 1} ({k.Mode} mode). Info bar: {HomeVision.BarSpecies(f)} {string.Concat(HomeVision.BarMarks(f).Select((m, i) => m == MarkColor.None ? "" : $"{m} {Marks.Names[i]} "))}");
                if (HomeVision.ReadSummary(f, _o.HomeLanguage, _o.OtNameLanguage.Length > 0 ? _o.OtNameLanguage : "en") is { } mon) Log("Summary screen: " + mon);
                Log(HomeVision.References.Available ? "Pokémon Automation's ball / type pictures: found." : "Pokémon Automation's ball / type pictures: NOT found (set its folder in Settings).");
                Log(DexTemplates.ResourceFolder() != null ? "Living dex templates: found." : "Living dex templates: NOT found (Pokémon Automation's folder).");
                Log(TextRecognition.Available ? "Text reading languages on this PC: " + string.Join(", ", TextRecognition.Languages())
                                              : "Text reading: not available on this system (the HOME sorter needs Windows).");
            }
            catch (Exception e) { Log("Capture card: " + e.Message); }
        });
    }
}

/// <summary>
/// When the HOME Box Sorter fails: its run log is kept, and the user is asked whether to report it. The whole report is shown
/// first, to read and change, and only sent when they press the send button. It becomes a GitHub issue titled "[Error report] HOME Box Sorter: ..." - the title ShinyForge's scheduled issue check looks for. Personal
/// details are removed (ErrorDoctor.Sanitize, plus OT names and IDs).
/// </summary>
public static class HomeSorterReport
{
    public static async Task Offer(Control owner, string error, string? logFile)
    {
        var tail = "";
        try
        {
            if (logFile != null && File.Exists(logFile))
            {
                using var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                tail = string.Join("\n", sr.ReadToEnd().Split('\n').TakeLast(60));
            }
        }
        catch { }
        // the user's Pokémon: trainer names and IDs stay private
        tail = System.Text.RegularExpressions.Regex.Replace(tail, @"OT [^(\n]*\(\d+\)", "OT <hidden>");
        var item = new HealthItem("HOME Box Sorter", HealthState.Error, error.Split('\n')[0], DateTime.Now, $"{error}\n\nRun log (last lines):\n{tail}");
        var shortError = error.Length <= 400 ? error : error[..400] + "…";
        if (!await Dialogs.YesNo(owner,
                $"The HOME Box Sorter stopped:\n\n{shortError}\n\nThe log was saved{(logFile != null ? $" as {Path.GetFileName(logFile)}" : "")} in Documents/ShinyForge/HOME Sorter.\n\n" +
                "Report it on GitHub, so it can be fixed in an update?\n" +
                "You'll see the whole report first, and nothing is sent until you say so. (Your user name, PC name, folders, " +
                "IP addresses, OT names and IDs are removed. Screenshots stay on this PC.)",
                "HOME Box Sorter - report the problem?")) return;
        var (title, body) = ErrorDoctor.PrepareReport(item, ErrorDoctor.Diagnose(item), null);
        var review = new ReportReviewWindow(title, body);
        if (Dialogs.Owner(owner) is not { IsVisible: true } window) return;
        await review.ShowDialog(window);
        if (review.Report is not { } report) return;
        var (filed, url) = await Task.Run(() => ErrorDoctor.SendReport(title, report));
        await Dialogs.Info(owner, filed
            ? $"Thank you - the report was filed on GitHub:\n{url}"
            : "GitHub's \"New issue\" page opened in your browser with the report filled in - press \"Create\" there to send it. Thank you!", "HOME Box Sorter");
    }
}

/// <summary>Shows a whole error report before it's sent, to read and change. <see cref="Report"/> is the text to send, null = don't.</summary>
public sealed class ReportReviewWindow : Window
{
    public string? Report { get; private set; }

    public ReportReviewWindow(string title, string body)
    {
        Title = "Read the report before it's sent";
        Width = 760; Height = 620; MinWidth = 480; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Skin.B(Skin.Panel); ShowInTaskbar = false; Icon = App.Icon;

        var text = new TextBox
        {
            Text = body, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 12, Background = Skin.B(Skin.PanelHi), Foreground = Skin.B(Skin.Text), BorderBrush = Skin.B(Skin.Border),
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        var about = new SelectableTextBlock
        {
            Text = title + "\n\nThis is everything that will be sent. You can change or delete any of it. Reports are public on GitHub: anyone can " +
                   "read them. If the GitHub CLI is signed in on this PC, the report is posted from your GitHub account right away. " +
                   "Otherwise GitHub opens in your browser, and you press \"Create\" there.",
            TextWrapping = TextWrapping.Wrap, Foreground = Skin.B(Skin.Text), FontSize = 13.5, Margin = new Thickness(0, 0, 0, 12),
        };
        var send = new FancyButton("Send to GitHub", "", Skin.Accent) { MinWidth = 90 };
        send.Click += (_, _) => { Report = text.Text ?? ""; Close(); };
        var cancel = new FancyButton("Don't send", "", Skin.PanelHi) { MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0), Children = { send, cancel },
        };
        DockPanel.SetDock(about, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(22, 20, 22, 18), Children = { about, buttons, text } };
    }
}

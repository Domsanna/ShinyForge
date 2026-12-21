using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ShinyForge.UI;

/// <summary>
/// ShinyForge's look: a calm dark palette, one icon font, flat buttons in a few kinds (see <see cref="FancyButton"/>)
/// and small control helpers. Every screen takes its colours from here.
/// </summary>
public static class Skin
{
    public static readonly Color Bg = Color.FromRgb(15, 15, 21);
    public static readonly Color Panel = Color.FromRgb(23, 23, 32);
    public static readonly Color PanelHi = Color.FromRgb(32, 32, 44);
    public static readonly Color Border = Color.FromRgb(44, 44, 60);
    public static readonly Color Accent = Color.FromRgb(124, 82, 245);
    public static readonly Color Accent2 = Color.FromRgb(30, 170, 184);
    public static readonly Color Gold = Color.FromRgb(240, 196, 84);
    public static readonly Color Text = Color.FromRgb(236, 236, 244);
    public static readonly Color Muted = Color.FromRgb(148, 148, 170);
    public static readonly Color Good = Color.FromRgb(46, 184, 128);
    public static readonly Color Warn = Color.FromRgb(234, 170, 46);
    public static readonly Color Bad = Color.FromRgb(232, 96, 96);
    public static readonly Color StopRed = Color.FromRgb(184, 52, 68);

    /// <summary>Windows' own icon font (Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10): one style of icon everywhere.</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // code points shared by both icon fonts
    public const string GlyphBack = "\uE72B", GlyphSettings = "\uE713", GlyphSparkle = "\uF4A5", GlyphRecord = "\uE7C8", GlyphSheet = "\uE80A",
        GlyphSave = "\uE74E", GlyphTools = "\uE90F", GlyphFolder = "\uE8B7", GlyphPlay = "\uE768", GlyphStop = "\uE71A", GlyphSync = "\uE895",
        GlyphInfo = "\uE946", GlyphGame = "\uE7FC", GlyphCheck = "\uE73E", GlyphWarn = "\uE7BA", GlyphDownload = "\uE896", GlyphUsb = "\uE88E",
        GlyphWifi = "\uE701", GlyphHelp = "\uE897", GlyphStar = "\uE734", GlyphHome = "\uE80F", GlyphLibrary = "\uE8F1", GlyphMore = "\uE712", GlyphBell = "\uEA8F", GlyphEdit = "\uE70F", GlyphRepeat = "\uE8EE";

    /// <summary>An icon from <see cref="IconFont"/> (the Glyph... constants).</summary>
    public static TextBlock Icon(string glyph, double size, Color color) => new()
    {
        Text = glyph, FontFamily = IconFont, FontSize = size, Foreground = B(color), VerticalAlignment = VerticalAlignment.Center,
    };

    public static IBrush B(Color c) => new SolidColorBrush(c);
    public static IBrush B(byte a, Color c) => new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
    public static Color FromDrawing(System.Drawing.Color c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static Color Lighter(Color c, double t) => Lerp(c, Colors.White, t);
    public static Color Darker(Color c, double t) => Lerp(c, Colors.Black, t);

    public static TextBlock T(string text, double size = 13, Color? color = null, FontWeight weight = FontWeight.Normal, bool wrap = true) => new()
    {
        Text = text, FontSize = size, Foreground = B(color ?? Text), FontWeight = weight,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
    };

    public static TextBlock Title(string text) => T(text, 24, Text, FontWeight.SemiBold, false);
    public static TextBlock H2(string text, Color? color = null) => T(text, 15, color ?? Text, FontWeight.SemiBold);
    public static TextBlock Small(string text, Color? color = null) => T(text, 11.5, color ?? Muted);
    public static TextBlock MutedText(string text) => T(text, 13, Skin.Muted);

    /// <summary>A row in a list: icon, a name with a line under it, and an optional button on the right.</summary>
    public static Border ListRow(string glyph, Color iconColor, string name, string? detail, Control? button)
    {
        var dock = new DockPanel();
        if (button != null) { DockPanel.SetDock(button, Dock.Right); button.VerticalAlignment = VerticalAlignment.Center; button.Margin = new Thickness(12, 0, 0, 0); dock.Children.Add(button); }
        var icon = Icon(glyph, 16, iconColor);
        icon.Width = 30;
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { T(name, 13.5, Text, FontWeight.Medium) } };
        if (detail != null) text.Children.Add(Small(detail));
        dock.Children.Add(text);
        return new Border
        {
            Background = B(Panel), BorderBrush = B(Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Child = dock,
        };
    }

    /// <summary>The top of a sidebar page: its title, a line under it, and the page's buttons on the right.</summary>
    public static DockPanel PageHeader(string title, Control subtitle, params Control[] actions)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (actions.Length > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            foreach (var a in actions) row.Children.Add(a);
            DockPanel.SetDock(row, Dock.Right);
            dock.Children.Add(row);
        }
        dock.Children.Add(new StackPanel { Spacing = 4, Children = { Title(title), subtitle } });
        return dock;
    }

    public static DockPanel PageHeader(string title, string subtitle, params Control[] actions) => PageHeader(title, MutedText(subtitle), actions);

    /// <summary>A number with its name under it (hunting time, encounters...).</summary>
    public static Border Stat(string name, TextBlock value)
    {
        value.FontSize = 18;
        value.FontWeight = FontWeight.SemiBold;
        value.Foreground = B(Text);
        return new Border
        {
            Background = B(PanelHi), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), MinWidth = 150,
            Child = new StackPanel { Spacing = 2, Children = { value, Small(name) } },
        };
    }

    /// <summary>
    /// Every tool window starts the same way: a strip with its icon, its name and a line about it, over what the window
    /// holds. Call it once the window's content is set.
    /// </summary>
    public static void Frame(Window w, string glyph, string title, string? subtitle = null)
    {
        w.Background = B(Bg);
        var icon = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(9), Background = B(45, Accent), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0), Child = Icon(glyph, 18, Accent),
        };
        ((Control)icon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((Control)icon.Child).VerticalAlignment = VerticalAlignment.Center;
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { T(title, 18, Text, FontWeight.SemiBold, false) } };
        if (subtitle != null) text.Children.Add(Small(subtitle));
        DockPanel.SetDock(icon, Dock.Left);
        var head = new Border
        {
            Background = B(Panel), BorderBrush = B(Border), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(20, 12),
            Child = new DockPanel { Children = { icon, text } },
        };
        DockPanel.SetDock(head, Dock.Top);
        var content = w.Content as Control;
        w.Content = null;
        var root = new DockPanel { Children = { head } };
        if (content != null) root.Children.Add(content);
        w.Content = root;
    }

    /// <summary>A window's row of buttons along its bottom edge (or, with <paramref name="bottom"/> false, under its top).</summary>
    public static Border Bar(Control child, bool bottom = true) => new()
    {
        Background = B(Panel), BorderBrush = B(Border), BorderThickness = bottom ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 0, 1),
        Padding = new Thickness(16, 10), Child = child,
    };

    /// <summary>A small heading over a group of rows or buttons.</summary>
    public static TextBlock Section(string text, double top = 22)
    {
        var t = T(text, 13, Muted, FontWeight.SemiBold, false);
        t.Margin = new Thickness(0, top, 0, 4);
        return t;
    }

    /// <summary>
    /// A "More" button whose menu holds the given buttons (their click and enabled state): the actions you need now and then,
    /// kept out of the way of the main ones. Buttons that are hidden are left out of the menu.
    /// </summary>
    public static FancyButton More(params FancyButton[] buttons)
    {
        var more = new FancyButton("More", GlyphMore, PanelHi);
        more.Click += (_, _) =>
        {
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var b in buttons.Where(b => b.IsVisible))
            {
                var item = new MenuItem { Header = b.Text, Icon = Icon(b.Glyph, 14, Muted), IsEnabled = b.IsEffectivelyEnabled };
                item.Click += (_, _) => b.PerformClick();
                menu.Items.Add(item);
            }
            menu.ShowAt(more);
        };
        return more;
    }

    public static StackPanel Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4) };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>
    /// A label, a box and buttons after it (Browse...) on one line, where the box takes the room that's left - up to its
    /// normal width - so on a narrow window it gets narrower instead of pushing the row out of its card.
    /// </summary>
    public static Grid Field(Control? label, Control box, params Control[] after)
    {
        var width = double.IsNaN(box.Width) ? 400 : box.Width;
        var g = new Grid { Margin = new Thickness(0, 4) };
        if (label != null) { g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)); label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new Thickness(0, 0, 8, 0); }
        g.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MaxWidth = width });
        foreach (var _ in after) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        g.ColumnDefinitions.Add(new ColumnDefinition(0, GridUnitType.Star));   // what's left over stays empty, at the end
        var col = 0;
        if (label != null) { Grid.SetColumn(label, col++); g.Children.Add(label); }
        box.Width = double.NaN;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(box, col++);
        g.Children.Add(box);
        foreach (var a in after) { a.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(a, col++); g.Children.Add(a); }
        return g;
    }

    /// <summary>
    /// A row of buttons (or other controls) that wraps onto more lines. The gaps come from the panel itself, so a button added
    /// to the row later (<c>row.Children.Add</c> / <c>Insert</c>) is spaced like the others instead of touching its neighbour.
    /// </summary>
    public static WrapPanel Wrap(params Control[] items)
    {
        var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 10), ItemSpacing = 8, LineSpacing = 6 };
        foreach (var i in items) { i.Margin = new Thickness(0); p.Children.Add(i); }
        return p;
    }

    public static StackPanel Column(double spacing = 6, params Control[] items)
    {
        var p = new StackPanel { Spacing = spacing };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static TextBox Input(string text = "", double width = 300) => new()
    {
        Text = text, Width = width, Background = B(PanelHi), Foreground = B(Text), BorderBrush = B(Border), FontSize = 13,
    };

    public static ComboBox Combo(IEnumerable<string> items, string? selected, double width = 300)
    {
        var list = items.ToList();
        var cb = new ComboBox
        {
            ItemsSource = list, Width = width, Background = B(PanelHi), Foreground = B(Text), FontSize = 13,
            // a long choice ends in "..." (with the whole text as a tip) rather than running under the arrow when the box is narrow
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((s, _) =>
            {
                var t = new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(t, s);
                return t;
            }),
        };
        cb.SelectedIndex = selected != null && list.Contains(selected) ? list.IndexOf(selected) : list.Count > 0 ? 0 : -1;
        return cb;
    }

    public static CheckBox Check(string text, bool on) => new() { Content = T(text, 13, Text, wrap: false), IsChecked = on };

    public static NumericUpDown Number(int min, int max, int value, double width = 120) => new()
    {
        Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Increment = 1, Width = width, FormatString = "0",
        Background = B(PanelHi), Foreground = B(Text),
    };

    public static LogView LogBox(double height = 140) => new(height);

    public static void Append(LogView box, string line) => box.Append(line);
}

/// <summary>A read-only log that scrolls inside itself (appending never scrolls the page around it).</summary>
public sealed class LogView : Border
{
    /// <summary>Only the newest lines are kept on screen (a long run - the HOME sorter writes thousands - stays quick).</summary>
    private const int MaxLines = 3000;
    private readonly SelectableTextBlock _text = new() { TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace"), FontSize = 12, Foreground = Skin.B(Skin.Text) };
    private readonly ScrollViewer _scroll;
    private readonly Queue<string> _lines = new();
    private readonly System.Text.StringBuilder _all = new();

    public LogView(double height)
    {
        Height = height;
        Background = Skin.B(Skin.PanelHi);
        BorderBrush = Skin.B(Skin.Border);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        _scroll = new ScrollViewer { Content = _text, Padding = new Thickness(6, 4) };
        Child = _scroll;
    }

    public string Text => _text.Text ?? "";

    public void Append(string line)
    {
        _lines.Enqueue(line);
        if (_lines.Count > MaxLines)
        {
            // drop the oldest quarter at once, so the text is rebuilt rarely
            while (_lines.Count > MaxLines * 3 / 4) _lines.Dequeue();
            _all.Clear();
            foreach (var l in _lines) _all.Append(l).Append(Environment.NewLine);
        }
        else _all.Append(line).Append(Environment.NewLine);
        _text.Text = _all.ToString();
        _scroll.ScrollToEnd();
    }

    public void Clear()
    {
        _lines.Clear();
        _all.Clear();
        _text.Text = "";
    }
}

/// <summary>
/// ShinyForge's button: flat, with an optional icon. Its colour says what kind it is - <see cref="Skin.Accent"/> for the main
/// action of a screen, <see cref="Skin.StopRed"/> for stop/delete, <see cref="Skin.PanelHi"/> for an ordinary (secondary)
/// action, any other colour for a solid button of that colour.
/// </summary>
public sealed class FancyButton : Border
{
    private readonly TextBlock _glyph = new() { FontSize = 14, FontFamily = Skin.IconFont, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private Color _color;
    private bool _hover, _down;
    public event EventHandler? Click;

    public FancyButton(string text, string glyph = "", Color? color = null)
    {
        _color = color ?? Skin.Accent;
        _glyph.Text = glyph;
        _glyph.IsVisible = glyph.Length > 0;
        _text.Text = text;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(12, 0, 14, 0);
        Height = 34;
        Cursor = new Cursor(StandardCursorType.Hand);
        Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _glyph, _text } };
        Focusable = true;
        Paint();
        PointerEntered += (_, _) => { _hover = true; Paint(); };
        PointerExited += (_, _) => { _hover = _down = false; Paint(); };
        PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _down = true; Paint(); } };
        PointerReleased += (_, e) =>
        {
            var fire = _down && IsEffectivelyEnabled && new Rect(Bounds.Size).Contains(e.GetPosition(this));
            _down = false;
            Paint();
            if (fire) Click?.Invoke(this, EventArgs.Empty);
        };
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && IsEffectivelyEnabled) Click?.Invoke(this, EventArgs.Empty); };
        PropertyChanged += (_, e) => { if (e.Property == IsEnabledProperty) Paint(); };
    }

    public string Text { get => _text.Text ?? ""; set => _text.Text = value; }
    public string Glyph { get => _glyph.Text ?? ""; set { _glyph.Text = value; _glyph.IsVisible = value.Length > 0; } }

    /// <summary>Does what a click does (the "More" menu's items).</summary>
    public void PerformClick() { if (IsEffectivelyEnabled) Click?.Invoke(this, EventArgs.Empty); }

    public Color BaseColor { get => _color; set { _color = value; Paint(); } }

    private bool Secondary => _color == Skin.PanelHi || _color == Skin.Panel;

    private void Paint()
    {
        Color bg, border, fg;
        if (!IsEnabled) (bg, border, fg) = (Skin.Panel, Skin.Border, Skin.Darker(Skin.Muted, .25));
        else if (Secondary)
        {
            bg = _down ? Skin.Panel : _hover ? Skin.Lighter(Skin.PanelHi, .06) : Skin.PanelHi;
            (border, fg) = (_hover ? Skin.Lighter(Skin.Border, .12) : Skin.Border, Skin.Text);
        }
        else
        {
            bg = _down ? Skin.Darker(_color, .12) : _hover ? Skin.Lighter(_color, .12) : _color;
            (border, fg) = (bg, Colors.White);
        }
        Background = Skin.B(bg);
        BorderBrush = Skin.B(border);
        _text.Foreground = Skin.B(fg);
        _glyph.Foreground = Skin.B(fg);
    }
}

/// <summary>A panel with an icon and a title: one feature on a screen.</summary>
public sealed class Card : Border
{
    public StackPanel Body { get; } = new() { Spacing = 4 };
    public string Title { get; }

    /// <param name="plain">No panel and no title: the card's rows straight on the page (a game page's tab).</param>
    public Card(string glyph, string heading, Color? accent = null, bool plain = false)
    {
        Title = heading;
        if (plain)
        {
            Body.Spacing = 6;
            Child = Body;
            return;
        }
        var a = accent ?? Skin.Accent;
        Background = Skin.B(Skin.Panel);
        BorderBrush = Skin.B(Skin.Border);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Margin = new Thickness(6);
        var head = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(18, 14, 18, 8),
            Children = { Skin.Icon(glyph, 16, a == Skin.Accent ? Skin.Gold : a), Skin.H2(heading) },
        };
        Child = new DockPanel
        {
            Children =
            {
                new StackPanel { [DockPanel.DockProperty] = Dock.Top, Children = { head } },
                new ScrollViewer { Content = Body, Padding = new Thickness(18, 0, 18, 14), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            },
        };
    }
}

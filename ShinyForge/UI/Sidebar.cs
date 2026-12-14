using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ShinyForge.UI;

/// <summary>One entry of the sidebar: an icon, a name and an optional count (updates waiting...).</summary>
public sealed class NavItem : Border
{
    private readonly TextBlock _icon, _text;
    private readonly Border _badge;
    private readonly TextBlock _badgeText = new() { FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black };
    private bool _selected, _hover;
    public event Action? Click;

    public NavItem(string glyph, string text)
    {
        _icon = Skin.Icon(glyph, 16, Skin.Muted);
        _text = Skin.T(text, 13.5, Skin.Muted, FontWeight.Medium, false);
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _badge = new Border
        {
            Background = Skin.B(Skin.Gold), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0), MinWidth = 18, Height = 18,
            VerticalAlignment = VerticalAlignment.Center, IsVisible = false, Child = _badgeText,
        };
        _badgeText.HorizontalAlignment = HorizontalAlignment.Center;
        _badgeText.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(this, text);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(_text, 1);
        Grid.SetColumn(_badge, 2);
        grid.Children.Add(_icon);
        grid.Children.Add(_text);
        grid.Children.Add(_badge);
        Child = grid;
        Height = 38;
        Padding = new Thickness(12, 0);
        CornerRadius = new CornerRadius(6);
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = true;
        Paint();
        PointerEntered += (_, _) => { _hover = true; Paint(); };
        PointerExited += (_, _) => { _hover = false; Paint(); };
        PointerReleased += (_, e) => { if (new Rect(Bounds.Size).Contains(e.GetPosition(this))) Click?.Invoke(); };
        KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) Click?.Invoke(); };
    }

    public bool Selected { get => _selected; set { _selected = value; Paint(); } }

    /// <summary>Icons only (a narrow window): the name shows as a tip.</summary>
    public bool Compact
    {
        set
        {
            _text.IsVisible = !value;
            Padding = new Thickness(value ? 10 : 12, 0);
            if (value) _badge.IsVisible = false; else Badge = _count;
        }
    }

    private int _count;

    /// <summary>A count beside the name (0 = none).</summary>
    public int Badge
    {
        set
        {
            _count = value;
            _badgeText.Text = value.ToString();
            _badge.IsVisible = value > 0 && _text.IsVisible;
            _icon.Foreground = Skin.B(value > 0 && !_text.IsVisible ? Skin.Gold : _selected ? Skin.Accent : Skin.Muted);
        }
    }

    private void Paint()
    {
        Background = Skin.B(_selected ? Skin.PanelHi : _hover ? Skin.Lighter(Skin.Panel, .04) : Skin.Panel);
        _text.Foreground = Skin.B(_selected || _hover ? Skin.Text : Skin.Muted);
        _icon.Foreground = Skin.B(_count > 0 && !_text.IsVisible ? Skin.Gold : _selected ? Skin.Accent : _hover ? Skin.Text : Skin.Muted);
    }
}

/// <summary>
/// Tabs across the top of a page. Every tab's content is made once and kept (a tab's timers and running parts carry on
/// while another tab shows); switching only shows another one.
/// </summary>
public sealed class PageTabs : DockPanel
{
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = 26 };
    private readonly Grid _pages = new();
    private readonly List<(Border Head, TextBlock Text, Control Page)> _tabs = new();
    public event Action<int>? Changed;

    public PageTabs()
    {
        var bar = new Border
        {
            BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(28, 0),
            Child = _strip,
        };
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        Children.Add(_pages);
    }

    public int Selected { get; private set; } = -1;

    public void Add(string glyph, string name, Control page)
    {
        var text = Skin.T(name, 13.5, Skin.Muted, FontWeight.SemiBold, false);
        var icon = Skin.Icon(glyph, 14, Skin.Muted);
        var head = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 2), BorderBrush = Brushes.Transparent, Padding = new Thickness(2, 12, 2, 10),
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { icon, text } },
        };
        var index = _tabs.Count;
        head.PointerReleased += (_, _) => Select(index);
        head.PointerEntered += (_, _) => { if (index != Selected) text.Foreground = Skin.B(Skin.Text); };
        head.PointerExited += (_, _) => { if (index != Selected) text.Foreground = Skin.B(Skin.Muted); };
        page.IsVisible = false;
        _tabs.Add((head, text, page));
        _strip.Children.Add(head);
        _pages.Children.Add(page);
    }

    public void Select(int index)
    {
        index = Math.Clamp(index, 0, _tabs.Count - 1);
        for (var i = 0; i < _tabs.Count; i++)
        {
            var (head, text, page) = _tabs[i];
            var on = i == index;
            page.IsVisible = on;
            head.BorderBrush = on ? Skin.B(Skin.Accent) : Brushes.Transparent;
            text.Foreground = Skin.B(on ? Skin.Text : Skin.Muted);
            if (head.Child is StackPanel { Children: [TextBlock icon, ..] }) icon.Foreground = Skin.B(on ? Skin.Accent : Skin.Muted);
        }
        Selected = index;
        Changed?.Invoke(index);
    }
}

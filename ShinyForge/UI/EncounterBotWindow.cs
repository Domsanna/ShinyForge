using System.ComponentModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ShinyForge.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// Every Sys-EncounterBot setting for one bot (what SysBot.exe's settings grid showed): the bot's own options, stop conditions,
/// timings, screen detection and files. Each setting shows Sys-EncounterBot's own description. Saved when the window closes.
/// </summary>
public sealed class EncounterBotSettingsWindow : Window
{
    public EncounterBotSettingsWindow(Game game, PokeRoutineType routine)
    {
        var c = EncounterBotService.Config;
        Title = $"ShinyForge - encounter bot settings ({game.Title})";
        Icon = App.Icon;
        Width = 760; Height = 860;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Skin.B(Skin.Bg);
        var body = new StackPanel { Margin = new Thickness(18), Spacing = 4 };

        var routineName = EncounterBotService.RoutinesFor(game).FirstOrDefault(r => r.Type == routine)?.Title ?? routine.ToString();
        body.Children.Add(Skin.Title(routineName));
        var eggs = EncounterBotService.IsBoxBot(routine);
        body.Children.Add(Skin.MutedText(eggs ? "ShinyForge's own bot. Each setting's description is under it; changes are saved when this window closes."
            : "Sys-EncounterBot's settings for this bot, kept by ShinyForge. Each setting's own description is under it; changes are saved when this window closes."));
        if (!eggs && AppSettings.Current.For(game.Id).StopTargets.Count > 0)
            body.Children.Add(Skin.T("This game has Stop targets in ShinyForge: when the bot starts, the first one fills in the species, form, gender " +
                                     "and shiny stop conditions below.", 13, Skin.Warn));

        object? botSettings = routine switch
        {
            PokeRoutineType.SWSH_EncounterBot => c.SWSH_Encounter,
            PokeRoutineType.SWSH_OverworldScan => c.SWSH_OverworldScan,
            PokeRoutineType.LGPE_EncounterBot => c.LGPE_Encounter,
            PokeRoutineType.LGPE_OverworldScan => c.LGPE_OverworldScan,
            PokeRoutineType.BDSP_RNG => c.BDSP_RNG,
            PokeRoutineType.SWSH_AlcremieBot => c.SWSH_Alcremie,
            PokeRoutineType.SWSH_AlcremieBoard => c.SWSH_AlcremieBoard,
            PokeRoutineType.SWSH_AntiqueDen => c.SWSH_AntiqueDen,
            PokeRoutineType.SV_EggBot => c.SV_Eggs,
            PokeRoutineType.SV_MiniorBot => c.SV_Minior,
            _ when eggs => EncounterBotService.EggSettings(routine),
            _ => null,
        };
        if (botSettings != null) Section(body, routineName + " settings", botSettings);
        if (!eggs)
        {
            Section(body, "Stop conditions", c.StopConditions);
            Section(body, "Timings (extra time for slower Switches)", c.Timings);
        }
        if (!EncounterBotService.IsBoardBot(routine))
        {
        var general = new StackPanel { Spacing = 4 };
        if (eggs) AddProperty(general, c.Timings, typeof(TimingSettings).GetProperty(nameof(TimingSettings.KeypressTime))!, 0);
        var picnic = EncounterBotService.IsPicnicBot(routine);      // never looks for the overworld
        if (!picnic) AddProperty(general, c, typeof(PokeBotHubConfig).GetProperty(nameof(PokeBotHubConfig.ScreenDetection))!, 0);
        if (!picnic) AddProperty(general, c, typeof(PokeBotHubConfig).GetProperty(nameof(PokeBotHubConfig.ConsoleLanguage))!, 0);
        body.Children.Add(Header(picnic ? "Waiting" : eggs ? "Waiting and overworld detection" : "Overworld detection"));
        body.Children.Add(general);
        if (!picnic) Section(body, "Files (encounter log, saved Pokémon)", c.Folder);
        }

        var close = new FancyButton("Save and close", Skin.GlyphCheck, Skin.Accent);
        close.Click += (_, _) => Close();
        var reset = new FancyButton("Reset to defaults", "", Skin.PanelHi);
        reset.Click += async (_, _) =>
        {
            if (!await Dialogs.YesNo(this, "Put every encounter bot setting back to Sys-EncounterBot's defaults?", "Encounter bot")) return;
            ResetObject(c, new PokeBotHubConfig());
            EncounterBotService.Save();
            Content = null;
            Close();
        };
        body.Children.Add(Skin.Wrap(close, reset));
        Content = new ScrollViewer { Content = body };
        Skin.Frame(this, Skin.GlyphSettings, "Encounter bot settings", $"Pokémon {game.Title}  •  saved as you change them");
        Closed += (_, _) => EncounterBotService.Save();
    }

    private static TextBlock Header(string text)
    {
        var h = Skin.H2(text);
        h.Margin = new Thickness(0, 16, 0, 2);
        return h;
    }

    private static void Section(StackPanel body, string title, object settings)
    {
        body.Children.Add(Header(title));
        var panel = new StackPanel { Spacing = 4 };
        AddObject(panel, settings, 0);
        body.Children.Add(new Border { Background = Skin.B(Skin.Panel), BorderBrush = Skin.B(Skin.Border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), Child = panel });
    }

    private static void AddObject(StackPanel panel, object obj, int depth)
    {
        foreach (var p in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || !p.CanRead) continue;
            if (p.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false }) continue;
            AddProperty(panel, obj, p, depth);
        }
    }

    /// <summary>"ExtraTimeLoadGame" -> "Extra Time Load Game", "Dogs_or_Calyrex" -> "Dogs or Calyrex".</summary>
    private static string Nice(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name.Replace('_', ' '), "(?<=[a-z0-9])(?=[A-Z])", " ").Replace("  ", " ");

    private static void AddProperty(StackPanel panel, object obj, PropertyInfo p, int depth)
    {
        var t = p.PropertyType;
        var under = Nullable.GetUnderlyingType(t);
        var desc = p.GetCustomAttribute<DescriptionAttribute>()?.Description;
        var label = Skin.T(Nice(p.Name), 13, Skin.Text, FontWeight.SemiBold, wrap: false);
        label.Margin = new Thickness(depth * 16, 6, 0, 0);

        // a group of settings (Max Lair settings, fossil settings, the RNG's generator...)
        if (t.IsClass && t != typeof(string))
        {
            if (p.GetValue(obj) is not { } inner) return;
            var h = Skin.T(Nice(p.Name), 14, Skin.Accent2, FontWeight.SemiBold, wrap: false);
            h.Margin = new Thickness(depth * 16, 10, 0, 0);
            panel.Children.Add(h);
            AddObject(panel, inner, depth + 1);
            return;
        }
        if (!p.CanWrite) return;

        Control editor;
        if (t == typeof(bool))
        {
            var cb = new CheckBox { IsChecked = (bool)p.GetValue(obj)!, Content = label };
            cb.IsCheckedChanged += (_, _) => p.SetValue(obj, cb.IsChecked == true);
            cb.Margin = new Thickness(depth * 16, 4, 0, 0);
            panel.Children.Add(cb);
            AddDescription(panel, desc, depth);
            return;
        }
        if ((under ?? t).IsEnum)
        {
            var et = under ?? t;
            var names = Enum.GetNames(et).ToList();
            if (under != null) names.Insert(0, "(not set)");
            var current = p.GetValue(obj);
            var box = new ComboBox
            {
                ItemsSource = names, Width = 300, MaxDropDownHeight = 420,
                SelectedItem = current == null ? names[0] : Enum.GetName(et, current) ?? current.ToString(),
            };
            if (box.SelectedItem == null) box.SelectedIndex = 0;
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not string n) return;
                p.SetValue(obj, n == "(not set)" ? null : Enum.Parse(et, n));
            };
            editor = box;
        }
        else if ((under ?? t) == typeof(string))
        {
            var tb = Skin.Input((string?)p.GetValue(obj) ?? "", 380);
            tb.TextChanged += (_, _) => p.SetValue(obj, tb.Text ?? "");
            editor = tb;
        }
        else if (IsNumber(under ?? t))
        {
            var nt = under ?? t;
            var v = p.GetValue(obj);
            var tb = Skin.Input(v?.ToString() ?? "", 160);
            if (under != null) tb.PlaceholderText = "empty = any";
            tb.TextChanged += (_, _) =>
            {
                var text = (tb.Text ?? "").Trim();
                if (text.Length == 0 && under != null) { p.SetValue(obj, null); tb.Foreground = Skin.B(Skin.Text); return; }
                try { p.SetValue(obj, Convert.ChangeType(text, nt, System.Globalization.CultureInfo.InvariantCulture)); tb.Foreground = Skin.B(Skin.Text); }
                catch { tb.Foreground = Skin.B(Skin.Bad); } // not a number (yet): kept as it was
            };
            editor = tb;
        }
        else return;

        editor.Margin = new Thickness(depth * 16, 2, 0, 0);
        editor.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(label);
        panel.Children.Add(editor);
        AddDescription(panel, desc, depth);
    }

    private static bool IsNumber(Type t) => t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(ulong) ||
                                            t == typeof(short) || t == typeof(ushort) || t == typeof(byte) || t == typeof(double) || t == typeof(float);

    private static void AddDescription(StackPanel panel, string? desc, int depth)
    {
        if (string.IsNullOrWhiteSpace(desc)) return;
        var d = Skin.Small(desc);
        d.Margin = new Thickness(depth * 16, 0, 0, 2);
        panel.Children.Add(d);
    }

    /// <summary>Copies every setting of <paramref name="from"/> into <paramref name="to"/> (nested groups too).</summary>
    private static void ResetObject(object to, object from)
    {
        foreach (var p in to.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
            var t = p.PropertyType;
            if (t.IsClass && t != typeof(string))
            {
                if (p.GetValue(to) is { } a && p.GetValue(from) is { } b) ResetObject(a, b);
            }
            else if (p.CanWrite) p.SetValue(to, p.GetValue(from));
        }
    }
}

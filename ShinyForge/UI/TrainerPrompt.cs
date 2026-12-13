using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// Asked at the start of every Pokémon inspection: the player's trainer name (OT) in the game, pre-filled with the one typed
/// last. Pokémon with that OT are marked as the player's own in the Collection Tracker; a name not used for the game before is
/// another player / save file, whose Pokémon get their own folder.
/// </summary>
public sealed class TrainerPrompt : Window
{
    private readonly TextBox _name;
    private string? _result;

    private TrainerPrompt(Game game)
    {
        Title = "ShinyForge - Trainer name";
        Icon = App.Icon;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Skin.B(Skin.Panel);
        var known = InspectedTracker.Trainers(game);
        _name = Skin.Input(InspectedTracker.CurrentTrainer(game) ?? "", 260);
        _name.FontSize = 17;
        _name.MaxLength = 24;
        var ok = new FancyButton("Continue", Skin.GlyphCheck, Skin.Accent);
        var cancel = new FancyButton("Cancel", "", Skin.PanelHi);
        var stack = new StackPanel { Margin = new Thickness(22, 18), Spacing = 10 };
        stack.Children.Add(Skin.H2($"What's your trainer name in {game.Title}?"));
        stack.Children.Add(Skin.Small("Type it exactly as the game shows it (capitals count). Pokémon with this original trainer (OT) are marked " +
                                      "as caught by you (OT = Y) in the Collection Tracker; the others still count as found (In Box = Y, OT = N). " +
                                      "DexTracker keeps every Pokémon whatever its OT.\n" +
                                      "A name you haven't used for this game before is taken as another player or save file: its Pokémon go in a " +
                                      "folder of their own inside Inspected Pokémon."));
        if (known.Count > 0) stack.Children.Add(Skin.Small("Used for this game so far: " + string.Join(", ", known)));
        stack.Children.Add(_name);
        stack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        Content = stack;
        async void Accept()
        {
            var name = (_name.Text ?? "").Trim();
            if (name.Length == 0)
            {
                await Dialogs.Info(this, "Type your trainer name (the OT shown on your trainer card in the game).", Title!);
                return;
            }
            if (!known.Contains(name) && known.Count > 0 &&
                await Dialogs.Show(this, $"\"{name}\" hasn't been used for {game.Title} before - ShinyForge takes it as another player or save file, " +
                                         $"and keeps its Pokémon in a folder of their own.\n\nPrevious name{(known.Count > 1 ? "s" : "")}: {string.Join(", ", known)}",
                                   Title!, "Use the new name", "Go back") != "Use the new name")
                return;
            _result = name;
            Close();
        }
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => Close();
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Accept(); };
        Opened += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }

    /// <summary>Asks the trainer name and remembers it for the game; null if cancelled.</summary>
    public static async Task<string?> Ask(Control? owner, Game game)
    {
        var w = new TrainerPrompt(game);
        if (Dialogs.Owner(owner) is { } o) await w.ShowDialog(o);
        if (w._result != null) InspectedTracker.UseTrainer(game, w._result);
        return w._result;
    }
}

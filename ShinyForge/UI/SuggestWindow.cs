using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ShinyForge.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// "Suggest a feature": what the user types becomes a GitHub issue titled "[Feature suggestion] ...", the title ShinyForge's
/// scheduled issue check looks for. Only the typed text and ShinyForge's version are sent, and the window says so.
/// </summary>
public sealed class SuggestWindow : Window
{
    public SuggestWindow(string text = "")
    {
        Title = "Suggest a feature";
        Width = 620; Height = 460; MinWidth = 460; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Skin.B(Skin.Panel); ShowInTaskbar = false; Icon = App.Icon;

        var idea = new TextBox
        {
            Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 2500, FontSize = 13.5,
            PlaceholderText = "For example: which game or console it's for, and what ShinyForge should do there.",
            Background = Skin.B(Skin.PanelHi), Foreground = Skin.B(Skin.Text), BorderBrush = Skin.B(Skin.Border), VerticalContentAlignment = VerticalAlignment.Top,
        };
        var about = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 12), Children = { Skin.H2("What would you like ShinyForge to do?"), Skin.Small("Put the idea in a few words on the first line: that becomes the title.") } };
        var notice = Skin.Small($"Sent: your text and \"ShinyForge {AppInfo.Display}\", nothing else. Suggestions are public on GitHub, so leave out personal details. " +
                                "If the GitHub CLI is signed in on this PC, it's posted from your GitHub account right away. Otherwise GitHub opens in your browser, and you " +
                                "press \"Create\" there (a free account is needed).");
        notice.Margin = new Thickness(0, 12, 0, 0);

        var send = new FancyButton("Send to GitHub", "", Skin.Accent) { IsEnabled = !string.IsNullOrWhiteSpace(text) };
        var cancel = new FancyButton("Cancel", "", Skin.PanelHi);
        idea.TextChanged += (_, _) => send.IsEnabled = !string.IsNullOrWhiteSpace(idea.Text);
        cancel.Click += (_, _) => Close();
        send.Click += async (_, _) =>
        {
            send.IsEnabled = idea.IsEnabled = false;
            try
            {
                var (title, body) = ErrorDoctor.PrepareSuggestion(idea.Text ?? "");
                var (filed, url) = await Task.Run(() => ErrorDoctor.SendReport(title, body));
                await Dialogs.Info(this, filed
                    ? $"Thank you! Your suggestion is on GitHub:\n{url}"
                    : "GitHub's \"New issue\" page opened in your browser with your suggestion filled in. Press \"Create\" there to send it. Thank you!", "Suggest a feature");
                Close();
            }
            catch (Exception e)
            {
                await Dialogs.Info(this, $"The suggestion couldn't be sent: {e.Message}\n\nYour text is still here, so you can try again.", "Suggest a feature");
                send.IsEnabled = idea.IsEnabled = true;
            }
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0), Children = { send, cancel },
        };
        DockPanel.SetDock(about, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(notice, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(22, 20, 22, 18), Children = { about, buttons, notice, idea } };
        Opened += (_, _) => idea.Focus();
    }
}

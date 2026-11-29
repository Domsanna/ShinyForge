using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// The Python hunter's display inside ShinyForge: its live text output, the picture it sees (vision mode) and the keep hunting /
/// stop question it asks after a find. Everything is read from files in the bot folder, so a hunt that kept running while
/// ShinyForge was closed shows up again when ShinyForge comes back.
/// </summary>
public sealed class HunterOutputView : DockPanel
{
    private const int MaxChars = 200_000, AttachBytes = 64 * 1024, ReadBytes = 256 * 1024;

    private readonly TextBox _text = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
        FontSize = 12, Background = Skin.B(Skin.PanelHi), Foreground = Skin.B(Skin.Text), BorderBrush = Skin.B(Skin.Border),
    };
    private readonly Image _picture = new() { Width = 384, Stretch = Stretch.Uniform, IsVisible = false, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Border _question;
    private readonly CheckBox _follow = Skin.Check("Follow new output", true);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly StringBuilder _held = new();
    private readonly StringBuilder _shown = new();
    private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
    private long _offset = -1;
    private int _run = -1;
    private DateTime _pictureTime;

    public HunterOutputView()
    {
        _follow.IsCheckedChanged += (_, _) =>
        {
            if (_follow.IsChecked != true || _held.Length == 0) return;
            var waiting = _held.ToString();
            _held.Clear();
            Append(waiting);
        };
        _question = BuildQuestion();
        SetDock(_question, Dock.Top);
        SetDock(_follow, Dock.Bottom);
        SetDock(_picture, Dock.Right);
        Children.Add(_question);
        Children.Add(_follow);
        Children.Add(_picture);
        Children.Add(_text);
        _timer.Tick += (_, _) => Tick();
        AttachedToVisualTree += (_, _) => { if (App.ScreenshotDir == null) _timer.Start(); };
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private Border BuildQuestion()
    {
        var keep = new FancyButton("Keep hunting", Skin.GlyphPlay, Skin.Accent);
        var stop = new FancyButton("Stop hunter", Skin.GlyphStop, Skin.StopRed);
        var text = Skin.T("The hunter found something and stopped pressing buttons. Take over with your controller.", 13);
        text.VerticalAlignment = VerticalAlignment.Center;
        var bar = new Border
        {
            Background = Skin.B(Skin.PanelHi), Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6), IsVisible = false, CornerRadius = new CornerRadius(6),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { keep, stop, text } },
        };
        keep.Click += async (_, _) =>
        {
            // one click must not reset the game on a Pokémon that hasn't been caught
            if (!await Dialogs.YesNo(this, "Keep hunting now? The hunter may reset the game, so anything you haven't caught and saved will be lost.", "Keep hunting")) return;
            bar.IsVisible = false;
            HuntService.AnswerHunter(keepHunting: true);
        };
        stop.Click += (_, _) =>
        {
            bar.IsVisible = false;
            HuntService.AnswerHunter(keepHunting: false);
        };
        return bar;
    }

    private void Tick()
    {
        ReadNewOutput();
        _question.IsVisible = HuntService.IsWaitingForAnswer;
        ShowPicture();
    }

    private void ReadNewOutput()
    {
        if (HuntService.ConsoleLogPath is not { } path || !File.Exists(path)) return;
        if (_run != HuntService.ConsoleRun)
        {
            _run = HuntService.ConsoleRun; // a new hunt started a new log
            Restart();
        }
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < _offset) Restart();
            var start = _offset < 0 ? Math.Max(0, fs.Length - AttachBytes) : _offset;
            var startsMidLine = _offset < 0 && start > 0;
            _offset = start;
            if (start >= fs.Length) return;
            fs.Seek(start, SeekOrigin.Begin);
            var bytes = new byte[Math.Min(fs.Length - start, ReadBytes)];
            var count = fs.Read(bytes, 0, bytes.Length);
            _offset = start + count;
            var chars = new char[_decoder.GetCharCount(bytes, 0, count)];
            var text = new string(chars, 0, _decoder.GetChars(bytes, 0, count, chars, 0));
            if (startsMidLine && text.IndexOf('\n') is >= 0 and var lineEnd) text = text[(lineEnd + 1)..];
            Append(text.Replace("\r", ""));
        }
        catch (IOException) { /* the log is being replaced: read it on the next tick */ }
        catch (UnauthorizedAccessException) { }
    }

    private void Restart()
    {
        _offset = -1;
        _decoder.Reset();
        _held.Clear();
        _shown.Clear();
        _text.Text = "";
    }

    private void Append(string text)
    {
        if (text.Length == 0) return;
        if (_follow.IsChecked != true)
        {
            _held.Append(text);
            if (_held.Length > MaxChars) _held.Remove(0, _held.Length - MaxChars);
            return;
        }
        _shown.Append(text);
        if (_shown.Length > MaxChars) _shown.Remove(0, _shown.Length - MaxChars / 2);
        _text.Text = _shown.ToString();
        _text.CaretIndex = _text.Text.Length; // scrolls to the newest line
    }

    private void ShowPicture()
    {
        if (HuntService.PreviewPath is not { } path || !File.Exists(path))
        {
            if (!_picture.IsVisible) return;
            _picture.IsVisible = false;
            (_picture.Source as IDisposable)?.Dispose();
            _picture.Source = null;
            _pictureTime = default;
            return;
        }
        try
        {
            var written = File.GetLastWriteTimeUtc(path);
            if (written == _pictureTime) return;
            var old = _picture.Source as IDisposable;
            _picture.Source = new Bitmap(new MemoryStream(File.ReadAllBytes(path)));
            old?.Dispose();
            _picture.IsVisible = true;
            _pictureTime = written;
        }
        catch (IOException) { /* the bot is replacing the picture: the next tick shows the new one */ }
        catch (UnauthorizedAccessException) { }
        catch (Exception) { /* not a whole picture yet */ }
    }
}

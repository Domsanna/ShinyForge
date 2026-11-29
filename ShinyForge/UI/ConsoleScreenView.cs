using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>
/// A console's screen, live, from its capture card (about 10 pictures a second). It shares the card's one reader
/// (<see cref="CaptureCard"/>) with the HOME sorter and screenshots, so watching never blocks them. Starts when it appears,
/// lets go of the card when it's removed. Click it to try again after a problem (e.g. Streamlabs had the card).
/// </summary>
public sealed class ConsoleScreenView : Border
{
    private readonly Image _picture = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _message = new()
    {
        Foreground = Skin.B(Skin.Muted), FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20),
    };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Func<string?> _device;
    private CaptureCard? _cam;
    private DateTime _shown;
    private bool _starting;
    private int _waits;
    private bool _attached;

    /// <param name="device">Which card to show (looked up each time it starts), e.g. <see cref="CaptureCard.HomeDevice"/>.</param>
    public ConsoleScreenView(Func<string?> device)
    {
        _device = device;
        Background = Brushes.Black;
        CornerRadius = new CornerRadius(8);
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        Child = new Grid { Children = { _picture, _message } };
        _tick.Tick += (_, _) => Refresh();
        PointerPressed += (_, _) => Restart();
        AttachedToVisualTree += (_, _) => { _attached = true; Begin(); };
        DetachedFromVisualTree += (_, _) => { _attached = false; Stop(); };
    }

    private void Restart()
    {
        if (_cam != null && !_cam.Stopped && !_message.IsVisible) return;
        Stop();
        Begin();
    }

    private void Begin()
    {
        if (_cam != null || _starting || App.ScreenshotDir != null) { if (App.ScreenshotDir != null) Say("Live picture from the capture card."); return; }
        _starting = true;
        _waits = 0;
        Say("Starting the capture card...");
        Task.Run(() =>
        {
            try
            {
                var device = _device();
                return device == null ? (null, "No capture card was found.") : (CaptureCard.Open(device), (string?)null);
            }
            catch (Exception e) { return ((CaptureCard?)null, e.Message); }
        }).ContinueWith(t =>
        {
            _starting = false;
            var (cam, error) = t.Result;
            if (!_attached) { cam?.Dispose(); return; }
            if (cam == null) { Say(error + "\n\nClick to try again."); return; }
            _cam = cam;
            _tick.Start();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void Refresh()
    {
        if (_cam == null) return;
        if (_cam.Stopped)
        {
            var why = _cam.NoPictureReason();
            Stop();
            Say(why + "\n\nClick to try again.");
            return;
        }
        var at = _cam.LastAt;
        if (at == _shown)
        {
            if (++_waits == 150 && _shown == default) Say(_cam.NoPictureReason()); // nothing for 15 s
            return;
        }
        if (_cam.LastJpeg() is not { } jpg) return;
        try
        {
            var old = _picture.Source as IDisposable;
            _picture.Source = new Bitmap(new MemoryStream(jpg));
            old?.Dispose();
            _shown = at;
            _message.IsVisible = false;
        }
        catch (Exception) { } // a broken picture: skip it
    }

    private void Say(string text)
    {
        _message.Text = text;
        _message.IsVisible = true;
    }

    private void Stop()
    {
        _tick.Stop();
        _cam?.Dispose(); // shared: the card stays open while the sorter still uses it
        _cam = null;
        _shown = default;
    }
}

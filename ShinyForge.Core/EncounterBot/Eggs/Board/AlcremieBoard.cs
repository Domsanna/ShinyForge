using ShinyForge.Core;
using ShinyForge.Services;
using ShinyForge.Services.HomeSorter;
using Pad = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.EncounterBot;

/// <summary>Connects the board bot to its hardware: the controller board and the capture card.</summary>
public static class AlcremieBoard
{
    /// <summary>The whole run, with the board and the card opened and closed around it. Returns the summary.</summary>
    public static string Run(AlcremieBoardSettings settings, Action<string> log, CancellationToken token)
    {
        if (!TextRecognition.Available) throw new EggStopException("This bot reads the Switch's screen with Windows' text recognition, so it only runs on Windows.");
        var device = settings.CaptureCard.Length > 0 ? settings.CaptureCard : CaptureCard.Switch1Device() ??
                     throw new IOException("No capture card was found. Plug in the one that shows the Switch, or enter its name in Bot settings.");
        if (!ConsoleKeepAwake.BoardGate.Wait(TimeSpan.FromSeconds(15), token)) throw new IOException("The controller board is busy (the HOME sorter or the turbo button is using it). Stop that first.");
        try
        {
            using var board = TurboService.ConnectBoard(settings.ComPort, token);
            log($"Controller board: {board.DeviceName}.");
            for (var i = 0; board.ConsoleConnected() == false; i++)
            {
                if (i == 10) throw new IOException(board.ConsoleProblem ?? "The board works, but the Switch isn't talking to it. Plug the board's other USB port into the dock, and wake the console.");
                if (token.WaitHandle.WaitOne(500)) token.ThrowIfCancellationRequested();
            }
            var card = CaptureCard.Open(device);
            try
            {
            log($"Capture card: {device}.");
            if (card.Grab(250, 15000) == null) throw new IOException(card.NoPictureReason());
            // a picture taken after the last press did its work: the card is a moment behind
            RgbImage Look()
            {
                if (card.Grab(200) is { } picture) return picture;
                // a run takes hours: when the card's reader ended, it's opened again
                for (var i = 0; i < 3; i++)
                {
                    token.ThrowIfCancellationRequested();
                    log("No picture from the capture card. Opening it again.");
                    card.Dispose();
                    card = CaptureCard.Open(device);
                    if (card.Grab(250, 15000) is { } again) return again;
                }
                throw new IOException(card.NoPictureReason());
            }
            return new AlcremieBoardRun(new SwShVision(Look), new BoardPad(board), settings, log, token).Run();
            }
            finally { card.Dispose(); }
        }
        finally { ConsoleKeepAwake.BoardGate.Release(); }
    }
}

/// <summary>The board as the bot's controller.</summary>
public sealed class BoardPad(PaBotBase2 board) : ISwShPad
{
    private static Pad Of(SwitchButton b) => b switch
    {
        SwitchButton.A => Pad.A, SwitchButton.B => Pad.B, SwitchButton.X => Pad.X, SwitchButton.Y => Pad.Y,
        SwitchButton.L => Pad.L, SwitchButton.R => Pad.R, SwitchButton.PLUS => Pad.Plus, SwitchButton.HOME => Pad.Home,
        SwitchButton.DUP => Pad.Up, SwitchButton.DDOWN => Pad.Down, SwitchButton.DLEFT => Pad.Left, SwitchButton.DRIGHT => Pad.Right,
        _ => throw new ArgumentOutOfRangeException(nameof(b), b.ToString()),
    };

    public void Press(SwitchButton button, int waitMs, int holdMs = 100) => board.Press(Of(button), holdMs, waitMs);

    /// <summary>From the top; to the right is clockwise. The positions are queued on the board, which keeps the time itself.</summary>
    public void Spin(bool clockwise, int ms)
    {
        const int steps = 12, stepMs = 50;
        for (var i = 0; i < ms / stepMs; i++)
        {
            var (x, y) = Position(i % steps, steps, clockwise);
            board.QueueLeftStick(x, y, stepMs);
        }
        board.WaitFor(board.Queue(Pad.None, 100));
    }

    internal static (int X, int Y) Position(int step, int steps, bool clockwise)
    {
        var a = 2 * Math.PI * step / steps * (clockwise ? 1 : -1);
        return (0x800 + (int)(0x7F0 * Math.Sin(a)), 0x800 + (int)(0x7F0 * Math.Cos(a)));
    }
}

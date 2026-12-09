using System.Text.Json;
using ShinyForge.Core;
using Btn = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services.HomeSorter;

/// <summary>The HOME sorter: grabbing the screen and pressing buttons.</summary>
public sealed partial class HomeSorterRunner
{
    private RgbImage? Frame(int extraDelay = 0) => _cam.Grab(_o.VideoDelayMs + extraDelay);

    private void Press(Btn b, int after = -1)
    {
        try { _pad.Press(b, 80, after < 0 ? _o.GameDelayMs : after); }
        catch (Exception e) when (e is TimeoutException or IOException && !_ct.IsCancellationRequested)
        {
            // the board stopped answering (a USB hiccup): connect again and press once more. Positions are checked on
            // screen afterwards (box counter, cursor, the Pokémon in the info bar), so a press that did happen is caught.
            _log($"  the controller board stopped answering ({e.Message}) - connecting to it again...");
            try { _pad?.Dispose(); } catch { }
            _pad = null!;
            Thread.Sleep(2000);
            ReconnectBoard();
            _pad.Press(b, 80, after < 0 ? _o.GameDelayMs : after);
        }
    }

    /// <summary>Opens the board again on the same port (after it stopped answering), up to 3 tries.</summary>
    private void ReconnectBoard()
    {
        Exception? last = null;
        for (var i = 0; i < 3; i++)
        {
            try
            {
                _pad = PaBotBase2.Connect(_o.ComPort, _log);
                _log($"  connected again: {_pad.DeviceName} on {_o.ComPort}.");
                _pad.Press(Btn.None, 50, 200);
                return;
            }
            catch (Exception e) { last = e; _log($"  {_o.ComPort}: {e.Message}"); Thread.Sleep(3000); }
        }
        throw new IOException("The controller board stopped answering and couldn't be connected again: " + last?.Message, last);
    }

    private RgbImage Need(Func<RgbImage, bool> test, string what, int tries = 8)
    {
        for (var i = 0; i < tries; i++)
        {
            _ct.ThrowIfCancellationRequested();
            if (Frame() is { } f && test(f)) return f;
            Thread.Sleep(120);
        }
        throw Fail($"{what} didn't show up on the capture card.");
    }

    private Exception Fail(string why)
    {
        try
        {
            if (_cam?.LastJpeg() is { } jpg)
            {
                var file = Path.Combine(OutputDir, $"problem {DateTime.Now:yyyy-MM-dd HH-mm-ss}.jpg");
                File.WriteAllBytes(file, jpg);
                why += $" (screenshot: {file})";
            }
        }
        catch { }
        return new InvalidOperationException(why);
    }

    /// <summary>B until the box view shows (Pokémon Automation's exit_menus; B only ever closes things in HOME's boxes).</summary>
    private void ExitMenus()
    {
        var nudges = 0;
        for (var i = 0; i < 20; i++)
        {
            var f = Frame();
            if (f != null && HomeVision.IsBoxView(f) && !HomeVision.IsSummary(f) && !HomeVision.IsMonMenu(f)) return;
            // the console's HOME Menu with Pokémon HOME suspended (after the console dimmed, verified live): A = Continue
            if (f != null && HomeVision.IsConsoleMenu(f))
            {
                _log("The console is on its HOME Menu with Pokémon HOME suspended - pressing A (Continue) to go back into it.");
                Press(Btn.A, 3000);
                continue;
            }
            // HOME's Main Menu: POKÉMON leads to "Select a game to connect" (verified live), so no button press gets safely
            // to the boxes from here - and more B presses would only back out of HOME. Stop with what to do.
            if (f != null && HomeVision.IsHomeMainMenu(f))
                throw Fail("Pokémon HOME is on its Main Menu, not the boxes. Open the HOME boxes (the screen with \"1/300\" under the box), then press Start again.");
            // a dimmed screen (no input for a while) can't be read: the keep-awake right-stick nudge wakes it and changes
            // nothing in HOME. Only a few times - then the usual B presses
            if (f != null && HomeVision.IsDimmed(f) && nudges < 3)
            {
                if (nudges++ == 0) _log("The console's screen is dimmed - waking it with a small right-stick nudge.");
                _pad.Hold(Btn.None, 60, 0x800 + 0x380, 0x800);
                Thread.Sleep(800);
                continue;
            }
            Press(Btn.B, 250);
        }
        throw Fail("HOME's box view wasn't found. Open Pokémon HOME, go to Pokémon (the boxes), and start again.");
    }

    /// <summary>Normal selection mode (red cursor). ZL cycles normal → relocate → multi, ZR the other way.</summary>
    private void NormalMode()
    {
        var misses = 0;
        for (var i = 0; i < 10; i++)
        {
            var f = Frame();
            // a box-name run leaves the cursor on the name (orange pill, live 2026-12-08): step into the grid first - the mode
            // can only be told from the arrow over a slot
            if (f != null && HomeVision.CursorOnBoxName(f) && i < 3)
            {
                Press(Btn.Down, 400);
                _cursor = (_cursor.Box, -1, -1);
                continue;
            }
            var c = f == null ? null : HomeVision.FindCursor(f);
            if (c == null)
            {
                // the cursor may be on the box name (Down steps into the grid), or HOME is in a mode whose cursor isn't the
                // red arrow (the green multi-select one, verified live): ZL cycles to the next mode
                if (misses++ % 2 == 0) Press(Btn.Down);
                else { _log("The red box cursor isn't showing - switching HOME's selection mode (ZL)."); Press(Btn.ZL, 400); }
                continue;
            }
            if (c.Value.Mode == "normal") return;
            if (c.Value.Mode == "glove")
            {
                // a Pokémon is still carried (a run stopped in the middle of a swap): B puts it back where it was picked up,
                // which is where ShinyForge's memory has it (a swap is only remembered once it's finished)
                _log("A Pokémon was still being carried from a stopped swap - B puts it back where it was picked up.");
                Press(Btn.B, _o.GameDelayMs + 400);
                continue;
            }
            Press(c.Value.Mode == "relocate" ? Btn.ZR : Btn.ZL, 300);
        }
        throw Fail("The box cursor (red arrow) wasn't found.");
    }

    /// <summary>Where the glove (carried Pokémon) is, from up to 3 pictures; null when it can't be seen.</summary>
    private (int Row, int Col)? GloveAt()
    {
        for (var i = 0; i < 3; i++)
            if (Frame(i * 120) is { } f && HomeVision.FindGlove(f) is { } g) return g;
        return null;
    }

    /// <summary>After a failed swap: if a Pokémon is still carried, B puts it back, so HOME matches what's remembered.</summary>
    private void PutBackCarried()
    {
        try
        {
            if (_pad == null || Frame() is not { } f || HomeVision.FindGlove(f) == null) return;
            _log("Putting the carried Pokémon back where it was picked up (B).");
            Press(Btn.B, _o.GameDelayMs + 400);
        }
        catch (Exception e) { _log("  couldn't put it back: " + e.Message); }
    }

    /// <summary>
    /// The box HOME shows. Once ShinyForge has found it, every L / R press is checked on screen and counted, and that count
    /// is trusted over the text reader (which can misread the first digit); a confident reading that disagrees stops the run.
    /// </summary>
    /// <summary>The box counter, read the same twice in a row (null when it can't be read).</summary>
    private int? CounterSure()
    {
        int? last = null;
        for (var i = 0; i < 10; i++)
        {
            if (Frame(i == 0 ? 0 : 150) is { } f && HomeVision.ReadBoxCounter(f) is { } c)
            {
                HomeSortPlanner.Boxes = c.Total;
                if (last == c.Box) return c.Box;
                last = c.Box;
            }
        }
        return null;
    }

    private int CurrentBox()
    {
        for (var i = 0; i < 4; i++)
            if (Frame() is { } f && HomeVision.ReadBoxCounter(f) is { } c)
            {
                HomeSortPlanner.Boxes = c.Total;
                if (_cursor.Box >= 0 && c.Box != _cursor.Box)
                {
                    // only believe a different number when a second picture says the same
                    if (Frame(200) is not { } f2 || HomeVision.ReadBoxCounter(f2) is not { } c2 || c2.Box != c.Box) return _cursor.Box;
                    _log($"  HOME's counter shows box {c.Box + 1} (twice), ShinyForge had counted box {_cursor.Box + 1} - going by the counter.");
                }
                _cursor = (c.Box, _cursor.Row, _cursor.Col);
                return c.Box;
            }
        if (_cursor.Box >= 0) return _cursor.Box;
        throw Fail("The box number under the box (like 12/300) couldn't be read - is HOME on the Pokémon boxes?");
    }

    /// <summary>
    /// L / R one box at a time; each press must visibly change the counter / box name (a dropped press is pressed again)
    /// and is counted. The counter is read back at the end.
    /// </summary>
    private void GoToBox(int box)
    {
        for (var round = 0; round < 6; round++)
        {
            var now = CurrentBox();
            if (now == box) return;
            // the shorter way round: HOME's boxes wrap (L on box 1 goes to the last box)
            var total = HomeSortPlanner.Boxes;
            var forward = ((box - now) % total + total) % total;
            var dir = forward <= total - forward ? Btn.R : Btn.L;
            var steps = Math.Min(forward, total - forward);
            _log($"  box {now + 1} -> {box + 1}: {steps} x {(dir == Btn.R ? "R" : "L")}");
            if (!_slowBoxes && steps > 2)
            {
                // quick: press L / R in a row (about 0.3 s a box instead of 2 s), then read the counter once and fix any
                // missed press on the next round. If HOME misses many quick presses, go back to one box at a time.
                for (var i = 0; i < steps; i++) Press(dir, FastBoxMs);
                Thread.Sleep(700); // the last box slides in
                // only a counter read twice the same counts here - never the count of presses
                if (CounterSure() is not { } seen)
                {
                    _slowBoxes = true;
                    _log("  the box counter couldn't be read after the quick presses - going one box at a time from here on.");
                    throw Fail($"The box number couldn't be read after moving towards box {box + 1}.");
                }
                _cursor = (seen, _cursor.Row, _cursor.Col);
                if (seen == box) return;
                var left = Math.Min(((box - seen) % total + total) % total, ((seen - box) % total + total) % total);
                if (left > steps / 2)
                {
                    _slowBoxes = true;
                    _log($"  HOME missed most of the quick presses (now box {seen + 1}) - going one box at a time from here on.");
                }
                continue;
            }
            while (now != box)
            {
                var before = Frame() is { } f0 ? HomeVision.CounterPrint(f0) : null;
                var moved = false;
                for (var tries = 0; tries < 3 && !moved; tries++)
                {
                    Press(dir, _o.GameDelayMs + 240);
                    // HOME slides the next box in: give it up to 2 s before deciding the press didn't register
                    var until = DateTime.UtcNow.AddSeconds(2);
                    while (!moved && DateTime.UtcNow < until)
                    {
                        moved = before == null || Frame() is not { } f1 || HomeVision.CounterChanged(before, HomeVision.CounterPrint(f1));
                        if (!moved) Thread.Sleep(80);
                    }
                    if (!moved) _log("  the box didn't change - pressing again");
                }
                if (!moved) throw Fail($"HOME doesn't change boxes (going to box {box + 1}).");
                now = ((now + (dir == Btn.R ? 1 : -1)) % total + total) % total;
                _cursor = (now, _cursor.Row, _cursor.Col);
            }
            // read back: a confident counter that disagrees wins, and the loop goes the rest of the way
        }
        if (CurrentBox() != box) throw Fail($"Couldn't get to box {box + 1}.");
    }

    /// <summary>Moves the cursor inside the box, checking where it really is first and after.</summary>
    private void GoToSlot(int row, int col)
    {
        for (var attempt = 0; ; attempt++)
        {
            var f = Frame();
            var c = f == null ? null : HomeVision.FindCursor(f);
            // while a Pokémon is picked up (after the first Y) the arrow looks different: go by the tracked position then
            if (c == null && _cursor.Row >= 0) c = (_cursor.Row, _cursor.Col, "tracked");
            if (c == null)
            {
                if (attempt >= 3) break;
                Press(Btn.Down); // off the grid (box name): step back in
                continue;
            }
            var (r, k, _) = c.Value;
            if (r == row && k == col) { _cursor = (_cursor.Box, row, col); return; }
            if (attempt >= 4) break;
            // rows: straight, or through the box name / bottom row when going between the first and last row (PA)
            if ((r == 0 && row == 4) || (r == 4 && row == 0))
                for (var i = 0; i < 3; i++) Press(r == 0 ? Btn.Up : Btn.Down);
            else
                for (var i = 0; i < Math.Abs(row - r); i++) Press(row > r ? Btn.Down : Btn.Up);
            var d = col - k;
            if (Math.Abs(d) <= 3) for (var i = 0; i < Math.Abs(d); i++) Press(d > 0 ? Btn.Right : Btn.Left);
            else for (var i = 0; i < Slot.Cols - Math.Abs(d); i++) Press(d > 0 ? Btn.Left : Btn.Right);
            _cursor = (_cursor.Box, row, col);
        }
        // last resort: up to the box name (a fixed place), down into row 1, and go from there
        for (var i = 0; i < 7; i++)
        {
            if (Frame() is { } fa && HomeVision.CursorOnBoxName(fa)) break;
            Press(Btn.Up);
        }
        Press(Btn.Down);
        var fb = Frame();
        var start = fb == null ? null : HomeVision.FindCursor(fb);
        var (r0, c0) = start is { } st ? (st.Row, st.Col) : (0, 0);
        for (var i = 0; i < Math.Abs(row - r0); i++) Press(row > r0 ? Btn.Down : Btn.Up);
        for (var i = 0; i < Math.Abs(col - c0); i++) Press(col > c0 ? Btn.Right : Btn.Left);
        if (Frame() is { } fc && HomeVision.FindCursor(fc) is { } end && (end.Row != row || end.Col != col))
            throw Fail($"The cursor didn't reach row {row + 1}, column {col + 1}.");
        _cursor = (_cursor.Box, row, col);
    }

    private void GoTo(int index)
    {
        var s = Slot.FromIndex(index);
        GoToBox(s.Box);
        GoToSlot(s.Row, s.Col);
    }
}

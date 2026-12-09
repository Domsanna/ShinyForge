using System.Text.Json;
using ShinyForge.Core;
using Btn = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services.HomeSorter;

/// <summary>The HOME sorter: naming the boxes.</summary>
public sealed partial class HomeSorterRunner
{
    /// <summary>"HOME 10" for an empty box 10 (0-based box 9).</summary>
    public static string EmptyName(int box) => $"HOME {box + 1}";

    /// <summary>
    /// The name a living dex box gets from the dex numbers planned in it: "1-30", "Shiny 31-60" (empty = no dex Pokémon there).
    /// </summary>
    private string DexBoxName(int box, List<DexEntry> layout)
    {
        var start = (_o.LivingDexStartBox - 1) * Slot.PerBox;
        var entries = Enumerable.Range(box * Slot.PerBox - start, Slot.PerBox).Where(i => i >= 0 && i < layout.Count && !layout[i].IsEmpty).Select(i => layout[i]).ToList();
        if (entries.Count == 0) return "";
        var shiny = entries[0].Shiny ?? _o.ShinyDex;
        var name = $"{(shiny ? "Shiny " : "")}{entries.Min(e => e.NatId)}-{entries.Max(e => e.NatId)}";
        return name.Length <= 16 ? name : name[..16];
    }

    /// <summary>
    /// After sorting: empty boxes are named "HOME n" (n = box number) and, if chosen, living dex boxes after their dex numbers.
    /// Only boxes whose name differs are renamed. A dry run only writes down what would be renamed.
    /// </summary>
    private void RenameAfterSort(List<int> boxes, Dictionary<int, HomeMon?> finalSlots, List<DexEntry>? layout, bool dryRun)
    {
        if (!_o.RenameEmptyBoxes && !(_o.NameDexBoxes && layout != null)) return;
        var wanted = new List<(int Box, string Name)>();
        foreach (var box in SweepOrder(boxes, Math.Max(0, _cursor.Box)))
        {
            var empty = Enumerable.Range(box * Slot.PerBox, Slot.PerBox).All(i => finalSlots.GetValueOrDefault(i) == null);
            var name = empty && _o.RenameEmptyBoxes ? EmptyName(box) : _o.NameDexBoxes && layout != null ? DexBoxName(box, layout) : "";
            if (name.Length > 0) wanted.Add((box, name));
        }
        if (dryRun)
        {
            if (wanted.Count > 0)
            {
                File.AppendAllLines(Path.Combine(OutputDir, $"{_o.OutputFile}-plan.txt"),
                    new[] { "", "Box names (only boxes whose name is different get renamed):" }.Concat(wanted.Select(w => $"box {w.Box + 1} -> \"{w.Name}\"")));
                _log($"After sorting, {wanted.Count} box(es) would get a name (empty boxes \"HOME n\"). See the plan file.");
            }
            return;
        }
        var renamed = 0;
        foreach (var (box, name) in wanted)
        {
            _ct.ThrowIfCancellationRequested();
            if (RenameBox(box, name)) renamed++;
        }
        if (wanted.Count > 0) _log($"Box names: {renamed} renamed, the rest already had the right name or couldn't be changed (see above).");
    }

    /// <summary>Renames the empty boxes in a range to "HOME n" (reads each box's slots, no summaries).</summary>
    public async Task<int> RenameEmptyBoxes(int firstBox, int lastBox) => await Task.Run(() =>
    {
        LogFile = Path.Combine(OutputDir, $"rename {DateTime.Now:yyyy-MM-dd HH-mm-ss}.log");
        _logFile = new StreamWriter(LogFile);
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            var renamed = 0;
            var boxes = SweepOrder(Enumerable.Range(firstBox, lastBox - firstBox + 1).ToList(), CurrentBox());
            var n = 0;
            foreach (var box in boxes)
            {
                _ct.ThrowIfCancellationRequested();
                Status($"Box {box + 1} ({++n}/{boxes.Count}): checking...");
                GoToBox(box);
                GoToSlot(0, 0);
                var f = Frame() ?? throw Fail("No picture.");
                if (HomeVision.OccupiedSlots(f).Any(x => x)) continue;
                if (RenameBox(box, EmptyName(box))) renamed++;
            }
            LeaveBoxName(); // back into the grid, where other tools expect the cursor
            Status($"Done: {renamed} empty box(es) renamed.");
            return renamed;
        }
        catch (Exception e) when (e is not OperationCanceledException) { _log("STOPPED: " + e.Message); throw; }
        finally { Release(); _logFile?.Dispose(); _logFile = null; }
    }, _ct);

    /// <summary>
    /// The name a box gets from what's in it: one species = its name ("Pikachu", "Shiny Pikachu" when all are shiny), several =
    /// the National Dex numbers they span ("25-151", "Shiny 1-30"), empty = "HOME n". "" = can't be named (nothing was read).
    /// Names are made typable on the Switch keyboard (Flabébé -> Flabebe, Nidoran♀ -> Nidoran F) and kept to 16 characters.
    /// </summary>
    public static string ContentName(int box, IEnumerable<HomeMon?> mons)
    {
        var all = mons.ToList();
        if (all.All(m => m == null)) return EmptyName(box);
        var read = all.OfType<HomeMon>().Where(m => !m.Unread).ToList();
        if (read.Count == 0) return "";
        var shiny = read.All(m => m.Shiny) ? "Shiny " : "";
        var species = read.Select(m => Typable(m.Species)).Where(s => s.Length > 0).Distinct().ToList();
        if (species.Count == 1 && read.Select(m => m.Species).Distinct().Count() == 1)
            return Fit(shiny + species[0], species[0]);
        var dex = read.Where(m => m.Dex > 0).Select(m => m.Dex).ToList();
        if (dex.Count == 0) return "";
        var range = dex.Min() == dex.Max() ? $"{dex.Min()}" : $"{dex.Min()}-{dex.Max()}";
        return Fit(shiny + range, range);
    }

    private static string Fit(string name, string shorter) => name.Length <= 16 ? name : shorter.Length <= 16 ? shorter : shorter[..16].TrimEnd();

    /// <summary>A species name as the Switch keyboard can type it: accents dropped, ♀/♂ as F/M, other characters left out.</summary>
    public static string Typable(string name)
    {
        var s = name.Replace("♀", " F").Replace("♂", " M").Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in s)
            if (ch == ' ' || KeyRows.Any(r => r.Contains(char.ToLowerInvariant(ch)))) sb.Append(ch);
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Names every box in a range after what's in it (<see cref="ContentName"/>). Each box is read like the sorter reads it
    /// (a box that looks as when it was last read comes from memory); nothing is moved.
    /// </summary>
    public async Task<int> NameBoxesByContents(int firstBox, int lastBox) => await Task.Run(() =>
    {
        LogFile = Path.Combine(OutputDir, $"name boxes {DateTime.Now:yyyy-MM-dd HH-mm-ss}.log");
        _logFile = new StreamWriter(LogFile);
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            var memory = _o.QuickRescan ? LoadCatalog() : null;
            var renamed = 0;
            var boxes = SweepOrder(Enumerable.Range(firstBox, lastBox - firstBox + 1).ToList(), CurrentBox());
            var n = 0;
            foreach (var box in boxes)
            {
                _ct.ThrowIfCancellationRequested();
                Status($"Box {box + 1} ({++n}/{boxes.Count}): reading what's in it...");
                var read = ReadOrRecall(box, memory);
                SaveCatalog(read.ToDictionary(r => r.Item1, r => r.Item2));
                var name = ContentName(box, read.Select(r => r.Item2));
                if (name.Length == 0) { _log($"  box {box + 1}: its Pokémon couldn't be read - name left as it is."); continue; }
                if (RenameBox(box, name)) renamed++;
            }
            LeaveBoxName(); // back into the grid, where other tools expect the cursor
            Status($"Done: {renamed} box(es) named after what's in them.");
            return renamed;
        }
        catch (Exception e) when (e is not OperationCanceledException) { _log("STOPPED: " + e.Message); throw; }
        finally { Release(); _logFile?.Dispose(); _logFile = null; }
    }, _ct);

    /// <summary>Gives every box in a range its default name back: "HOME n" (n = box number), full or empty. Nothing is moved.</summary>
    public async Task<int> ResetBoxNames(int firstBox, int lastBox) => await Task.Run(() =>
    {
        LogFile = Path.Combine(OutputDir, $"reset names {DateTime.Now:yyyy-MM-dd HH-mm-ss}.log");
        _logFile = new StreamWriter(LogFile);
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            var renamed = 0;
            var boxes = SweepOrder(Enumerable.Range(firstBox, lastBox - firstBox + 1).ToList(), CurrentBox());
            var n = 0;
            foreach (var box in boxes)
            {
                _ct.ThrowIfCancellationRequested();
                Status($"Box {box + 1} ({++n}/{boxes.Count}): resetting its name...");
                if (RenameBox(box, EmptyName(box))) renamed++;
            }
            LeaveBoxName(); // back into the grid, where other tools expect the cursor
            Status($"Done: {renamed} box name(s) reset to \"HOME n\".");
            return renamed;
        }
        catch (Exception e) when (e is not OperationCanceledException) { _log("STOPPED: " + e.Message); throw; }
        finally { Release(); _logFile?.Dispose(); _logFile = null; }
    }, _ct);

    /// <summary>The Switch keyboard's letter keys, row by row (row 0 = digits); the key under the cursor starts at "1".</summary>
    private static readonly string[] KeyRows = { "1234567890-", "qwertyuiop/", "asdfghjkl:'", "zxcvbnm,.?!" };

    /// <summary>
    /// Renames one box: Up to its name, A opens the Switch keyboard, B deletes the old name one character at a time, the new
    /// name is typed key by key (Shift = left stick click, Y = space), and only when the keyboard shows exactly the new name
    /// is it confirmed with +. Anything else: X cancels and the old name stays. Returns true when the name is right.
    /// </summary>
    public bool RenameBox(int box, string name)
    {
        if (name.Length > 16 || name.Any(c => c != ' ' && !KeyRows.Any(r => r.Contains(char.ToLowerInvariant(c)))))
        {
            _log($"  box {box + 1}: \"{name}\" can't be typed - skipped.");
            return false;
        }
        GoToBox(box);
        // read the name with the cursor ON it: while a Pokémon is under the cursor HOME draws its "Name (Lv. N)" label over
        // the name pill and OCR mixes the two (live: "Ige (Lv. 16) E 283 HO" for "HOME 283" - every box was re-typed)
        var current = "";
        for (var attempt = 0; attempt < 2; attempt++)
        {
            // A only ever on the box name, seen orange: live 2026-12-08 an A meant for it landed on Palkia (Pokémon menu opened).
            // Up from the name goes to the tabs at the top, so from the name it's A alone.
            if (!OnBoxName())
            {
                GoToSlot(0, 0);
                Press(Btn.Up);
                if (!OnBoxName())
                {
                    _cursor = (_cursor.Box, -1, -1); // not sure where it is: GoToSlot finds it again
                    _log($"  box {box + 1}: the cursor didn't get onto the box name - not pressing A.");
                    try { if (_cam.LastJpeg() is { } nj) File.WriteAllBytes(Path.Combine(OutputDir, $"box name box {box + 1} {DateTime.Now:HH-mm-ss}.jpg"), nj); }
                    catch (IOException) { } // for checking the orange-pill test on a real picture
                    continue;
                }
            }
            _cursor = (_cursor.Box, -1, -1);
            if (current.Length == 0)
            {
                var f0 = Frame();
                current = f0 is null ? "" : HomeVision.ReadBoxName(f0);
                // an empty read right after R: the new box's name wasn't drawn yet (live: boxes 52 / 201 re-typed)
                if (current.Length == 0 && Frame(400) is { } f1) { f0 = f1; current = HomeVision.ReadBoxName(f1); }
                if (f0 is not null && HomeVision.BoxNameIs(f0, name, current)) return true;
            }
            Status($"Box {box + 1}: renaming \"{current}\" to \"{name}\"...");
            Press(Btn.A, _o.GameDelayMs + 600);  // opens the keyboard
            int? len = null;
            for (var i = 0; i < 8 && len == null; i++) if (Frame() is { } f) len = HomeVision.KeyboardLength(f);
            if (len == null)
            {
                _log("  the keyboard didn't open - backing out.");
                BackToBoxView();
                continue;
            }
            var fast = Math.Min(_o.GameDelayMs, 200);
            for (var i = 0; i < len.Value; i++) Press(Btn.B, fast); // delete the old name
            if (Frame() is { } fe && HomeVision.KeyboardLength(fe) is > 0 and var left)
                for (var i = 0; i < left; i++) Press(Btn.B, fast);
            // type it
            int r = 0, c = 0;
            foreach (var ch in name)
            {
                if (ch == ' ') { Press(Btn.Y, fast); continue; }
                var lower = char.ToLowerInvariant(ch);
                var tr = Array.FindIndex(KeyRows, row => row.Contains(lower));
                var tc = KeyRows[tr].IndexOf(lower);
                for (; r < tr; r++) Press(Btn.Down, fast);
                for (; r > tr; r--) Press(Btn.Up, fast);
                for (; c < tc; c++) Press(Btn.Right, fast);
                for (; c > tc; c--) Press(Btn.Left, fast);
                if (char.IsUpper(ch)) Press(Btn.LStick, fast); // Shift for the next letter
                Press(Btn.A, fast);
            }
            var typed = "";
            var shows = false;
            for (var i = 0; i < 4 && !shows; i++)
                if (Frame(i * 150) is { } ft) shows = HomeVision.KeyboardShowsAny(ft, name, out typed);
            if (shows)
            {
                LeaveKeyboard(cancel: false);
                var fn = Frame(300); // the pill redraws after +: an instant read gave "HOME n" for "HOME 71"
                var now = fn is null ? "" : HomeVision.ReadBoxName(fn);
                var ok = fn is not null && HomeVision.BoxNameIs(fn, name, now);
                _log($"  box {box + 1}: \"{current}\" → \"{name}\"{(ok ? "" : $" (the box now reads \"{now}\")")}");
                return true;
            }
            _log($"  box {box + 1}: the keyboard shows \"{typed}\" instead of \"{name}\" - cancelled, the old name stays.");
            try { if (_cam.LastJpeg() is { } kj) File.WriteAllBytes(Path.Combine(OutputDir, $"keyboard box {box + 1} {DateTime.Now:HH-mm-ss}.jpg"), kj); }
            catch (IOException) { } // only a picture for checking the reader later
            LeaveKeyboard(cancel: true);
        }
        return false;
    }

    private bool OnBoxName() => Frame() is { } f && HomeVision.CursorOnBoxName(f);

    private void LeaveBoxName()
    {
        if (!OnBoxName()) return;
        Press(Btn.Down);
        _cursor = (_cursor.Box, -1, -1);
    }

    /// <summary>
    /// After an A that didn't open the keyboard: never X (in the box view X = List View). B closes a Pokémon menu (or the
    /// keyboard if it opened late); with the plain box view showing nothing is pressed.
    /// </summary>
    private void BackToBoxView()
    {
        for (var i = 0; i < 4; i++)
        {
            var f = Frame(300);
            if (f == null) continue;
            if (HomeVision.KeyboardLength(f) != null) { LeaveKeyboard(cancel: true); return; }
            if (HomeVision.IsBoxView(f) && !HomeVision.IsMonMenu(f) && !HomeVision.IsSummary(f)) break;
            Press(Btn.B, 500);
        }
        _cursor = (_cursor.Box, -1, -1); // unknown: GoToSlot finds it again
    }

    /// <summary>Closes the keyboard (+ = OK, X = cancel) and makes sure the box view is back with the cursor in the grid.</summary>
    private void LeaveKeyboard(bool cancel)
    {
        Press(cancel ? Btn.X : Btn.Plus, _o.GameDelayMs + 600);
        for (var i = 0; i < 6; i++)
        {
            if (Frame() is { } f && HomeVision.IsBoxView(f) && HomeVision.KeyboardLength(f) == null) break;
            Press(Btn.B, 400);
        }
        _cursor = (_cursor.Box, -1, -1); // the cursor is on the box name: GoToSlot steps back into the grid
    }

    /// <summary>
    /// The order to read boxes in: one sweep from the current box, R or L - whichever reaches the farthest box with fewer
    /// presses (the boxes wrap). Reading box 103 then box 1 from box 104 is 1 + 102 L presses instead of 103 L + 102 R.
    /// </summary>
    private static List<int> SweepOrder(List<int> boxes, int here)
    {
        var total = HomeSortPlanner.Boxes;
        int Fwd(int b) => ((b - here) % total + total) % total;
        int Back(int b) => ((here - b) % total + total) % total;
        var distinct = boxes.Distinct().ToList();
        return distinct.Max(Fwd) <= distinct.Max(Back) ? distinct.OrderBy(Fwd).ToList() : distinct.OrderBy(Back).ToList();
    }

    /// <summary>
    /// Some living dex slots have no fitting Pokémon in the dex and reject boxes: read the other boxes of HOME (all of them
    /// if needed) for them before giving up. Boxes the remembered catalogue says hold a match go first, then the rest nearest
    /// first (the boxes wrap). Only Pokémon that fill a missing slot are added; the search stops when every slot is found.
    /// Returns the slots of the Pokémon found.
    /// </summary>
    private List<int> SearchOtherBoxes(List<int> readBoxes, List<DexEntry> layout, List<int> missingIdx, Dictionary<int, HomeMon?> slots)
    {
        var missing = missingIdx.Select(i => layout[i]).ToList();
        var total = HomeSortPlanner.Boxes;
        var read = readBoxes.ToHashSet();
        var here = Math.Max(0, _cursor.Box);
        var remembered = LoadCatalog();
        bool Promising(int box) => remembered != null && Enumerable.Range(box * Slot.PerBox, Slot.PerBox)
            .Any(i => remembered.Slots.GetValueOrDefault(i) is { } m && missing.Any(e => HomeSortPlanner.Fits(e, m, _o)));
        var others = Enumerable.Range(0, total).Where(b => !read.Contains(b))
            .OrderBy(b => Promising(b) ? 0 : 1)
            .ThenBy(b => ((b - here) % total + total) % total) // onwards from where the cursor is: one R press per box
            .ToList();
        Status($"{missing.Count} living dex slot(s) have no Pokémon in the dex / reject boxes - looking in the remembered boxes first.");
        var found = new List<int>();
        // 1) the remembered boxes: the nearest remembered Pokémon that fits, checked on screen (info bar) before it counts
        if (remembered != null)
        {
            var here0 = _cursor.Box >= 0 ? new Slot(_cursor.Box, Math.Max(0, _cursor.Row), Math.Max(0, _cursor.Col)).Index : 0;
            foreach (var e in missing.ToList())
            {
                _ct.ThrowIfCancellationRequested();
                var pick = remembered.Slots.Where(kv => kv.Value != null && !read.Contains(kv.Key / Slot.PerBox) && !slots.ContainsKey(kv.Key)
                                                        && HomeSortPlanner.Fits(e, kv.Value!, _o))
                    .OrderBy(kv => HomeSortPlanner.Distance(here0, kv.Key)).Select(kv => (int?)kv.Key).FirstOrDefault();
                if (pick is not { } pos) continue;
                var mon = remembered.Slots[pos]!;
                GoTo(pos);
                var bar = Frame() is { } fb ? HomeVision.BarSpecies(fb) : "";
                if (!SameName(bar, mon.Species))
                {
                    _log($"  remembered {mon.Species} at {Slot.FromIndex(pos)} isn't there any more (the box shows \"{bar}\") - that box will be read.");
                    continue;
                }
                _log($"  found {e.Slug} in memory at {Slot.FromIndex(pos)} (checked on screen).");
                slots[pos] = mon;
                found.Add(pos);
                missing.Remove(e);
                here0 = pos;
            }
        }
        if (missing.Count > 0) Status($"{missing.Count} living dex slot(s) still missing - searching the other {others.Count} boxes for them.");
        var searched = new Dictionary<int, HomeMon?>();
        var n = 0;
        foreach (var box in others)
        {
            if (missing.Count == 0) break;
            _ct.ThrowIfCancellationRequested();
            Status($"Searching box {box + 1} ({++n}/{others.Count}) for {missing.Count} missing Pokémon...");
            // a box that hasn't changed since it was last read comes from memory (one look instead of every summary)
            foreach (var (i, m) in ReadOrRecall(box, _o.QuickRescan ? remembered : null))
            {
                searched[i] = m;
                if (m == null) continue;
                var hit = missing.FindIndex(e => HomeSortPlanner.Fits(e, m, _o));
                if (hit < 0) continue;
                _log($"  found {missing[hit].Slug} ({m}) at {Slot.FromIndex(i)}");
                slots[i] = m;
                found.Add(i);
                missing.RemoveAt(hit);
            }
            SaveCatalog(searched); // remembered for next time (helps the next search start in the right box)
        }
        _log(missing.Count == 0 ? $"All missing Pokémon found ({found.Count})."
            : $"Searched {n} box(es): found {found.Count}; still missing: {string.Join(", ", missing.Take(20).Select(e => e.Slug))}{(missing.Count > 20 ? ", ..." : "")}.");
        return found;
    }

    private bool _gate;

    /// <summary>Lets go of the board, the capture card and the board lock (keep-awake may nudge again).</summary>
    private void Release()
    {
        try { _cam?.Dispose(); } catch { }
        try { _pad?.Dispose(); } catch { }
        _cam = null!;
        _pad = null!;
        if (_gate) { _gate = false; ConsoleKeepAwake.BoardGate.Release(); }
    }

    private void Connect()
    {
        if (!_gate)
        {
            if (!ConsoleKeepAwake.BoardGate.Wait(TimeSpan.FromSeconds(20))) throw new IOException("The controller board is busy (keep-awake or a setup check) - try again.");
            _gate = true;
        }
        Status("Connecting to the controller board...");
        var ports = _o.ComPort.Length > 0 ? new[] { _o.ComPort }
            : PokeldnService.FindBoards().Select(b => b.Port).Concat(PaBotBase2.Ports()).Distinct().ToArray();
        if (ports.Length == 0) throw new IOException("No serial port was found - plug in the ESP32-S3 / Pico W flashed with Pokémon Automation's PABotBase2 firmware.");
        Exception? last = null;
        foreach (var port in ports)
        {
            try
            {
                _pad = PaBotBase2.Connect(port, _log);
                _o.ComPort = port;
                _log($"Controller: {_pad.DeviceName} on {port}.");
                break;
            }
            catch (Exception e) { last = e; _log($"{port}: {e.Message}"); }
        }
        if (_pad == null) throw new IOException(last?.Message ?? "No controller board answered.", last);
        if (_pad.ConsoleConnected() == false)
            _log("The board says the Switch isn't talking to it yet - plug the board's USB cable into the dock / console.");

        var device = _o.Device.Length > 0 ? _o.Device : CaptureCard.HomeDevice() ?? throw new IOException("No capture card was found.");
        _cam = CaptureCard.Open(device);
        _log($"Capture card: {device}.");
        // the card itself takes a few seconds to start (USB Video / MS2109 cards especially)
        if (_cam.Grab(_o.VideoDelayMs, 15000) is not { } first) throw new IOException(_cam.NoPictureReason());
        if (HomeVision.StdDevSum(first, new HomeVision.Box(0, 0, 1, 1)) < 3)
            throw new IOException($"The capture card \"{device}\" shows a black picture - wake the console and open Pokémon HOME's boxes.");
        // the first press of a new controller often only wakes the console up
        _pad.Press(Btn.None, 50, 200);
    }
}

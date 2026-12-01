using System.Text.Json;
using ShinyForge.Core;
using Btn = ShinyForge.Services.HomeSorter.PaBotBase2.Button;

namespace ShinyForge.Services.HomeSorter;

/// <summary>
/// Runs a HOME sort on the console: a PABotBase2 board is the controller, the capture card is the eyes.
/// 1. reads every box in the range (empty slots from the box picture, each Pokémon from its summary screen),
/// 2. plans the whole sort (<see cref="HomeSortPlanner"/>) and writes the catalogue + plan files,
/// 3. does the swaps (unless Dry Run), checking the cursor before each Y press and the moved Pokémon after it,
///    and saves where everything is after every swap so a stopped run never loses track.
/// Navigation follows Pokémon Automation's HOME programs (L/R for boxes, the d-pad wraps around the grid), but every
/// step is checked on screen and corrected instead of being counted blind.
/// </summary>
public sealed partial class HomeSorterRunner
{
    private readonly HomeSorterOptions _o;
    private readonly Action<string> _log;
    private readonly CancellationToken _ct;
    private PaBotBase2 _pad = null!;
    private CaptureCard _cam = null!;
    private (int Box, int Row, int Col) _cursor = (-1, -1, -1);
    /// <summary>Wait after each quick L / R press when crossing many boxes.</summary>
    private const int FastBoxMs = 230;
    /// <summary>Set when HOME missed too many quick presses: boxes are then changed one checked press at a time.</summary>
    private bool _slowBoxes;
    private StreamWriter? _logFile;

    public event Action<string>? Progress;
    public event Action<int, int, int>? Stats; // pokémon, empty, swaps
    public int Swaps { get; private set; }
    /// <summary>The log file of the last run (for error reports).</summary>
    public string? LogFile { get; private set; }
    /// <summary>Pokémon whose summary couldn't be read (they're left where they are).</summary>
    public int Unreadable { get; private set; }

    public static string OutputDir => Directory.CreateDirectory(OutputDirOverride ?? Path.Combine(OsInfo.DocumentsDir, "ShinyForge", "HOME Sorter")).FullName;
    /// <summary>Tests use their own folder, so they never touch a real run's saved progress (session.json, remembered boxes).</summary>
    public static string? OutputDirOverride { get; set; }
    public static string CatalogFile => Path.Combine(OutputDir, "remembered_boxes.json");

    private readonly bool _resume;
    private HomeSession _session = new();

    /// <param name="resume">Continue the stopped run saved in session.json (same settings): boxes it read aren't read again.</param>
    public HomeSorterRunner(HomeSorterOptions o, Action<string> log, CancellationToken ct, bool resume = false)
    {
        _resume = resume;
        _o = o;
        _ct = ct;
        _log = s =>
        {
            log(s);
            try { _logFile?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); _logFile?.Flush(); } catch { }
        };
    }

    // ================================================================ checks before starting
    /// <summary>Pokémon Automation's start checks plus ShinyForge's; returns the problems (empty = fine).</summary>
    public static List<string> Check(HomeSorterOptions o, List<DexEntry>? template)
    {
        var p = new List<string>();
        if (!TextRecognition.Available) p.Add("No text reader (OCR) is available on this computer.");
        if (o.Mode == SortMode.BoxSorter)
        {
            if (o.Rules.Count == 0) p.Add("At least one sort rule is needed.");
            p.AddRange(DexTemplates.SortRangeProblems(o, HomeSortPlanner.Boxes));
        }
        else
        {
            if (template == null) p.Add("The living dex template couldn't be read.");
            else p.AddRange(DexTemplates.BoxProblems(template.Count, o, HomeSortPlanner.Boxes));
        }
        return p;
    }

    // ================================================================ run
    public async Task<SortPlan?> RunAsync() => await Task.Run(Run, _ct);

    /// <summary>Diagnostics: goes to box 1, presses L once and returns the box HOME then shows (300 = the boxes wrap around).</summary>
    public async Task<int> ProbeWrap() => await Task.Run(() =>
    {
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            GoToBox(0);
            Press(Btn.L, _o.GameDelayMs + 400);
            for (var i = 0; i < 5; i++)
                if (Frame() is { } f && HomeVision.ReadBoxCounter(f) is { } c) return c.Box + 1;
            return -1;
        }
        finally { Release(); }
    }, _ct);

    /// <summary>Diagnostics: goes to a box's first slot, then presses the buttons one by one, saving a picture after each.</summary>
    public async Task Explore(int box, string[] keys, string folder) => await Task.Run(() =>
    {
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            GoToBox(box);
            GoToSlot(0, 0);
            var n = 0;
            if (_cam.LastJpeg() is { } j0) File.WriteAllBytes(Path.Combine(folder, $"explore-{n:00}-start.jpg"), j0);
            foreach (var k in keys)
            {
                Press(Enum.Parse<Btn>(k, true), _o.GameDelayMs + 400);
                Frame();
                if (_cam.LastJpeg() is { } j) File.WriteAllBytes(Path.Combine(folder, $"explore-{++n:00}-{k}.jpg"), j);
                _log($"pressed {k}");
            }
        }
        finally { Release(); }
    }, _ct);

    /// <summary>Steps through boxes from <paramref name="start"/> (reading only) to the first one with at least two Pokémon.</summary>
    public async Task<int> FindBoxWithPokemon(int start, int count) => await Task.Run(() =>
    {
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            for (var b = start; b < Math.Min(Slot.MaxBoxes, start + count); b++)
            {
                _ct.ThrowIfCancellationRequested();
                GoToBox(b);
                GoToSlot(0, 0);
                var n = HomeVision.OccupiedSlots(Frame() ?? throw Fail("No picture.")).Count(x => x);
                _log($"Box {b + 1}: {n} Pokémon");
                if (n >= 2) return b;
            }
            return -1;
        }
        finally
        {
            Release();
        }
    }, _ct);

    /// <summary>
    /// Swaps the first two Pokémon of a box and swaps them back, each move checked in the info bar - a safe way to see that
    /// the controller, the capture card and the swap work (the box ends exactly as it started).
    /// </summary>
    public async Task<bool> SwapTest(int box) => await Task.Run(() =>
    {
        _logFile = new StreamWriter(Path.Combine(OutputDir, $"swap test {DateTime.Now:yyyy-MM-dd HH-mm-ss}.log"));
        try
        {
            Connect();
            ExitMenus();
            NormalMode();
            GoToBox(box);
            GoToSlot(0, 0);
            var occupied = HomeVision.OccupiedSlots(Frame() ?? throw Fail("No picture."));
            // the first and the last Pokémon: the carried one crosses rows and columns (where a misread cursor once dropped
            // Pokémon in the wrong slots)
            var all = Enumerable.Range(0, Slot.PerBox).Where(i => occupied[i]).ToList();
            var two = all.Count < 2 ? all : new List<int> { all[0], all[^1] };
            two = two.Select(i => box * Slot.PerBox + i).ToList();
            if (two.Count < 2) throw new InvalidOperationException($"Box {box + 1} needs at least two Pokémon for the swap test.");
            var slots = new Dictionary<int, HomeMon?>();
            foreach (var i in two)
            {
                GoTo(i);
                var name = HomeVision.BarSpecies(Frame() ?? throw Fail("No picture."));
                _log($"{Slot.FromIndex(i)}: {name}");
                slots[i] = new HomeMon { Species = name };
            }
            DoSwap(new SwapStep(two[0], two[1], "test"), slots);
            _log("Swapped - now swapping back.");
            DoSwap(new SwapStep(two[1], two[0], "test back"), slots);
            _log("Swap test done: the box is as it was.");
            return true;
        }
        finally
        {
            Release();
            _logFile?.Dispose();
            _logFile = null;
        }
    }, _ct);

    private SortPlan? Run()
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
        LogFile = Path.Combine(OutputDir, $"run {stamp}.log");
        _logFile = new StreamWriter(LogFile);
        try
        {
            List<DexEntry>? template = null;
            if (_o.Mode == SortMode.LivingDex)
            {
                var path = DexTemplates.PathFor(_o) ?? throw new FileNotFoundException("Pokémon Automation's Resources folder wasn't found, so its living dex templates can't be read. Pick a Custom template file or set Pokémon Automation's folder in Settings.");
                var one = DexTemplates.Load(path);
                template = DexTemplates.Layout(one, _o);
                _log($"Living dex template: {Path.GetFileName(path)} ({one.Count} slots, {(one.Count + 29) / 30} boxes).");
                if (DexTemplates.ShinyStartBox(one, _o) is { } shinyBox)
                    _log($"Regular dex: boxes {_o.LivingDexStartBox}-{shinyBox - 1}; shiny dex right after it: boxes {shinyBox}-{_o.LivingDexStartBox + (template.Count + 29) / 30 - 1}.");
            }
            var problems = Check(_o, template);
            if (problems.Count > 0) throw new InvalidOperationException(string.Join("\n", problems));
            if (!HomeVision.References.Available)
                _log("Pokémon Automation's ball/type pictures weren't found - balls, types and origin marks won't be read (regional forms can't be told apart).");

            Connect();
            Status("Finding the box view...");
            ExitMenus();
            NormalMode();

            // ---- 1. read the boxes
            var boxes = _o.Mode == SortMode.BoxSorter
                ? Enumerable.Range(_o.SortStartBox - 1, _o.BoxCount).ToList()
                : Enumerable.Range(_o.LivingDexStartBox - 1, (template!.Count + 29) / 30)
                    .Concat(Enumerable.Range(_o.RejectBoxStart - 1, _o.RejectBoxEnd - _o.RejectBoxStart + 1)).ToList();
            // every scan starts at box 1 and goes up from there: the same starting point every time. Box 1 is read too (HOME
            // puts gifts and transfers there): a new arrival that fills a missing dex slot moves into the dex, the rest stays.
            Status("Starting at box 1 - " + HomeSorterOptions.Box1Rule);
            GoToBox(0);
            boxes = boxes.Where(b => b != 0).Distinct().OrderBy(b => b).ToList();
            if (_o.Mode == SortMode.LivingDex) boxes.Insert(0, 0);
            var slots = new Dictionary<int, HomeMon?>();
            // continue a stopped run: the boxes it read come from memory (box 1 is always read again - gifts land there)
            var saved = _resume ? HomeSession.Resumable(_o) : null;
            var remembered = saved != null ? LoadCatalog() : null;
            if (saved != null && remembered != null)
            {
                _session = saved;
                foreach (var b in saved.ReadBoxes.Where(b => b != 0 && boxes.Contains(b)))
                    for (var i = b * Slot.PerBox; i < (b + 1) * Slot.PerBox; i++) slots[i] = remembered.Slots.GetValueOrDefault(i);
                _log($"Continuing the run from {saved.Started:g}: {saved.ReadBoxes.Count(b => b != 0)} box(es) already read, {saved.SwapsDone} swap(s) done - " +
                     "their Pokémon come from memory (every swap still checks the Pokémon on screen first).");
            }
            else
            {
                _session = new HomeSession { Key = HomeSession.KeyFor(_o) };
                _session.Save();
            }
            var toRead = boxes.Where(b => b == 0 || !_session.ReadBoxes.Contains(b)).ToList();
            // fast re-scan: boxes that look exactly as when they were last read come from memory
            var memory = _o.QuickRescan ? remembered ?? LoadCatalog() : null;
            var n = 0;
            foreach (var box in toRead)
            {
                _ct.ThrowIfCancellationRequested();
                Status($"Reading box {box + 1} ({++n}/{toRead.Count})...");
                var read = ReadOrRecall(box, memory);
                foreach (var (i, m) in read) slots[i] = m;
                // remembered right away: a stopped run continues after this box
                SaveCatalog(read.ToDictionary(r => r.Item1, r => r.Item2));
                if (!_session.ReadBoxes.Contains(box)) _session.ReadBoxes.Add(box);
                _session.Save();
                Stats?.Invoke(slots.Values.Count(m => m != null), slots.Values.Count(m => m == null), 0);
            }
            _session.ScanDone = true;
            _session.Save();
            SaveCatalog(slots);
            Save($"{_o.OutputFile}.json", slots);

            // ---- 2. plan
            var cursor = _cursor.Box >= 0 ? new Slot(_cursor.Box, _cursor.Row, _cursor.Col).Index : 0;
            // box 1's Pokémon may fill dex slots, nothing is ever put into box 1
            var box1 = Enumerable.Range(0, Slot.PerBox).Where(i => slots.GetValueOrDefault(i) != null).ToList();
            if (BoxesRecalled > 0)
                _log($"Fast re-scan: {BoxesRecalled} box(es) unchanged or nearly so came from memory ({SlotsReread} changed slot(s) read), {BoxesRead} read in full.");
            var plan = _o.Mode == SortMode.BoxSorter ? HomeSortPlanner.PlanBoxSort(slots, _o, cursor) : HomeSortPlanner.PlanLivingDex(slots, template!, _o, cursor, box1);
            AlreadySorted = plan.Steps.Count == 0;
            if (_o.Mode == SortMode.BoxSorter && AlreadySorted)
                Status($"Already sorted: boxes {_o.SortStartBox}-{_o.SortStartBox + _o.BoxCount - 1} are in order by your rules - nothing needs to move.");
            if (_o.Mode == SortMode.LivingDex)
            {
                var spots = template!.Count(e => !e.IsEmpty);
                var searched = false;
                if (plan.Unfilled > 0)
                {
                    bool search;
                    if (AlreadySorted)
                    {
                        // the user's dex is sorted: say so, and let them decide whether HOME's other boxes are searched
                        var open = plan.MissingEntries.Take(6).Select(i => HomeMissing.Name(template![i], _o)).ToList();
                        Status($"Your living dex is already sorted: {spots - plan.Unfilled:N0} of {spots:N0} spots hold the right Pokémon. {plan.Unfilled:N0} spot(s) are open.");
                        search = AskUser(
                            $"Your living dex is already sorted: {spots - plan.Unfilled:N0} of {spots:N0} spots hold the right Pokémon and none of them needs to move.\n\n" +
                            $"{plan.Unfilled:N0} spot(s) are still open - {string.Join(", ", open)}{(plan.Unfilled > open.Count ? ", ..." : "")}.\n\n" +
                            "Search all of the other boxes in HOME for Pokémon that fill them, and move each one into its spot?" +
                            (_o.DryRun ? "\n(Dry Run is on: they're found and planned, not moved.)" : ""),
                            _o.SearchAllBoxes);
                        if (!search) _log("You chose not to search the other boxes.");
                    }
                    else search = _o.SearchAllBoxes;
                    if (search)
                    {
                        var outside = SearchOtherBoxes(boxes, template!, plan.MissingEntries, slots);
                        searched = true;
                        cursor = _cursor.Box >= 0 && _cursor.Row >= 0 ? new Slot(_cursor.Box, _cursor.Row, _cursor.Col).Index : cursor;
                        plan = HomeSortPlanner.PlanLivingDex(slots, template!, _o, cursor, box1.Concat(outside).ToList());
                    }
                }
                if (plan.Unfilled > 0) BuildMissingReport(plan, template!, searched, slots);
                else if (AlreadySorted && plan.Steps.Count == 0) Status("Your living dex is complete and already sorted - every spot holds the right Pokémon. Nothing needs to move.");
            }
            // safety: the plan must never put a Pokémon into box 1 that wasn't already there
            foreach (var i in Enumerable.Range(0, Slot.PerBox))
                if (plan.Target.TryGetValue(i, out var t) && t != null && !ReferenceEquals(t, slots.GetValueOrDefault(i)))
                    throw new InvalidOperationException("The plan would put a Pokémon into box 1, which is kept free for gifts and transfers - stopped before moving anything.");
            Save($"{_o.OutputFile}-sorted.json", plan.Target);
            File.WriteAllLines(Path.Combine(OutputDir, $"{_o.OutputFile}-plan.txt"),
                plan.Notes.Concat(plan.Steps.Select((s, i) => $"{i + 1}. {Slot.FromIndex(s.From)} ⇄ {Slot.FromIndex(s.To)}: {s.What}")));
            if (Unreadable > 0) _log($"{Unreadable} Pokémon couldn't be read and stay where they are - see the screenshots in the HOME Sorter folder.");
            _log($"Plan: {plan.Pokemon} Pokémon, {plan.Empty} empty slots, {plan.Excluded} excluded (markings / Pokémon GO), {plan.Steps.Count} swaps.");
            foreach (var note in plan.Notes) _log(note);
            Stats?.Invoke(plan.Pokemon, plan.Empty, 0);
            Learn(null);
            if (_o.DryRun)
            {
                _session.FromDryRun = true;
                _session.Save();
                RenameAfterSort(boxes, plan.Target.Keys.Union(slots.Keys).ToDictionary(k => k, k => plan.Target.TryGetValue(k, out var t) ? t : slots.GetValueOrDefault(k)),
                                _o.Mode == SortMode.LivingDex ? template : null, dryRun: true);
                Status($"Dry run done: {plan.Steps.Count} swaps planned. See {_o.OutputFile}.json, {_o.OutputFile}-sorted.json and {_o.OutputFile}-plan.txt.");
                return plan;
            }

            // ---- 3. swap
            var swapClock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < plan.Steps.Count; i++)
            {
                _ct.ThrowIfCancellationRequested();
                var step = plan.Steps[i];
                Status($"Swap {i + 1}/{plan.Steps.Count}: {step.What}");
                // how long the rest will take, from the swaps done so far in this run
                if (i > 0 && i % 10 == 0)
                {
                    var left = TimeSpan.FromTicks(swapClock.Elapsed.Ticks / i * (plan.Steps.Count - i));
                    _log($"  {i} swaps done in {swapClock.Elapsed:h\\:mm}; about {(left.TotalHours >= 1 ? $"{(int)left.TotalHours} h {left.Minutes} min" : $"{left.Minutes} min")} left for the other {plan.Steps.Count - i}.");
                }
                DoSwap(step, slots);
                Swaps++;
                Stats?.Invoke(plan.Pokemon, plan.Empty, Swaps);
                SaveCatalog(slots);
                _session.SwapsDone++;
                _session.Save();
            }
            if (Swaps >= 10) Learn(swapClock.Elapsed.TotalSeconds / Swaps);
            RenameAfterSort(boxes, slots, _o.Mode == SortMode.LivingDex ? template : null, dryRun: false);
            _session.Finished = true;
            _session.Save();
            Status(Swaps == 0 && AlreadySorted ? "Done: everything was already in its spot - nothing was moved."
                : $"Done: {Swaps} swaps.{(MissingReport != null ? " Some living dex spots are still open - see the list of missing Pokémon." : "")}");
            return plan;
        }
        catch (OperationCanceledException) { _log($"Stopped by you after {Swaps} swaps."); PutBackCarried(); throw; }
        catch (Exception e) { _log("STOPPED: " + e.Message); _log(e.ToString()); PutBackCarried(); throw; } // the reason goes in the run log too
        finally
        {
            Release();
            _logFile?.Dispose();
            _logFile = null;
        }
    }

    private void Status(string s) { _log(s); Progress?.Invoke(s); }

    // ================================================================ smarter
    /// <summary>The plan needed no swaps: everything was already where the settings want it.</summary>
    public bool AlreadySorted { get; private set; }
    /// <summary>The living dex spots that stayed open, what they are and where the user's game saves hold one (null = none open).</summary>
    public string? MissingReport { get; private set; }
    /// <summary>
    /// Asks the user a yes / no question in the middle of a run (the UI shows it); null = nobody to ask, the default is taken.
    /// </summary>
    public Func<string, Task<bool>>? Ask { get; set; }

    /// <summary>Asks and waits; the console gets a harmless right-stick nudge every 2 minutes meanwhile so it doesn't dim.</summary>
    private bool AskUser(string question, bool fallback)
    {
        if (Ask == null) return fallback;
        var answer = Ask(question);
        while (!answer.Wait(TimeSpan.FromMinutes(2), _ct))
            try { _pad.Hold(Btn.None, 60, 0x800 + 0x380, 0x800); } catch { }
        return answer.Result;
    }

    /// <summary>Lists the open living dex spots, looks for them in the user's game saves, writes &lt;output&gt;-missing.txt.</summary>
    private void BuildMissingReport(SortPlan plan, List<DexEntry> layout, bool searchedAllOfHome, Dictionary<int, HomeMon?> slots)
    {
        var missing = plan.MissingEntries.Select(i => (i, layout[i])).ToList();
        Status($"{missing.Count} living dex spot(s) have no Pokémon in HOME - looking for them in your game saves...");
        var saves = new List<(string Game, PKHeX.Core.SaveFile Save, string Path)>();
        try { saves = HomeMissing.KnownSaves(_log); }
        catch (Exception e) { _log("  couldn't look through the game saves: " + e.Message); }
        var hits = HomeMissing.SearchSaves(missing, _o, saves);
        MissingReport = HomeMissing.Report(missing, _o, searchedAllOfHome, hits, saves.Count, slots);
        var file = Path.Combine(OutputDir, $"{_o.OutputFile}-missing.txt");
        try { File.WriteAllText(file, MissingReport); } catch { }
        _log(MissingReport);
        _log($"(This list is saved as {Path.GetFileName(file)} in the HOME Sorter folder.)");
    }

    /// <summary>Remembers how fast this console reads summaries and swaps (for the time estimates).</summary>
    private void Learn(double? secondsPerSwap)
    {
        if (_summaries >= 20) _o.SecondsPerSummary = Math.Round(_summarySeconds / _summaries, 2);
        if (secondsPerSwap is { } s) _o.SecondsPerSwap = Math.Round(s, 1);
    }

    // ================================================================ files
    private static void Save(string name, Dictionary<int, HomeMon?> slots)
    {
        var list = slots.OrderBy(kv => kv.Key).Select(kv => new
        {
            box = Slot.FromIndex(kv.Key).Box + 1, row = Slot.FromIndex(kv.Key).Row + 1, column = Slot.FromIndex(kv.Key).Col + 1,
            pokemon = kv.Value,
        });
        File.WriteAllText(Path.Combine(OutputDir, name), JsonSerializer.Serialize(list, HomeCatalog.Json));
    }

    /// <summary>Remembers where every Pokémon is (updated after every swap).</summary>
    private static void SaveCatalog(Dictionary<int, HomeMon?> slots)
    {
        var known = LoadCatalog() ?? new HomeCatalog();
        foreach (var (k, v) in slots) known.Slots[k] = v;
        known.Read = DateTime.Now;
        SafeFile.WriteAllText(CatalogFile, JsonSerializer.Serialize(known, HomeCatalog.Json));
    }

    public static HomeCatalog? LoadCatalog()
    {
        try { return File.Exists(CatalogFile) ? JsonSerializer.Deserialize<HomeCatalog>(File.ReadAllText(CatalogFile), HomeCatalog.Json) : null; }
        catch { return null; }
    }
}

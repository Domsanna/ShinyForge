using System.Runtime.InteropServices;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Updates the user's Pokédex tracker workbooks (.xlsm) through Microsoft Excel itself, so macros, formulas,
/// external links and the embedded sprite pictures are all preserved. Columns are found by their header text
/// ("Name", "In Box", "OT", "Shiny"); rows are matched by Pokémon name. Cells are only ever changed from N to Y.
/// </summary>
public static class SpreadsheetService
{
    /// <summary>
    /// Spreadsheets shipped with ShinyForge. Portable: "Spreadsheets" next to ShinyForge.exe (used in place, so it travels with the
    /// drive). Installed: the installer puts them in Documents\ShinyForge\Spreadsheets (never overwritten / removed, it's your progress).
    /// </summary>
    public static string BundledRoot => AppPaths.IsPortable
        ? Path.Combine(AppPaths.AppDir, "Spreadsheets")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ShinyForge", "Spreadsheets");

    /// <summary>Where the tracker for <paramref name="game"/> is: a file you chose, else your spreadsheet folder (Settings), else the bundled copy.</summary>
    public static string? FindWorkbook(Game game) => FindWorkbook(game, AppSettings.Current.SpreadsheetRoot);

    public static string? FindWorkbook(Game game, string root)
    {
        var configured = AppSettings.Current.For(game.Id).SpreadsheetPath;
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;
        return InGameFolder(game) ?? FindIn(game, root) ?? FindIn(game, BundledRoot) ?? FindIn(game, Path.Combine(AppPaths.AppDir, "Spreadsheets"));
    }

    /// <summary>The tracker in the game's "Collection tracker" folder (GameFolders), if there is one.</summary>
    public static string? InGameFolder(Game game)
    {
        var dir = Path.Combine(GameFolders.For(game), GameFolders.Tracker);
        try
        {
            return Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir, "*.xls*").Where(f => !Path.GetFileName(f).StartsWith("~$")).OrderBy(f => f).FirstOrDefault()
                : null;
        }
        catch { return null; }
    }

    /// <summary>Every copy of the game's tracker ShinyForge could use: the one you chose, your spreadsheet folder's, the bundled ones.</summary>
    public static List<string> AllWorkbooks(Game game)
    {
        var found = new List<string?>
        {
            AppSettings.Current.For(game.Id).SpreadsheetPath is { Length: > 0 } c && File.Exists(c) ? c : null,
            InGameFolder(game), FindIn(game, AppSettings.Current.SpreadsheetRoot), FindIn(game, BundledRoot), FindIn(game, Path.Combine(AppPaths.AppDir, "Spreadsheets")),
        };
        return found.OfType<string>().Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Text for the UI: where the tracker came from.</summary>
    public static string Describe(Game game, string? wb)
    {
        // DexTracker replaced the spreadsheets: they are no longer downloaded, but one you already have is still kept up to date.
        if (wb == null)
            return "Spreadsheet (optional): none - DexTracker is used. If you already have a Pokédex tracker spreadsheet, 'Choose spreadsheet' keeps it updated too.";
        var full = Path.GetFullPath(wb);
        var where = !string.IsNullOrWhiteSpace(AppSettings.Current.For(game.Id).SpreadsheetPath) ? "chosen by you"
            : full.StartsWith(Path.GetFullPath(GameFolders.For(game)), StringComparison.OrdinalIgnoreCase) ? "the game's Collection tracker folder"
            : !string.IsNullOrWhiteSpace(AppSettings.Current.SpreadsheetRoot) && full.StartsWith(Path.GetFullPath(AppSettings.Current.SpreadsheetRoot), StringComparison.OrdinalIgnoreCase) ? "your spreadsheet folder"
            : "bundled with ShinyForge";
        return $"Spreadsheet (auto-recognized, {where}): {Path.GetFileName(wb)}";
    }

    /// <summary>"(25) Sun" → "Sun": a tracker folder's game name without its number.</summary>
    public static string LabelOf(string folderName)
    {
        var close = folderName.IndexOf(')');
        return close >= 0 ? folderName[(close + 1)..] : folderName;
    }

    private static string? FindIn(Game game, string root)
    {
        if (string.IsNullOrWhiteSpace(game.Spreadsheet) || string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return null;
        var want = Collection.Normalize(game.Spreadsheet);
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            if (Collection.Normalize(LabelOf(Path.GetFileName(dir))) != want)
                continue;
            var file = Directory.EnumerateFiles(dir, "*.xls*").FirstOrDefault(f => !Path.GetFileName(f).StartsWith("~$"));
            if (file != null)
                return file;
        }
        return null;
    }

    public sealed record Result(int MarkedInBox, int MarkedOT, int MarkedShiny, int Sheets, List<string> Notes);

    /// <summary>Updating a tracker drives Microsoft Excel (COM), which exists only on Windows.</summary>
    public static bool CanUpdate => OperatingSystem.IsWindows();

    /// <summary><see cref="Update"/> on its own STA thread (Excel's COM automation needs one), for any caller.</summary>
    public static Task<Result> UpdateAsync(string workbookPath, Collection owned, Action<string> progress) => OnSta(() => Update(workbookPath, owned, progress));

    /// <summary><see cref="Reset"/> on its own STA thread (Excel's COM automation needs one).</summary>
    public static Task<int> ResetAsync(string workbookPath, Action<string> progress) => OnSta(() => Reset(workbookPath, progress));

    private static Task<T> OnSta<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception e) { tcs.SetException(e); }
        }) { IsBackground = true, Name = "Excel" };
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }

    public static Result Update(string workbookPath, Collection owned, Action<string> progress)
    {
        if (!CanUpdate)
            throw new PlatformNotSupportedException("Updating a Pokédex tracker uses Microsoft Excel on Windows, which keeps the trackers' macros and pictures intact. " +
                                                    "On macOS and Linux you can open the tracker and read your collection in ShinyForge's Pokédex window.");
        var notes = new List<string>();
        int inBox = 0, ot = 0, shiny = 0, sheets = 0;
        var type = Type.GetTypeFromProgID("Excel.Application")
                   ?? throw new InvalidOperationException("Microsoft Excel is not installed - it's needed to update the .xlsm trackers safely.");
        dynamic? app = null, wb = null;
        try
        {
            progress("Starting Excel...");
            app = Activator.CreateInstance(type)!;
            app.Visible = false;
            app.DisplayAlerts = false;
            app.ScreenUpdating = false;
            app.AskToUpdateLinks = false;
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable: never run the workbook's macros

            progress($"Opening {Path.GetFileName(workbookPath)} (large trackers can take a while)...");
            wb = app.Workbooks.Open(workbookPath, 0 /*UpdateLinks: don't*/, false /*ReadOnly*/);
            if ((bool)wb.ReadOnly)
                throw new IOException("The tracker is open somewhere else (read-only). Close it in Excel and try again.");

            foreach (dynamic ws in wb.Worksheets)
            {
                string sheetName = ws.Name;
                dynamic used = ws.UsedRange;
                int firstRow = used.Row, firstCol = used.Column;
                object raw = used.Value2;
                if (raw is not object[,] values)
                    continue;
                int rows = values.GetLength(0);

                var (header, cName, cBox, cOT, cShiny) = FindHeader(values);
                if (header < 0)
                    continue;
                sheets++;
                progress($"Updating sheet '{sheetName}'...");

                for (int r = header + 1; r <= rows; r++)
                {
                    if (values[r, cName] is not string name || name.Length == 0)
                        continue;
                    if (!owned.BySpecies.TryGetValue(Collection.Normalize(name), out var e))
                        continue;
                    if (e.Owned && SetY(ws, values, r, cBox, firstRow, firstCol)) inBox++;
                    if (e.OwnOT && cOT > 0 && SetY(ws, values, r, cOT, firstRow, firstCol)) ot++;
                    if (e.Shiny && cShiny > 0 && SetY(ws, values, r, cShiny, firstRow, firstCol)) shiny++;
                }
                Marshal.ReleaseComObject(used);
            }

            progress("Saving the tracker...");
            wb.Save();
            notes.Add($"Updated {Path.GetFileName(workbookPath)}");
            return new Result(inBox, ot, shiny, sheets, notes);
        }
        finally
        {
            try { wb?.Close(false); } catch { }
            try { app?.Quit(); } catch { }
            if (wb != null) Marshal.ReleaseComObject(wb);
            if (app != null) Marshal.ReleaseComObject(app);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    /// <summary>Header row: within the first 10 rows, contains "Name" and "In Box". Returns its row and the columns (-1 = none).</summary>
    private static (int Header, int Name, int Box, int OT, int Shiny) FindHeader(object[,] values)
    {
        int rows = values.GetLength(0), cols = values.GetLength(1);
        for (int r = 1; r <= Math.Min(rows, 10); r++)
        {
            int n = -1, b = -1, o = -1, s = -1;
            for (int c = 1; c <= cols; c++)
            {
                var h = (values[r, c] as string)?.Trim().ToLowerInvariant();
                if (h == "name") n = c;
                else if (h == "in box") b = c;
                else if (h == "ot") o = c;
                else if (h == "shiny") s = c;
            }
            if (n > 0 && b > 0)
                return (r, n, b, o, s);
        }
        return (-1, -1, -1, -1, -1);
    }

    /// <summary>
    /// "Start over": sets every 'In Box', 'OT' and 'Shiny' mark that is Y back to N (N/A and every other column are left
    /// alone), through Excel like <see cref="Update"/>. Returns how many cells were cleared.
    /// </summary>
    public static int Reset(string workbookPath, Action<string> progress)
    {
        if (!CanUpdate)
            throw new PlatformNotSupportedException("Clearing a Pokédex tracker uses Microsoft Excel on Windows.");
        var type = Type.GetTypeFromProgID("Excel.Application")
                   ?? throw new InvalidOperationException("Microsoft Excel is not installed - it's needed to change the .xlsm trackers safely.");
        int cleared = 0;
        dynamic? app = null, wb = null;
        try
        {
            progress("Starting Excel...");
            app = Activator.CreateInstance(type)!;
            app.Visible = false;
            app.DisplayAlerts = false;
            app.ScreenUpdating = false;
            app.AskToUpdateLinks = false;
            app.AutomationSecurity = 3; // never run the workbook's macros

            progress($"Opening {Path.GetFileName(workbookPath)} (large trackers can take a while)...");
            wb = app.Workbooks.Open(workbookPath, 0, false);
            if ((bool)wb.ReadOnly)
                throw new IOException("The tracker is open somewhere else (read-only). Close it in Excel and try again.");

            foreach (dynamic ws in wb.Worksheets)
            {
                dynamic used = ws.UsedRange;
                int firstRow = used.Row, firstCol = used.Column;
                object raw = used.Value2;
                Marshal.ReleaseComObject(used);
                if (raw is not object[,] values)
                    continue;
                var (header, cName, cBox, cOT, cShiny) = FindHeader(values);
                if (header < 0)
                    continue;
                progress($"Clearing sheet '{(string)ws.Name}'...");
                for (int r = header + 1; r <= values.GetLength(0); r++)
                {
                    if (values[r, cName] is not string name || name.Length == 0)
                        continue;
                    foreach (var c in new[] { cBox, cOT, cShiny }.Where(c => c > 0))
                        if ((values[r, c] as string)?.Trim().ToUpperInvariant() == "Y")
                        {
                            ws.Cells[firstRow + r - 1, firstCol + c - 1].Value2 = "N";
                            cleared++;
                        }
                }
            }
            progress("Saving the tracker...");
            wb.Save();
            return cleared;
        }
        finally
        {
            try { wb?.Close(false); } catch { }
            try { app?.Quit(); } catch { }
            if (wb != null) Marshal.ReleaseComObject(wb);
            if (app != null) Marshal.ReleaseComObject(app);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    /// <summary>Sets a cell to "Y" only if it is currently "N" (never touches "Y" or "N/A"). Returns true if changed.</summary>
    private static bool SetY(dynamic ws, object[,] values, int r, int c, int firstRow, int firstCol)
    {
        var current = (values[r, c] as string)?.Trim().ToUpperInvariant();
        if (current != "N")
            return false;
        ws.Cells[firstRow + r - 1, firstCol + c - 1].Value2 = "Y";
        values[r, c] = "Y";
        return true;
    }
}

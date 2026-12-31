using System.Diagnostics;
using System.Reflection;
using System.Text;
using RocsPcFixer;

// RoCs-PC Fixer. Double-click it and answer the questions, or run it with options (see --help).
Console.OutputEncoding = Encoding.UTF8;
var options = args.Where(a => a.StartsWith("--")).Select(a => a.ToLowerInvariant()).ToHashSet();
var ask = !options.Contains("--yes") && !Console.IsInputRedirected;
var exit = 1;
using var stop = new CancellationTokenSource();
var writing = false;
Console.CancelKeyPress += (_, e) =>
{
    // while files are being replaced: finish the one it's on, then stop
    e.Cancel = true;
    stop.Cancel();
    if (writing) Console.WriteLine("\nStopping after this file...");
};
try { exit = Main2(); }
catch (OperationCanceledException) { Console.WriteLine("\n\nStopped. Nothing in the collection was changed."); }
catch (Exception e) { Console.WriteLine($"\n\nSomething went wrong: {e.Message}\n\n{e}"); }
if (ask)
{
    Console.WriteLine("\nPress Enter to close.");
    Console.ReadLine();
}
return exit;

int Main2()
{
    var version = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
    var pkhex = typeof(PKHeX.Core.PKM).Assembly.GetName().Version;
    Console.WriteLine($"RoCs-PC Fixer {version}  (PKHeX {pkhex})\n");
    if (options.Contains("--help"))
    {
        Console.WriteLine("""
            RoCs-PC-Fixer.exe [RoCs-PC folder] [options]

              --check      only check, change nothing in the collection
              --keep-pid   don't give Pokémon with impossible PID/IVs new ones
              --undo       put the originals of the last run back
              --yes        don't ask anything
              --no-open    don't open the results folder at the end
            """);
        return 0;
    }
    string[] known = ["--check", "--keep-pid", "--undo", "--yes", "--no-open", "--help"];
    if (options.Except(known).FirstOrDefault() is { } unknown) { Console.WriteLine($"Unknown option {unknown}. Try --help."); return 2; }

    if (FindFolder(args.FirstOrDefault(a => !a.StartsWith("--"))) is not { } root) return 2;
    var results = Collection.ResultsFolder(root);
    Console.WriteLine($"Collection:  {root}\nResults:     {results}\n");
    var output = new Output(root, results, Progress);

    var mode = options.Contains("--undo") ? "U" : options.Contains("--check") ? "C" : "F";
    var rebuild = !options.Contains("--keep-pid");
    if (ask && mode == "F")
    {
        Console.WriteLine("  F  Fix the collection (the originals are backed up first)");
        Console.WriteLine("  C  Check only, change nothing in the collection");
        if (output.BackupsToUndo().Count > 0) Console.WriteLine("  U  Undo: put the originals of the last run back");
        mode = Choose("\nWhat do you want to do?", output.BackupsToUndo().Count > 0 ? "FCU" : "FC");
        if (mode == "F" && rebuild)
        {
            Console.WriteLine("\nSome Pokémon have a PID and IVs that can't exist together. They can only be legal with NEW ones:");
            Console.WriteLine("same species, trainer, nature and shininess, but different IVs.");
            rebuild = Choose("Give those new PID/IVs?", "YN") == "Y";
        }
        Console.WriteLine();
    }
    if (mode == "U") return Undo(output);

    var timer = Stopwatch.StartNew();
    Console.WriteLine("Loading PKHeX...");
    Fixer.Prepare();
    var fixer = new Fixer(root, rebuild, Progress);
    var all = fixer.Run(stop.Token);
    var bad = all.Where(e => e.Status != Status.Legal).ToList();
    var changed = bad.Where(e => e.Changed).ToList();
    int Count(Status s) => bad.Count(e => e.Status == s);
    var check = mode == "C";

    Console.WriteLine($"""

        Checked      {all.Count,8:N0}
        Illegal      {bad.Count,8:N0}
          {(check ? "Can be fixed" : "Fixed"),-14}{Count(Status.Fixed),5:N0}   same PID, IVs and trainer
          {(check ? "Needs new PID" : "New PID/IVs"),-14}{Count(Status.Rebuilt),5:N0}
          {"HOME tracker",-14}{Count(Status.Tracker),5:N0}   legal except for the tracker
          {"Can't fix",-14}{Count(Status.Unfixed),5:N0}

        """);
    if (fixer.Unreadable > 0) Console.WriteLine($"{fixer.Unreadable:N0} files couldn't be read as a Pokémon and were left alone.\n");

    if (check)
    {
        Console.WriteLine($"Nothing in the collection was changed. Report:\n  {output.WriteReport(bad, "Check report")}");
        Open(results);
        return 0;
    }

    var skipped = new List<string>();
    if (changed.Count > 0)
    {
        stop.Token.ThrowIfCancellationRequested();
        var backup = output.Backup(changed);
        writing = true;
        (var replaced, skipped) = output.Replace(changed, stop.Token);
        if (replaced == changed.Count) backup = Output.MarkFinished(backup);
        Console.WriteLine($"Originals backed up:\n  {backup}\n");
        Console.WriteLine($"{replaced:N0} of {changed.Count:N0} files replaced with their legal version.");
        foreach (var s in skipped.Take(20)) Console.WriteLine($"  Not replaced - {s}");
        if (skipped.Count > 20) Console.WriteLine($"  ...and {skipped.Count - 20:N0} more");
        if (stop.IsCancellationRequested)
        {
            Console.WriteLine("\nStopped partway. Run it again to finish, or choose Undo to put the originals back.");
            return 1;
        }
    }
    var edited = output.WriteIllegal(all, rebuild);
    if (edited > 0) Console.WriteLine($"{edited:N0} files in the Illegal folder were edited or added by you, so they were left there.");
    if (bad.Count > 0) Console.WriteLine($"Report of every change:\n  {output.WriteReport(bad, "Report of all changes")}");
    Console.WriteLine($"What still needs something ({Count(Status.Tracker) + Count(Status.Unfixed):N0}):\n  {output.IllegalFolder}");
    Console.WriteLine($"\nDone in {timer.Elapsed:m\\:ss}.");
    Open(output.IllegalFolder);
    return skipped.Count > 0 ? 1 : 0;
}

int Undo(Output output)
{
    var backups = output.BackupsToUndo();
    if (backups.Count == 0) { Console.WriteLine("There's no backup to put back."); return 2; }
    foreach (var backup in backups) Console.WriteLine($"Backup:  {backup}");
    Console.WriteLine(backups.Count > 1 ? "\nThe last run carried on from one that didn't finish, so all of these are put back.\n" : "");
    if (ask && Choose("Put these originals back in the collection? Changes made to those files since then are lost.", "YN") != "Y") return 0;
    var (restored, skipped) = output.Restore(backups);
    Console.WriteLine($"{restored:N0} originals put back.");
    foreach (var s in skipped.Take(20)) Console.WriteLine($"  Skipped - {s}");
    return skipped.Count > 0 ? 1 : 0;
}

string? FindFolder(string? given)
{
    if (given != null)
    {
        if (Collection.Normalize(given) is { } chosen) return chosen;
        Console.WriteLine($"That isn't a RoCs-PC folder (no \"NN - Gen ...\" folders in it):\n  {given}");
        return null;
    }
    Console.WriteLine("Looking for your RoCs-PC folder...");
    var found = Collection.FindAll();
    if (found.Count == 1) return found[0];
    if (!ask)
    {
        Console.WriteLine(found.Count == 0 ? "No RoCs-PC folder found. Give its path." : "More than one RoCs-PC folder found. Give the path of the one to use:");
        foreach (var f in found) Console.WriteLine($"  {f}");
        return null;
    }
    if (found.Count > 1)
    {
        Console.WriteLine("\nFound more than one:");
        for (var i = 0; i < found.Count; i++) Console.WriteLine($"  {i + 1}  {found[i]}");
    }
    while (true)
    {
        Console.Write(found.Count > 1 ? "\nWhich one? Type its number, or drag another folder here and press Enter: " : "\nNot found. Drag your RoCs-PC folder into this window and press Enter: ");
        var line = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(line)) return null;
        if (int.TryParse(line.Trim(), out var n) && n >= 1 && n <= found.Count) return found[n - 1];
        if (Collection.Normalize(line) is { } typed) return typed;
        Console.WriteLine("That isn't a RoCs-PC folder: it has to hold the \"01 - Gen I - ...\" folders.");
    }
}

string Choose(string question, string keys)
{
    while (true)
    {
        Console.Write($"{question} [{string.Join('/', keys.ToCharArray())}] ");
        var line = Console.ReadLine() ?? throw new OperationCanceledException();
        var key = line.Trim().ToUpperInvariant();
        if (key.Length > 0 && keys.Contains(key[0])) return key[..1];
    }
}

void Progress(string what, int done, int total)
{
    if (Console.IsOutputRedirected) { if (done == total) Console.WriteLine($"{what}: {total:N0}"); return; }
    if (done != total && done % 100 != 0) return;
    lock (stop) Console.Write($"\r{what}: {done:N0} of {total:N0}   {(done == total ? "\n" : "")}");
}

void Open(string folder)
{
    if (!ask || options.Contains("--no-open") || !OperatingSystem.IsWindows()) return;
    try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false }); }
    catch (Exception) { /* the path is on the screen */ }
}

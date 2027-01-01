using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// The parts of ShinyForge that keep working in the background: shiny hunts (Python hunter, SysBot.exe, 3DS bot), the other
/// bots (trades, the HOME sorter...) and recordings. When the user closes ShinyForge they are listed and, if the user agrees, stopped together with it - the
/// hunter used to keep pressing buttons on the Switch after ShinyForge was gone.
/// </summary>
public static class RunningParts
{
    /// <summary>Something running; <paramref name="Game"/> = the game it belongs to, when there is one (the Running now list opens it).</summary>
    public sealed record Part(string Name, Action Stop, Game? Game = null);

    private static readonly List<(object Owner, Func<string?> Describe, Action Stop, Game? Game)> Others = new();

    /// <summary>A part that lives in a page (the 3DS bot): <paramref name="describe"/> returns its name while it runs, else null.</summary>
    public static void Register(object owner, Func<string?> describe, Action stop, Game? game = null)
    {
        lock (Others) Others.Add((owner, describe, stop, game));
    }

    public static void Unregister(object owner)
    {
        lock (Others) Others.RemoveAll(o => ReferenceEquals(o.Owner, owner));
    }

    /// <summary>
    /// Stops a bot that runs in a task and waits until it's really done: the trade bot puts box 1 slot 1 back, the sorter puts
    /// down the Pokémon it carries. Without the wait ShinyForge was gone before that happened.
    /// </summary>
    public static void StopAndWait(CancellationTokenSource? cts, Task? run)
    {
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }   // it ended by itself meanwhile
        try { run?.Wait(TimeSpan.FromSeconds(45)); } catch { }       // stopped or failed: its window says so
    }

    /// <summary>The names of the registered parts that run (no process scan).</summary>
    public static List<string> FindRegistered()
    {
        lock (Others) return Others.Select(o => o.Describe()).OfType<string>().ToList();
    }

    /// <summary>Everything that is running now (empty = ShinyForge can just close).</summary>
    public static List<Part> Find()
    {
        var parts = new List<Part>();
        try
        {
            if (HuntService.IsPythonHuntRunning())
            {
                var held = HuntService.HeldFind;
                var pyGame = AppSettings.Current.LastHuntGames.TryGetValue("python", out var py) ? GameCatalog.All.FirstOrDefault(g => g.Id == py) : null;
                parts.Add(new Part("The shiny hunter (Python bot)" + (pyGame != null ? $" - Pokémon {pyGame.Title}" : "") + (held != null ? $" - {held} is waiting for your answer" : ""),
                    () => HuntService.StopPythonHunt(wait: true), pyGame));
            }
            if (EncounterBotService.RunningGame is { } eb)
                parts.Add(new Part($"The encounter bot (Pokémon {eb.Title})", () => EncounterBotService.Stop(wait: true), eb));
            foreach (var p in HuntService.SysBotProcesses())
                parts.Add(new Part("The SysBot.exe hunting bot", () => HuntService.StopSysBot(p, wait: true)));
        }
        catch (Exception e) { AppPaths.Log("Looking for running hunts: " + e.Message); }
        if (TurboService.Describe() is { } turbo) parts.Add(new Part(turbo, TurboService.Stop));
        foreach (var r in RecordingService.Running())
            parts.Add(new Part("A gameplay recording" + (r.Name.Length > 0 ? $" ({r.Name})" : ""), r.Stop));
        lock (Others)
            foreach (var (_, describe, stop, game) in Others)
                if (describe() is { } name) parts.Add(new Part(name, stop, game));
        return parts;
    }

    /// <summary>The question asked before closing.</summary>
    public static string Question(IReadOnlyList<Part> parts) =>
        "Part of ShinyForge is still running:\n\n" + string.Join("\n", parts.Select(p => "  •  " + p.Name)) + "\n\n" +
        $"Closing ShinyForge will also stop {(parts.Count == 1 ? "it" : "them")}" +
        (parts.Any(p => p.Name.Contains("recording")) ? " (recordings are saved first)" : "") + ". Is that OK?";

    /// <summary>Stops the parts (waits for each, a few seconds at most) and every shiny-clip buffer.</summary>
    public static void StopAll(IEnumerable<Part> parts)
    {
        foreach (var p in parts)
        {
            try { p.Stop(); AppPaths.Log("Closing ShinyForge stopped: " + p.Name); }
            catch (Exception e) { AppPaths.Log($"Stopping {p.Name}: {e.Message}"); }
        }
        ShinyClipService.StopAll();
    }
}

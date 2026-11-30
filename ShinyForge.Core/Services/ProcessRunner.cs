using System.Diagnostics;

namespace ShinyForge.Services;

/// <summary>What a command-line program printed and how it ended.</summary>
public sealed record ProcessResult(int ExitCode, string Output, string Errors, bool TimedOut)
{
    /// <summary>Standard output followed by standard error.</summary>
    public string All => Output + Errors;
    public bool Ok => !TimedOut && ExitCode == 0;
}

/// <summary>
/// Runs a command-line program and collects what it prints - the one way ShinyForge does this. Both outputs are read at the same
/// time (reading one after the other, or not reading one, hangs when the program fills the other pipe), and a program that runs
/// longer than its timeout is killed (with everything it started), so a stuck tool - FFmpeg listing a misbehaving capture card,
/// winget waiting for something - can never freeze ShinyForge.
/// </summary>
public static class ProcessRunner
{
    public static ProcessResult Run(string exe, IEnumerable<string> args, int timeoutMs = 30000, string? workingDir = null) =>
        RunAsync(exe, args, timeoutMs, workingDir).GetAwaiter().GetResult();

    public static Task<ProcessResult> RunAsync(string exe, IEnumerable<string> args, int timeoutMs = 30000, string? workingDir = null,
                                               CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe);
        foreach (var a in args) psi.ArgumentList.Add(a);
        return RunAsync(psi, timeoutMs, workingDir, ct);
    }

    /// <summary>The same with a ready-made command line (<paramref name="arguments"/> as typed in a terminal).</summary>
    public static Task<ProcessResult> RunAsync(string exe, string arguments, int timeoutMs = 30000, string? workingDir = null,
                                               CancellationToken ct = default) =>
        RunAsync(new ProcessStartInfo(exe, arguments), timeoutMs, workingDir, ct);

    private static async Task<ProcessResult> RunAsync(ProcessStartInfo psi, int timeoutMs, string? workingDir, CancellationToken ct)
    {
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.WorkingDirectory = workingDir ?? "";
        var exe = psi.FileName;
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{Path.GetFileName(exe)} didn't start.");
        var output = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = p.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeoutMs);
        var timedOut = false;
        try { await p.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            timedOut = true;
            try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
            try { await p.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { }
            ct.ThrowIfCancellationRequested();
        }
        // once the program has ended its pipes close and both reads finish (a child it left running could keep them open)
        var outText = await Finish(output).ConfigureAwait(false);
        var errText = await Finish(errors).ConfigureAwait(false);
        return new ProcessResult(timedOut ? -1 : p.ExitCode, outText, errText, timedOut);
    }

    private static async Task<string> Finish(Task<string> read)
    {
        try { return await read.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
        catch { return ""; }
    }
}

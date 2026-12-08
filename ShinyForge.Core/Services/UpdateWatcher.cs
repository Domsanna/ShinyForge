using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// Keeps ShinyForge and its tools up to date while it runs: one check at start, then again every hour (ticking every 5 minutes so
/// a computer that slept catches up). A release made while ShinyForge stays open (pokeldn shipped 3 versions overnight once)
/// shows up without a restart. The window shows <see cref="BannerText"/>; <see cref="Announced"/> fires only when something new
/// appears, so the same update isn't announced again every hour after the banner was closed.
/// </summary>
public static class UpdateWatcher
{
    /// <summary>How often the timer looks whether the last check is an hour old.</summary>
    public static TimeSpan TickEvery { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Something new to update (the banner text to show). Raised on a background thread.</summary>
    public static event Action<string>? Announced;

    private static readonly HashSet<string> Told = new();
    private static readonly object Gate = new();
    private static string? _appUpdateText;
    private static Timer? _timer;
    private static int _checking;

    /// <summary>A newer ShinyForge the hourly check found ("ShinyForge 1.x is available"), or null.</summary>
    public static string? AppUpdateText { get { lock (Gate) return _appUpdateText; } }

    /// <summary>The check at start (tools only - the app itself is offered in its own window then). Returns the banner text, or null.</summary>
    public static async Task<string?> CheckAtStart()
    {
        // the trade bot's event files (Project Pokémon's Event Gallery) update by themselves, in the background
        _ = Task.Run(EventTrade.EventGallery.UpdateQuietly);
        var updates = await DependencyService.CheckUpdates();
        lock (Gate) foreach (var u in updates) Told.Add(u.Item);
        return BannerText();
    }

    /// <summary>Starts the hourly re-check (no-op when already started).</summary>
    public static void Start()
    {
        lock (Gate) _timer ??= new Timer(_ => _ = Recheck(), null, TickEvery, TickEvery);
    }

    public static void Stop()
    {
        lock (Gate) { _timer?.Dispose(); _timer = null; }
    }

    /// <summary>
    /// One re-check, if the last one is at least <see cref="DependencyService.RecheckEvery"/> old and checks are turned on.
    /// Announces only what's new since the last announcement; returns whether anything was.
    /// </summary>
    public static async Task<bool> Recheck()
    {
        if (!AppSettings.Current.CheckUpdatesOnStart || !DependencyService.CheckIsOlderThan(DependencyService.RecheckEvery)) return false;
        if (Interlocked.Exchange(ref _checking, 1) == 1) return false;
        try
        {
            var news = false;
            _ = Task.Run(EventTrade.EventGallery.UpdateQuietly);
            // ShinyForge itself: only named in the banner (no window pops up in the middle of a hunt); Tools & Updates installs it
            try
            {
                if (await AppUpdateService.CheckAsync() is { IsNewer: true } r && r.Tag != AppSettings.Current.SkippedAppVersion)
                    lock (Gate)
                    {
                        _appUpdateText = $"ShinyForge {r.VersionText} is available";
                        news |= Told.Add("ShinyForge " + r.Tag);
                    }
            }
            catch (Exception e) { AppPaths.Log("ShinyForge update check: " + e.Message); }
            var updates = await DependencyService.CheckUpdates();
            lock (Gate) foreach (var u in updates) news |= Told.Add(u.Item);
            AppPaths.Log($"Hourly update check: {(updates.Count == 0 ? "nothing new" : string.Join(", ", updates.Select(u => u.Item)))}");
            // only something new opens the banner; what's in it is always everything still pending
            if (news && BannerText() is { } text) Announced?.Invoke(text);
            return news;
        }
        catch (Exception e) { AppPaths.Log("Hourly update check: " + e.Message); return false; }
        finally { Interlocked.Exchange(ref _checking, 0); }
    }

    /// <summary>What the update banner says now - pending updates and missing tools - or null when nothing is left.</summary>
    public static string? BannerText()
    {
        var parts = new List<string>();
        if (AppUpdateText is { } app) parts.Add(app);
        var updates = DependencyService.Updates.Where(u => !SupportFiles.IsSupportItem(u.Item)).ToList();
        if (updates.Count > 0) parts.Add($"{updates.Count} update(s) available ({string.Join(", ", updates.Select(u => u.Item))})");
        var needed = DependencyService.Updates.Where(u => SupportFiles.IsSupportItem(u.Item)).ToList();
        if (needed.Count > 0) parts.Add($"{needed.Count} missing part(s) the tools need ({string.Join(", ", needed.Select(u => u.Item))})");
        var missing = DependencyService.All.Where(d => d.State == DepState.Missing && d.Wanted).ToList();
        if (missing.Count > 0) parts.Add($"{missing.Count} optional tool(s) not installed ({string.Join(", ", missing.Select(m => m.Name))})");
        return parts.Count == 0 ? null : string.Join("   •   ", parts);
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services.Achievements;

/// <summary>
/// RetroAchievements (retroachievements.org) for the Game Boy to DS games: it has its own achievement sets for them, which
/// unlock in an emulator that supports RetroAchievements (RetroArch...) while you're logged in to your account there.
/// ShinyForge only reads your progress (your user name + your Web API key) and shows a pop-up for each new unlock.
/// </summary>
public static class RetroAchievements
{
    public const string Site = "https://retroachievements.org";
    public const string SignUpUrl = Site + "/createaccount.php";
    public const string LoginUrl = Site + "/login";
    /// <summary>Where the Web API key is (Settings → Authentication → Web API Key).</summary>
    public const string KeyUrl = Site + "/settings";
    public const string EmulatorsUrl = "https://docs.retroachievements.org/general/emulator-support-and-issues.html";

    private static readonly HttpClient Http = WebClients.Make(TimeSpan.FromSeconds(20), githubJson: false);
    private static readonly Dictionary<int, List<(int Id, string Title, int Count, string Icon)>> GameLists = new();
    private static System.Threading.Timer? _poll;
    private static DateTime _since = DateTime.UtcNow;

    public sealed record RaAchievement(int Id, string Title, string Description, int Points, string BadgeUrl, DateTime? Earned, bool Hardcore);
    public sealed record RaProgress(int GameId, string Title, string IconUrl, List<RaAchievement> List)
    {
        public int Earned => List.Count(a => a.Earned != null);
        public string Url => $"{Site}/game/{GameId}";
    }

    public static bool Linked => AppSettings.Current.RaUser.Length > 0 && AppSettings.Current.RaApiKey.Length > 0;

    /// <summary>RetroAchievements' console number for a game's platform (null: RetroAchievements has none of ours).</summary>
    public static int? ConsoleId(Platform p) => p switch { Platform.GB => 4, Platform.GBC => 6, Platform.GBA => 5, Platform.NDS => 18, _ => null };

    /// <summary>Which RetroAchievements title is which of our games (the main set: no subsets, hacks or prototypes).</summary>
    private static readonly Dictionary<string, string> TitlePatterns = new()
    {
        ["gb_red"] = @"\bRed\b", ["gb_blue"] = @"\bBlue\b", ["gb_green"] = @"\bGreen\b|Midori", ["gb_yellow"] = @"\bYellow\b",
        ["gbc_gold"] = @"\bGold\b", ["gbc_silver"] = @"\bSilver\b", ["gbc_crystal"] = @"\bCrystal\b",
        ["gba_ruby"] = @"\bRuby\b", ["gba_sapphire"] = @"\bSapphire\b", ["gba_emerald"] = @"\bEmerald\b",
        ["gba_firered"] = @"FireRed|Fire Red", ["gba_leafgreen"] = @"LeafGreen|Leaf Green",
        ["nds_diamond"] = @"\bDiamond\b", ["nds_pearl"] = @"\bPearl\b", ["nds_platinum"] = @"\bPlatinum\b",
        ["nds_heartgold"] = @"HeartGold|Heart Gold", ["nds_soulsilver"] = @"SoulSilver|Soul Silver",
        ["nds_black"] = @"\bBlack\b(?!\s*(Version\s*)?2)", ["nds_white"] = @"\bWhite\b(?!\s*(Version\s*)?2)",
        ["nds_black2"] = @"\bBlack\s*(Version\s*)?2", ["nds_white2"] = @"\bWhite\s*(Version\s*)?2",
    };

    private static async Task<JsonNode?> Get(string api, string query)
    {
        var s = AppSettings.Current;
        var url = $"{Site}/API/{api}.php?y={Uri.EscapeDataString(s.RaApiKey)}&{query}";
        using var resp = await Http.GetAsync(url);
        var text = await resp.Content.ReadAsStringAsync();
        if (resp.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            throw new InvalidOperationException("RetroAchievements refused the user name / Web API key - check them (retroachievements.org → Settings → Authentication).");
        if (!resp.IsSuccessStatusCode) throw new IOException($"RetroAchievements answered {(int)resp.StatusCode}.");
        return JsonNode.Parse(text);
    }

    /// <summary>Checks a user name + Web API key. Returns null when they work, else what's wrong.</summary>
    public static async Task<string?> VerifyAsync(string user, string key)
    {
        var s = AppSettings.Current;
        var (oldU, oldK) = (s.RaUser, s.RaApiKey);
        s.RaUser = user; s.RaApiKey = key;
        try
        {
            var p = await Get("API_GetUserProfile", "u=" + Uri.EscapeDataString(user));
            return p?["User"] is null && p?["ULID"] is null ? "RetroAchievements doesn't know that user." : null;
        }
        catch (Exception e) { return e.Message; }
        finally { s.RaUser = oldU; s.RaApiKey = oldK; }
    }

    /// <summary>The RetroAchievements game for one of ours (null: none found / not linked).</summary>
    public static async Task<(int Id, string Title, int Count, string Icon)?> FindGameAsync(Game game)
    {
        if (ConsoleId(game.Platform) is not { } console || !TitlePatterns.TryGetValue(game.Id, out var pattern)) return null;
        List<(int, string, int, string)> list;
        lock (GameLists) GameLists.TryGetValue(console, out list!);
        if (list == null)
        {
            var arr = (await Get("API_GetGameList", $"i={console}&f=1"))?.AsArray() ?? new JsonArray();
            list = arr.Select(n => ((int?)n?["ID"] ?? 0, (string?)n?["Title"] ?? "", (int?)n?["NumAchievements"] ?? 0, (string?)n?["ImageIcon"] ?? "")).ToList();
            lock (GameLists) GameLists[console] = list;
        }
        var re = new Regex(pattern, RegexOptions.IgnoreCase);
        return list.Where(g => Regex.IsMatch(g.Item2, @"Pok[eé]mon", RegexOptions.IgnoreCase) && re.IsMatch(g.Item2)
                               && !g.Item2.Contains('~') && !g.Item2.Contains("[Subset", StringComparison.OrdinalIgnoreCase)
                               && !Regex.IsMatch(g.Item2, @"Pinball|Trading Card|Mystery Dungeon|Ranger|Puzzle|Dash|Picross|Trozei|Battle Revolution|Tetris", RegexOptions.IgnoreCase))
            .OrderByDescending(g => g.Item3).Select(g => ((int, string, int, string)?)g).FirstOrDefault();
    }

    // ------------------------------------------------------------------ the summaries on the Achievements page's list
    /// <summary>One RetroAchievements game in short: earned / all, and points earned / all.</summary>
    public sealed record RaSummary(int Earned, int Total, int Points, int TotalPoints, DateTime Read);

    private static Dictionary<string, RaSummary>? _summaries;
    private static string SummaryFile => Path.Combine(AppPaths.DataDir, "retroachievements-summary.json");
    private static int _refreshing;
    private static DateTime _stale = DateTime.MinValue;   // a new unlock: every summary is read again on the next refresh

    /// <summary>A summary changed (the list shows it).</summary>
    public static event Action? SummariesChanged;

    private static Dictionary<string, RaSummary> Summaries()
    {
        if (_summaries != null) return _summaries;
        try
        {
            if (File.Exists(SummaryFile))
                _summaries = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, RaSummary>>(File.ReadAllText(SummaryFile));
        }
        catch { }
        return _summaries ??= new();
    }

    /// <summary>The last read summary of a game of ours (kept between runs), or null when never read - or for another account.</summary>
    public static RaSummary? SummaryOf(Game game)
    {
        lock (GameLists) return Summaries().GetValueOrDefault(AppSettings.Current.RaUser.ToLowerInvariant() + "/" + game.Id);
    }

    /// <summary>Keeps a game's summary (from a full read of its progress); says so when it changed.</summary>
    public static void Remember(Game game, RaProgress p)
    {
        var s = new RaSummary(p.Earned, p.List.Count, p.List.Where(a => a.Earned != null).Sum(a => a.Points), p.List.Sum(a => a.Points), DateTime.UtcNow);
        var key = AppSettings.Current.RaUser.ToLowerInvariant() + "/" + game.Id;
        bool changed;
        lock (GameLists)
        {
            var all = Summaries();
            changed = !all.TryGetValue(key, out var old) || old with { Read = s.Read } != s;
            all[key] = s;
            try { File.WriteAllText(SummaryFile, System.Text.Json.JsonSerializer.Serialize(all)); } catch { }
        }
        if (changed) SummariesChanged?.Invoke();
    }

    /// <summary>
    /// Reads the summary of every game of ours that's older than <paramref name="maxAge"/> (one at a time - RetroAchievements
    /// asks apps not to hurry). Games with no RetroAchievements set are skipped. Safe to call often: one refresh at a time.
    /// </summary>
    public static async Task RefreshSummariesAsync(IEnumerable<Game> games, TimeSpan maxAge)
    {
        if (!Linked || Interlocked.Exchange(ref _refreshing, 1) == 1) return;
        try
        {
            foreach (var g in games)
            {
                var s = SummaryOf(g);
                if (s != null && DateTime.UtcNow - s.Read < maxAge && s.Read > _stale) continue;
                try
                {
                    if (await FindGameAsync(g) is not { } found) continue;
                    Remember(g, await ProgressAsync(found.Id));
                    await Task.Delay(300);
                }
                catch (Exception e) { AppPaths.Log($"RetroAchievements ({g.Title}): {e.Message}"); break; }   // offline: try again later
            }
        }
        finally { Interlocked.Exchange(ref _refreshing, 0); }
    }

    /// <summary>Your progress in one RetroAchievements game.</summary>
    public static async Task<RaProgress> ProgressAsync(int gameId)
    {
        var j = await Get("API_GetGameInfoAndUserProgress", $"g={gameId}&u={Uri.EscapeDataString(AppSettings.Current.RaUser)}")
                ?? throw new IOException("RetroAchievements sent nothing.");
        var list = new List<RaAchievement>();
        if (j["Achievements"] is JsonObject achs)
            foreach (var (_, a) in achs)
            {
                if (a == null) continue;
                var hard = Date(a["DateEarnedHardcore"]);
                list.Add(new RaAchievement((int?)a["ID"] ?? 0, (string?)a["Title"] ?? "", (string?)a["Description"] ?? "", (int?)a["Points"] ?? 0,
                    $"https://media.retroachievements.org/Badge/{(string?)a["BadgeName"]}.png", hard ?? Date(a["DateEarned"]), hard != null));
            }
        return new RaProgress(gameId, (string?)j["Title"] ?? "", "https://media.retroachievements.org" + ((string?)j["ImageIcon"] ?? ""),
            list.OrderBy(a => a.Earned == null).ThenBy(a => a.Id).ToList());
    }

    private static DateTime? Date(JsonNode? n) =>
        n?.GetValueKind() == System.Text.Json.JsonValueKind.String &&
        DateTime.TryParse((string?)n, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;

    /// <summary>Watches your RetroAchievements account for new unlocks (a pop-up for each) while ShinyForge runs.</summary>
    public static void StartWatching()
    {
        _poll?.Dispose();
        _poll = null;
        if (!Linked || !AppSettings.Current.AchievementsEnabled) return;
        _since = DateTime.UtcNow;
        _poll = new System.Threading.Timer(_ => _ = PollAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60));
    }

    public static void StopWatching() { _poll?.Dispose(); _poll = null; }

    /// <summary>Looks for new unlocks now (e.g. right after the emulator closed) instead of waiting for the next minute.</summary>
    public static Task PollNowAsync() => Linked ? PollAsync() : Task.CompletedTask;

    // ------------------------------------------------------------------ the emulator's sign-in
    /// <summary>
    /// Signs the emulator in: RetroAchievements' own emulator login (the one RetroArch uses) turns the user name + password
    /// into a login token. Only the token is kept - the password is sent to RetroAchievements once and forgotten.
    /// Returns (the user name as RetroAchievements spells it, the token), or throws with RetroAchievements' reason.
    /// </summary>
    public static async Task<(string User, string Token)> EmulatorLoginAsync(string user, string password)
    {
        var j = await Connect(new() { ["r"] = "login2", ["u"] = user, ["p"] = password });
        return ((string?)j["User"] ?? user, (string?)j["Token"] ?? throw new IOException("RetroAchievements sent no login token."));
    }

    /// <summary>Is the emulator's saved sign-in still good? Null when it is, else what's wrong.</summary>
    public static async Task<string?> CheckEmulatorLoginAsync(string user, string token)
    {
        try { await Connect(new() { ["r"] = "login2", ["u"] = user, ["t"] = token }); return null; }
        catch (Exception e) { return e.Message; }
    }

    private static async Task<JsonNode> Connect(Dictionary<string, string> form)
    {
        using var resp = await Http.PostAsync(Site + "/dorequest.php", new FormUrlEncodedContent(form));
        var text = await resp.Content.ReadAsStringAsync();
        JsonNode? j = null;
        try { j = JsonNode.Parse(text); } catch { }
        if (j?["Success"]?.GetValue<bool>() == true) return j;
        var why = (string?)j?["Error"] ?? (resp.IsSuccessStatusCode ? "RetroAchievements didn't accept it." : $"RetroAchievements answered {(int)resp.StatusCode}.");
        throw new InvalidOperationException(why);
    }

    private static int _polling;

    private static async Task PollAsync()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var arr = (await Get("API_GetUserRecentAchievements", $"u={Uri.EscapeDataString(AppSettings.Current.RaUser)}&m=30"))?.AsArray();
            if (arr == null) return;
            var shown = AchievementTracker.Data.RaShown;
            foreach (var a in arr.Reverse())
            {
                if (a == null || (int?)a["AchievementID"] is not { } id || shown.Contains(id)) continue;
                if (Date(a["Date"]) is not { } when || when < _since) continue; // only what's earned while ShinyForge runs
                lock (shown) shown.Add(id);
                _stale = DateTime.UtcNow;   // the list's numbers are read again
                var pts = (int?)a["Points"] ?? 0;
                AchievementTracker.Push((string?)a["Title"] ?? "", (string?)a["Description"] ?? "", pts >= 25 ? Tier.Gold : pts >= 10 ? Tier.Silver : Tier.Bronze,
                    (string?)a["GameTitle"] ?? "RetroAchievements", "https://media.retroachievements.org" + ((string?)a["BadgeURL"] ?? ""), retro: true, points: pts);
            }
        }
        catch (Exception e) { AppPaths.Log("RetroAchievements: " + e.Message); }
        finally { Interlocked.Exchange(ref _polling, 0); }
    }
}

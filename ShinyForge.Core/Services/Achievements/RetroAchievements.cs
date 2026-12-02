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
                var pts = (int?)a["Points"] ?? 0;
                AchievementTracker.Push((string?)a["Title"] ?? "", (string?)a["Description"] ?? "", pts >= 25 ? Tier.Gold : pts >= 10 ? Tier.Silver : Tier.Bronze,
                    (string?)a["GameTitle"] ?? "RetroAchievements", "https://media.retroachievements.org" + ((string?)a["BadgeURL"] ?? ""), retro: true, points: pts);
            }
        }
        catch (Exception e) { AppPaths.Log("RetroAchievements: " + e.Message); }
        finally { Interlocked.Exchange(ref _polling, 0); }
    }
}

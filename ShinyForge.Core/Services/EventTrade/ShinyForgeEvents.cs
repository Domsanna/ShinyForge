using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// ShinyForge's own event cards: the <c>events</c> folder of ShinyForge's GitHub repository, for cards that aren't in Project
/// Pokémon's Event Gallery. Every user gets them with the update checks (start + hourly), next to the gallery: each card goes in
/// its game's folder of the event files folder, inside "ShinyForge Events" (by card type: .wa9 = Legends Z-A, .wc9 = Scarlet &amp;
/// Violet...). Only the folder's newest commit is read from GitHub's commit feed (no rate limit); when it changed, the folder's
/// file list is read once and only new or changed cards are downloaded. Cards removed from the repository are removed here too;
/// nothing else is ever touched.
/// </summary>
public static class ShinyForgeEvents
{
    /// <summary>Where the cards are: ShinyForge's repository and folder (a test points these at another repository's folder).</summary>
    internal static string Repo = AppInfo.Repo, RepoFolder = "events", Branch = "main";
    public const string SubFolder = "ShinyForge Events";
    public const string StateFile = ".shinyforge-events.json";
    private static string Esc(string path) => Uri.EscapeDataString(path).Replace("%2F", "/");
    public static string FeedUrl => $"https://github.com/{Repo}/commits/{Branch}/{Esc(RepoFolder)}.atom";
    public static string TreeUrl(string commit) => $"https://api.github.com/repos/{Repo}/git/trees/{commit}:{Esc(RepoFolder)}?recursive=1";
    public static string RawUrl(string commit, string path) => $"https://raw.githubusercontent.com/{Repo}/{commit}/{Esc(RepoFolder)}/{Esc(path)}";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The last check's result for the trade window ("ShinyForge events: 3 cards"), empty before one.</summary>
    public static string Status { get; private set; } = "";

    public static EventGalleryState? ReadState(string? root = null)
    {
        try
        {
            var f = Path.Combine(root ?? EventFiles.Root, StateFile);
            return File.Exists(f) ? JsonSerializer.Deserialize<EventGalleryState>(File.ReadAllText(f)) : null;
        }
        catch { return null; }
    }

    /// <summary>The newest commit that changed the events folder, or null when the repository has no such folder.</summary>
    public static async Task<(string Commit, DateTime Date)?> LatestAsync(HttpClient http)
    {
        using var resp = await http.GetAsync(FeedUrl);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;   // no events folder yet
        resp.EnsureSuccessStatusCode();
        var feed = await resp.Content.ReadAsStringAsync();
        var sha = Regex.Match(feed, @"Commit/([0-9a-f]{40})");
        if (!sha.Success) return null;
        var date = Regex.Match(feed, @"<entry>.*?<updated>([^<]+)</updated>", RegexOptions.Singleline);
        return (sha.Groups[1].Value, date.Success && DateTime.TryParse(date.Groups[1].Value, out var d) ? d.ToUniversalTime() : DateTime.UtcNow);
    }

    /// <summary>Where a card of the repository's events folder goes (relative to the event files folder), or null for other files.</summary>
    public static string? MapPath(string repoPath) =>
        EventGallery.GameOf(Path.GetExtension(repoPath)) is { } game ? Path.Combine(game, SubFolder, Path.GetFileName(repoPath)) : null;

    /// <summary>
    /// Brings the cards up to date when the events folder changed. Returns a line for the user when something changed, null when
    /// it was already up to date. Throws when GitHub can't be reached.
    /// </summary>
    public static async Task<string?> UpdateAsync(Action<string> progress, string? root = null, bool force = false)
    {
        await Gate.WaitAsync();
        try
        {
            root ??= EventFiles.Root;
            using var http = WebClients.Make(TimeSpan.FromMinutes(5), githubJson: false);
            var latest = await LatestAsync(http);
            var state = ReadState(root);
            if (latest == null)
            {
                Status = "ShinyForge events: none shared yet";
                return null;
            }
            var (commit, date) = latest.Value;
            if (!force && state != null && state.Commit == commit)
            {
                Status = $"ShinyForge events: {state.Files.Count} card{(state.Files.Count == 1 ? "" : "s")}, up to date";
                return null;
            }

            progress("Checking ShinyForge's own event cards...");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            var tree = JsonNode.Parse(await http.GetStringAsync(TreeUrl(commit)))?["tree"]?.AsArray() ?? new JsonArray();
            var full = Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var written = new List<string>();
            var fetched = 0;
            foreach (var item in tree)
            {
                if (item?["type"]?.GetValue<string>() != "blob" || item["path"]?.GetValue<string>() is not { } path) continue;
                if (MapPath(path) is not { } rel) continue;
                var target = Path.GetFullPath(Path.Combine(root, rel));
                if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;   // never outside the folder
                var size = item["size"]?.GetValue<long>() ?? -1;
                var sha = item["sha"]?.GetValue<string>() ?? "";
                // unchanged: same size and the same git blob hash
                if (!(File.Exists(target) && new FileInfo(target).Length == size && BlobSha(target) == sha))
                {
                    var bytes = await http.GetByteArrayAsync(RawUrl(commit, path));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await File.WriteAllBytesAsync(target, bytes);
                    fetched++;
                }
                written.Add(rel);
            }
            // cards an older version of the folder had and this one doesn't (never anything else)
            if (state != null)
            {
                var keep = new HashSet<string>(written, StringComparer.OrdinalIgnoreCase);
                foreach (var rel in state.Files.Where(f => !keep.Contains(f)))
                    try
                    {
                        var f = Path.GetFullPath(Path.Combine(root, rel));
                        if (f.StartsWith(full, StringComparison.OrdinalIgnoreCase) && File.Exists(f)) File.Delete(f);
                    }
                    catch { }
            }
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, StateFile), JsonSerializer.Serialize(new EventGalleryState
                { Commit = commit, CommitDate = date, Downloaded = DateTime.UtcNow, Files = written }));
            var removed = state?.Files.Count(f => !written.Contains(f, StringComparer.OrdinalIgnoreCase)) ?? 0;
            AppPaths.Log($"ShinyForge events {commit[..7]}: {written.Count} cards ({fetched} downloaded, {removed} removed) in {root}");
            Status = $"ShinyForge events: {written.Count} card{(written.Count == 1 ? "" : "s")} (updated {date.ToLocalTime():d MMM yyyy})";
            if (fetched == 0 && removed == 0) return null;
            EventFiles.Reload();
            EventGallery.RaiseUpdated();
            return Status;
        }
        finally { Gate.Release(); }
    }

    /// <summary>The update check's quiet form: never throws, only logs.</summary>
    public static async Task UpdateQuietly()
    {
        try
        {
            var said = await UpdateAsync(s => AppPaths.Log(s));
            if (said != null) AppPaths.Log(said);
        }
        catch (Exception e)
        {
            Status = "ShinyForge events: couldn't check (offline?)";
            AppPaths.Log("ShinyForge events update: " + e.Message);
        }
    }

    /// <summary>Git's blob hash of a file ("blob &lt;size&gt;\0" + bytes, SHA-1) - what GitHub's file list gives for each file.</summary>
    internal static string BlobSha(string file)
    {
        try
        {
            var data = File.ReadAllBytes(file);
            var head = System.Text.Encoding.ASCII.GetBytes($"blob {data.Length}\0");
            return Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData([.. head, .. data]));
        }
        catch { return ""; }
    }
}

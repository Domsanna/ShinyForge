using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>What the event files folder holds: the gallery commit it came from and the files ShinyForge put there.</summary>
public sealed class EventGalleryState
{
    public string Commit { get; set; } = "";
    public DateTime CommitDate { get; set; }
    public DateTime Downloaded { get; set; }
    /// <summary>Paths (relative to the folder) ShinyForge wrote - only these are ever removed by an update.</summary>
    public List<string> Files { get; set; } = new();
}

/// <summary>
/// Keeps the event files folder (<see cref="EventFiles.Root"/>) up to date with Project Pokémon's Event Gallery, which Project
/// Pokémon publishes on GitHub (projectpokemon/EventsGallery - the same files as projectpokemon.org's Event Gallery pages).
/// The newest commit is read from GitHub's commit feed (no API rate limit); when it is newer than the folder's, the gallery zip
/// is downloaded and sorted into one folder per game. Files the user added are never touched; files an older gallery had and
/// the new one doesn't are removed. Runs with the update checks (start + hourly).
/// </summary>
public static class EventGallery
{
    public const string Repo = "projectpokemon/EventsGallery";
    public const string Branch = "master";
    public const string StateFile = ".shinyforge-gallery.json";
    public static string FeedUrl => $"https://github.com/{Repo}/commits/{Branch}.atom";
    public static string ZipUrl(string commit) => $"https://codeload.github.com/{Repo}/zip/{commit}";

    public const string SV = "Pokemon Scarlet & Violet", ZA = "Pokemon Legends Z-A", SWSH = "Pokemon Sword & Shield",
        BDSP = "Pokemon Brilliant Diamond & Shining Pearl", PLA = "Pokemon Legends Arceus", LGPE = "Pokemon Let's Go Pikachu & Let's Go Eevee",
        G7 = "Pokemon Sun, Moon, Ultra Sun & Ultra Moon", G6 = "Pokemon X, Y, Omega Ruby & Alpha Sapphire",
        G5 = "Pokemon Black, White, Black 2 & White 2", G4 = "Pokemon Diamond, Pearl, Platinum, HeartGold & SoulSilver",
        G3 = "Pokemon Ruby, Sapphire, Emerald, FireRed & LeafGreen", G2 = "Pokemon Gold, Silver & Crystal", G1 = "Pokemon Red, Blue & Yellow",
        Unreleased = "_Unreleased & Debug Events (not legal)", Extras = "_Extras", Other = "Other Events";

    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The last check's result for the windows ("Event files: up to date (gallery of 13 Nov 2026)").</summary>
    public static string Status { get; private set; } = "";

    /// <summary>Raised (on a background thread) after the folder was updated (the gallery or ShinyForge's own events).</summary>
    public static event Action? Updated;

    internal static void RaiseUpdated() => Updated?.Invoke();

    public static EventGalleryState? ReadState(string? root = null)
    {
        try
        {
            var f = Path.Combine(root ?? EventFiles.Root, StateFile);
            return File.Exists(f) ? JsonSerializer.Deserialize<EventGalleryState>(File.ReadAllText(f)) : null;
        }
        catch { return null; }
    }

    /// <summary>The newest gallery commit on GitHub and its date.</summary>
    public static async Task<(string Commit, DateTime Date)> LatestAsync(HttpClient http)
    {
        var feed = await http.GetStringAsync(FeedUrl);
        var sha = Regex.Match(feed, @"Commit/([0-9a-f]{40})");
        if (!sha.Success) throw new IOException("GitHub's list of Event Gallery changes couldn't be read.");
        var date = Regex.Match(feed, @"<entry>.*?<updated>([^<]+)</updated>", RegexOptions.Singleline);
        return (sha.Groups[1].Value, date.Success && DateTime.TryParse(date.Groups[1].Value, out var d) ? d.ToUniversalTime() : DateTime.UtcNow);
    }

    /// <summary>
    /// Checks GitHub and updates the folder when the gallery changed (or the folder has none of it yet). Returns a line for
    /// the user when something was downloaded, null when it was already up to date. Throws when GitHub can't be reached.
    /// </summary>
    public static async Task<string?> UpdateAsync(Action<string> progress, string? root = null, bool force = false)
    {
        await Gate.WaitAsync();
        try
        {
            root ??= EventFiles.Root;
            using var http = WebClients.Make(TimeSpan.FromMinutes(15), githubJson: false);
            var (commit, date) = await LatestAsync(http);
            var state = ReadState(root);
            if (!force && state != null && state.Commit == commit && Directory.Exists(root))
            {
                Status = $"Event files: up to date (Project Pokémon's Event Gallery of {date.ToLocalTime():d MMM yyyy})";
                return null;
            }

            progress("Downloading Project Pokémon's Event Gallery (about 25 MB)...");
            var tmp = Path.Combine(Path.GetTempPath(), $"ShinyForge-gallery-{Guid.NewGuid():N}.zip");
            try
            {
                using (var resp = await http.GetAsync(ZipUrl(commit), HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync();
                    await using var dst = File.Create(tmp);
                    var buf = new byte[1 << 20];
                    long done = 0, last = 0; int n;
                    while ((n = await src.ReadAsync(buf)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n));
                        done += n;
                        if (Environment.TickCount64 - last > 1000) { last = Environment.TickCount64; progress($"Downloading the Event Gallery... {done / 1048576} MB"); }
                    }
                }

                progress("Sorting the event files into one folder per game...");
                var written = Install(tmp, root, state);
                var newState = new EventGalleryState { Commit = commit, CommitDate = date, Downloaded = DateTime.UtcNow, Files = written };
                File.WriteAllText(Path.Combine(root, StateFile), JsonSerializer.Serialize(newState));
                WriteReadme(root);
                AppPaths.Log($"Event Gallery {commit[..7]} ({date:yyyy-MM-dd}): {written.Count} files in {root}");
            }
            finally { try { File.Delete(tmp); } catch { } }

            EventFiles.Reload();
            Status = $"Event files: updated to Project Pokémon's Event Gallery of {date.ToLocalTime():d MMM yyyy} ({EventFiles.Loaded:N0} cards)";
            Updated?.Invoke();
            return Status;
        }
        finally { Gate.Release(); }
    }

    /// <summary>The update check's quiet form: never throws, only logs (the start / hourly checks).</summary>
    public static async Task UpdateQuietly()
    {
        try
        {
            var said = await UpdateAsync(s => AppPaths.Log(s));
            if (said != null) AppPaths.Log(said);
        }
        catch (Exception e)
        {
            Status = "Event files: couldn't check for updates (offline?)";
            AppPaths.Log("Event Gallery update: " + e.Message);
        }
        await ShinyForgeEvents.UpdateQuietly();   // and ShinyForge's own cards, the same way
    }

    /// <summary>Unpacks the gallery zip into the per-game folders; returns the files written (relative paths).</summary>
    internal static List<string> Install(string zipFile, string root, EventGalleryState? old)
    {
        Directory.CreateDirectory(root);
        var full = Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var written = new List<string>();
        using (var zip = ZipFile.OpenRead(zipFile))
            foreach (var e in zip.Entries)
            {
                if (e.Name.Length == 0) continue;
                var slash = e.FullName.IndexOf('/');
                if (slash < 0 || MapPath(e.FullName[(slash + 1)..]) is not { } rel) continue;
                var target = Path.GetFullPath(Path.Combine(root, rel));
                if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;   // never outside the folder
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (!(File.Exists(target) && new FileInfo(target).Length == e.Length && SameBytes(e, target)))
                    e.ExtractToFile(target, overwrite: true);
                written.Add(rel);
            }
        // files an older gallery put here and this one doesn't have any more (never the user's own)
        if (old != null)
        {
            var keep = new HashSet<string>(written, StringComparer.OrdinalIgnoreCase);
            foreach (var rel in old.Files.Where(f => !keep.Contains(f)))
                try
                {
                    var f = Path.GetFullPath(Path.Combine(root, rel));
                    if (f.StartsWith(full, StringComparison.OrdinalIgnoreCase) && File.Exists(f)) File.Delete(f);
                }
                catch { }
        }
        return written;
    }

    private static bool SameBytes(ZipArchiveEntry e, string file)
    {
        try
        {
            using var a = e.Open();
            using var b = File.OpenRead(file);
            var x = new byte[81920]; var y = new byte[81920];
            while (true)
            {
                var n = a.ReadAtLeast(x, x.Length, throwOnEndOfStream: false);
                var m = b.ReadAtLeast(y, y.Length, throwOnEndOfStream: false);
                if (n != m || !x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, m))) return false;
                if (n == 0) return true;
            }
        }
        catch { return false; }
    }

    /// <summary>The game folder a card format belongs to.</summary>
    internal static string? GameOf(string ext) => ext.ToLowerInvariant() switch
    {
        ".wc9" => SV, ".wa9" => ZA, ".wc8" => SWSH, ".wb8" => BDSP, ".wa8" => PLA, ".wb7" or ".wb7full" => LGPE,
        ".wc7" or ".wc7full" => G7, ".wc6" or ".wc6full" => G6, ".pgf" or ".wc5full" => G5, ".pcd" or ".pgt" or ".wc4" => G4,
        _ => null,
    };

    /// <summary>
    /// Where a gallery file goes (path inside the repository, '/'-separated) - relative to the event files folder, or null to
    /// leave it out. Unknown new gallery folders land in "Other Events" so a new game's cards are still read.
    /// </summary>
    public static string? MapPath(string repoPath)
    {
        var p = repoPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0) return null;
        string Join(string first, IEnumerable<string> rest) => Path.Combine(new[] { first }.Concat(rest).ToArray());
        if (p.Length == 1) return p[0].Equals("README.md", StringComparison.OrdinalIgnoreCase) ? "About - Project Pokemon Events Gallery.md" : null;
        switch (p[0])
        {
            case "Unreleased": return Join(Unreleased, p.Skip(1));
            case "Extras": return Join(Extras, p.Skip(1));
            case "PKHeX Legality":
                if (p[^1].EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return null;
                return GameOf(Path.GetExtension(p[^1])) is { } g ? Path.Combine(g, "PKHeX Legality Fixes", p[^1]) : Path.Combine(Extras, "PKHeX Legality Fixes", p[^1]);
            case "Released": break;
            default: return null;
        }
        if (p.Length < 3) return Join(Other, p.Skip(1));
        var gen = p[1];
        var rest = p.Skip(2).ToArray();
        string? game = (gen, rest[0]) switch
        {
            ("Gen 9", "SV") => SV, ("Gen 9", "ZA") => ZA,
            ("Gen 8", "SwSh") => SWSH, ("Gen 8", "BDSP") => BDSP, ("Gen 8", "PLA") => PLA,
            ("Gen 7", "Switch") => LGPE, ("Gen 7", "3DS") => G7,
            _ => null,
        };
        if (game != null) return Join(game, rest.Skip(1));
        if (gen == "Gen 8" && rest[0] == "HOME Simulated WCs" && rest.Length >= 2)
            return Path.Combine(GameOf(Path.GetExtension(rest[^1])) ?? SWSH, "HOME Simulated Wondercards", rest[^1]);
        game = gen switch { "Gen 6" => G6, "Gen 5" => G5, "Gen 4" => G4, "Gen 3" => G3, "Gen 2" => G2, "Gen 1" => G1, _ => null };
        return game != null ? Join(game, rest) : Join(Other, p.Skip(1));
    }

    private static void WriteReadme(string root)
    {
        try
        {
            File.WriteAllText(Path.Combine(root, "README.txt"),
                "POKEMON EVENT FILES\r\n===================\r\n\r\n" +
                "Project Pokemon's Event Gallery (github.com/projectpokemon/EventsGallery, the same files as\r\n" +
                "projectpokemon.org/home/files/category/2-event-gallery/), sorted into one folder per game. ShinyForge checks for a\r\n" +
                "newer gallery with its update checks (at start and every hour) and updates this folder by itself.\r\n\r\n" +
                "ShinyForge's Trade bot reads the wonder cards in the game folders (Settings > Paths > Event files folder) and offers\r\n" +
                "them next to PKHeX's own event database under \"Event Pokemon\". Cards PKHeX already has are not listed twice, and a\r\n" +
                "card PKHeX can't make legal is never traded. Folders starting with \"_\" are never read:\r\n" +
                "  _Unreleased & Debug Events (not legal)   test / debug cards that were never handed out\r\n" +
                "  _Extras                                  Project Pokemon's tracking spreadsheets and a zip of PCD cards\r\n\r\n" +
                "Each game folder also keeps the gallery's other files for that game: Gen 1-3 Pokemon files (.pk1/.pk2/.pk3), e-Reader\r\n" +
                "cards, Dream World, C-Gear / Pokedex skins, musicals, Pokemon World Tournament files, QR codes, and Sword/Shield\r\n" +
                "Wild Area, Scarlet/Violet Raid and Outbreak event data. The trade bot uses only the wonder cards; open the rest with\r\n" +
                "PKHeX (drag a file onto a box slot) or the tools in \"About - Project Pokemon Events Gallery.md\".\r\n\r\n" +
                "ShinyForge's own cards (github.com/Domsanna/ShinyForge, events folder - cards that aren't in the gallery) go in\r\n" +
                "\"ShinyForge Events\" inside each game folder and are kept up to date the same way.\r\n\r\n" +
                "You can add your own cards to a game folder: updates never remove or replace files the gallery doesn't have.\r\n" +
                "Files from the gallery itself are replaced by the gallery's newest copy. Restart ShinyForge after adding cards.\r\n");
        }
        catch { }
    }
}

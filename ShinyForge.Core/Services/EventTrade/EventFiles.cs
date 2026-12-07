using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.EventTrade;

/// <summary>
/// The event files folder: wonder cards downloaded from Project Pokémon's Event Gallery, one folder per game
/// ("Pokemon Scarlet &amp; Violet", "Pokemon Sword &amp; Shield"...). Its cards are added to PKHeX's event database the same way
/// PKHeX and SysBot read an "mgdb" folder, so the trade bot can give them out and PKHeX's legality check knows them. Folders
/// starting with "_" (unreleased / debug cards, extras) are never read.
/// </summary>
public static class EventFiles
{
    public const string RootName = "Pokemon Event Files";

    /// <summary>Card file types PKHeX reads (Gen 4 and newer).</summary>
    private static readonly HashSet<string> CardExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pcd", ".pgt", ".wc4", ".pgf", ".wc5full", ".wc6", ".wc6full", ".wc7", ".wc7full", ".wb7", ".wb7full",
        ".wc8", ".wb8", ".wa8", ".wc9", ".wa9",
    };

    /// <summary>Default: portable = next to ShinyForge.exe, installed = Documents\ShinyForge\Pokemon Event Files.</summary>
    public static string DefaultRoot => AppPaths.IsPortable
        ? Path.Combine(AppPaths.LaunchDir, RootName)
        : Path.Combine(OsInfo.DocumentsDir, "ShinyForge", RootName);

    /// <summary>The event files folder: the one chosen in Settings, else <see cref="DefaultRoot"/>.</summary>
    public static string Root => string.IsNullOrWhiteSpace(AppSettings.Current.EventFilesRoot) ? DefaultRoot : AppSettings.Current.EventFilesRoot.Trim();

    private static readonly object Gate = new();
    private static bool _loaded;

    /// <summary>How many cards the folder added to PKHeX's event database (0 before <see cref="EnsureLoaded"/>).</summary>
    public static int Loaded { get; private set; }

    /// <summary>Adds the folder's cards to PKHeX's event database (once per start, and after <see cref="Reload"/>).</summary>
    public static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var folders = CardFolders(Root);
                if (folders.Length == 0 && Loaded == 0) return;
                EncounterEvent.RefreshMGDB(folders);
                Loaded = All().Count();
                AppPaths.Log($"Event files: {Loaded} cards from {folders.Length} folders in {Root}");
            }
            catch (Exception e) { AppPaths.Log("Event files: " + e.Message); }
        }
    }

    /// <summary>Reads the folder again (after an Event Gallery update) - the trade bot's list follows at its next refresh.</summary>
    public static void Reload()
    {
        lock (Gate) _loaded = false;
        EnsureLoaded();
        EventCatalog.Reset();
    }

    /// <summary>The cards read from the folder (PKHeX's external event database).</summary>
    public static IEnumerable<MysteryGift> All() =>
        EncounterEvent.EGDB_G4.Cast<MysteryGift>()
            .Concat(EncounterEvent.EGDB_G5).Concat(EncounterEvent.EGDB_G6).Concat(EncounterEvent.EGDB_G7).Concat(EncounterEvent.EGDB_G7GG)
            .Concat(EncounterEvent.EGDB_G8).Concat(EncounterEvent.EGDB_G8A).Concat(EncounterEvent.EGDB_G8B)
            .Concat(EncounterEvent.EGDB_G9).Concat(EncounterEvent.EGDB_G9A);

    /// <summary>
    /// The top-most folders holding card files, inside the game folders (not "_..." ones). Only folders with cards are read,
    /// so raid / outbreak data and QR-code pictures next to them are never mistaken for cards. PKHeX reads sub-folders too.
    /// </summary>
    public static string[] CardFolders(string root)
    {
        if (!Directory.Exists(root)) return Array.Empty<string>();
        var withCards = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in Directory.EnumerateDirectories(root))
        {
            if (Path.GetFileName(game).StartsWith('_')) continue;
            foreach (var f in Directory.EnumerateFiles(game, "*", SearchOption.AllDirectories))
                if (CardExtensions.Contains(Path.GetExtension(f)))
                    withCards.Add(Path.GetDirectoryName(f)!);
        }
        // drop a folder whose parent folder is already read (PKHeX reads sub-folders itself)
        var top = new List<string>();
        foreach (var d in withCards)
            if (!top.Any(t => d.StartsWith(t + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) top.Add(d);
        return top.ToArray();
    }
}

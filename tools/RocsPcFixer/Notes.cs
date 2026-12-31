using System.Text;

namespace RocsPcFixer;

/// <summary>The two text files: what each remaining Pokémon needs, and the report of every change.</summary>
internal static class Notes
{
    public const string NeedsName = "What each Pokemon needs.txt";

    private enum Group { Tracker, Check, Replace, Decide }

    private static readonly (Group Group, string Title)[] Titles =
    [
        (Group.Tracker, "NEEDS A HOME TRACKER  (files in the Tracker folder)"),
        (Group.Check, "MAY BE FIXABLE OR GENUINE, NEEDS CHECKING  (files in the Unfixed folder)"),
        (Group.Decide, "ONLY POSSIBLE WITH A NEW PID/IVs  (files in the Unfixed folder)"),
        (Group.Replace, "CANNOT BE FIXED, NEEDS REPLACING  (files in the Unfixed folder)"),
    ];

    private static (Group, string) Need(Entry e, bool rebuild)
    {
        var (path, name, wrong) = (e.Path, e.FileName, e.Remaining);
        bool Has(string s) => name.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (e.Status == Status.Tracker)
            return (Group.Tracker, "Needs a real HOME tracker. Move it into Pokemon HOME and back out so HOME assigns one. Do not type in a made-up tracker.");
        if (Has("Cosplay"))
            return (Group.Replace, "Cannot be legal in this format. Cosplay Pikachu can never leave Omega Ruby / Alpha Sapphire. Keep the .pk6 version.");
        if (e.Species == "Arceus")
            return (Group.Replace, "The in-game Arceus event (Azure Flute) was never released. Replace it with a distributed event Arceus.");
        if (e.Species is "Darkrai" or "Shaymin" && !wrong.Contains("Mystery Gift"))
            return (Group.Replace, "Does not match any legal way to get this Pokemon in its game. Replace it with a real event one.");
        if (Has("Celebi {Illegal}"))
            return (Group.Replace, "This Celebi was never available with these details. Replace it with a real event Celebi.");
        if (Has("{E-AR}"))
            return (Group.Replace, "Not legal in English: this one was only given out in Japan. Replace it with the Japanese version.");
        if (wrong.Contains("Non Japanese Mew"))
            return (Group.Replace, "Not legal in English: the Faraway Island Mew was only released in Japan. Replace it with a Japanese one or another event Mew.");
        if (e.Species == "Mew" && wrong.Contains("OT Name too long"))
            return (Group.Replace, "The trainer name is too long for a Japanese game, and this Mew was only released in Japan. Replace it.");
        if (wrong.Contains("Unreleased event"))
            return (Group.Replace, "This event was never released for this language and game. Replace it with a released one.");
        if (e.Shiny && wrong.Contains("shiny mismatch") || e.Shiny && Has("HADOU"))
            return (Group.Replace, "This event could never be shiny. Replace it with one that isn't.");
        if (wrong.Contains("nicknamed") && Has("HRB2010"))
            return (Group.Replace, "The file's data is corrupted. Needs a clean copy of this event from another source.");
        if (e.Species == "Mew" && e.IsGameBoy)
            return (Group.Replace, "This is what the in-game Mew glitch gives, not a real distribution. Replace it with an event Mew (for example OT GF, ID 22796).");
        if (!rebuild && (wrong.Contains("PID+") || path.Contains("Daycare Eggs")))
            return (Group.Decide, "Its PID and IVs (or its stats) can't exist in the game. Run the fixer again and let it give this Pokemon new ones, or replace it.");
        if (wrong.Contains("Mystery Gift") || path.Contains("/GTS/") || path.Contains("Daisuki") || Has("[TRU]"))
            return (Group.Check, "PKHeX has no matching event on record, so it may be genuine. Find its original wonder card. Without one, treat it as unverified.");
        if (path.Contains("XDCOLO") && e.Species is "Rapidash" or "Ponyta" or "Teddiursa")
            return (Group.Check, "Looks like an XD Shadow Pokemon that was exported wrongly. Export it from the XD save again.");
        if (wrong.Contains("PID+"))
            return (Group.Replace, "Its PID and IVs can't exist together, and no legal version with the same trainer, nature and gender was found. Replace it with a genuine copy.");
        return (Group.Check, "Does not match any place it could have been caught or hatched. Check its location, level, ball and version in PKHeX, or replace it.");
    }

    public static string Needs(IReadOnlyCollection<Entry> left, bool rebuild)
    {
        var groups = left.Select(e => (Entry: e, Need: Need(e, rebuild))).ToLookup(x => x.Need.Item1);
        var shown = Titles.Where(t => groups.Contains(t.Group)).ToList();
        var text = new StringBuilder();
        text.AppendLine("WHAT THE REMAINING POKEMON NEED").AppendLine();
        text.AppendLine(left.Count == 0 ? "Nothing: every Pokemon in the collection is legal." : $"{left.Count:N0} Pokemon in the collection are still not legal.");
        text.AppendLine("Paths are the same in this folder and in the collection.").AppendLine();
        for (var i = 0; i < shown.Count; i++) text.AppendLine($"   {groups[shown[i].Group].Count(),5:N0}  {i + 1}. {shown[i].Title}");
        for (var i = 0; i < shown.Count; i++)
        {
            text.AppendLine().AppendLine().AppendLine(new string('=', 90)).AppendLine($"{i + 1}. {shown[i].Title}").AppendLine(new string('=', 90));
            foreach (var need in groups[shown[i].Group].GroupBy(x => x.Need.Item2).OrderByDescending(g => g.Count()))
            {
                text.AppendLine().AppendLine($"WHAT IT NEEDS ({need.Count():N0}): {need.Key}").AppendLine();
                foreach (var (e, _) in need) text.AppendLine($"   {e.Path}");
            }
        }
        return text.ToString();
    }

    public static string Report(IEnumerable<Entry> entries)
    {
        var text = new StringBuilder();
        text.AppendLine("Result,Species,Shiny,Format,Why it was illegal,What was changed,What is still wrong,File");
        foreach (var e in entries.OrderByDescending(e => e.Status).ThenBy(e => e.Path, StringComparer.Ordinal))
            text.AppendLine(string.Join(',', new[] { e.Status.ToString(), e.Species, e.Shiny ? "yes" : "", e.Format, e.Problem, e.Changes, e.Remaining, e.Path }.Select(Cell)));
        return text.ToString();
    }

    // a cell that starts with one of these would be run as a formula by Excel
    private static string Cell(string s)
    {
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.AsSpan().ContainsAny(',', '"', '\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}

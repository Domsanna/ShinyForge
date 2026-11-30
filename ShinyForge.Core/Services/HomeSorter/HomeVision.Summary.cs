using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services.HomeSorter;

/// <summary>Reading the Pokémon summary screen in HOME.</summary>
public static partial class HomeVision
{
    /// <summary>
    /// The national dex number on the summary ("No. 0111"). Windows' OCR mangles thin 1s ("No.Ol 11", "No. 01 7 1"), so:
    /// every reading is cleaned up (O→0, l/I/|/!→1) and must give 4 digits, and the number is checked against the species
    /// name next to it (PKHeX's species names): an exact name wins, otherwise a number needs the name or a second reading
    /// to agree. -1 = not readable.
    /// </summary>
    public static int ReadDex(RgbImage img, string homeLanguage = "en")
    {
        var votes = new Dictionary<int, int>();
        var texts = TextRecognition.Available ? TextRecognition.ReadAll(Crop(img, DexBox), "en") : Read(img, DexBox) is { } one ? new[] { one } : Array.Empty<string>();
        foreach (var raw in texts)
        {
            var t = raw.Trim();
            var at = t.IndexOf('.');                       // after "No."
            if (at >= 0) t = t[(at + 1)..];
            else if (t.StartsWith("No", StringComparison.OrdinalIgnoreCase)) t = t[2..];
            t = Regex.Replace(t, @"[Oo]", "0");
            t = Regex.Replace(t, @"[lIi|!\]\[]", "1");
            t = Regex.Replace(t, @"\s+", "");
            var m = Regex.Match(t, @"^(\d{4})");
            if (!m.Success || int.Parse(m.Groups[1].Value) is not (> 0 and <= 1025) and var bad) continue;
            var d = int.Parse(m.Groups[1].Value);
            votes[d] = votes.GetValueOrDefault(d) + 1;
        }
        var (nameDex, exact) = SpeciesNames.Find(Clean(Read(img, NameBox, lang: homeLanguage) ?? ""), homeLanguage);
        if (nameDex > 0 && (exact || votes.ContainsKey(nameDex))) return nameDex;   // the name decides / confirms
        var best = votes.OrderByDescending(v => v.Value).FirstOrDefault();
        if (best.Value >= 2) return best.Key;                                        // two readings agree
        if (nameDex > 0 && votes.Count == 0) return nameDex;                         // digits unreadable, name close enough
        return votes.Count == 1 && nameDex <= 0 && best.Value == 1 && SpeciesNames.Count == 0 ? best.Key : -1;
    }

    /// <summary>Species names → national dex number, from PKHeX (per HOME language), with a fuzzy match for OCR slips.</summary>
    /// <summary>Natures, abilities and moves as the games spell them (PKHeX's lists): OCR slips like "H a Sty", "t Swim" or
    /// "• Fire Punch" become "Hasty", "Swift Swim", "Fire Punch", so the same Pokémon always gets the same details.</summary>
    public static class GameText
    {
        public enum Kind { Nature, Ability, Move }
        private static readonly Dictionary<(string, Kind), Dictionary<string, string>> Lists = new();
        private static string Key(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static Dictionary<string, string> For(string lang, Kind kind)
        {
            lock (Lists)
            {
                if (Lists.TryGetValue((lang, kind), out var d)) return d;
                d = new Dictionary<string, string>();
                try
                {
                    var code = lang switch { "zh-Hans" => "zh-Hans", "zh-Hant" => "zh-Hant", _ => lang.Split('-')[0] };
                    var s = PKHeX.Core.GameInfo.GetStrings(code);
                    var names = kind switch { Kind.Nature => s.natures, Kind.Ability => s.abilitylist, _ => s.movelist };
                    foreach (var n in names.Skip(kind == Kind.Nature ? 0 : 1)) if (Key(n).Length > 0) d.TryAdd(Key(n), n);
                }
                catch (Exception e) { AppPaths.Log($"HOME sorter: {kind} names for {lang}: {e.Message}"); }
                return Lists[(lang, kind)] = d;
            }
        }

        /// <summary>The real name for an OCR'd one: exact, else the one closest name (a few letters off), else the one name
        /// that ends with / contains what was read; the text as read when nothing fits for sure.</summary>
        public static string Canon(string text, Kind kind, string lang)
        {
            var key = Key(text);
            if (key.Length < 3) return text;
            var d = For(lang, kind);
            if (d.Count == 0) return text;
            if (d.TryGetValue(key, out var exact)) return exact;
            var limit = Math.Max(1, key.Length / 4);
            var near = d.Select(kv => (kv.Value, Dist: Math.Abs(kv.Key.Length - key.Length) > limit ? 99 : TextDistance.Between(kv.Key, key)))
                .Where(x => x.Dist <= limit).OrderBy(x => x.Dist).ToList();
            if (near.Count > 0 && (near.Count == 1 || near[1].Dist > near[0].Dist)) return near[0].Value;
            if (key.Length >= 4)
            {
                var part = d.Where(kv => kv.Key.EndsWith(key) || kv.Key.StartsWith(key)).Select(kv => kv.Value).Distinct().ToList();
                if (part.Count == 1) return part[0];
            }
            return text.TrimStart('•', '·', '-', '*', ' ');
        }
    }

    public static class SpeciesNames
    {
        private static readonly Dictionary<string, Dictionary<string, int>> ByLang = new();
        public static int Count { get; private set; }

        private static string Key(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static Dictionary<string, int> For(string lang)
        {
            lock (ByLang)
            {
                if (ByLang.TryGetValue(lang, out var d)) return d;
                d = new Dictionary<string, int>();
                try
                {
                    var code = lang switch { "zh-Hans" => "zh-Hans", "zh-Hant" => "zh-Hant", _ => lang.Split('-')[0] };
                    var names = PKHeX.Core.GameInfo.GetStrings(code).specieslist;
                    for (var i = 1; i < names.Length && i <= 1025; i++) d.TryAdd(Key(names[i]), i);
                }
                catch (Exception e) { AppPaths.Log("HOME sorter: species names for " + lang + ": " + e.Message); }
                Count = Math.Max(Count, d.Count);
                return ByLang[lang] = d;
            }
        }

        /// <summary>(dex, exact) for an OCR'd name: exact match, else the only name at most 2 letters off; (-1, false) if none.</summary>
        public static (int Dex, bool Exact) Find(string name, string lang)
        {
            var key = Key(name);
            if (key.Length < 3) return (-1, false);
            var d = For(lang);
            if (d.TryGetValue(key, out var exact)) return (exact, true);
            var close = d.Where(kv => Math.Abs(kv.Key.Length - key.Length) <= 2 && TextDistance.Between(kv.Key, key) <= 2).Select(kv => kv.Value).Distinct().ToList();
            return close.Count == 1 ? (close[0], false) : (-1, false);
        }

    }

    /// <summary>Everything on the summary screen. Only the dex number is required; anything unreadable stays empty.</summary>
    public static HomeMon? ReadSummary(RgbImage img, string homeLanguage, string otLanguage)
    {
        var dex = ReadDex(img, homeLanguage);
        if (dex <= 0) return null;
        var mon = new HomeMon { Dex = dex };
        mon.Species = Clean(Read(img, NameBox, lang: homeLanguage) ?? "");
        mon.Level = ReadLevel(img);
        if (otLanguage.Length > 0) mon.OtName = Clean(Read(img, OtNameBox, lang: otLanguage) ?? "");
        if (Regex.Match((Read(img, OtIdBox, digits: true) ?? "").Replace(" ", ""), @"(\d{1,6})") is { Success: true } id) mon.OtId = int.Parse(id.Groups[1].Value);
        mon.Nature = GameText.Canon(Clean(Read(img, NatureBox, lang: homeLanguage) ?? ""), GameText.Kind.Nature, homeLanguage);
        mon.Stats = ReadStats(img);
        mon.Moves = (Read(img, MovesBox, lang: homeLanguage) ?? "").Split('\n').Select(Clean).Where(m => m.Length > 2).Take(4)
            .Select(m => GameText.Canon(m, GameText.Kind.Move, homeLanguage)).ToList();
        mon.Ability = GameText.Canon(Clean(Read(img, AbilityBox, lang: homeLanguage) ?? ""), GameText.Kind.Ability, homeLanguage);
        mon.Language = Clean(Read(img, LanguageBox) ?? "").ToUpperInvariant();
        mon.Gender = ReadGender(img);
        mon.Shiny = StdDevSum(img, ShinyBox) > 30;
        mon.Alpha = StdDevSum(img, AlphaBox) > 40;
        mon.Gigantamax = Count(img, GmaxBox, (r, g, b) => r >= 196 && g >= 32 && g <= 220 && b >= 88 && b <= 235 && r > g + 60) * 1080.0 * 1080 / (img.Height * img.Height) > 250;
        mon.Ball = References.Ball(img);
        (mon.PrimaryType, mon.SecondaryType) = References.Types(img);
        mon.OriginMark = References.Origin(img);
        // GO: its origin mark, else the "Seems to have been first met in Pokémon GO" line (HOME in English)
        mon.FromGo = mon.OriginMark == "go" || Regex.IsMatch(Read(img, MetBox, lang: homeLanguage) ?? "", @"Pok[eé]mon\s*G[O0]\b", RegexOptions.IgnoreCase);
        mon.Marks = MarkX.Select(x => MarkAt(img, x, MarkY, MarkR)).ToArray();
        return mon;
    }

    /// <summary>The part after "Lv." with letters OCR confuses with digits turned back into digits ("Lv. S" → 5).</summary>
    /// <summary>The level: OCR first (each good read teaches the digit shapes), the learned shapes when OCR drops the
    /// digits - Windows OCR skips a lone "5" or thin "1"s, which made level 5 and level 11 Pokémon "Lv. 0".</summary>
    public static int ReadLevel(RgbImage img)
    {
        var crop = Crop(img, LevelBox);
        var glyphs = LevelGlyphs(crop);
        foreach (var t in TextRecognition.Available ? TextRecognition.ReadAll(crop, "en") : new[] { Read(img, LevelBox) ?? "" })
            if (Regex.Match(LevelDigits(t), @"(\d{1,3})\s*$") is { Success: true } lv
                && int.Parse(lv.Groups[1].Value) is var l and >= 1 and <= 100
                && (glyphs.Count == 0 || glyphs.Count == lv.Groups[1].Value.Length))
            {
                LevelDigitShapes.Learn(crop, l.ToString(), glyphs);
                return l;
            }
        return glyphs.Count > 0 && LevelDigitShapes.Read(crop, glyphs) is { } v and >= 1 and <= 100 ? v : 0;
    }

    private static string LevelDigits(string t)
    {
        var at = t.IndexOf('.');
        var tail = at >= 0 ? t[(at + 1)..] : Regex.Replace(t, @"^\s*L\s*[vV]", "");
        var map = new Dictionary<char, char> { ['O'] = '0', ['o'] = '0', ['D'] = '0', ['l'] = '1', ['I'] = '1', ['i'] = '1', ['|'] = '1', ['!'] = '1',
            ['S'] = '5', ['s'] = '5', ['B'] = '8', ['Z'] = '2', ['z'] = '2', ['G'] = '6', ['b'] = '6', ['q'] = '9', ['g'] = '9', ['A'] = '4', ['T'] = '7' };
        return new string(tail.Select(c => map.GetValueOrDefault(c, c)).ToArray()).Trim();
    }

    /// <summary>Female = enough red in the gender spot, male = enough blue (Pokémon Automation's 1% rule), else genderless.</summary>
    private static string ReadGender(RgbImage img)
    {
        var total = Area(img, GenderBox);
        var red = Count(img, GenderBox, (r, g, b) => r >= 150 && g <= 100 && b <= 100);
        var blue = Count(img, GenderBox, (r, g, b) => b >= 150 && r <= 100 && g <= 100);
        return red > total / 100 ? "female" : blue > total / 100 ? "male" : "genderless";
    }

    /// <summary>
    /// ShinyForge: one marking. Unset markings are white with a grey outline; set ones are blue or pink-red. The light green
    /// background is never "blue enough" or "red enough".
    /// </summary>
    private static MarkColor MarkAt(RgbImage img, double cx, double cy, double rad)
    {
        var b = new Box(cx - rad, cy - rad * 16 / 9.0, rad * 2, rad * 2 * 16 / 9.0);
        var n = Area(img, b);
        var blue = Count(img, b, (r, g, bl) => bl > 150 && bl > r + 60 && bl > g + 15);
        var red = Count(img, b, (r, g, bl) => r > 170 && r > g + 70 && r > bl + 20);
        if (blue > n * 0.12 && blue > red) return MarkColor.Blue;
        if (red > n * 0.12) return MarkColor.Red;
        return MarkColor.None;
    }
}

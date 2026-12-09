using System.Text.RegularExpressions;
using ShinyForge.Core;

namespace ShinyForge.Services.HomeSorter;

/// <summary>The reference pictures HOME screens are compared with.</summary>
public static partial class HomeVision
{
    /// <summary>
    /// Balls, types and origin marks matched against Pokémon Automation's own reference pictures (Resources\PokemonHome\
    /// PokeballSprites.png + .json, Resources\Pokemon\Types\Gen9\*.png, Resources\PokemonHome\OriginMarks\*.png) read from
    /// the user's Pokémon Automation folder - nothing of theirs is copied into ShinyForge.
    /// </summary>
    public static class References
    {
        private sealed record Sprite(string Name, int Width, int Height, byte[] Pixels);
        private static List<Sprite>? _balls, _types, _origins;
        private static readonly object Gate = new();

        public static string? Folder { get; set; }

        private static void Load()
        {
            lock (Gate)
            {
                if (_balls != null) return;
                _balls = new(); _types = new(); _origins = new();
                var res = Folder ?? DexTemplates.ResourceFolder();
                if (res == null) return;
                try
                {
                    var sheet = Path.Combine(res, "PokemonHome", "PokeballSprites.png");
                    var map = Path.Combine(res, "PokemonHome", "PokeballSprites.json");
                    if (File.Exists(sheet) && File.Exists(map) && Images.DecodeRgba(File.ReadAllBytes(sheet)) is { } s)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(map));
                        var sw = doc.RootElement.GetProperty("spriteWidth").GetInt32();
                        var sh = doc.RootElement.GetProperty("spriteHeight").GetInt32();
                        foreach (var p in doc.RootElement.GetProperty("spriteLocations").EnumerateObject())
                        {
                            var top = p.Value.GetProperty("top").GetInt32();
                            var left = p.Value.GetProperty("left").GetInt32();
                            var px = new byte[sw * sh * 4];
                            for (var y = 0; y < sh; y++)
                                Buffer.BlockCopy(s.Pixels, ((top + y) * s.Width + left) * 4, px, y * sw * 4, sw * 4);
                            _balls.Add(new Sprite(p.Name, sw, sh, px));
                        }
                    }
                    foreach (var (folder, list) in new[] { (Path.Combine(res, "Pokemon", "Types", "Gen9"), _types), (Path.Combine(res, "PokemonHome", "OriginMarks"), _origins) })
                        if (Directory.Exists(folder))
                            foreach (var f in Directory.GetFiles(folder, "*.png"))
                                if (Images.DecodeRgba(File.ReadAllBytes(f)) is { } t)
                                    list.Add(new Sprite(Path.GetFileNameWithoutExtension(f), t.Width, t.Height, t.Pixels));
                }
                catch (Exception e) { AppPaths.Log("HOME sorter: couldn't read Pokémon Automation's reference pictures: " + e.Message); }
            }
        }

        public static bool Available { get { Load(); return _balls!.Count > 0; } }

        private static Dictionary<string, Sprite>? _home;
        private static List<string>? _national;

        /// <summary>
        /// Pokémon Automation's HOME sprites (Resources\Pokemon\AllHomeSprites.png + .json): every boxable Pokémon, form,
        /// gender difference and shiny as HOME draws it in the boxes (64x64), and the national dex list (slug per number).
        /// </summary>
        private static void LoadHome()
        {
            lock (Gate)
            {
                if (_home != null) return;
                _home = new(); _national = new();
                var res = Folder ?? DexTemplates.ResourceFolder();
                if (res == null) return;
                try
                {
                    var sheet = Path.Combine(res, "Pokemon", "AllHomeSprites.png");
                    var map = Path.Combine(res, "Pokemon", "AllHomeSprites.json");
                    if (File.Exists(sheet) && File.Exists(map) && Images.DecodeRgba(File.ReadAllBytes(sheet)) is { } s)
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(map));
                        var sw = doc.RootElement.GetProperty("spriteWidth").GetInt32();
                        var sh = doc.RootElement.GetProperty("spriteHeight").GetInt32();
                        foreach (var p in doc.RootElement.GetProperty("spriteLocations").EnumerateObject())
                        {
                            var top = p.Value.GetProperty("top").GetInt32();
                            var left = p.Value.GetProperty("left").GetInt32();
                            var px = new byte[sw * sh * 4];
                            for (var y = 0; y < sh; y++) Buffer.BlockCopy(s.Pixels, ((top + y) * s.Width + left) * 4, px, y * sw * 4, sw * 4);
                            _home[p.Name] = new Sprite(p.Name, sw, sh, px);
                        }
                    }
                    var nat = Path.Combine(res, "Pokemon", "Pokedex", "Pokedex-National.json");
                    if (File.Exists(nat))
                        _national = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllText(nat)) ?? new();
                }
                catch (Exception e) { AppPaths.Log("HOME sorter: couldn't read Pokémon Automation's HOME sprites: " + e.Message); }
            }
        }

        /// <summary>A HOME sprite as a PNG (64x64), or null when there's no such sprite / no Pokémon Automation Resources folder.</summary>
        public static byte[]? SpritePng(string slug)
        {
            LoadHome();
            return _home!.TryGetValue(slug, out var s) ? Images.EncodePng(new RgbaImage(s.Width, s.Height, s.Pixels)) : null;
        }

        /// <summary>The species slug for a national dex number ("bulbasaur" for 1), or "".</summary>
        public static string SpeciesSlug(int dex) { LoadHome(); return dex >= 1 && dex <= _national!.Count ? _national[dex - 1] : ""; }

        /// <summary>The HOME sprites of a species (forms, genders; shiny ones end in "-shiny").</summary>
        public static List<string> FormsOf(string species)
        {
            LoadHome();
            return species.Length == 0 ? new() : _home!.Keys.Where(k => k == species || k == species + "-shiny" || k.StartsWith(species + "-")).ToList();
        }

        /// <summary>
        /// Which form a Pokémon is, from its box icon: HOME's summary doesn't name the form (Minior's core, Alcremie's cream
        /// and sweet, Vivillon's pattern, Unown's letter...). The icon is compared with every sprite of the species (shiny ones
        /// for a shiny): 8x8 cells of average colour where the sprite isn't see-through. Returns the best sprite slug and how
        /// clearly it won (the gap to the next best different form), or null when the species has one look only.
        /// </summary>
        public static (string Slug, double Margin)? Form(RgbImage icon, int dex, bool shiny, string gender = "") =>
            FormRanking(icon, dex, shiny, gender) is { Count: > 0 } r
                ? (r[0].Slug, r.Skip(1).FirstOrDefault(x => Core(x.Slug) != Core(r[0].Slug)).Slug is null ? 999
                    : r.Skip(1).First(x => Core(x.Slug) != Core(r[0].Slug)).Score - r[0].Score)
                : null;

        private static string Core(string slug) => string.Join("-", slug.Split('-').Where(t => t is not ("male" or "female" or "shiny")));

        /// <summary>Every candidate sprite with its score (lower = more alike), best first - for <see cref="Form"/> and tests.</summary>
        public static List<(string Slug, double Score)> FormRanking(RgbImage icon, int dex, bool shiny, string gender = "")
        {
            var species = SpeciesSlug(dex);
            var all = FormsOf(species);
            // shiny: the shiny sprites, plus forms that look the same when shiny (no "-shiny" sprite, e.g. Minior's Meteor form)
            var cands = shiny ? all.Where(k => k.EndsWith("-shiny") || (!k.EndsWith("-shiny") && !all.Contains(k + "-shiny") && !all.Any(o => o.EndsWith("-shiny") && o.StartsWith(k)))).ToList()
                              : all.Where(k => !k.EndsWith("-shiny")).ToList();
            if (cands.Count == 0) cands = all;
            // a gender difference is read from the summary's ♂ / ♀: only that gender's sprites
            if (gender is "male" or "female")
            {
                var other = gender == "male" ? "female" : "male";
                var same = cands.Where(k => !k.Split('-').Contains(other)).ToList();
                if (same.Count > 0) cands = same;
            }
            if (cands.Count <= 1) return cands.Select(c => (c, 0.0)).ToList();
            // the Pokémon in the icon: pixels unlike the pale slot background
            bool Bg((int R, int G, int B) p) => Math.Min(p.R, Math.Min(p.G, p.B)) > 200 && Math.Max(p.R, Math.Max(p.G, p.B)) - Math.Min(p.R, Math.Min(p.G, p.B)) < 50;
            int x0 = icon.Width, y0 = icon.Height, x1 = -1, y1 = -1;
            for (var y = 0; y < icon.Height; y++)
                for (var x = 0; x < icon.Width; x++)
                    if (!Bg(Rgb(icon, x, y))) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x + 1); y1 = Math.Max(y1, y + 1); }
            if (x1 - x0 < 8 || y1 - y0 < 8) return new();
            var shot = Cells(8, x0, y0, x1, y1, (x, y) => { var p = Rgb(icon, x, y); return Bg(p) ? null : p; });
            // the silhouette, finer: tells shapes apart (Unown letters, Squawkabilly crests) where colours are the same
            var shape = Shape(icon.Width, icon.Height, (x, y) => !Bg(Rgb(icon, x, y)));
            var scores = new List<(string Slug, double Score)>();
            foreach (var slug in cands)
            {
                var s = _home![slug];
                var (sx0, sy0, sx1, sy1) = OpaqueBounds(s);
                if (sx1 - sx0 < 4) continue;
                var cells = Cells(8, sx0, sy0, sx1, sy1, (x, y) => { var o = (y * s.Width + x) * 4; return s.Pixels[o + 3] < 128 ? null : (s.Pixels[o], s.Pixels[o + 1], s.Pixels[o + 2]); });
                // cells where one has the Pokémon and the other doesn't count as a full mismatch (shape: Unown letters)
                var d = cells.Zip(shot).Select(z => z.First == null && z.Second == null ? (double?)null
                    : z.First == null || z.Second == null ? 160 : Dist(z.First.Value, z.Second.Value)).OfType<double>().ToList();
                var sshape = Shape(s.Width, s.Height, (x, y) => s.Pixels[(y * s.Width + x) * 4 + 3] >= 128);
                var overlap = shape == null || sshape == null ? 0.5
                    : (double)shape.Zip(sshape, (a, b) => a && b).Count(v => v) / Math.Max(1, shape.Zip(sshape, (a, b) => a || b).Count(v => v));
                if (d.Count > 0) scores.Add((slug, d.Average() + 120 * (1 - overlap)));
            }
            scores.Sort((a, b) => a.Score.CompareTo(b.Score));
            return scores;
        }

        /// <summary>The ball: the screen part and every ball sprite brought to 24x24 and compared where the sprite isn't see-through.</summary>
        public static string Ball(RgbImage img)
        {
            Load();
            if (_balls!.Count == 0) return "";
            var crop = Crop(img, BallBox);
            // find the ball itself: pixels unlike the background (taken from the bottom corners); rows that are almost all
            // "different" are something covering the screen (a friend-online popup), not the ball
            var bg = Avg(Rgb(crop, 1, crop.Height - 2), Rgb(crop, crop.Width - 2, crop.Height - 2));
            bool Ball((int, int, int) p) => Dist(p, bg) > 60;
            int bx0 = crop.Width, by0 = crop.Height, bx1 = -1, by1 = -1;
            for (var y = 0; y < crop.Height; y++)
            {
                var row = Enumerable.Range(0, crop.Width).Count(x => Ball(Rgb(crop, x, y)));
                if (row == 0 || row > crop.Width * 0.9) continue;
                for (var x = 0; x < crop.Width; x++)
                    if (Ball(Rgb(crop, x, y))) { bx0 = Math.Min(bx0, x); by0 = Math.Min(by0, y); bx1 = Math.Max(bx1, x + 1); by1 = Math.Max(by1, y + 1); }
            }
            if (bx1 - bx0 < 10 || by1 - by0 < 10) return "";
            // 6x6 cells of average colour: the sprites are drawn a bit differently from HOME's, cells smooth that out
            var shot = Cells(6, bx0, by0, bx1, by1, (x, y) => Rgb(crop, x, y));
            string best = ""; var bestScore = double.MaxValue;
            foreach (var s in _balls)
            {
                var (x0, y0, x1, y1) = OpaqueBounds(s);
                if (x1 - x0 < 6) continue;
                var cells = Cells(6, x0, y0, x1, y1, (x, y) => { var o = (y * s.Width + x) * 4; return s.Pixels[o + 3] < 200 ? null : (s.Pixels[o], s.Pixels[o + 1], s.Pixels[o + 2]); });
                var d = cells.Zip(shot).Where(z => z.First != null && z.Second != null).Select(z => Dist(z.First!.Value, z.Second!.Value)).ToList();
                if (d.Count < 20) continue;
                if (d.Average() < bestScore) { bestScore = d.Average(); best = s.Name; }
            }
            return bestScore < 110 ? best : "";
        }

        private static List<(double, double, double)?> Cells(int g, int x0, int y0, int x1, int y1, Func<int, int, (int R, int G, int B)?> at)
        {
            var r = new List<(double, double, double)?>();
            for (var cy = 0; cy < g; cy++)
                for (var cx = 0; cx < g; cx++)
                {
                    double sr = 0, sg = 0, sb = 0; var n = 0;
                    for (var y = y0 + cy * (y1 - y0) / g; y < y0 + (cy + 1) * (y1 - y0) / g; y++)
                        for (var x = x0 + cx * (x1 - x0) / g; x < x0 + (cx + 1) * (x1 - x0) / g; x++)
                            if (at(x, y) is { } p) { sr += p.R; sg += p.G; sb += p.B; n++; }
                    r.Add(n == 0 ? null : (sr / n, sg / n, sb / n));
                }
            return r;
        }


        /// <summary>
        /// The one or two type circles: coloured blobs side by side in the type box. Each blob's main colour is compared with
        /// each type icon's main colour.
        /// </summary>
        public static (string, string) Types(RgbImage img)
        {
            Load();
            if (_types!.Count == 0) return ("", "");
            // the first type's circle always sits at the same spot, the second (if any) right next to it - they can touch, so
            // each spot is sampled on its own instead of looking for separate blobs
            var names = new[] { TypeSpot1, TypeSpot2 }.Select(spot =>
            {
                var px = Disc(img, spot.X, spot.Y, 0.011).Where(IconPixel).ToList();
                if (px.Count < 80) return (Name: "", D: 999.0); // only teal header: no second type
                var c = MainColour(px);
                return _types.Select(t => (t.Name, D: Dist(c, MainColour(Opaque(t))))).OrderBy(t => t.D).First();
            }).Where(t => t.D < 60).Select(t => t.Name).ToList();
            return (names.ElementAtOrDefault(0) ?? "", names.ElementAtOrDefault(1) ?? "");
        }

        /// <summary>The origin mark: the dark glyph's shape (16x16 on/off) against each mark's opaque shape.</summary>
        public static string Origin(RgbImage img)
        {
            Load();
            if (_origins!.Count == 0) return "";
            var crop = Crop(img, OriginBox);
            var dark = Shape(crop.Width, crop.Height, (x, y) => { var (r, g, b) = Rgb(crop, x, y); return r + g + b < 3 * 110; });
            if (dark == null) return "";
            string best = ""; var bestScore = 0.0;
            foreach (var o in _origins)
            {
                var shape = Shape(o.Width, o.Height, (x, y) => o.Pixels[(y * o.Width + x) * 4 + 3] > 128);
                if (shape == null) continue;
                var both = dark.Zip(shape, (a, b) => a && b).Count(v => v);
                var either = dark.Zip(shape, (a, b) => a || b).Count(v => v);
                var iou = either == 0 ? 0 : (double)both / either;
                if (iou > bestScore) { bestScore = iou; best = o.Name; }
            }
            return bestScore > 0.55 ? best : "";
        }

        private static bool[]? Shape(int w, int h, Func<int, int, bool> on)
        {
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) if (on(x, y)) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); }
            if (x1 - x0 < 6 || y1 - y0 < 6) return null;
            var r = new bool[16 * 16];
            for (var y = 0; y < 16; y++)
                for (var x = 0; x < 16; x++)
                    r[y * 16 + x] = on(x0 + (x * 2 + 1) * (x1 - x0 + 1) / 32, y0 + (y * 2 + 1) * (y1 - y0 + 1) / 32);
            return r;
        }

        private static (int, int, int, int) OpaqueBounds(Sprite s)
        {
            int x0 = s.Width, y0 = s.Height, x1 = 0, y1 = 0;
            for (var y = 0; y < s.Height; y++) for (var x = 0; x < s.Width; x++)
                    if (s.Pixels[(y * s.Width + x) * 4 + 3] > 128) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x + 1); y1 = Math.Max(y1, y + 1); }
            return (x0, y0, x1, y1);
        }

        private static IEnumerable<(int, int, int)> Opaque(Sprite s)
        {
            for (var i = 0; i < s.Width * s.Height; i++)
                if (s.Pixels[i * 4 + 3] > 200) yield return (s.Pixels[i * 4], s.Pixels[i * 4 + 1], s.Pixels[i * 4 + 2]);
        }

        /// <summary>HOME's teal header behind the type icons.</summary>
        private static readonly (double, double, double) Teal = (24, 206, 184);

        /// <summary>Part of a type icon's coloured disc: not the teal header and not the white glyph.</summary>
        private static bool IconPixel((int R, int G, int B) p) => Math.Min(p.R, Math.Min(p.G, p.B)) <= 190 && Dist(p, Teal) >= 70;

        private static (double, double, double) Avg((int R, int G, int B) a, (int R, int G, int B) b) => ((a.R + b.R) / 2.0, (a.G + b.G) / 2.0, (a.B + b.B) / 2.0);

        /// <summary>Average colour of a type icon's disc (white glyph and teal header left out).</summary>
        private static (double, double, double) MainColour(IEnumerable<(int R, int G, int B)> px)
        {
            double r = 0, g = 0, b = 0; var n = 0;
            foreach (var p in px.Where(IconPixel)) { r += p.R; g += p.G; b += p.B; n++; }
            return n == 0 ? (0, 0, 0) : (r / n, g / n, b / n);
        }

        private static double Dist((int R, int G, int B) a, (double R, double G, double B) b) => Dist(((double)a.R, (double)a.G, (double)a.B), b);

        private static double Dist((double R, double G, double B) a, (double R, double G, double B) b) =>
            Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));

        /// <summary>The pixels in a circle (radius as a fraction of the picture height... width-corrected).</summary>
        private static IEnumerable<(int R, int G, int B)> Disc(RgbImage img, double cx, double cy, double r)
        {
            var rx = r * img.Width; var ry = r * img.Width; // round on screen: same radius in pixels both ways
            int x0 = (int)(cx * img.Width - rx), x1 = (int)(cx * img.Width + rx), y0 = (int)(cy * img.Height - ry), y1 = (int)(cy * img.Height + ry);
            for (var y = Math.Max(0, y0); y <= Math.Min(img.Height - 1, y1); y++)
                for (var x = Math.Max(0, x0); x <= Math.Min(img.Width - 1, x1); x++)
                {
                    var dx = (x - cx * img.Width) / rx; var dy = (y - cy * img.Height) / ry;
                    if (dx * dx + dy * dy <= 1) yield return Rgb(img, x, y);
                }
        }

        private static (int, int, int) Rgb(RgbImage i, int x, int y) { var o = (y * i.Width + x) * 3; return (i.Pixels[o], i.Pixels[o + 1], i.Pixels[o + 2]); }
    }
}

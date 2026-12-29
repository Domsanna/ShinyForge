using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using ShinyForge.Core;
using ShinyForge.Services;

/// <summary>ShinyForge opening a game itself, at the real speed: nothing may be sent while the game starts (see GameLaunch).</summary>
static partial class AntiqueDenTest
{
    /// <summary>The HOME menu with Shield selected as the first game, "Who is using the software?" with three users, or a black screen.</summary>
    private static Dictionary<string, byte[]> Screens()
    {
        byte[] Draw(Action<Graphics> draw)
        {
            using var b = new Bitmap(1280, 720, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b)) draw(g);
            using var m = new MemoryStream();
            b.Save(m, ImageFormat.Jpeg);
            return m.ToArray();
        }
        // what a game shows while it starts, too: black, white, the Switch logo
        using var icon = Image.FromFile(Path.Combine(AppPaths.AssetsDir, "SwitchIcons", "01008DB008C2C000.jpg"));
        return new()
        {
            ["Closed"] = Draw(g => { g.Clear(Color.FromArgb(45, 45, 45)); g.FillRectangle(Brushes.DeepSkyBlue, 92, 186, 272, 272); g.DrawImage(icon, 100, 194, 256, 256); }),
            ["User"] = Draw(g => { g.Clear(Color.FromArgb(70, 70, 70)); for (var i = 0; i < 3; i++) g.FillRectangle(Brushes.Orange, 415 + 150 * i, 430, 140, 140); }),
            [""] = Draw(g => g.Clear(Color.Black)),
            ["white"] = Draw(g => g.Clear(Color.White)),
            ["logo"] = Draw(g => { g.Clear(Color.Black); g.FillRectangle(Brushes.White, 45, 35, 150, 40); g.FillRectangle(Brushes.White, 980, 610, 260, 70); }),
        };
    }

    public static void Opener(Action<bool, string> check)
    {
        var screens = Screens();
        bool Picker(string s) => ConsoleFtpLauncher.IsUserPicker(Images.DecodeScreen(screens[s])!);
        check(Picker("User") && !Picker("") && !Picker("white") && !Picker("logo") && !Picker("Closed"), "the user picker is recognised, a black, white, logo or HOME screen isn't taken for it");
        var shield = GameCatalog.Get("sw_shield");
        ushort id = 43000;
        var results = new ConcurrentQueue<(bool, string)>();
        var work = new List<Task>();
        // answer: the user picked on the picker (null = cancelled)
        SwitchGameLauncher.ChooseUser = (_, users) => users == 3 ? Pick.Value : 0;
        void Case(string name, bool card, Action<Sim> prepare, int? user, Func<Sim, string?, Exception?, double, bool> good, int cancelAfter = 0) => work.Add(Task.Factory.StartNew(() =>
        {
            using var sim = new Sim(id++) { NoDen = true, TitleScreen = 1, Version = card ? "3.33" : "2.4" };
            sim.Screen = at => screens.TryGetValue(at, out var p) ? p : screens[""];
            sim.CloseIt();
            prepare(sim);
            Pick.Value = user;
            CaptureCard.TestPicture = card ? sim.Picture : () => null;
            string? title = null;
            Exception? error = null;
            using var stop = new CancellationTokenSource();
            if (cancelAfter > 0) _ = Task.Run(async () => { while (sim.State.Name != "Loading") await Task.Delay(20); await Task.Delay(cancelAfter); stop.Cancel(); });
            var t = Stopwatch.StartNew();
            try { title = SwitchGameLauncher.OpenGame("127.0.0.1", sim.Port, shield, null, stop.Token); } catch (Exception e) { error = e; }
            var took = t.Elapsed.TotalSeconds;
            Thread.Sleep(300);
            results.Enqueue((sim.Bad.Count == 0 && good(sim, title, error, took),
                $"{name}: {title ?? "not opened"} after {took:0} s, at {sim.State.Name}{(error != null ? $" [{error.GetType().Name}: {error.Message}]" : "")}{(sim.Bad.Count > 0 ? " WRONG: " + string.Join(", ", sim.Bad.Distinct()) : "")}"));
        }, TaskCreationOptions.LongRunning));
        bool Opened(Sim s, string? title, Exception? e, double _) => title == "01008DB008C2C000" && e == null && s.State.Name == "Loading";
        foreach (var card in new[] { true, false })
        {
            var by = card ? "capture card" : "sys-botbase screenshots";
            Case($"{by}, asks for the user, the third plays", card, _ => { }, 2, (s, t, e, took) => Opened(s, t, e, took) && s.UserAt == 2);
            Case($"{by}, starts right away", card, s => s.AsksUser = false, 0, Opened);
            Case($"{by}, no user picked", card, _ => { }, null, (s, t, e, _) => e is OperationCanceledException && s.State.Name == "User");
            Case($"{by}, cancelled while the game starts", card, s => s.AsksUser = false, 0, (s, _, e, _) => e is OperationCanceledException && s.State.Name == "Loading", cancelAfter: 1500);
            Case($"{by}, the game never starts", card, s => s.LoseLaunch = 99, 0, (s, _, e, _) => e is IOException && s.State.Name == "Closed");
        }
        Task.WaitAll(work.ToArray());
        SwitchGameLauncher.ChooseUser = null;
        foreach (var (ok, what) in results.OrderBy(r => r.Item2)) check(ok, what);
        check(results.Count == work.Count, $"all {work.Count} openings ended");
    }
    private static readonly ThreadLocal<int?> Pick = new();
}

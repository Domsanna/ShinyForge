using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>`SelfTest swsheyes FOLDER`: what the Alcremie board bot reads from saved pictures of the Switch.</summary>
internal static class AlcremieEyes
{
    public static int Print(string folder)
    {
        SwShIcon? milcery = null;
        foreach (var f in Directory.GetFiles(folder, "*.png").OrderBy(File.GetLastWriteTime))
        {
            var img = Images.Decode(File.ReadAllBytes(f))!;
            var eyes = new SwShVision(() => img);
            var where = eyes.Where();
            var s = where switch
            {
                SwShPlace.XMenu => eyes.Menu() is var x ? string.Join("|", x.Lines) + " @" + x.At : "",
                SwShPlace.Party => eyes.Party() is var p ? string.Join("|", p.Names) + " @" + p.At + Pop(eyes.Popup(where)) + " msg:" + eyes.Message() : "",
                SwShPlace.Bag => eyes.Bag() is var b ? $"{b.Pouch} / {b.Item} / {string.Join("|", b.Lines)} @{b.At}" + Pop(eyes.Popup(where)) + " msg:" + eyes.Message() : "",
                SwShPlace.Boxes => eyes.Boxes(true) is var b ? $"{b.Name} {b.Cursor.Spot}{b.Cursor.Index} moves={b.Moves} icons={string.Join(",", b.Icons.Select((v, i) => (v, i)).Where(v => v.v != null).Select(v => v.i + ":" + (milcery == null ? "?" : $"{milcery.Difference(v.v!):0}")))} party={string.Join("|", eyes.BoxParty())} name={(b.Cursor.Spot == SwShSpot.Slot ? eyes.BoxedName(b.Cursor.Index) : "-")} shiny={eyes.PanelShiny()}" : "",
                SwShPlace.HomeMenu => eyes.HomeIcon(),
                SwShPlace.Settings => eyes.Settings().ToString(),
                SwShPlace.DatePage => eyes.DatePage().ToString(),
                SwShPlace.DateDialog => eyes.DateDialog(out var o) + " " + o,
                _ => "",
            };
            if (Path.GetFileNameWithoutExtension(f) == "box1") { milcery = eyes.Boxes(true).Icons[1]; File.WriteAllText(Path.Combine(folder, "milcery.txt"), string.Join(",", milcery!.Cells)); }
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(f),-14}{where,-11}{s}");
        }
        return 0;
        static string Pop(SwShPopup? p) => p == null ? "" : $" popup[{string.Join("|", p.Lines)} @{p.At}]";
    }

    /// <summary>sys-botbase's buttons in place of the board's, to try the bot on a hacked Switch. The eyes stay the capture card.</summary>
    private sealed class WifiPad(SysBotSession s) : ISwShPad
    {
        public Action<string>? Pressed;
        public void Press(SwitchButton button, int waitMs, int holdMs = 100) { s.Send("press " + button); Thread.Sleep(holdMs); s.Send("release " + button); Thread.Sleep(waitMs); Pressed?.Invoke(button.ToString()); }
        public void Spin(bool clockwise, int ms) => throw new InvalidOperationException("this test doesn't spin");
    }

    /// <summary>
    /// `SelfTest swshboard IP PART`: the board bot's steps on a real Switch, without evolving anything. count = look through the boxes;
    /// move = the last Alcremie of a box to the party, a sweet for it and back again, everything as before; sweet and back = its two halves; clock = as far as the
    /// date settings, which must be set over the internet, so that nothing can be changed.
    /// </summary>
    public static int Live(string ip, string part)
    {
        AlcremieBoardProgress.FileName = "Alcremie board live test.json";
        using var session = new SysBotSession(ip, 6000);
        using var card = CaptureCard.Open(CaptureCard.Switch1Device() ?? throw new IOException("no card"));
        if (card.Grab(250, 15000) == null) throw new IOException(card.NoPictureReason());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Say(string s) => Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0.0}  {s}");
        var eyes = new SwShVision(() => card.Grab(200) ?? throw new IOException(card.NoPictureReason()));
        var pad = new WifiPad(session);
        // SFTRACE=folder: a picture and what was read after every A
        if (Environment.GetEnvironmentVariable("SFTRACE") is { Length: > 0 } trace)
        {
            var count = 0; var run = "";
            pad.Pressed = b =>
            {
                if (b != "A") { run += b + " "; return; }
                Say($"{run}A -> {eyes.Where()}; bag \"{eyes.Bag().Pouch}\" / \"{eyes.Bag().Item}\"; menu {string.Join("|", eyes.Popup(eyes.Where())?.Lines ?? Array.Empty<string>())}; said \"{eyes.Message()}\""); run = "";
                if (card.LastJpeg() is { } j) File.WriteAllBytes(Path.Combine(trace, $"a{count++:00}.jpg"), j);
            };
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(170));
        AlcremieBoardRun Bot(AlcremieBoardSettings s, string raw = "Milcery") => new(eyes, pad, s, Say, cts.Token) { Raw = raw, Trace = Environment.GetEnvironmentVariable("SFTRACE") is { Length: > 0 } ? Say : null };
        try
        {
            switch (part)
            {
                case "count": Bot(new AlcremieBoardSettings { HowManyForms = 50 }).Run(); break;
                case "shiny": Bot(new AlcremieBoardSettings { HowManyForms = 50, Milcery = MilceryChoice.Shiny_only }).Run(); break;
                case "sweet":
                {
                    var b = Bot(new(), "Alcremie");
                    b.ToOverworld(); Say("overworld");
                    b.OpenParty();
                    var last = eyes.Party().Names.ToList().FindLastIndex(n => n.Length > 0);
                    Say($"party place {last + 1}: {eyes.Party().Names[last]}");
                    b.GiveSweet(last, "Ribbon Sweet"); Say("given");
                    b.GiveSweet(last, "Clover Sweet"); Say("changed for another");
                    b.TakeBack(last); Say("taken back");
                    break;
                }
                case "back":        // the last of the party to SLOT of BOX
                {
                    var b = Bot(new(), "Alcremie");
                    b.ToOverworld(); b.OpenBoxes(); b.Survey(); Say("looked through the boxes");
                    var last = eyes.BoxParty().Count(n => n.Length > 0) - 1;
                    b.GoToBox(b.NameIndex(Environment.GetEnvironmentVariable("BOX")!));
                    b.Carry(true, last, false, int.Parse(Environment.GetEnvironmentVariable("SLOT")!) - 1, "Alcremie"); Say("back in its slot");
                    b.ToOverworld(); Say("overworld");
                    break;
                }
                case "clock": Bot(new()).SetClock(DateTime.Now); break;
                case "move":
                    var bot = Bot(new(), "Alcremie");
                    bot.ToOverworld(); Say("overworld");
                    bot.OpenBoxes(); Say("boxes open");
                    bot.Survey(); Say("looked through the boxes");
                    var box = eyes.Boxes(true);
                    Say($"on {box.Name}, {box.Icons.Count(i => i != null)} there");
                    bot.GoToBox(bot.NameIndex(Environment.GetEnvironmentVariable("BOX") ?? "Box 2"));
                    box = eyes.Boxes(true);
                    var (slot, place) = (box.Icons.ToList().FindLastIndex(i => i != null), eyes.BoxParty().Count(n => n.Length > 0));
                    Say($"{box.Name}: slot {slot + 1} goes to party place {place + 1}");
                    bot.Carry(false, slot, true, place, "Alcremie"); Say("in the party");
                    bot.GiveSweet(place, "Ribbon Sweet"); Say("given");
                    bot.GiveSweet(place, "Clover Sweet"); Say("changed for another");
                    try { cts.Token.ThrowIfCancellationRequested(); bot.TakeBack(place); Say("taken back"); } catch (EggStopException e) { Say(e.Message); }
                    bot.OpenBoxes(); bot.GoToBox(bot.NameIndex(Environment.GetEnvironmentVariable("BOX") ?? "Box 2"));
                    bot.Carry(true, place, false, slot, "Alcremie"); Say("back in its slot");
                    bot.ToOverworld(); Say("overworld");
                    break;
            }
        }
        catch (Exception e) { Say(e.GetType().Name + ": " + e.Message); if (card.LastJpeg() is { } j) File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "eggread", "stop.jpg"), j); }
        finally { try { File.Delete(AlcremieBoardProgress.File); } catch (IOException) { } }
        return 0;
    }
}

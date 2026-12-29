using ShinyForge.Services;

/// <summary>The plug-in check of the trade bot's board, with made-up ports and boards. Opens no real port.</summary>
static class BoardFirmwareTest
{
    /// <summary>A real controller board (only its version is read, nothing is pressed): boardfirmwarelive, port in BOARD_PORT.</summary>
    public static void Live(Action<bool, string> check)
    {
        var port = Environment.GetEnvironmentVariable("BOARD_PORT") ?? throw new ArgumentException("BOARD_PORT");
        if (BoardFirmware.PaOpen()) { Console.WriteLine("Pokémon Automation is open - not asked"); return; }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var a = ShinyForge.Services.HomeSorter.PaBotBase2.AskFirmware(port);
        check(a is { Controller: true, Chip.Length: > 0 }, $"{port}: {a} in {clock.Elapsed.TotalSeconds:0.0} s; Pokémon Automation's folder has {(a == null ? null : BoardFirmware.LatestController(a.Chip)) ?? "none"}");
    }

    public static async Task Run(Action<bool, string> check)
    {
        var real = (BoardFirmware.Ports, BoardFirmware.Boards, BoardFirmware.Ask, BoardFirmware.Latest, BoardFirmware.Ready, BoardFirmware.Busy, BoardFirmware.Now, BoardFirmware.AskController, BoardFirmware.LatestController, BoardFirmware.HasPokeldn, BoardFirmware.PaOpen, BoardFirmware.Known, BoardFirmware.Remember);
        var ports = new List<string>();
        var boards = new List<UsbBoard>();
        var asked = new List<string>();
        var (version, target, latest, ready, busy, inUse) = ("1.11.0", "esp32s3", (string?)"1.16.0", true, false, false);
        var now = DateTime.UtcNow;
        var changes = 0;
        var askedPa = new List<string>();
        var (paVersion, paNewest, paOpen, pokeldn) = ((string?)"2026101400", (string?)"2026102500", false, true);
        var knownBoards = new HashSet<string>();
        BoardFirmware.AskController = p => { askedPa.Add(p); return inUse ? throw new IOException("in use") : paVersion == null ? null : new BoardAnswer(true, paVersion, "ESP32-S3"); };
        BoardFirmware.LatestController = chip => chip == "ESP32-S3" ? paNewest : null;
        BoardFirmware.HasPokeldn = () => pokeldn;
        BoardFirmware.PaOpen = () => paOpen;
        BoardFirmware.Known = b => knownBoards.Contains(b.Port);
        BoardFirmware.Remember = b => knownBoards.Add(b.Port);
        FirmwareInfo Info() => new(true, version, $"pokeldn-radio {target} version={version}", null);
        BoardFirmware.Ports = () => ports.ToArray();
        BoardFirmware.Boards = () => boards;
        BoardFirmware.Ask = p => { asked.Add(p); return inUse ? new(false, null, "", "in use") { InUse = true } : version == "" ? new(false, null, "", "nothing") : Info(); };
        BoardFirmware.Latest = () => Task.FromResult(latest);
        BoardFirmware.Ready = () => ready;
        BoardFirmware.Busy = () => busy;
        BoardFirmware.Now = () => now;
        void Changed() => changes++;
        BoardFirmware.Changed += Changed;
        void Plug(string port, string vid = "303A") { ports.Add(port); boards.Add(new(port, port, vid, "")); }
        void Fresh() { BoardFirmware.Reset(); ports.Clear(); boards.Clear(); asked.Clear(); askedPa.Clear(); knownBoards.Clear(); (paVersion, paNewest, paOpen, pokeldn) = ("2026101400", "2026102500", false, true); changes = 0; (version, target, latest, ready, busy, inUse) = ("1.11.0", "esp32s3", "1.16.0", true, false, false); }
        try
        {
            check(BoardFirmware.IsOlder("1.9.0", "1.16.0") && !BoardFirmware.IsOlder("1.16.0", "1.9.0") && !BoardFirmware.IsOlder("1.16.0", "1.16.0") && !BoardFirmware.IsOlder(null, "1.16.0") && !BoardFirmware.IsOlder("dev", "1.16.0"),
                "versions are compared as numbers, unreadable ones are never old");

            Fresh();
            ports.Add("COM3");                      // Bluetooth: never one of the boards
            Plug("COM7", "1A86");                   // a USB-serial chip: could be a 3D printer
            for (var i = 0; i < 5; i++) await BoardFirmware.Look();
            check(asked.Count == 0 && askedPa.Count == 0 && BoardFirmware.Current == null, "other ports, and USB-serial devices ShinyForge never used, are never opened");
            Plug("COM4");
            for (var i = 0; i < 5; i++) await BoardFirmware.Look();
            check(BoardFirmware.Current is { Installed: "1.11.0", Latest: "1.16.0", Board.Port: "COM4" } && asked.SequenceEqual(new[] { "COM4" }) && changes == 1, "a board that's plugged in is asked once, and its old firmware is told once");
            BoardFirmware.Answered("COM4", new BoardAnswer(false, "1.16.0", "esp32s3"));
            await BoardFirmware.Look();
            check(BoardFirmware.Current == null && changes == 2, "the notice goes away after the update");
            latest = "1.17.0";
            await BoardFirmware.Look();
            check(BoardFirmware.Current is { Latest: "1.17.0" } && asked.Count == 1, "a newer release is noticed while the board stays plugged in");
            ports.Remove("COM4");
            await BoardFirmware.Look();
            check(BoardFirmware.Current == null, "the notice goes away when the board is unplugged");
            ports.Add("COM4");
            await BoardFirmware.Look();
            check(asked.Count == 2 && BoardFirmware.Current != null, "plugged in again, it's checked again");

            Fresh(); version = "1.16.0"; Plug("COM4");
            await BoardFirmware.Look();
            check(asked.Count == 1 && BoardFirmware.Current == null && changes == 0, "current firmware: nothing is said");

            Fresh(); version = ""; Plug("COM4");
            for (var i = 0; i < 3; i++) await BoardFirmware.Look();
            check(asked.Count == 1 && BoardFirmware.Current == null, "a board with other firmware is asked once and left alone");

            Fresh(); target = "esp32c6"; Plug("COM4");
            await BoardFirmware.Look();
            check(BoardFirmware.Current == null, "another chip isn't compared with the ESP32-S3's firmware");

            Fresh(); latest = null; Plug("COM4");
            await BoardFirmware.Look();
            check(BoardFirmware.Current == null, "offline: nothing is said");
            latest = "1.16.0";
            await BoardFirmware.Look();
            check(BoardFirmware.Current != null && asked.Count == 1, "back online: compared without asking the board again");

            Fresh(); busy = true; Plug("COM4");
            await BoardFirmware.Look();
            check(asked.Count == 0, "nothing is opened while pokeldn runs or firmware is written");
            busy = false; inUse = true;
            for (var i = 0; i < 4; i++) await BoardFirmware.Look();
            check(asked.Count == 1, "a board that's in use isn't tried again at once");
            inUse = false; now += TimeSpan.FromSeconds(61);
            await BoardFirmware.Look();
            check(asked.Count == 2 && BoardFirmware.Current != null, "but a minute later");

            Fresh(); ready = false; Plug("COM4");
            await BoardFirmware.Look();
            check(asked.Count == 0, "with update checks off, no board is opened");
            Fresh(); pokeldn = false; Plug("COM4");
            await BoardFirmware.Look();
            check(asked.Count == 0, "without pokeldn, no board is asked for its trade firmware");

            // the controller board (Pokémon Automation's firmware), behind a USB-serial chip
            Fresh(); knownBoards.Add("COM7"); Plug("COM7", "1A86");
            for (var i = 0; i < 4; i++) await BoardFirmware.Look();
            check(BoardFirmware.Current is { Controller: true, Installed: "2026101400", Latest: "2026102500", Board.Port: "COM7" } && askedPa.Count == 1 && asked.Count == 0 && changes == 1, "a controller board used before: its old firmware is told once");
            BoardFirmware.Answered("COM7", new BoardAnswer(true, "2026102500", "ESP32-S3"));
            await BoardFirmware.Look();
            check(BoardFirmware.Current == null, "controller board updated: the notice goes away");
            Fresh(); paNewest = null; knownBoards.Add("COM7"); Plug("COM7", "1A86");
            await BoardFirmware.Look();
            check(BoardFirmware.Current == null, "no Pokémon Automation folder: nothing is said about the controller board");
            Fresh(); paOpen = true; knownBoards.Add("COM7"); Plug("COM7", "1A86");
            await BoardFirmware.Look();
            check(askedPa.Count == 0, "the controller board isn't opened while Pokémon Automation is open");
            paOpen = false; now += TimeSpan.FromSeconds(61);
            ShinyForge.Services.HomeSorter.ConsoleKeepAwake.BoardGate.Wait();
            try { await BoardFirmware.Look(); check(askedPa.Count == 0, "nor while the sorter, the turbo button or a bot uses it"); }
            finally { ShinyForge.Services.HomeSorter.ConsoleKeepAwake.BoardGate.Release(); }
            now += TimeSpan.FromSeconds(61); inUse = true;
            await BoardFirmware.Look();
            check(askedPa.Count == 1 && BoardFirmware.Current == null, "a controller board another program holds waits");
            inUse = false; now += TimeSpan.FromSeconds(61);
            await BoardFirmware.Look();
            check(askedPa.Count == 2 && BoardFirmware.Current != null, "and is asked once it's free");
            Fresh(); paVersion = null; knownBoards.Add("COM7"); Plug("COM7", "1A86");
            await BoardFirmware.Look();
            check(BoardFirmware.Current is { Controller: false, Latest: "1.16.0" } && askedPa.Count == 1 && asked.Count == 1, "a known board with the trade firmware behind a USB-serial chip is compared as one");
            Fresh(); Plug("COM7", "1A86");
            await BoardFirmware.Look();
            BoardFirmware.Answered("COM7", new BoardAnswer(true, "2026101400", "ESP32-S3"));      // the turbo button used it
            await BoardFirmware.Look();
            check(askedPa.Count == 0 && knownBoards.Contains("COM7") && BoardFirmware.Current is { Controller: true }, "a board used for the first time is remembered, and compared at once");

            // the version numbers in Pokémon Automation's file names
            var pa = Directory.CreateTempSubdirectory("sf-pa-").FullName;
            try
            {
                Directory.CreateDirectory(Path.Combine(pa, "Firmware"));
                foreach (var f in new[] { "PABotBase2-ESP32-2026110100.bin", "PABotBase2-ESP32-S3-2026101400.bin", "PABotBase2-ESP32-S3-2026102500.bin", "PABotBase2-Pico1W-2026092800.uf2", "README.md" })
                    File.WriteAllText(Path.Combine(pa, "Firmware", f), "");
                var cmd = Path.Combine(pa, "SerialPrograms-Windows.cmd");
                check(PokemonAutomation.NewestFirmware("ESP32-S3", cmd)?.Version == "2026102500" && PokemonAutomation.NewestFirmware("ESP32", cmd)?.Version == "2026110100" && PokemonAutomation.NewestFirmware("Pico1W", cmd)?.Version == "2026092800"
                      && PokemonAutomation.NewestFirmware("RP2040", cmd) == null && PokemonAutomation.NewestFirmware("", cmd) == null && PokemonAutomation.NewestFirmware("ESP32-S3", null) == null, "the newest file for the board's own chip is found");
            }
            finally { Directory.Delete(pa, true); }

            Fresh(); Plug("COM4");
            BoardFirmware.Answered("COM4", new BoardAnswer(false, version, target));      // the trade bot was first
            await BoardFirmware.Look();
            check(asked.Count == 0 && BoardFirmware.Current != null, "what the trade bot was told is used");
        }
        finally
        {
            BoardFirmware.Changed -= Changed;
            BoardFirmware.Reset();
            (BoardFirmware.Ports, BoardFirmware.Boards, BoardFirmware.Ask, BoardFirmware.Latest, BoardFirmware.Ready, BoardFirmware.Busy, BoardFirmware.Now, BoardFirmware.AskController, BoardFirmware.LatestController, BoardFirmware.HasPokeldn, BoardFirmware.PaOpen, BoardFirmware.Known, BoardFirmware.Remember) = real;
        }
        var newest = await PokeldnService.LatestFirmwareVersionAsync();
        check(Version.TryParse(newest, out _), $"GitHub: the newest firmware is {newest ?? "unknown"}");
    }
}

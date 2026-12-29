using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShinyForge.Core;

public sealed class GameSettings
{
    public string GameFolder { get; set; } = "";       // where the game's exported save files live
    public string SaveFilePath { get; set; } = "";     // a specific save the user chose for the tracker (optional)
    /// <summary>The trainer name typed at the start of the last Pokémon inspection (its Pokémon with that OT are the player's own).</summary>
    public string InspectTrainer { get; set; } = "";
    /// <summary>The ROM this game is played from in ShinyForge's emulator (RetroArch) - remembered where the user found it.</summary>
    public string EmuRomPath { get; set; } = "";
    /// <summary>The save the emulator plays from and writes back to (any copy the user chose: sav.dat, .sav, .srm).</summary>
    public string EmuSavePath { get; set; } = "";
    /// <summary>Every trainer name typed for the game's inspections and its folder inside Inspected Pokémon ("" = the first one, Inspected Pokémon itself).</summary>
    public Dictionary<string, string> InspectTrainerFolders { get; set; } = new();
    public string RecordingFolder { get; set; } = "";
    public int SegmentMinutes { get; set; } = 10;
    public string VideoSource { get; set; } = "";
    public string AudioDevice { get; set; } = "";
    /// <summary>Console frame drawn around the recording: "auto" (or "") = the game's console, "none", or a ConsoleFrames key.</summary>
    public string Overlay { get; set; } = "auto";
    /// <summary>3DS Capture windows: cut off the black border around DS / Game Boy pictures.</summary>
    public bool CropToGame { get; set; } = true;
    public string SpreadsheetPath { get; set; } = "";  // auto-detected if empty
    public bool AutoMonitor { get; set; }
    public string HuntBot { get; set; } = "";
    /// <summary>The encounter bot (Sys-EncounterBot) picked for this game: a PokeRoutineType name.</summary>
    public string EncounterRoutine { get; set; } = "";
    /// <summary>Stop when one of these shows up (besides any shiny) - see Services.StopTargets.</summary>
    public List<StopTarget> StopTargets { get; set; } = new();
    /// <summary>The Checkpoint backup folder (on the SD card) last copied for this game; set = the next scan is a rescan.</summary>
    public string CheckpointBackup { get; set; } = "";
    /// <summary>The 3DS hunt's Mode drop-down: 0 = auto, 1 = soft reset (static), 2 = wild encounters.</summary>
    public int Hunt3DSMode { get; set; }
    /// <summary>The 3DS hunt's Walk drop-down: walk up / down instead of left / right.</summary>
    public bool Hunt3DSWalkVertical { get; set; }
    /// <summary>3DS wild hunt walks the movement the user taught ("Teach movement").</summary>
    public bool Hunt3DSWalkTaught { get; set; }
    /// <summary>Ultra Sun / Ultra Moon: which region's Partner Cap Pikachu QR code the Hunt tab shows (0 = NA / PAL).</summary>
    public int PartnerCapQrRegion { get; set; }
    /// <summary>The Collection Tracker's "Read from" choice (blank = the first: live from the Switch where there is one).</summary>
    public string TrackerSource { get; set; } = "";
}

/// <summary>One stop target: a species, a form (-1 = any), a gender (any / male / female) and shiny (any / shiny / star / square / not).</summary>
public sealed class StopTarget
{
    public ushort Species { get; set; }
    public int Form { get; set; } = -1;
    public string Gender { get; set; } = "any";
    public string Shiny { get; set; } = "any";
}

/// <summary>Hunt options chosen in the "Hunt options" window (used by the Python hunter and the 3DS bot).</summary>
public sealed class HuntOptions
{
    // stop rules (besides shinies)
    /// <summary>Old "species, comma separated" box - moved into each game's StopTargets when its Hunt options are saved.</summary>
    public string StopSpecies { get; set; } = "";
    public List<string> StopNatures { get; set; } = new();
    public int MinIvTotal { get; set; }                        // 0 = off
    public Dictionary<string, int> MinIvs { get; set; } = new(); // HP Atk Def SpA SpD Spe -> 0..31
    public bool RequireAll { get; set; }
    // optional auto-catch (off by default)
    public string AutoCatch { get; set; } = "off";             // off | non_legendary | all
    /// <summary>Old setting: the ball's position in the POKé BALLS pocket (used only while <see cref="BallItem"/> is 0).</summary>
    public int BallSlot { get; set; } = 1;
    /// <summary>The ball auto-catch throws, as its Gen 3 item number (<see cref="Balls"/>); the hunter finds it in the bag.</summary>
    public int BallItem { get; set; }
    /// <summary>FireRed / LeafGreen's Poké Balls (Gen 3 item numbers).</summary>
    public static readonly (int Item, string Name)[] Balls =
    {
        (1, "Master Ball"), (2, "Ultra Ball"), (3, "Great Ball"), (4, "Poké Ball"), (6, "Net Ball"), (7, "Dive Ball"), (8, "Nest Ball"),
        (9, "Repeat Ball"), (10, "Timer Ball"), (11, "Luxury Ball"), (12, "Premier Ball"), (5, "Safari Ball"),
    };
    /// <summary>The ball to show as chosen: the one set, or for old settings the Master Ball (position 1) / Poké Ball.</summary>
    [JsonIgnore] public int ChosenBall => BallItem > 0 ? BallItem : BallSlot == 1 ? 1 : 4;
    public int MaxBalls { get; set; } = 25;
    // optional shiny RNG manipulation (FireRed/LeafGreen Switch, static encounters) - never on unless the user turns it on
    public bool RngEnabled { get; set; }
    public List<string> RngNatures { get; set; } = new();
    public Dictionary<string, int> RngMinIvs { get; set; } = new();

    /// <summary>Nature / IV rules set (the stop targets are per game: GameSettings.StopTargets).</summary>
    public bool HasStopRules => StopNatures.Count > 0 || MinIvTotal > 0 || MinIvs.Values.Any(v => v > 0);
}

public sealed class AppSettings
{
    public HuntOptions Hunt { get; set; } = new();
    /// <summary>The games list's filter: "" = all, "switch", "3ds" (3DS and older handhelds) or "bot".</summary>
    public string LastPlatform { get; set; } = "";
    /// <summary>The game pages opened last, newest first (the Home page's "Your games").</summary>
    public List<string> RecentGames { get; set; } = new();
    public string SwitchIP { get; set; } = "";   // asked for the first time a Switch feature needs it
    public int SwitchPort { get; set; } = 6000;
    /// <summary>
    /// How ShinyForge talks to sys-botbase: "WiFi" (TCP, the Switch can stay docked) or "USB" (cable; the Switch is out of the
    /// dock, so no capture card picture, and the WiFi-only Python hunter can't run). sys-botbase-cpp listens on one of them
    /// at a time (its config.cfg) - <see cref="Services.SysBotBaseInstaller.SetMode"/> changes both together.
    /// </summary>
    public string SwitchConnection { get; set; } = "WiFi";
    /// <summary>The sys-botbase version the Switch said last, with its address ("192.168.0.5:6000 3.33") - see <see cref="Services.SysBotBaseInstaller.KnownVersion"/>.</summary>
    public string SysBotBaseSeen { get; set; } = "";
    /// <summary>
    /// The Atmosphère version ShinyForge installed ldn_mitm for ("" = not installed by ShinyForge; "yours" = the user says it's
    /// there). Sword / Shield / BDSP bots over WiFi need it - see <see cref="Services.LdnMitmInstaller"/>.
    /// </summary>
    public string LdnMitmFor { get; set; } = "";
    /// <summary>
    /// The capture card that shows the Switch, for screenshots while it runs sys-botbase-cpp ("" = found by itself: the
    /// card the Switch games record from, else an Elgato / Game Capture card) - see Services.CaptureCard.
    /// </summary>
    public string SwitchScreenDevice { get; set; } = "";
    /// <summary>The Pokémon HOME box sorter's options (Services.HomeSorter) - Pokémon Automation's options plus ShinyForge's.</summary>
    public Services.HomeSorter.HomeSorterOptions HomeSorter { get; set; } = new();
    /// <summary>The event distribution trade bot's choices (Services.EventTrade).</summary>
    public Services.EventTrade.EventTradeOptions EventTrade { get; set; } = new();
    /// <summary>The Turbo button page's choices (Services.TurboService).</summary>
    public Services.TurboOptions Turbo { get; set; } = new();
    [JsonIgnore] public bool SwitchUsb => SwitchConnection.Equals("USB", StringComparison.OrdinalIgnoreCase);
    /// <summary>The 3DS's IP address: saved, and asked again only when the 3DS doesn't answer there.</summary>
    public string ThreeDSIP { get; set; } = "";
    /// <summary>The 3DS controller window takes input from a PC controller (XInput), even while another window has the focus.</summary>
    public bool ThreeDSGamepad { get; set; } = true;
    public string SpreadsheetRoot { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Bot Spreadsheets");
    /// <summary>Open 3DS Capture by itself for a 3DS game's page and its tools (hunts, SOS chains), so they can see the screens.</summary>
    public bool AutoOpen3DSCapture { get; set; } = true;
    public string Capture3DSPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "3ds_capture.6.1", "3ds_capture.exe");
    /// <summary>Pokémon Automation's SerialPrograms-Windows.cmd (unzipped by the user; found automatically when empty).</summary>
    public string PokemonAutomationPath { get; set; } = "";
    public string StreamlabsPath { get; set; } = @"C:\Program Files\Streamlabs OBS\Streamlabs OBS.exe";
    public string FfmpegPath { get; set; } = "";
    public string PKHeXPath { get; set; } = "";
    /// <summary>The folder holding one save folder per game (blank = Documents\ShinyForge\Pokemon Game Save files) - see GameSaveFolders.</summary>
    public string GameSavesRoot { get; set; } = "";
    /// <summary>The folder holding one master folder per game (blank = "ShinyForge Games" next to GameSavesRoot, else in Documents\ShinyForge) - see GameFolders.</summary>
    public string GamesRoot { get; set; } = "";
    /// <summary>The files of older versions were moved into the games folder, or the user said not to (GameFolderMigration).</summary>
    public bool GameFoldersOrganized { get; set; }
    /// <summary>The folder of downloaded event cards, one folder per game (blank = Documents\ShinyForge\Pokemon Event Files) - see EventFiles.</summary>
    public string EventFilesRoot { get; set; } = "";
    public string PythonBotFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Switch 1 Pokemon Bot");
    public string SysBotPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads",
        "Sys-EncounterBot.NET-2.7.1", "Sys-EncounterBot.NET-2.7.1", "SysBot.Pokemon.WinForms", "bin", "x64", "Release", "net47", "SysBot.exe");
    public bool CheckUpdatesOnStart { get; set; } = true;
    /// <summary>Use PKHeX's newest untested code (a nightly build of its source) instead of its releases - see PkhexLibrary.</summary>
    public bool PkhexNightly { get; set; }
    /// <summary>A ShinyForge release the user chose to skip ("v1.0.12"); no reminder until a newer one comes out.</summary>
    public string SkippedAppVersion { get; set; } = "";

    // pokeldn (local wireless trades through an ESP32-S3)
    /// <summary>pokeldn.exe chosen by hand (blank = the copy ShinyForge installs in its Tools folder).</summary>
    public string PokeldnPath { get; set; } = "";
    /// <summary>Location of the user's Switch prod.keys. Only the path is stored - the file is never copied.</summary>
    public string ProdKeysPath { get; set; } = "";
    /// <summary>The ESP32-S3 introduction and first-time setup were completed.</summary>
    public bool PokeldnSetupDone { get; set; }
    /// <summary>Boards behind a general USB-serial chip that answered ShinyForge once ("COM7|1A86|55D3"): only these are asked for their firmware's version when plugged in.</summary>
    public List<string> KnownBoards { get; set; } = new();

    // FullDex (mamesj/fulldex: DS / GBA / 3DS games in widescreen on the PC)
    /// <summary>"Pokemon Fulldex.exe" chosen by hand (blank = the copy ShinyForge installs in its Tools folder).</summary>
    public string FullDexPath { get; set; } = "";
    /// <summary>A Game Boy ROMs folder chosen for mGBA (its saves sit beside the ROMs); blank = FullDex's ROMs folder and SD cards.</summary>
    public string MgbaRomsFolder { get; set; } = "";

    // ShinyForge's emulator (RetroArch, for the RetroAchievements games)
    /// <summary>Where the user last found a ROM / a save for the emulator: the Find buttons look there first, the pickers open there.</summary>
    public List<string> EmuRomFolders { get; set; } = new();
    public List<string> EmuSaveFolders { get; set; } = new();
    /// <summary>The RetroAchievements account the emulator is signed in with: its user name and login token (never the password).</summary>
    public string RaEmuUser { get; set; } = "";
    public string RaEmuToken { get; set; } = "";
    /// <summary>RetroAchievements hardcore mode in the emulator (full points; in-game saves still work, save states don't).</summary>
    public bool RaHardcore { get; set; } = true;

    /// <summary>A Checkpoint saves folder chosen by hand (e.g. a copy of the SD card on the PC); blank = search the drives.</summary>
    public string CheckpointFolder { get; set; } = "";

    // ---- notifications (phone / Discord)
    public string DiscordWebhookUrl { get; set; } = "";
    public bool DiscordMentionEveryone { get; set; }
    public string NtfyTopic { get; set; } = "";
    public string NtfyServer { get; set; } = "https://ntfy.sh";
    public bool NotifyShiny { get; set; } = true;
    public bool NotifyProblems { get; set; } = true;
    public bool NotifyWarnings { get; set; }

    // ---- safety / convenience
    public bool KeepAwake { get; set; } = true;
    public bool AutoBackups { get; set; } = true;
    /// <summary>A finished scan of a game's Pokémon also fills that game's bank in OpenHome, when the user has OpenHome.</summary>
    public bool OpenHomeFill { get; set; } = true;
    public int BackupsToKeepSaves { get; set; } = 20;
    public int BackupsToKeepSheets { get; set; } = 3;

    // ---- shiny clips (rolling buffer while hunting)
    public bool ShinyClips { get; set; } = true;
    public int ShinyClipSeconds { get; set; } = 60;
    /// <summary>Recordings and shiny clips are encoded by the graphics card when it can (NVENC / Quick Sync / AMF) - far less processor use.</summary>
    public bool GpuEncoding { get; set; } = true;
    /// <summary>Warn when the PC's processor stays busy (75% or more over a minute).</summary>
    public bool WarnHighCpu { get; set; } = true;
    /// <summary>The version that last asked "can ShinyForge check whether your PC can be optimized?" (every new version asks once).</summary>
    public string OptimizeAskedVersion { get; set; } = "";
    /// <summary>The answer: the graphics card's encoder is only tested and used after a yes.</summary>
    public bool OptimizeAllowed { get; set; }
    /// <summary>How many of the optimization checks (<c>PcOptimizer.ChecksVersion</c>) this PC has done; done checks aren't run again.</summary>
    public int OptimizeChecksDone { get; set; }
    /// <summary>What the check found: the graphics card encoder that works (h264_nvenc...), "none", or "" (not checked yet).</summary>
    public string GpuEncoderFound { get; set; } = "";
    /// <summary>The numbers the encoder test measured (shown in Settings > Performance).</summary>
    public string GpuTestResult { get; set; } = "";

    /// <summary>Folder with the console frame PNGs for recordings (blank = Desktop\Console Frames).</summary>
    public string ConsoleFramesFolder { get; set; } = "";

    // ---- stream overlay + phone remote (small built-in web server)
    public bool OverlayEnabled { get; set; }
    public bool RemoteEnabled { get; set; }
    public int WebPort { get; set; } = 8765;
    public string RemotePin { get; set; } = "";

    // ---- achievements
    /// <summary>Track ShinyForge's achievements (3DS / Switch games) from the saves, the live game and the hunters.</summary>
    public bool AchievementsEnabled { get; set; } = true;
    /// <summary>Show a pop-up (in ShinyForge and on the stream overlay) when one is earned.</summary>
    public bool AchievementPopups { get; set; } = true;
    public bool AchievementSound { get; set; } = true;
    /// <summary>RetroAchievements account (Game Boy to DS games): user name and its Web API key (retroachievements.org/settings).</summary>
    public string RaUser { get; set; } = "";
    public string RaApiKey { get; set; } = "";
    /// <summary>The game each bot last hunted ("python" / "sysbot" -> game id): a hunt still running after a restart gets its hunt profile.</summary>
    public Dictionary<string, string> LastHuntGames { get; set; } = new();
    public Dictionary<string, GameSettings> Games { get; set; } = new();

    public GameSettings For(string gameId)
    {
        if (!Games.TryGetValue(gameId, out var g))
            Games[gameId] = g = new GameSettings();
        return g;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static AppSettings Current { get; private set; } = Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new AppSettings();
        }
        catch (Exception e)
        {
            // a broken settings file is kept (the next save would overwrite it with the defaults and every setting would be lost)
            var keep = AppPaths.SettingsFile + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { File.Copy(AppPaths.SettingsFile, keep, overwrite: true); } catch { }
            AppPaths.Log($"Settings load failed ({e.Message}) - starting with the defaults; the old file was kept as {Path.GetFileName(keep)}");
        }
        return new AppSettings();
    }

    private static readonly object SaveGate = new();

    /// <summary>Saves the settings (whole or not at all; one save at a time - the windows, hunts and the HOME sorter all save).</summary>
    public void Save()
    {
        try { lock (SaveGate) SafeFile.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Json)); }
        catch (Exception e) { AppPaths.Log("Settings save failed: " + e.Message); }
    }
}

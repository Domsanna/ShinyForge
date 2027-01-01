using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PKHeX.Core;
using ShinyForge.Core;
using ShinyForge.EncounterBot;

namespace ShinyForge.Services;

/// <summary>One of Sys-EncounterBot's bots, as ShinyForge offers it for a game.</summary>
public sealed record EncounterRoutine(PokeRoutineType Type, string Title, string Description);

/// <summary>
/// Sys-EncounterBot (Let's Go, Sword/Shield, Brilliant Diamond/Shining Pearl) inside ShinyForge: its settings (saved in
/// DataDir\EncounterBot\config.json, taken over once from SysBot.exe's own config.json) and one bot running at a time over
/// ShinyForge's sys-botbase connection.
/// </summary>
public static class EncounterBotService
{
    public static string Folder => Path.Combine(AppPaths.DataDir, "EncounterBot");
    public static string ConfigPath => Path.Combine(Folder, "config.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>The bots for a game (what SysBot.exe offered for it).</summary>
    public static IReadOnlyList<EncounterRoutine> RoutinesFor(Game game) => game.Bot switch
    {
        BotKind.SysBotLGPE => new EncounterRoutine[]
        {
            new(PokeRoutineType.LGPE_EncounterBot, "Encounter bot",
                "Soft resets legendaries and stationary Pokémon, gifts, trades and GO Park, or just shows the stats of every battle (live stats). Optional: Fortune Teller nature and Lure."),
            new(PokeRoutineType.LGPE_OverworldScan, "Overworld scan",
                "Watches the Pokémon that spawn in the overworld (spawn chains, catch combos, wild birds) and stops on the shiny or species you want."),
        },
        BotKind.SysBotSWSH => new EncounterRoutine[]
        {
            new(PokeRoutineType.SWSH_EncounterBot, "Encounter bot",
                "Live stats, Max Lair (with lair path editing), eggs, soft resets (Eternatus, Regigigas, Regis, legendary dogs / Calyrex, Swords of Justice, Keldeo, Spiritomb, strong spawns, gifts, fossils, trades, Motostoke Gym), and walking a line for wild encounters."),
            new(PokeRoutineType.SWSH_OverworldScan, "Overworld scan",
                "Reads the Pokémon around you in the overworld (Wild Area, Isle of Armor, Crown Tundra), and rerolls the Galarian birds and the Isle of Armor Wailord."),
            new(PokeRoutineType.SWSH_EggBot, "Egg boxes", EggAbout("the lady at the Route 5 Nursery")),
            new(PokeRoutineType.SWSH_AlcremieBot, "Alcremie forms",
                "Finds the Milcery in your boxes, gives each its sweet and spins it into the next of Alcremie's 63 forms. The Switch's clock is changed over WiFi, so day, night and 7 PM " +
                "come right away. The log names each form before the spin. They're checked and sorted in three boxes in the order of Serebii's list."),
            new(PokeRoutineType.SWSH_AlcremieBoard, "Alcremie forms (ESP32 board)",
                "The same for a Switch that isn't hacked: an ESP32-S3 board presses the buttons and the bot reads your capture card's picture. It finds the Milcery in your boxes, " +
                "gives them the sweets from your Bag, changes the time in System Settings and spins. The game and the Switch must be in English."),
            new(PokeRoutineType.SWSH_AntiqueDen, "Shiny Antique Sinistea (raid den)",
                "New, with two catches on a real Switch so far - back up your save and watch the first run. Reads a Crown Tundra den, skips the days to its next shiny raid with the Switch's clock over WiFi, rolls until that raid is an Antique Sinistea, and catches it. " +
                "Stand in front of the den at the Old Cemetery, Giant's Bed or Ballimere Lake that the guide shows. It stops after two, or as many as you set."),
        },
        BotKind.SysBotBDSP => new EncounterRoutine[]
        {
            new(PokeRoutineType.BDSP_RNG, "RNG",
                "Reads the game's RNG: generates upcoming results, calculates the delay, and advances to a shiny / wanted target by itself (statics, wild, eggs, events)."),
            new(PokeRoutineType.BDSP_EggBot, "Egg boxes", EggAbout("the man outside the Nursery")),
        },
        _ when game.Id is "sw_scarlet" or "sw_violet" => new EncounterRoutine[]
        {
            new(PokeRoutineType.SV_EggBot, "Picnic eggs",
                "For the instant egg mod: start a picnic, stand in front of the basket and press Start. It takes the eggs out, " +
                "closes the basket so it fills again, and goes on until every box is full, or until it has as many as you set. It hatches and releases nothing. You save the game yourself. Tried on a real Switch in Scarlet (938 eggs in one run), not in Violet yet: back up your save first."),
            new(PokeRoutineType.SV_MiniorBot, "Shiny Minior (picnic eggs)",
                "For the instant egg mod: put a Minior and a Ditto in your party, start a picnic, stand in front of the basket and press Start. It takes eggs out until one is a shiny Minior, " +
                "and says which box and slot it's in. An egg always has the core colour of its own parent, never a random one: use a Ditto and one Minior, or a Ditto and up to five Minior with different cores. With Every Colour on, it hunts the colours you don't have shiny yet. It checks your party and Shiny Charm first and tells you your odds. It hatches and releases nothing, and you save the game yourself. " +
                "New, and not tried on a real Switch yet; the picnic egg bot it's built on is. Back up your save first."),
        },
        _ => Array.Empty<EncounterRoutine>(),
    };

    private static string EggAbout(string who) =>
        "For an instant egg cheat. Turn the cheat on, stand facing " + who + " and press Start: it collects eggs until every box is full, " +
        "saves the game and stops. It hatches and releases nothing.";

    public static bool IsEggBot(PokeRoutineType type) => type is PokeRoutineType.SWSH_EggBot or PokeRoutineType.BDSP_EggBot;
    /// <summary>ShinyForge's own bots (not Sys-EncounterBot's): they only know one update of the game.</summary>
    public static bool IsBoxBot(PokeRoutineType type) => IsEggBot(type) || type is PokeRoutineType.SWSH_AlcremieBot or PokeRoutineType.SWSH_AntiqueDen || IsPicnicBot(type) || IsBoardBot(type);
    /// <summary>At a picnic's basket in Scarlet / Violet.</summary>
    public static bool IsPicnicBot(PokeRoutineType type) => type is PokeRoutineType.SV_EggBot or PokeRoutineType.SV_MiniorBot;
    /// <summary>Runs without sys-botbase: a controller board and a capture card.</summary>
    public static bool IsBoardBot(PokeRoutineType type) => type == PokeRoutineType.SWSH_AlcremieBoard;
    public static EggBoxSettings EggSettings(PokeRoutineType type) => type == PokeRoutineType.BDSP_EggBot ? Config.BDSP_Eggs : Config.SWSH_Eggs;

    // ------------------------------------------------------------------ settings
    private static PokeBotHubConfig? _config;

    /// <summary>The bot settings (loaded once; taken over from SysBot.exe's config.json the first time).</summary>
    public static PokeBotHubConfig Config
    {
        get
        {
            if (_config != null) return _config;
            _config = Load(ConfigPath) ?? ImportFromSysBot() ?? new PokeBotHubConfig();
            Upgrade(_config);
            Normalize(_config);
            return _config;
        }
    }

    private const int SettingsVersion = 1;

    /// <summary>
    /// Until 3.9.2 a new installation's bot had no stop condition at all and stopped at the very first Pokémon, shiny or not. Settings
    /// still like that look for any shiny now. Only once: whoever turns Shiny Target off afterwards keeps it off.
    /// </summary>
    internal static void Upgrade(PokeBotHubConfig c)
    {
        if (c.SettingsVersion < 1 && c.StopConditions.MatchesEverything())
        {
            c.StopConditions.ShinyTarget = TargetShinyType.AnyShiny;
            AppPaths.Log("Encounter bot: no stop condition was set, so Shiny Target is now AnyShiny.");
        }
        c.SettingsVersion = SettingsVersion;
    }

    private static PokeBotHubConfig? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<PokeBotHubConfig>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) { AppPaths.Log("Encounter bot settings unreadable, defaults used: " + e.Message); SafeFile.KeepUnreadable(path); return null; }
    }

    /// <summary>SysBot.exe's own settings ("Hub" in its config.json), so what the user set there carries over.</summary>
    private static PokeBotHubConfig? ImportFromSysBot()
    {
        var candidates = new List<string>();
        if (DependencyService.PathOf("SysBot.exe") is { } exe) candidates.Add(Path.Combine(Path.GetDirectoryName(exe)!, "config.json"));
        if (!string.IsNullOrWhiteSpace(AppSettings.Current.SysBotPath))
            candidates.Add(Path.Combine(Path.GetDirectoryName(AppSettings.Current.SysBotPath) ?? "", "config.json"));
        foreach (var path in candidates.Where(File.Exists).Distinct())
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path))?["Hub"] is not JsonObject hub) continue;
                var cfg = hub.Deserialize<PokeBotHubConfig>(Json);
                if (cfg == null) continue;
                AppPaths.Log("Encounter bot settings taken over from " + path);
                return cfg;
            }
            catch (Exception e) { AppPaths.Log($"Couldn't take over SysBot settings from {path}: {e.Message}"); }
        }
        return null;
    }

    /// <summary>Files go to ShinyForge's folder (the encounter log, the dump folder when none is set).</summary>
    private static void Normalize(PokeBotHubConfig c)
    {
        Directory.CreateDirectory(Folder);
        var log = c.Folder.EncounterLogFile;
        if (!string.IsNullOrWhiteSpace(log) && !Path.IsPathRooted(log)) c.Folder.EncounterLogFile = Path.Combine(Folder, log);
        if (string.IsNullOrWhiteSpace(c.Folder.DumpFolder) || !Directory.Exists(c.Folder.DumpFolder))
            c.Folder.DumpFolder = Path.Combine(Folder, "dump");
        if (c.Folder.Dump) Directory.CreateDirectory(c.Folder.DumpFolder);
    }

    public static void Save()
    {
        Directory.CreateDirectory(Folder);
        Normalize(Config);
        Config.SettingsVersion = SettingsVersion;
        SafeFile.WriteAllText(ConfigPath, JsonSerializer.Serialize(Config, Json));
    }

    /// <summary>
    /// The game's first stop target (ShinyForge's Stop targets) as the bot's species / form / gender / shiny stop conditions.
    /// Without a target the bot's own stop conditions stay as they are set in its settings.
    /// </summary>
    public static void ApplyStopTargets(Game game)
    {
        if (AppSettings.Current.For(game.Id).StopTargets.FirstOrDefault() is not { } t) return;
        var stop = Config.StopConditions;
        stop.StopOnSpecies = (Species)t.Species;
        stop.StopOnForm = t.Form >= 0 ? t.Form : null;
        stop.TargetGender = t.Gender switch { "male" => TargetGenderType.Male, "female" => TargetGenderType.Female, _ => TargetGenderType.Any };
        stop.ShinyTarget = t.Shiny switch
        {
            "shiny" => TargetShinyType.AnyShiny, "star" => TargetShinyType.StarOnly, "square" => TargetShinyType.SquareOnly,
            "not" => TargetShinyType.NonShiny, _ => TargetShinyType.DisableOption,
        };
    }

    // ------------------------------------------------------------------ running
    private static CancellationTokenSource? _cts;
    private static Task? _task;

    /// <summary>The game whose bot runs now (null when none runs).</summary>
    public static Game? RunningGame { get => _running; internal set => (_running, _found) = (value, false); }
    private static Game? _running;
    private static volatile bool _found;
    /// <summary>The game whose bot still hunts: not from its last find on, while it lets go of the Switch. The hunt is finished then,
    /// and a new, empty one started by itself in that second (2026-12-29).</summary>
    public static Game? HuntingGame => _found ? null : RunningGame;
    /// <summary>The bot found what it was looking for, and stops.</summary>
    internal static void FoundIt() => _found = true;
    public static PokeRoutineType RunningRoutine { get; private set; }
    public static bool IsRunning => _task is { IsCompleted: false };

    /// <summary>Every line the bot logs (any thread).</summary>
    public static event Action<string>? Logged;
    /// <summary>The bot found what it was looking for (any thread): the Pokémon (if it knows it) and a short description.</summary>
    public static event Action<Game, PKM?, string>? Found;
    /// <summary>The bot kept a shiny that isn't its target and goes on (any thread): clip it, the hunt isn't finished.</summary>
    public static event Action<Game, PKM>? Kept;
    /// <summary>Each encounter the bot read (any thread).</summary>
    public static event Action<Game, PKM>? Encountered;
    /// <summary>The bot stopped (any thread): null = it ended normally or was stopped, else the error.</summary>
    public static event Action<Game, Exception?>? Stopped;

    private static DateTime _lastSaid;

    private static void Say(string line)
    {
        _lastSaid = DateTime.Now;
        AppPaths.Log("Encounter bot: " + line.Replace(Environment.NewLine, " | ").Replace("\n", " | "));
        Logged?.Invoke(line);
    }

    /// <summary>The bot for a routine, the way Sys-EncounterBot's BotFactory picked it.</summary>
    private static PokeRoutineExecutorBase Create(PokeRoutineType type, PokeBotState state)
    {
        var c = Config;
        return type switch
        {
            PokeRoutineType.LGPE_EncounterBot => new EncounterBot7B(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.LGPE_OverworldScan => new BotOverworld7B(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.SWSH_EggBot => new EggBoxBotSWSH(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.SWSH_AlcremieBot => new EggBoxBotSWSH(state, new PokeBotHub<PK8>(c), evolve: true),
            PokeRoutineType.SWSH_AntiqueDen => new AntiqueDenBot(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.BDSP_EggBot => new EggBoxBotBDSP(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.SV_EggBot => new PicnicEggBotSV(state, c),
            PokeRoutineType.SV_MiniorBot => new MiniorBotSV(state, c),
            PokeRoutineType.BDSP_RNG => new BDSPBotRNG(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.SWSH_OverworldScan => new BotOverworld(state, new PokeBotHub<PK8>(c)),
            PokeRoutineType.SWSH_EncounterBot => c.SWSH_Encounter.EncounteringType switch
            {
                EncounterMode.Dogs_or_Calyrex => new EncounterBotDog(state, new PokeBotHub<PK8>(c)),
                EncounterMode.HorizontalLine or EncounterMode.VerticalLine => new EncounterBotLine(state, new PokeBotHub<PK8>(c)),
                EncounterMode.Keldeo => new EncounterBotKeldeo(state, new PokeBotHub<PK8>(c)),
                EncounterMode.Fossils => new EncounterBotFossil(state, new PokeBotHub<PK8>(c)),
                EncounterMode.MaxLair => new EncounterBotLair(state, new PokeBotHub<PK8>(c)),
                EncounterMode.LiveStatsChecking => new EncounterBotLive(state, new PokeBotHub<PK8>(c)),
                EncounterMode.Eggs => new EncounterBotEgg(state, new PokeBotHub<PK8>(c)),
                _ => new EncounterBotReset(state, new PokeBotHub<PK8>(c)),
            },
            _ => throw new ArgumentException($"No bot for {type}."),
        };
    }

    /// <summary>A short name of what the bot will do ("Max Lair (Heatran)", "Overworld scan").</summary>
    public static string Describe(PokeRoutineType type)
    {
        var c = Config;
        return type switch
        {
            PokeRoutineType.SWSH_EncounterBot => c.SWSH_Encounter.EncounteringType switch
            {
                EncounterMode.MaxLair => "Max Lair" + (c.SWSH_Encounter.MaxLairSettings.EditLairPath != LairSpecies.None ? $" ({c.SWSH_Encounter.MaxLairSettings.EditLairPath})" : ""),
                var m => m.ToString().Replace('_', ' '),
            },
            PokeRoutineType.SWSH_OverworldScan => "Overworld scan: " + c.SWSH_OverworldScan.EncounteringType,
            PokeRoutineType.LGPE_EncounterBot => "Encounter bot: " + c.LGPE_Encounter.EncounteringType,
            PokeRoutineType.LGPE_OverworldScan => "Overworld scan: " + c.LGPE_OverworldScan.Routine,
            PokeRoutineType.BDSP_RNG => "RNG: " + c.BDSP_RNG.Routine,
            PokeRoutineType.SWSH_AlcremieBot => "Alcremie forms: " + (c.SWSH_Alcremie.HowManyForms is > 0 and < 63 and var f ? $"the first {f}" : "all 63") +
                                                c.SWSH_Alcremie.Milcery switch { MilceryChoice.Shiny_only => ", shiny Milcery", MilceryChoice.Plain_only => ", plain Milcery", _ => ", any Milcery" },
            PokeRoutineType.SWSH_AlcremieBoard => "Alcremie forms (ESP32 board): " + (c.SWSH_AlcremieBoard.HowManyForms is > 0 and < 63 and var f ? $"the first {f}" : "all 63") +
                                                  (c.SWSH_AlcremieBoard.StartWithForm > 0 ? $", from form {c.SWSH_AlcremieBoard.StartWithForm}" : ""),
            PokeRoutineType.SWSH_AntiqueDen => $"Shiny Antique Sinistea: {Math.Max(1, c.SWSH_AntiqueDen.HowMany)}, den at {AntiqueDens.Name(c.SWSH_AntiqueDen.Den)}",
            PokeRoutineType.SV_EggBot => "Picnic eggs: " + (c.SV_Eggs.MaxEggs is > 0 and var e ? $"{e} eggs" : "until every box is full"),
            PokeRoutineType.SV_MiniorBot => c.SV_Minior.EveryColour ? "Shiny Minior: every core colour, from picnic eggs" : $"Shiny Minior: {Math.Max(1, c.SV_Minior.HowManyShinies)}, from picnic eggs",
            _ when IsEggBot(type) => "Egg boxes: " + (EggSettings(type).MaxEggs is > 0 and var n ? $"{n} eggs" : "until every box is full"),
            _ => type.ToString(),
        };
    }

    /// <summary>
    /// Starts the bot on the Switch at <paramref name="ip"/> (or USB, as set). Throws when one already runs or the Switch
    /// doesn't answer. The settings are saved first. A dropped connection is reconnected and the bot started again (see
    /// <see cref="MaxDrops"/>).
    /// </summary>
    public static void Start(Game game, PokeRoutineType type, string ip, int port)
    {
        if (IsRunning) throw new InvalidOperationException($"The encounter bot is already running ({RunningGame?.Title}).");
        if (!RoutinesFor(game).Any(r => r.Type == type)) throw new ArgumentException($"Pokémon {game.Title} has no {type} bot.");
        if (IsBoardBot(type)) { StartBoard(game, type); return; }
        if (!IsBoxBot(type)) ApplyStopTargets(game);
        Save();
        var (conn, bot) = Connect(game, type, ip, port); // throws IOException when the Switch doesn't answer
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        RunningGame = game;
        RunningRoutine = type;
        Say($"Starting {Describe(type)} for Pokémon {game.Title}.");
        if (!IsBoxBot(type) && Config.StopConditions.MatchesEverything())
            Say("No stop condition is set (Shiny Target is DisableOption), so the first Pokémon counts as found, shiny or not. For a shiny hunt, set Shiny Target to AnyShiny in Bot settings.");
        var watch = CancellationTokenSource.CreateLinkedTokenSource(token);   // ends the watchdog when the bot ends by itself, too
        var watching = watch.Token;
        _ = Task.Run(async () =>
        {
            // a bot that keeps pressing but gets nowhere for minutes has a dead virtual controller (see BotConnection.Reattach);
            // when attaching it again doesn't help either, the game or the Switch has frozen (a crash of a system module such
            // as bcat leaves the game on screen, unanswering): the bot stops and says so instead of pressing for hours
            _frozen = null;
            var stalls = 0;
            var ownLine = DateTime.MinValue;
            try
            {
                while (true)
                {
                    await Task.Delay(StallTime / 6, watching).ConfigureAwait(false);
                    var now = DateTime.Now;
                    if (_lastSaid != ownLine) stalls = 0;   // the bot logged something since: it got somewhere
                    if (now - _lastSaid < StallTime || now - conn.LastInput > TimeSpan.FromSeconds(30)) continue;
                    if (++stalls > FrozenAfterReattaches)
                    {
                        var minutes = StallTime.TotalMinutes * stalls;
                        _frozen = $"No progress for {minutes:0.#} minutes, even with the virtual controller attached again {FrozenAfterReattaches} times - " +
                                  $"Pokémon {game.Title} or the Switch seems to have frozen or crashed (check the Switch's screen; Atmosphère keeps " +
                                  "a crash report in atmosphere/crash_reports on the SD card). The bot stopped; restart the game, then the bot.";
                        Say(_frozen);
                        AppPaths.Log("Encounter bot: " + _frozen);
                        if (AppSettings.Current.NotifyShiny)
                            NotifyService.Send("⚠ Encounter bot stopped: the Switch seems frozen", _frozen, important: true);
                        _cts?.Cancel();
                        break;
                    }
                    Say($"No progress for {StallTime.TotalMinutes:0.#} minutes while pressing buttons - attaching the Switch's virtual controller again.");
                    ownLine = _lastSaid;
                    conn.Reattach();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { AppPaths.Log("Encounter bot watchdog: " + e.Message); }
        });
        _task = Task.Run(async () =>
        {
            Exception? failure = null;
            var drops = 0;                  // in a row, without the bot getting anywhere in between
            try
            {
                while (true)
                {
                    var ran = DateTime.Now;
                    try { await bot.RunAsync(token).ConfigureAwait(false); break; }
                    catch (Exception e) when (!token.IsCancellationRequested && IsConnectionLoss(e))
                    {
                        // the Switch resets the connection when the game switches local wireless over (in Max Lair: as an adventure
                        // ends and as the next one starts), or WiFi blinked: reconnect and start the bot again, unless it keeps
                        // dropping before the bot gets anywhere
                        drops = DateTime.Now - ran > TimeSpan.FromMinutes(2) ? 1 : drops + 1;
                        if (drops > MaxDrops) throw;
                        Say($"Lost the connection to the Switch ({e.Message.TrimEnd('.')}) - reconnecting...");
                        try { conn.Dispose(); } catch { }
                        (conn, bot) = await Reconnect(game, type, ip, port, token).ConfigureAwait(false)
                                      ?? throw new IOException("The Switch didn't come back within a minute: " + e.Message, e);
                        Say("Reconnected - starting the bot again.");
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                failure = e;
                Say("The bot stopped: " + e.Message);
                if (IsBoxBot(type) && AppSettings.Current.NotifyShiny)
                    NotifyService.Send($"⚠ The {Own(type)} stopped", $"Pokémon {game.Title}: {e.Message}", important: true);
                // the Switch isn't there any more: in these games that's local wireless taking the WiFi down
                if (IsConnectionLoss(e) && !conn.IsUsb && LdnMitmInstaller.Needed(game) && !HealthMonitor.CanReach(ip, port, 3000))
                    Say(LdnMitmInstaller.WhyNeeded);
            }
            finally
            {
                watch.Cancel();
                // the bots let go of the controller themselves; this also releases anything still held
                try { conn.Dispose(); } catch { }
                Say(_frozen != null ? "Bot stopped (the game seems frozen)." : token.IsCancellationRequested ? "Bot stopped." : "Bot finished.");
                RunningGame = null;
                if (_frozen != null && failure == null) failure = new TimeoutException(_frozen);
                Stopped?.Invoke(game, failure);
            }
        });
    }

    /// <summary>The bot on a controller board: nothing to connect to over WiFi, and nothing to attach again.</summary>
    private static void StartBoard(Game game, PokeRoutineType type)
    {
        Save();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        (RunningGame, RunningRoutine, _frozen) = (game, type, null);
        Say($"Starting {Describe(type)} for Pokémon {game.Title}.");
        _task = Task.Run(() =>
        {
            Exception? failure = null;
            try
            {
                var summary = AlcremieBoard.Run(Config.SWSH_AlcremieBoard, Say, token);
                Say(summary);
                if (AppSettings.Current.NotifyShiny) NotifyService.Send("✅ The Alcremie bot is finished", $"Pokémon {game.Title}: {summary}", important: true);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                failure = e;
                Say("The bot stopped: " + e.Message);
                if (AppSettings.Current.NotifyShiny) NotifyService.Send("⚠ The Alcremie bot stopped", $"Pokémon {game.Title}: {e.Message}", important: true);
            }
            finally
            {
                try { Save(); } catch (Exception e) { AppPaths.Log("Encounter bot settings: " + e.Message); }   // Start With Form counts once
                Say(token.IsCancellationRequested ? "Bot stopped." : "Bot finished.");
                RunningGame = null;
                Stopped?.Invoke(game, failure);
            }
        });
    }

    /// <summary>Stalls after this many re-attaches (each <see cref="StallTime"/>) mean the game froze: the bot stops.</summary>
    internal const int FrozenAfterReattaches = 2;

    /// <summary>Why the watchdog stopped the bot (the game seemed frozen), or null.</summary>
    private static string? _frozen;

    /// <summary>A bot that presses buttons this long without logging anything gets its virtual controller attached again.</summary>
    internal static TimeSpan StallTime { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>More dropped connections than this in a row (each within 2 minutes of reconnecting) stop the bot.</summary>
    private const int MaxDrops = 5;

    private static bool IsConnectionLoss(Exception e) => e is IOException or System.Net.Sockets.SocketException;

    /// <summary>The name of one of ShinyForge's own bots, for its messages.</summary>
    private static string Own(PokeRoutineType type) => type switch
    {
        PokeRoutineType.SWSH_AlcremieBot => "Alcremie bot",
        PokeRoutineType.SWSH_AntiqueDen => "Antique Sinistea bot",
        PokeRoutineType.SV_EggBot => "picnic egg bot",
        PokeRoutineType.SV_MiniorBot => "shiny Minior bot",
        _ => "egg box program",
    };

    /// <summary>Why one of ShinyForge's own bots can't run in the open game (they only know one update's memory layout), or null.</summary>
    private static string? EggProblem(Game game, SysBotSession s)
    {
        if (s.TitleId() is not { } title) return $"No game is running on the Switch. Open Pokémon {game.Title} and load your save first.";
        if (!Extract.SwitchBoxes.TitleIds(game).Contains(title, StringComparer.OrdinalIgnoreCase))
            return $"Pokémon {game.Title} isn't the game running on the Switch. Open it and load your save first.";
        return Extract.SwitchBoxes.NeededUpdate(game) is { } need && s.GameVersionText() is { Length: > 0 } has && has != need
            ? $"Pokémon {game.Title} is on update {has}, and this bot only knows update {need}. Nothing was changed." : null;
    }

    /// <summary>A new connection and bot, wired to this service's events.</summary>
    private static (BotConnection, PokeRoutineExecutorBase) Connect(Game game, PokeRoutineType type, string ip, int port)
    {
        var session = new SysBotSession(ip, port);
        if (IsBoxBot(type) && EggProblem(game, session) is { } wrong)
        {
            session.Dispose();
            throw new InvalidOperationException(wrong);
        }
        var conn = new BotConnection(session, session.IsUsb ? "USB" : ip);
        var bot = Create(type, new PokeBotState(conn, type, Say));
        bot.Done += summary =>
        {
            if (AppSettings.Current.NotifyShiny) NotifyService.Send($"The {Own(type)} finished", $"Pokémon {game.Title}: {summary}", important: true);
        };
        bot.Found += (pk, what) =>
        {
            var name = what ?? (pk == null ? "a match" : (pk.IsShiny ? "Shiny " : "") + SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English));
            var shiny = pk?.IsShiny ?? name.StartsWith("Shiny", StringComparison.Ordinal);
            var species = pk != null ? SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English) : name.Replace("Shiny ", "");
            FoundIt();
            try { HuntProfiles.OnFound(HuntProfiles.BotGroup(game), species, shiny); } catch (Exception e) { AppPaths.Log("Hunt profile: " + e.Message); }
            if (AppSettings.Current.NotifyShiny)
                NotifyService.Send((shiny ? "✨ " : "Found ") + name + " (encounter bot)",
                    $"Pokémon {game.Title}: {(type == PokeRoutineType.SV_MiniorBot ? "the shiny Minior bot" : Describe(type))} found {name}" + (pk != null ? $" Lv.{pk.CurrentLevel}, {(Nature)pk.Nature}, IVs {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}" : "") +
                    (type == PokeRoutineType.SV_MiniorBot ? ". It's an egg: the bot's log says which box and slot. Save the game yourself. The bot stopped." : ". The bot stopped."), important: true);
            Found?.Invoke(game, pk, name);
        };
        bot.Encountered += pk =>
        {
            if (!bot.CountsItself) BotEncounterTally.Add(game);
            Encountered?.Invoke(game, pk);
        };
        bot.Counted += () => BotEncounterTally.Add(game);
        bot.Kept += pk =>
        {
            var name = SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English);
            if (AppSettings.Current.NotifyShiny)
                NotifyService.Send($"✨ Kept a shiny {name} (encounter bot)",
                    $"Pokémon {game.Title}: {(IsEggBot(type) ? "Egg boxes hatched" : type == PokeRoutineType.SV_MiniorBot ? "the shiny Minior bot has an egg of" : Describe(type) + " caught")} a shiny {name} Lv.{pk.CurrentLevel}, {(Nature)pk.Nature}, IVs {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}" +
                    (IsEggBot(type) ? ". It's in your party, and collecting goes on." : type is PokeRoutineType.SWSH_AntiqueDen or PokeRoutineType.SV_MiniorBot ? " and goes on with the next one." : " and goes on hunting the legendary."), important: true);
            Kept?.Invoke(game, pk);
        };
        return (conn, bot);
    }

    /// <summary>Tries to connect again every 5 seconds for a minute; null if the Switch doesn't come back.</summary>
    private static async Task<(BotConnection, PokeRoutineExecutorBase)?> Reconnect(Game game, PokeRoutineType type, string ip, int port, CancellationToken token)
    {
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(5000, token).ConfigureAwait(false);
            try { return Connect(game, type, ip, port); }
            catch (Exception e) when (IsConnectionLoss(e)) { }
        }
        return null;
    }

    /// <summary>Stops the running bot (it finishes its current step, lets go of the buttons and detaches).</summary>
    public static void Stop(bool wait = false)
    {
        _cts?.Cancel();
        if (wait) try { _task?.Wait(TimeSpan.FromSeconds(10)); } catch { }
    }
}

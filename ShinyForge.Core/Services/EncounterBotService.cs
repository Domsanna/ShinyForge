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
        },
        BotKind.SysBotBDSP => new EncounterRoutine[]
        {
            new(PokeRoutineType.BDSP_RNG, "RNG",
                "Reads the game's RNG: generates upcoming results, calculates the delay, and advances to a shiny / wanted target by itself (statics, wild, eggs, events)."),
        },
        _ => Array.Empty<EncounterRoutine>(),
    };

    // ------------------------------------------------------------------ settings
    private static PokeBotHubConfig? _config;

    /// <summary>The bot settings (loaded once; taken over from SysBot.exe's config.json the first time).</summary>
    public static PokeBotHubConfig Config
    {
        get
        {
            if (_config != null) return _config;
            _config = Load(ConfigPath) ?? ImportFromSysBot() ?? new PokeBotHubConfig();
            Normalize(_config);
            return _config;
        }
    }

    private static PokeBotHubConfig? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<PokeBotHubConfig>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) { AppPaths.Log("Encounter bot settings unreadable, defaults used: " + e.Message); return null; }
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
    public static Game? RunningGame { get; private set; }
    public static PokeRoutineType RunningRoutine { get; private set; }
    public static bool IsRunning => _task is { IsCompleted: false };

    /// <summary>Every line the bot logs (any thread).</summary>
    public static event Action<string>? Logged;
    /// <summary>The bot found what it was looking for (any thread): the Pokémon (if it knows it) and a short description.</summary>
    public static event Action<Game, PKM?, string>? Found;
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
        ApplyStopTargets(game);
        Save();
        var (conn, bot) = Connect(game, type, ip, port); // throws IOException when the Switch doesn't answer
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        RunningGame = game;
        RunningRoutine = type;
        Say($"Starting {Describe(type)} for Pokémon {game.Title}.");
        _ = Task.Run(async () =>
        {
            // a bot that keeps pressing but gets nowhere for minutes has a dead virtual controller (see BotConnection.Reattach)
            try
            {
                while (true)
                {
                    await Task.Delay(StallTime / 6, token).ConfigureAwait(false);
                    var now = DateTime.Now;
                    if (now - _lastSaid < StallTime || now - conn.LastInput > TimeSpan.FromSeconds(30)) continue;
                    Say($"No progress for {StallTime.TotalMinutes:0.#} minutes while pressing buttons - attaching the Switch's virtual controller again.");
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
                // the Switch isn't there any more: in these games that's local wireless taking the WiFi down
                if (IsConnectionLoss(e) && !conn.IsUsb && LdnMitmInstaller.Needed(game) && !HealthMonitor.CanReach(ip, port, 3000))
                    Say(LdnMitmInstaller.WhyNeeded);
            }
            finally
            {
                // the bots let go of the controller themselves; this also releases anything still held
                try { conn.Dispose(); } catch { }
                Say(token.IsCancellationRequested ? "Bot stopped." : "Bot finished.");
                RunningGame = null;
                Stopped?.Invoke(game, failure);
            }
        });
    }

    /// <summary>A bot that presses buttons this long without logging anything gets its virtual controller attached again.</summary>
    internal static TimeSpan StallTime { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>More dropped connections than this in a row (each within 2 minutes of reconnecting) stop the bot.</summary>
    private const int MaxDrops = 5;

    private static bool IsConnectionLoss(Exception e) => e is IOException or System.Net.Sockets.SocketException;

    /// <summary>A new connection and bot, wired to this service's events.</summary>
    private static (BotConnection, PokeRoutineExecutorBase) Connect(Game game, PokeRoutineType type, string ip, int port)
    {
        var session = new SysBotSession(ip, port);
        var conn = new BotConnection(session, session.IsUsb ? "USB" : ip);
        var bot = Create(type, new PokeBotState(conn, type, Say));
        bot.Found += (pk, what) =>
        {
            var name = what ?? (pk == null ? "a match" : (pk.IsShiny ? "Shiny " : "") + SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English));
            var shiny = pk?.IsShiny ?? name.StartsWith("Shiny", StringComparison.Ordinal);
            var species = pk != null ? SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English) : name.Replace("Shiny ", "");
            try { HuntProfiles.OnFound(HuntProfiles.BotGroup(game), species, shiny); } catch (Exception e) { AppPaths.Log("Hunt profile: " + e.Message); }
            if (AppSettings.Current.NotifyShiny)
                NotifyService.Send((shiny ? "✨ " : "Found ") + name + " (encounter bot)",
                    $"Pokémon {game.Title}: {Describe(type)} found {name}" + (pk != null ? $" Lv.{pk.CurrentLevel}, {(Nature)pk.Nature}, IVs {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}" : "") +
                    ". The bot stopped.", important: true);
            Found?.Invoke(game, pk, name);
        };
        bot.Encountered += pk => Encountered?.Invoke(game, pk);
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

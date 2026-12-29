using System.Diagnostics;
using System.IO.Ports;
using ShinyForge.Core;
using ShinyForge.Services.HomeSorter;

namespace ShinyForge.Services;

/// <summary>What a board said about its firmware.</summary>
/// <param name="Controller">Pokémon Automation's controller firmware; false = pokeldn's trade radio</param>
/// <param name="Chip">"esp32s3" (pokeldn) or "ESP32-S3" (Pokémon Automation); empty when unknown</param>
public sealed record BoardAnswer(bool Controller, string? Version, string Chip);

/// <summary>A board whose firmware is older than the newest.</summary>
public sealed record OldFirmware(UsbBoard Board, bool Controller, string Installed, string Latest);

/// <summary>
/// Watches for ShinyForge's boards: when one is plugged in (or was already, as ShinyForge starts) it is asked once which
/// firmware it runs. The trade radio (pokeldn) is compared with pokeldn's newest release, the controller (PABotBase2: HOME Box
/// Sorter, turbo button, Alcremie forms) with the firmware in the user's own Pokémon Automation folder. Nothing is installed
/// here - the window offers it. A board on Espressif's own USB is asked as a trade radio. Behind a general USB-serial chip
/// (CH343, CP210x) there can be anything, a 3D printer too, and opening the port can reset it: only boards that ShinyForge
/// talked to before are asked there. Nothing is opened while another program or a ShinyForge bot can be using the board.
/// </summary>
public static class BoardFirmware
{
    private static readonly object Gate = new();
    /// <summary>Ports that were looked at since they appeared: the board, or null when it isn't one to ask.</summary>
    private static readonly Dictionary<string, UsbBoard?> Seen = new();
    /// <summary>What boards answered since they were plugged in, whoever asked (null = neither firmware).</summary>
    private static readonly Dictionary<string, BoardAnswer?> Answers = new();
    private static readonly Dictionary<string, (int Tries, DateTime Next)> Later = new();
    private static CancellationTokenSource? _stop;

    /// <summary>The board that needs an update, or null.</summary>
    public static OldFirmware? Current { get; private set; }
    /// <summary><see cref="Current"/> changed (any thread).</summary>
    public static event Action? Changed;

    // replaced by the self-test
    internal static Func<string[]> Ports = SerialPort.GetPortNames;
    internal static Func<List<UsbBoard>> Boards = PokeldnService.FindBoards;
    internal static Func<string, FirmwareInfo> Ask = p => PokeldnService.QueryFirmware(p);
    internal static Func<Task<string?>> Latest = PokeldnService.LatestFirmwareVersionAsync;
    /// <summary>Asks a controller board; null = it isn't one.</summary>
    internal static Func<string, BoardAnswer?> AskController = PaBotBase2.AskFirmware;
    internal static Func<string, string?> LatestController = ControllerFirmware;
    internal static Func<bool> Ready = () => AppSettings.Current.CheckUpdatesOnStart;
    internal static Func<bool> HasPokeldn = () => PokeldnService.FindApp() != null;
    /// <summary>Pokémon Automation is open: it connects to the board by itself, so it isn't opened in between.</summary>
    internal static Func<bool> PaOpen = () => Running("SerialPrograms");
    internal static Func<UsbBoard, bool> Known = b => IsKnown(b, AppSettings.Current);
    // esptool: the board leaves USB and comes back while its firmware is written, and nobody may open it then
    internal static Func<bool> Busy = () => PokeldnService.Flashing || Running("pokeldn") || Running("esptool");
    internal static Func<DateTime> Now = () => DateTime.UtcNow;

    private static bool Running(string program)
    {
        var p = Process.GetProcessesByName(program);
        foreach (var x in p) x.Dispose();
        return p.Length > 0;
    }

    private static string Key(UsbBoard b) => $"{b.Port}|{b.Vid}|{b.Pid}";

    internal static bool IsKnown(UsbBoard b, AppSettings s) =>
        s.KnownBoards.Contains(Key(b)) || b.Port == s.HomeSorter.ComPort || b.Port == s.Turbo.ComPort;

    private static (string? Launcher, DateTime Until) _pa;

    private static string? ControllerFirmware(string chip)
    {
        // looking for Pokémon Automation's folder goes through several folders: once every few minutes is enough
        if (DateTime.UtcNow >= _pa.Until) _pa = (PokemonAutomation.Find(), DateTime.UtcNow.AddMinutes(5));
        return PokemonAutomation.NewestFirmware(chip, _pa.Launcher)?.Version;
    }

    /// <summary>True when both versions can be read and the first is the older one ("1.9.0" &lt; "1.16.0").</summary>
    public static bool IsOlder(string? have, string? than) => Version.TryParse(have, out var a) && Version.TryParse(than, out var b) && a < b;

    /// <summary>The newest firmware version when this board's is older, else null. For trades ShinyForge only has the ESP32-S3's firmware.</summary>
    public static async Task<string?> NewerThan(BoardAnswer a)
    {
        if (a.Version == null) return null;
        if (a.Controller) return LatestController(a.Chip) is { } own && uint.TryParse(a.Version, out var have) && uint.TryParse(own, out var than) && have < than ? own : null;
        return a.Chip is "" or "esp32s3" && await Latest().ConfigureAwait(false) is { } latest && IsOlder(a.Version, latest) ? latest : null;
    }

    /// <summary>A board answered somebody: it needn't be asked again, and a just updated one is noticed.</summary>
    internal static void Answered(string port, BoardAnswer answer)
    {
        lock (Gate) { Answers[port] = answer; _remember.Add(port); }
    }

    /// <summary>Ports that answered and may have to be kept in <see cref="AppSettings.KnownBoards"/>.</summary>
    private static readonly HashSet<string> _remember = new();
    internal static Action<UsbBoard> Remember = b =>
    {
        if (AppSettings.Current.KnownBoards.Contains(Key(b))) return;
        AppSettings.Current.KnownBoards = AppSettings.Current.KnownBoards.Append(Key(b)).ToList();
        AppSettings.Current.Save();
    };

    public static void Start()
    {
        if (_stop != null) return;
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try { await Look().ConfigureAwait(false); }
                catch (Exception e) { AppPaths.Log("Board firmware check: " + e.Message); }
                try { await Task.Delay(4000, token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        });
    }

    public static void Stop() { _stop?.Cancel(); _stop = null; }

    /// <summary>One look at the ports. Cheap when nothing was plugged in: only the list of port names is read.</summary>
    internal static async Task Look()
    {
        var ports = Ports().ToHashSet();
        string[] fresh;
        lock (Gate)
        {
            foreach (var gone in Seen.Keys.Concat(Answers.Keys).Concat(Later.Keys).Where(p => !ports.Contains(p)).Distinct().ToArray())
            {
                Seen.Remove(gone); Answers.Remove(gone); Later.Remove(gone);
            }
            fresh = ports.Where(p => !Seen.ContainsKey(p) && (!Later.TryGetValue(p, out var l) || Now() >= l.Next)).ToArray();
        }
        bool answered;
        lock (Gate) answered = _remember.Count > 0;
        if ((fresh.Length > 0 || answered) && Ready() && !Busy())
        {
            var boards = Boards();
            RememberAnswered(boards);
            foreach (var port in fresh)
            {
                if (boards.FirstOrDefault(b => b.Port == port) is not { } board)
                {
                    // Windows can name a port before it says what's on it
                    if (!TryLater(port, 3, TimeSpan.Zero)) lock (Gate) Seen[port] = null;
                    continue;
                }
                bool known;
                lock (Gate) known = Answers.ContainsKey(port);
                if (!known)
                {
                    // not a board to ask: still listed, so an answer it gives a bot later is compared too
                    if (!board.NativeUsb && !Known(board)) { lock (Gate) Seen[port] = board; continue; }
                    if (Busy()) return;
                    // another program has it (or is about to): try again in a minute, for as long as it's plugged in
                    if (!TryAsk(board, out var answer)) { TryLater(port, int.MaxValue, TimeSpan.FromMinutes(1)); continue; }
                    lock (Gate) Answers[port] = answer;
                    AppPaths.Log($"Board on {port}: " + (answer == null ? "no firmware ShinyForge knows" : $"{(answer.Controller ? "Pokémon Automation" : "pokeldn")} firmware {answer.Version ?? "(no version)"}"));
                }
                lock (Gate) Seen[port] = board;
            }
        }
        await Compare().ConfigureAwait(false);
    }

    /// <summary>Asks the board what it runs (null = something else). False when it can't be asked now.</summary>
    private static bool TryAsk(UsbBoard board, out BoardAnswer? answer)
    {
        answer = null;
        if (!board.NativeUsb)
        {
            if (PaOpen() || !ConsoleKeepAwake.BoardGate.Wait(0)) return false;
            try { answer = AskController(board.Port); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            finally { ConsoleKeepAwake.BoardGate.Release(); }
            if (answer != null) return true;
        }
        if (!HasPokeldn()) return true;
        var info = Ask(board.Port);
        if (info.InUse) return false;
        if (info.Answered) answer = new BoardAnswer(false, info.Version, info.Target);
        return true;
    }

    private static void RememberAnswered(List<UsbBoard> boards)
    {
        string[] ports;
        lock (Gate) { ports = _remember.ToArray(); _remember.Clear(); }
        foreach (var b in boards.Where(b => !b.NativeUsb && ports.Contains(b.Port))) Remember(b);
    }

    private static bool TryLater(string port, int tries, TimeSpan wait)
    {
        lock (Gate)
        {
            var n = Later.TryGetValue(port, out var l) ? l.Tries + 1 : 1;
            Later[port] = (n, Now() + wait);
            return n < tries;
        }
    }

    /// <summary>The boards' versions against the newest one, which is looked up again every hour: a board can stay plugged in for weeks.</summary>
    private static async Task Compare()
    {
        (UsbBoard Board, BoardAnswer Answer)[] known;
        lock (Gate) known = Seen.Where(s => s.Value != null && Answers.GetValueOrDefault(s.Key) != null).Select(s => (s.Value!, Answers[s.Key]!)).ToArray();
        OldFirmware? old = null;
        foreach (var (board, answer) in known)
            if (await NewerThan(answer).ConfigureAwait(false) is { } latest) { old = new OldFirmware(board, answer.Controller, answer.Version!, latest); break; }
        if (old == Current) return;
        Current = old;
        if (old != null) AppPaths.Log($"The board on {old.Board.Port} has {(old.Controller ? "Pokémon Automation" : "pokeldn")} firmware {old.Installed}, {old.Latest} is the newest.");
        Changed?.Invoke();
    }

    /// <summary>Forgets everything (the self-test).</summary>
    internal static void Reset() { lock (Gate) { Seen.Clear(); Answers.Clear(); Later.Clear(); _remember.Clear(); Current = null; } }
}

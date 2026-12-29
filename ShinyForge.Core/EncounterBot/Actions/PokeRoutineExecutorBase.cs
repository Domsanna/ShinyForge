using System.Diagnostics;
using PKHeX.Core;

namespace ShinyForge.EncounterBot
{
    /// <summary>
    /// What Sys-EncounterBot's RoutineExecutor / SwitchRoutineExecutor / PokeRoutineExecutorBase gave every bot: buttons, sticks,
    /// screen and controller commands, logging and the trainer it plays as.
    /// </summary>
    public abstract class PokeRoutineExecutorBase
    {
        protected readonly PokeBotState Config;
        public readonly BotConnection Connection;
        protected readonly BotConnection SwitchConnection;
        public readonly bool UseCRLF = true;

        protected PokeRoutineExecutorBase(PokeBotState cfg)
        {
            Config = cfg;
            Connection = SwitchConnection = cfg.Connection;
        }

        public LanguageID GameLang { get; private set; }
        public GameVersion Version { get; private set; }
        public string InGameName { get; private set; } = "SysBot.NET";

        /// <summary>
        /// Raised when the bot found what the stop conditions ask for (ShinyForge: notifications, clips, hunt profiles): the
        /// Pokémon, or (when the bot only knows a little about it) a description such as "Shiny Pikachu".
        /// </summary>
        public event Action<PKM?, string?>? Found;
        /// <summary>Raised with each encounter the bot reads.</summary>
        public event Action<PKM>? Encountered;
        /// <summary>Raised when the bot kept a shiny that isn't its target and goes on (Max Lair: a shiny caught on the way).</summary>
        public event Action<PKM>? Kept;
        /// <summary>Raised when a bot with an end of its own (egg boxes) got there: what it did.</summary>
        public event Action<string>? Done;
        protected void OnDone(string summary) => Done?.Invoke(summary);
        protected void OnFound(PKM? pk, string? what) => Found?.Invoke(pk, what);
        protected void OnKept(PKM pk) => Kept?.Invoke(pk);
        /// <summary>Raised for one encounter of the hunt when that isn't one Pokémon read (Max Lair: one adventure started).</summary>
        public event Action? Counted;
        /// <summary>True: <see cref="Counted"/> is the hunt's encounters, not each Pokémon read.</summary>
        public virtual bool CountsItself => false;
        protected void OnCounted() => Counted?.Invoke();
        protected void OnEncountered(PKM pk) => Encountered?.Invoke(pk);

        public void Log(string message) => Config.Log(message);

        public virtual string GetSummary() => $"{Connection.Label} - {Config.InitialRoutine}";

        protected void InitSaveData(SaveFile sav)
        {
            GameLang = (LanguageID)sav.Language;
            Version = sav.Version;
            InGameName = sav.OT;
            Connection.Label = $"{InGameName}-{sav.DisplayTID:000000}";
            Log($"{Connection.Name} identified as {Connection.Label}, using {GameLang}.");
        }

        protected bool IsValidTrainerData() => GameLang > LanguageID.None && GameLang <= LanguageID.ChineseT && InGameName.Length > 0 && Version > 0;

        /// <summary>Runs the bot until it ends by itself or the token is cancelled.</summary>
        public async Task RunAsync(CancellationToken token)
        {
            LogUtil.Sink = Log;
            Log("Initializing connection with console...");
            await InitialStartup(token).ConfigureAwait(false);
            await MainLoop(token).ConfigureAwait(false);
        }

        public virtual async Task InitialStartup(CancellationToken token) => await EchoCommands(false, token).ConfigureAwait(false);
        public abstract Task MainLoop(CancellationToken token);
        public abstract Task HardStop();
        public void SoftStop() => Config.Pause();

        private readonly GameLaunch _launch = new();

        protected async Task<bool> GameRuns(CancellationToken token) => (await SwitchConnection.GetTitleID(token).ConfigureAwait(false)).Length > 0;

        /// <summary>Opens the game from the HOME menu; see <see cref="GameLaunch"/> for why nothing is sent while it starts.</summary>
        protected async Task OpenClosedGame(TimingSettings timing, CancellationToken token, Func<SwitchButton, Task>? press = null)
        {
            if (!await _launch.Open(timing, press ?? (b => Click(b, 0, token)), () => GameRuns(token), token).ConfigureAwait(false))
                throw new InvalidOperationException("The game didn't open again. Open it, load your save and press Start again.");
        }

        /// <summary>
        /// The A's for the title screen. When the game stopped with an error message, they would close it and start the game again,
        /// with the next A right after: it's opened the quiet way then, and gets its time to load (<paramref name="loadMs"/>).
        /// </summary>
        protected async Task PressThroughTitle(TimingSettings timing, int times, int loadMs, CancellationToken token)
        {
            for (int i = 0, again = 0; i < times; i++)
            {
                if (!await GameRuns(token).ConfigureAwait(false))
                {
                    if (++again > 3) throw new InvalidOperationException("The game keeps closing while it loads. Start it yourself and see what it says.");
                    Log("The game closed while it was loading. Opening it again.");
                    await OpenClosedGame(timing, token).ConfigureAwait(false);
                    await EggInput.Wait(loadMs, token).ConfigureAwait(false);
                    i = 0;
                }
                await Click(SwitchButton.A, 1_000, token).ConfigureAwait(false);
            }
        }

        public async Task Click(SwitchButton b, int delay, CancellationToken token)
        {
            await Connection.SendAsync(SwitchCommand.Click(b), token).ConfigureAwait(false);
            await EggInput.Wait(delay, token).ConfigureAwait(false);
        }

        public async Task Click(SwitchButton b, int delayMin, int delayMax, CancellationToken token) =>
            await Click(b, Util.Rand.Next(delayMin, delayMax), token).ConfigureAwait(false);

        public async Task PressAndHold(SwitchButton b, int hold, int delay, CancellationToken token)
        {
            await Connection.SendAsync(SwitchCommand.Hold(b), token).ConfigureAwait(false);
            await Task.Delay(hold).ConfigureAwait(false);
            await Connection.SendAsync(SwitchCommand.Release(b), CancellationToken.None).ConfigureAwait(false);
            await Task.Delay(delay).ConfigureAwait(false);
        }

        public async Task DaisyChainCommands(int delay, IEnumerable<SwitchButton> buttons, CancellationToken token)
        {
            foreach (var b in buttons)
                await Click(b, delay, token).ConfigureAwait(false);
        }

        public async Task SetStick(SwitchStick stick, short x, short y, int delay, CancellationToken token)
        {
            await Connection.SendAsync($"setStick {stick} {x} {y}", token).ConfigureAwait(false);
            await Task.Delay(delay, token).ConfigureAwait(false);
        }

        public async Task SetStick(SwitchStick stick, short x, short y, int delayMin, int delayMax, CancellationToken token) =>
            await SetStick(stick, x, y, Util.Rand.Next(delayMin, delayMax), token).ConfigureAwait(false);

        public async Task SetDeviceType(HidDeviceType type, CancellationToken token) =>
            await Connection.SendAsync(SwitchCommand.Configure(SwitchConfigureParameter.controllerType, (int)type), token).ConfigureAwait(false);

        public async Task DetachController(CancellationToken token) => await Connection.SendAsync("detachController", token).ConfigureAwait(false);

        public async Task SetScreen(ScreenState state, CancellationToken token) =>
            await Connection.SendAsync(state == ScreenState.On ? "screenOn" : "screenOff", token).ConfigureAwait(false);

        public async Task EchoCommands(bool value, CancellationToken token)
        {
            if (Connection.IsUsb) return; // USB never echoes (and doesn't know the option)
            await Connection.SendAsync(SwitchCommand.Configure(SwitchConfigureParameter.echoCommands, value ? 1 : 0), token).ConfigureAwait(false);
        }

        public async Task<bool> ReadUntilChanged(uint offset, byte[] comparison, int waitms, int waitInterval, bool match, CancellationToken token) =>
            await ReadUntilChanged(offset, comparison, waitms, waitInterval, match, false, token).ConfigureAwait(false);

        /// <summary>Reads an offset until it matches (or no longer matches) the comparison value; false when the time ran out.</summary>
        public async Task<bool> ReadUntilChanged(ulong offset, byte[] comparison, int waitms, int waitInterval, bool match, bool absolute, CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            do
            {
                var result = absolute
                    ? await SwitchConnection.ReadBytesAbsoluteAsync(offset, comparison.Length, token).ConfigureAwait(false)
                    : await Connection.ReadBytesAsync((uint)offset, comparison.Length, token).ConfigureAwait(false);
                if (match == result.SequenceEqual(comparison))
                    return true;
                await Task.Delay(waitInterval, token).ConfigureAwait(false);
            } while (sw.ElapsedMilliseconds < waitms);
            return false;
        }
    }
}

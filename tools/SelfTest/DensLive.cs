using System.Net.Sockets;
using PKHeX.Core;
using ShinyForge.EncounterBot;
using ShinyForge.Services;

/// <summary>
/// The Antique Sinistea bot on a real Switch, without installing ShinyForge: SelfTest &lt;workdir&gt; denslive &lt;ip&gt; [polteageist] [notes.json].
/// It PRESSES BUTTONS, SAVES THE GAME and CHANGES THE CLOCK. A file named "stop" in the work folder ends it. Everything it says is in live.log there.
/// notes.json is a hunt file of an earlier run (EncounterBot\Dens), to go on from it.
/// </summary>
static class AntiqueDenLive
{
    public static async Task<int> Run(string ip, string[] options)
    {
        var work = AppSettingsRoot();
        var stopFile = Path.Combine(work, "stop");
        if (File.Exists(stopFile)) File.Delete(stopFile);
        using var log = new StreamWriter(Path.Combine(work, "live.log"), append: true) { AutoFlush = true };
        void Say(string s) { lock (log) { var l = $"{DateTime.Now:HH:mm:ss}  {s}"; log.WriteLine(l); Console.WriteLine(l); } }
        if (options.FirstOrDefault(o => o.EndsWith(".json")) is { } notes)
        {
            Directory.CreateDirectory(AntiqueDenSession.Folder);
            File.Copy(notes, Path.Combine(AntiqueDenSession.Folder, Path.GetFileName(notes)), true);
            Say("Going on from " + Path.GetFileName(notes));
        }
        var hub = new PokeBotHub<PK8>(new PokeBotHubConfig { ScreenDetection = ScreenDetectionMode.ConsoleLanguageSpecific, ConsoleLanguage = ConsoleLanguageParameter.English });
        hub.Config.Folder.EncounterLogFile = "";
        hub.Config.SWSH_AntiqueDen.HowMany = 1;
        hub.Config.SWSH_AntiqueDen.PolteageistToo = options.Contains("polteageist");
        using var stop = new CancellationTokenSource();
        _ = Task.Run(async () => { while (!File.Exists(stopFile)) await Task.Delay(500); Say("Stopping."); stop.Cancel(); });
        for (var drops = 0; ; drops++)
        {
            try
            {
                using var session = new SysBotSession(ip, 6000);
                var bot = new AntiqueDenBot(new PokeBotState(new BotConnection(session, "Switch"), PokeRoutineType.SWSH_AntiqueDen, Say), hub);
                await bot.RunAsync(stop.Token);
                Say("ENDED normally.");
                return 0;
            }
            catch (OperationCanceledException) { Say("ENDED: stopped."); return 0; }
            catch (Exception e) when (e is IOException or SocketException && drops < 8 && !stop.IsCancellationRequested) { Say("Connection lost, trying again: " + e.Message); await Task.Delay(6000); }
            catch (Exception e) { Say("ENDED with an error: " + e.Message); return 1; }
        }
    }

    private static string AppSettingsRoot() => Path.GetFullPath(Environment.GetCommandLineArgs()[1]);
}

using System.Diagnostics;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// A console's screen from its capture card. One FFmpeg reads each card at 1920x1080 (small text like HOME's box counter
/// needs it), 10 JPEG pictures a second, and is shared by everything in ShinyForge that wants that screen: the HOME sorter,
/// the live console views, and Switch screenshots when sys-botbase can't take them. Cheap "USB Video" (MS2109) cards can only
/// be opened once, so there must never be two readers on a card.
/// <para>Long users call <see cref="Open"/> and Dispose the lease when done; one-off screenshots use <see cref="GrabJpeg"/>,
/// which keeps the reader open for <see cref="IdleStop"/> after the last picture.</para>
/// <para>sys-botbase-cpp (3.x) can't take screenshots once a game runs (its fixed 3 MB heap: pixelPeek fails with
/// std::bad_alloc and its command thread dies), which is why Switch screenshots come from the card.</para>
/// </summary>
public sealed class CaptureCard : IDisposable
{
    private static readonly TimeSpan IdleStop = TimeSpan.FromSeconds(30);
    private static readonly Dictionary<string, Reader> Readers = new();
    private static readonly object Gate = new();
    private static (List<string> List, DateTime At)? _devices;
    private static System.Threading.Timer? _idle;

    static CaptureCard() => AppDomain.CurrentDomain.ProcessExit += (_, _) => StopAll(); // never leave an FFmpeg behind

    private readonly Reader _reader;
    private bool _disposed;

    private CaptureCard(Reader r) => _reader = r;

    public string Device => _reader.Device;

    /// <summary>FFmpeg said the card is used by another program (cheap USB cards can only be open in one program).</summary>
    public bool InUse => _reader.InUse;

    /// <summary>The reader stopped (the card is busy or gone).</summary>
    public bool Stopped => _reader.Exited;

    /// <summary>Why there's no picture, for the user.</summary>
    public string NoPictureReason() => InUse
        ? $"The capture card \"{Device}\" is in use by another program (Streamlabs / OBS / a camera app) - this kind of card can only be open " +
          "in one program. Close that program (or remove the card from its scene) and try again."
        : $"The capture card \"{Device}\" shows nothing. Is the console on and its dock connected?";

    /// <summary>A lease on the card's shared reader (started if needed). Dispose it when done.</summary>
    public static CaptureCard Open(string device)
    {
        lock (Gate) return new CaptureCard(Acquire(device));
    }

    /// <summary>
    /// A picture that left the card at least <paramref name="delayMs"/> after this call (the capture-card delay: what a button
    /// press just did is on it). Null when the card shows nothing.
    /// </summary>
    public RgbImage? Grab(int delayMs, int timeoutMs = 5000) => _reader.Wait(delayMs, timeoutMs) is { } jpg ? Images.Decode(jpg) : null;

    /// <summary>The last picture as JPEG bytes (for error screenshots).</summary>
    public byte[]? LastJpeg() => _reader.Last().Jpeg;

    /// <summary>When the last picture was taken (UTC), to tell a new picture from the last one.</summary>
    public DateTime LastAt => _reader.Last().At;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (Gate) Release(_reader);
    }

    // ------------------------------------------------------------------ one-off screenshots

    /// <summary>
    /// A JPEG of the screen taken AFTER this call (FFmpeg + the card add ~0.1-0.2 s), or null when there's no such card or it
    /// shows nothing. The reader stays open <see cref="IdleStop"/> after the last call, so a series of screenshots is quick.
    /// </summary>
    public static byte[]? GrabJpeg(string device, int timeoutMs = 6000)
    {
        if (RecordingService.FindFfmpeg() == null) return null;
        Reader r;
        lock (Gate)
        {
            r = Acquire(device);
            r.KeptUntil = DateTime.UtcNow + IdleStop;
            Release(r); // the keep-alive time holds it from here
            _idle ??= new System.Threading.Timer(_ => StopIdle(), null, 5000, 5000);
        }
        var jpg = r.Wait(250, timeoutMs);
        if (jpg == null) AppPaths.Log($"No picture from the capture card \"{device}\".");
        return jpg;
    }

    /// <summary>The self test's made-up card, for the thread that sets it.</summary>
    [ThreadStatic] internal static Func<byte[]?>? TestPicture;

    /// <summary>A Switch 1 screenshot from its capture card (see <see cref="Switch1Device"/>), or null.</summary>
    public static byte[]? GrabSwitch1() => TestPicture is { } t ? t() : Switch1Device() is { } d ? GrabJpeg(d) : null;

    // ------------------------------------------------------------------ which card

    /// <summary>FFmpeg's video devices, looked up at most every 2 minutes (listing them starts FFmpeg).</summary>
    public static List<string> Devices()
    {
        lock (Gate)
        {
            if (_devices is { } d && DateTime.Now - d.At < TimeSpan.FromMinutes(2)) return d.List;
            var list = Equipment.VideoSources();
            _devices = (list, DateTime.Now);
            return list;
        }
    }

    public static bool IsSwitch2Card(string d) =>
        d.Contains("USB Video", StringComparison.OrdinalIgnoreCase) || d.Contains("MS2109", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Switch 1's card: the one set in Settings, else the card the Switch games record from (not a Switch 2 "USB Video"
    /// card), else an Elgato / "Game Capture" card. Null when none is plugged in.
    /// </summary>
    public static string? Switch1Device()
    {
        var present = Devices();
        if (present.Count == 0) return null;
        var s = AppSettings.Current;
        if (present.Contains(s.SwitchScreenDevice)) return s.SwitchScreenDevice;
        var fromGames = GameCatalog.ForSwitch
            .Select(g => s.Games.TryGetValue(g.Id, out var gs) ? gs.VideoSource : "")
            .Where(v => v.StartsWith(RecordingService.DevicePrefix))
            .Select(v => v[RecordingService.DevicePrefix.Length..])
            .Where(d => present.Contains(d) && !IsSwitch2Card(d))
            .GroupBy(d => d).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        return fromGames ?? StreamlabsService.GuessDevices(present).Switch1;
    }

    /// <summary>
    /// The card showing Pokémon HOME: the one picked in the HOME sorter, else a Switch 2 card ("USB Video" / MS2109 - HOME
    /// usually runs there), else the Switch 1 card, else any card.
    /// </summary>
    public static string? HomeDevice()
    {
        var present = Devices();
        var set = AppSettings.Current.HomeSorter.Device;
        if (present.Contains(set)) return set;
        return present.FirstOrDefault(IsSwitch2Card) ?? Switch1Device() ?? present.FirstOrDefault();
    }

    /// <summary>FFmpeg's input arguments for a capture device on this OS.</summary>
    public static string[] InputArgs(string device) =>
        OsInfo.IsMac ? new[] { "-f", "avfoundation", "-framerate", "30", "-i", device + ":none" }
        : OsInfo.IsLinux ? new[] { "-f", "v4l2", "-framerate", "30", "-i", device.Split(' ')[0] }
        : new[] { "-f", "dshow", "-rtbufsize", "64M", "-i", "video=" + device };

    /// <summary>
    /// The Python hunter's own reader (it runs out of process, handed over in shinyforge.json): 5 JPEG pictures a second at
    /// 1280x720, to standard output.
    /// </summary>
    public static readonly string[] PythonOutputArgs =
        { "-an", "-vf", "fps=5,scale=1280:720", "-pix_fmt", "yuvj420p", "-c:v", "mjpeg", "-q:v", "3", "-f", "image2pipe", "pipe:1" };

    private static readonly string[] OutputArgs =
        { "-an", "-vf", "fps=10,scale=1920:1080", "-pix_fmt", "yuvj420p", "-c:v", "mjpeg", "-q:v", "2", "-f", "image2pipe", "pipe:1" };

    // ------------------------------------------------------------------ readers (Gate held)

    private static Reader Acquire(string device)
    {
        if (!Readers.TryGetValue(device, out var r) || r.Exited)
        {
            r?.Stop();
            r = Reader.Start(device);
            Readers[device] = r;
        }
        r.Users++;
        return r;
    }

    private static void Release(Reader r)
    {
        r.Users--;
        if (r.Users <= 0 && DateTime.UtcNow >= r.KeptUntil) Close(r);
    }

    private static void Close(Reader r)
    {
        if (Readers.TryGetValue(r.Device, out var c) && c == r) Readers.Remove(r.Device);
        r.Stop();
    }

    private static void StopIdle()
    {
        lock (Gate)
            foreach (var r in Readers.Values.ToList())
                if (r.Users <= 0 && DateTime.UtcNow >= r.KeptUntil) Close(r);
    }

    /// <summary>Stops every reader (ShinyForge closing).</summary>
    public static void StopAll()
    {
        lock (Gate)
            foreach (var r in Readers.Values.ToList()) Close(r);
    }

    /// <summary>One FFmpeg reading one card.</summary>
    private sealed class Reader
    {
        private readonly object _gate = new();
        private byte[]? _frame;
        private DateTime _frameAt;
        public required string Device { get; init; }
        public required Process Process { get; init; }
        public bool InUse { get; private set; }
        public int Users;
        /// <summary>FFmpeg ended (or this reader was stopped and its process disposed).</summary>
        public bool Exited { get { try { return Process.HasExited; } catch (InvalidOperationException) { return true; } } }
        public DateTime KeptUntil = DateTime.MinValue;

        public static Reader Start(string device)
        {
            if (RecordingService.FindFfmpeg() is not { } ff) throw new FileNotFoundException("FFmpeg isn't installed - add it in Tools & Updates.");
            var psi = new ProcessStartInfo(ff)
            { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-hide_banner", "-loglevel", "error" }.Concat(InputArgs(device)).Concat(OutputArgs)) psi.ArgumentList.Add(a);
            var r = new Reader { Device = device, Process = Process.Start(psi)! };
            var lastLogged = DateTime.MinValue;
            var skipped = 0;
            r.Process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                // a half-sent MJPEG frame makes FFmpeg print the same decode error many times a second (GitHub issue #3):
                // logged at most once a minute, with how many were left out
                var noise = e.Data.Contains("No JPEG data", StringComparison.OrdinalIgnoreCase) ||
                            e.Data.Contains("Error submitting packet to decoder", StringComparison.OrdinalIgnoreCase) ||
                            e.Data.Contains("Invalid data found when processing input", StringComparison.OrdinalIgnoreCase);
                if (noise && (DateTime.UtcNow - lastLogged).TotalSeconds < 60) { skipped++; return; }
                if (noise)
                {
                    lastLogged = DateTime.UtcNow;
                    if (skipped > 0) AppPaths.Log($"Capture card \"{device}\": ({skipped} more damaged frames skipped in the last minute)");
                    skipped = 0;
                }
                AppPaths.Log($"Capture card \"{device}\" FFmpeg: " + e.Data);
                if (e.Data.Contains("already in use", StringComparison.OrdinalIgnoreCase)) r.InUse = true;
            };
            r.Process.BeginErrorReadLine();
            new Thread(r.ReadFrames) { IsBackground = true, Name = "Capture card " + device }.Start();
            return r;
        }

        private void ReadFrames()
        {
            var s = new BufferedStream(Process.StandardOutput.BaseStream, 1 << 17);
            byte Next() => s.ReadByte() is var b and >= 0 ? (byte)b : throw new EndOfStreamException();
            try
            {
                while (true)
                {
                    var jpg = Jpeg.Read(Next);
                    if (jpg == null) continue;
                    lock (_gate) { _frame = jpg; _frameAt = DateTime.UtcNow; }
                }
            }
            catch (Exception e) when (e is IOException or EndOfStreamException or InvalidDataException or InvalidOperationException) { } // FFmpeg stopped
        }

        public (byte[]? Jpeg, DateTime At) Last() { lock (_gate) return (_frame, _frameAt); }

        /// <summary>A picture taken at least <paramref name="delayMs"/> from now, or null after the timeout / when FFmpeg stopped.</summary>
        public byte[]? Wait(int delayMs, int timeoutMs)
        {
            var wanted = DateTime.UtcNow.AddMilliseconds(delayMs);
            var until = DateTime.UtcNow.AddMilliseconds(delayMs + timeoutMs);
            while (DateTime.UtcNow < until)
            {
                lock (_gate) if (_frame != null && _frameAt >= wanted) return _frame;
                if (Exited) break;
                Thread.Sleep(15);
            }
            return null;
        }

        public void Stop()
        {
            try { if (!Process.HasExited) { Process.StandardInput.Write('q'); if (!Process.WaitForExit(1500)) Process.Kill(); } } catch { }
            try { Process.Dispose(); } catch { }
        }
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using ShinyForge.Core;

namespace ShinyForge.Services;

/// <summary>
/// One FFmpeg per window (Windows' gdigrab), each sending its picture to the recording FFmpeg over a local TCP connection.
/// One FFmpeg with two gdigrab inputs gets only about 3 new pictures a second (measured on 3DS Capture's Top + Bottom
/// windows: each alone gives 30, two separate FFmpegs 30 each), so a two-screen recording stuttered. A grabber ends by
/// itself when the recording FFmpeg closes its connection, or 15 s after starting if nothing ever connected.
/// </summary>
public sealed class WindowGrabbers : IDisposable
{
    private readonly List<(string Title, int Port)> _windows = new();
    private readonly List<Process> _running = new();

    /// <summary>Adds a window and returns the FFmpeg input that reads its picture.</summary>
    public string Add(string windowTitle)
    {
        var port = FreePort();
        _windows.Add((windowTitle, port));
        return $"-f nut -i tcp://127.0.0.1:{port}";
    }

    /// <summary>Starts the grabbers and waits until each is listening (call before the recording FFmpeg).</summary>
    public void Start(string ffmpeg)
    {
        foreach (var (title, port) in _windows)
        {
            var args = $"-hide_banner -loglevel error -f gdigrab -framerate 30 -draw_mouse 0 -i title=\"{title}\" " +
                       $"-c:v rawvideo -f nut \"tcp://127.0.0.1:{port}?listen=1&listen_timeout=15000\"";
            var p = Process.Start(new ProcessStartInfo(ffmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true });
            if (p == null) continue;
            p.ErrorDataReceived += (_, e) =>
            {
                // the recording stopping closes the connection: that is how a grabber is meant to end
                if (!string.IsNullOrWhiteSpace(e.Data) && !e.Data.Contains("-10053") && !e.Data.Contains("-10054") && !e.Data.Contains("muxing") &&
                    !e.Data.Contains("trailer") && !e.Data.Contains("closing file") && !e.Data.Contains("Last message repeated"))
                    AppPaths.Log($"window grabber ({title}): {e.Data}");
            };
            p.BeginErrorReadLine();
            _running.Add(p);
        }
        // the recording FFmpeg must not connect before a grabber listens (it would fail at once)
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until && !_windows.All(w => Listening(w.Port)) && _running.All(p => !p.HasExited)) Thread.Sleep(50);
    }

    public void Dispose()
    {
        foreach (var p in _running)
        {
            try { if (!p.WaitForExit(2000)) p.Kill(); } catch { }
            p.Dispose();
        }
        _running.Clear();
    }

    private static bool Listening(int port)
    {
        try { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port); }
        catch { return true; }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

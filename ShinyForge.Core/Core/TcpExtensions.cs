using System.Net.Sockets;

namespace ShinyForge.Core;

public static class TcpExtensions
{
    /// <summary>
    /// Connects, waiting at most <paramref name="timeoutMs"/> (false = no answer in time; a refused connection throws, like
    /// ConnectAsync().Wait()). An attempt that is given up still fails later, once the client is closed: that failure is
    /// observed here, so it isn't reported as an unexpected background error.
    /// </summary>
    public static bool ConnectWithin(this TcpClient client, string host, int port, int timeoutMs)
    {
        var task = client.ConnectAsync(host, port);
        if (task.Wait(timeoutMs)) return true;
        _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return false;
    }
}

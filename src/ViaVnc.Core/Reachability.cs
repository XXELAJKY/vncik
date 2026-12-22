using System.Net.Sockets;

namespace ViaVnc.Core;

public static class Reachability
{
    public static async Task<bool> IsReachableAsync(Computer c, TimeSpan timeout)
    {
        try
        {
            using var client = new TcpClient();
            using var cancel = new CancellationTokenSource(timeout);
            await client.ConnectAsync(c.Address, c.Port, cancel.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return false;
        }
    }
}

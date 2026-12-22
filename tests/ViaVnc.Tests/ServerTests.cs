using ViaVnc.Core;
using Xunit;

namespace ViaVnc.Tests;

/// <summary>
/// Skúška proti skutočnému VNC serveru. Beží len ak je nastavené VIAVNC_TEST_PORT
/// (a VIAVNC_TEST_PASSWORD) pre server na 127.0.0.1.
/// </summary>
public sealed class ServerTests
{
    private static int Port => int.TryParse(Environment.GetEnvironmentVariable("VIAVNC_TEST_PORT"), out var p) ? p : 0;
    private static string Password => Environment.GetEnvironmentVariable("VIAVNC_TEST_PASSWORD") ?? "";

    [Fact]
    public async Task ReceivesScreenFromRealServer()
    {
        if (Port == 0) return;
        using var client = await RfbClient.ConnectAsync("127.0.0.1", Port, () => Task.FromResult<string?>(Password));
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var updates = 0;
        client.Updated += () =>
        {
            if (++updates == 1)
            {
                _ = client.SendPointerAsync(10, 10, 0);
                _ = client.SendKeyAsync(0xFFE1, true);
                _ = client.SendKeyAsync(0xFFE1, false);
                cancel.CancelAfter(TimeSpan.FromSeconds(2));
            }
        };
        try { await client.RunAsync(cancel.Token); }
        catch (OperationCanceledException) { }
        Assert.True(updates >= 1, "server neposlal obraz");
        Assert.True(client.Width >= 640 && client.Height >= 480);
        lock (client.Sync) Assert.Contains(client.Pixels, p => p != 0);
        Console.WriteLine($"{client.Width}x{client.Height} „{client.DesktopName}“, aktualizácie: {updates}");
    }

    [Fact]
    public async Task RejectsWrongPassword()
    {
        if (Port == 0 || Password.Length == 0) return;
        await Assert.ThrowsAsync<VncAuthException>(() =>
            RfbClient.ConnectAsync("127.0.0.1", Port, () => Task.FromResult<string?>("zle")));
    }
}

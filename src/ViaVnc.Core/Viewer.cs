using System.Diagnostics;
using System.Net.Sockets;

namespace ViaVnc.Core;

public enum ViewerKind { TightVnc, TigerVnc }

/// <summary>Spúšťanie nainštalovaného VNC prehliadača. Heslo si pýta samotný prehliadač.</summary>
public static class Viewer
{
    public static ViewerKind KindOf(string path) =>
        Path.GetFileName(path).StartsWith("tvnviewer", StringComparison.OrdinalIgnoreCase)
            ? ViewerKind.TightVnc : ViewerKind.TigerVnc;

    public static ProcessStartInfo StartInfo(string viewerPath, Computer c, bool viewOnly)
    {
        if (c.Validate() is { } error) throw new ArgumentException(error);
        var host = c.Address.Contains(':') ? $"[{c.Address}]" : c.Address;
        var info = new ProcessStartInfo(viewerPath) { UseShellExecute = false };
        info.ArgumentList.Add($"{host}::{c.Port}");
        if (viewOnly)
            info.ArgumentList.Add(KindOf(viewerPath) == ViewerKind.TightVnc ? "-viewonly=yes" : "-ViewOnly=1");
        return info;
    }

    /// <summary>Cesta k prehliadaču na bežných miestach, alebo prázdny reťazec.</summary>
    public static string Detect()
    {
        IEnumerable<string> candidates;
        if (OperatingSystem.IsWindows())
        {
            var roots = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(Environment.GetFolderPath).Where(p => p.Length > 0).Distinct().ToList();
            candidates = roots.Select(r => Path.Combine(r, "TightVNC", "tvnviewer.exe"))
                .Concat(roots.Select(r => Path.Combine(r, "TigerVNC", "vncviewer.exe")));
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates = Directory.Exists("/Applications")
                ? Directory.GetDirectories("/Applications", "TigerVNC*.app")
                    .OrderDescending()
                    .Select(app => Path.Combine(app, "Contents", "MacOS"))
                    .Where(Directory.Exists)
                    .SelectMany(Directory.GetFiles)
                : [];
        }
        else candidates = ["/usr/bin/xtigervncviewer", "/usr/bin/vncviewer"];
        return candidates.FirstOrDefault(File.Exists) ?? "";
    }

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

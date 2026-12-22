using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using ViaVnc.Core;

namespace ViaVnc.App;

/// <summary>
/// Inštalácia novej verzie z GitHubu. Na Windows sa spustený súbor premenuje na .old a nahradí novým
/// (Windows dovolí premenovať bežiaci program). Na macOS sa otvorí stránka na stiahnutie.
/// </summary>
internal static class Updater
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public static Task<Release?> CheckAsync()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        return Updates.LatestAsync(Http, cancel.Token);
    }

    public static bool CanInstall(Release release) =>
        OperatingSystem.IsWindows() && ExePath() is not null && release.Assets.ContainsKey(Asset);

    private static string Asset => Updates.AssetName(RuntimeInformation.RuntimeIdentifier);

    private static string? ExePath() =>
        Environment.ProcessPath is { } p && Path.GetFileName(p).Equals("Via.VNC.exe", StringComparison.OrdinalIgnoreCase) ? p : null;

    /// <summary>Stiahne, vymení a spustí novú verziu. Po úspechu treba program ukončiť.</summary>
    public static async Task InstallAsync(Release release)
    {
        var exe = ExePath() ?? throw new InvalidOperationException("Aktualizácia funguje len pre Via.VNC.exe.");
        var folder = Path.GetDirectoryName(exe)!;
        var zip = Path.Combine(Path.GetTempPath(), $"viavnc-{Guid.NewGuid():N}.zip");
        var fresh = Path.Combine(folder, "Via.VNC.new");
        try
        {
            await using (var source = await Http.GetStreamAsync(release.Assets[Asset]))
            await using (var target = File.Create(zip))
                await source.CopyToAsync(target);
            using (var archive = ZipFile.OpenRead(zip))
            {
                // Z balíka sa berie iba samotný program, cesty z archívu sa nepoužívajú.
                var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("Via.VNC.exe", StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException("Balík neobsahuje Via.VNC.exe.");
                entry.ExtractToFile(fresh, overwrite: true);
            }
            var old = exe + ".old";
            File.Delete(old);
            File.Move(exe, old);
            try { File.Move(fresh, exe); }
            catch
            {
                File.Move(old, exe);
                throw;
            }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder });
        }
        finally
        {
            File.Delete(zip);
            if (File.Exists(fresh)) File.Delete(fresh);
        }
    }

    /// <summary>Po aktualizácii zmaže starú verziu.</summary>
    public static void CleanUp()
    {
        try
        {
            if (ExePath() is { } exe && File.Exists(exe + ".old")) File.Delete(exe + ".old");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

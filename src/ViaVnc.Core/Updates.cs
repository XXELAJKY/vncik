using System.Text.Json;

namespace ViaVnc.Core;

public sealed record Release(Version Version, string PageUrl, IReadOnlyDictionary<string, string> Assets);

/// <summary>Zistí najnovšie vydanie vo verejnom repozitári na GitHube (bez prihlásenia).</summary>
public static class Updates
{
    public const string Repository = "XXELAJKY/vncik";
    public static string ReleasesPage => $"https://github.com/{Repository}/releases";

    public static async Task<Release?> LatestAsync(HttpClient http, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("Via.VNC");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // zatiaľ žiadne vydanie
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(ct));
    }

    public static Release? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!TryVersion(root.GetProperty("tag_name").GetString(), out var version)) return null;
        var page = root.TryGetProperty("html_url", out var u) ? u.GetString() ?? ReleasesPage : ReleasesPage;
        var assets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("assets", out var list))
            foreach (var a in list.EnumerateArray())
                if (a.GetProperty("name").GetString() is { } name && a.GetProperty("browser_download_url").GetString() is { } url
                    && url.StartsWith($"https://github.com/{Repository}/releases/download/", StringComparison.Ordinal))
                    assets[name] = url;
        return new Release(version, page.StartsWith("https://github.com/", StringComparison.Ordinal) ? page : ReleasesPage, assets);
    }

    public static bool TryVersion(string? tag, out Version version)
    {
        version = new Version(0, 0);
        var text = (tag ?? "").Trim().TrimStart('v', 'V');
        if (!Version.TryParse(text, out var v)) return false;
        version = new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        return true;
    }

    public static Version Current
    {
        get
        {
            var v = typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>Názov balíka pre tento počítač, napríklad Via.VNC-win-arm64.zip.</summary>
    public static string AssetName(string runtimeId) => $"Via.VNC-{runtimeId}.zip";
}

using Avalonia;
using Avalonia.Media;

namespace ViaVnc.App;

/// <summary>Prepínateľný vzhľad: farby sú zdroje aplikácie, okná ich čítajú cez DynamicResource.</summary>
internal static class AppTheme
{
    public const string Via = "via";
    public const string M365 = "m365";

    private static readonly Dictionary<string, (string Via, string M365)> Colors = new()
    {
        ["AppBg"] = ("#F4F6F9", "#F3F3F3"),
        ["HeaderBg"] = ("#0E2A47", "#FFFFFF"),
        ["HeaderFg"] = ("#FFFFFF", "#242424"),
        ["HeaderMuted"] = ("#B8C7D9", "#505050"),
        ["HeaderLine"] = ("#0E2A47", "#E0E0E0"),
        ["SideBg"] = ("#FFFFFF", "#FFFFFF"),
        ["PaneBg"] = ("#F8FAFC", "#FFFFFF"),
        ["CardBg"] = ("#FFFFFF", "#FFFFFF"),
        ["Line"] = ("#DDE3EA", "#E0E0E0"),
        ["ControlBorder"] = ("#C9D3DE", "#D1D1D1"),
        ["Accent"] = ("#087F91", "#0F6CBD"),
        ["AccentHover"] = ("#0B5563", "#0A5A9E"),
        ["AccentSoft"] = ("#E3F3F6", "#EBF3FC"),
        ["Selected"] = ("#D3EEF2", "#EBF3FC"),
        ["Text"] = ("#14202E", "#242424"),
        ["Muted"] = ("#5B6B7D", "#505050"),
    };

    public static string Current { get; private set; } = Via;

    public static void Apply(string name)
    {
        Current = name == M365 ? M365 : Via;
        var resources = Application.Current!.Resources;
        foreach (var (key, (via, m365)) in Colors)
            resources[key] = new SolidColorBrush(Color.Parse(Current == M365 ? m365 : via));
        resources["ControlRadius"] = new CornerRadius(Current == M365 ? 4 : 6);
        resources["CardRadius"] = new CornerRadius(Current == M365 ? 6 : 8);
    }

    public static IBrush Brush(string key) =>
        Application.Current!.Resources.TryGetResource(key, null, out var value) && value is IBrush b ? b : Brushes.Black;
}

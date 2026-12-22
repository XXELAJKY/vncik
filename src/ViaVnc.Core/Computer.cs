namespace ViaVnc.Core;

public sealed record Computer
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Address { get; init; } = "";
    public int Port { get; init; } = 5900;
    public string System { get; init; } = "Windows";
    public string Department { get; init; } = "";
    public string Room { get; init; } = "";
    public string Note { get; init; } = "";
    public bool Favorite { get; init; }

    /// <summary>Chyba v údajoch, alebo null ak je záznam v poriadku.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) return "Chýba názov počítača.";
        if (!IsValidAddress(Address)) return "Neplatná adresa (povolený je názov počítača alebo IP adresa).";
        if (Port is < 1 or > 65535) return "Port musí byť od 1 do 65535.";
        return null;
    }

    /// <summary>
    /// Zadanie z riadku rýchleho pripojenia: „adresa“, „adresa:port“ alebo „adresa::port“.
    /// Číslo pod 100 za jednou dvojbodkou je číslo obrazovky (port 5900 + číslo). Vráti null, ak je zadanie neplatné.
    /// </summary>
    public static Computer? ParseTarget(string input)
    {
        var text = input.Trim();
        var host = text;
        var port = 5900;
        var v6 = text.StartsWith('[');
        var colon = v6 ? text.IndexOf("]:", StringComparison.Ordinal) + 1 : text.IndexOf(':');
        if (v6 && colon == 0)
        {
            if (!text.EndsWith(']')) return null;
            host = text[1..^1];
        }
        else if (colon > 0 && (v6 || text.Count(c => c == ':') <= 2 && !global::System.Net.IPAddress.TryParse(text, out _)))
        {
            host = v6 ? text[1..(colon - 1)] : text[..colon];
            var rest = text[(colon + 1)..];
            var literal = rest.StartsWith(':');
            if (literal) rest = rest[1..];
            if (!int.TryParse(rest, global::System.Globalization.NumberStyles.None, null, out port)) return null;
            if (!literal && port < 100) port += 5900;
        }
        var computer = new Computer { Name = host, Address = host, Port = port };
        return computer.Validate() is null ? computer : null;
    }

    // Adresa ide do sieťového pripojenia a môže pochádzať z importu:
    // nesmie vyzerať ako prepínač ani obsahovať medzery či iné znaky.
    public static bool IsValidAddress(string address)
    {
        if (address.Length is 0 or > 253 || address[0] == '-') return false;
        if (address.Contains(':'))
            return global::System.Net.IPAddress.TryParse(address, out var ip)
                   && ip.AddressFamily == global::System.Net.Sockets.AddressFamily.InterNetworkV6;
        return address.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }
}

public sealed record HistoryEntry(DateTime TimeUtc, string Computer, string Address, string Reason, bool ViewOnly, int Port = 5900);

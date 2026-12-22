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

    // Adresa ide na príkazový riadok prehliadača a môže pochádzať z importu:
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

public sealed record HistoryEntry(DateTime TimeUtc, string Computer, string Address, string Reason, bool ViewOnly);

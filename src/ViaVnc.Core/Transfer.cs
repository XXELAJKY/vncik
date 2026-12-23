using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace ViaVnc.Core;

public sealed record ImportResult(List<Computer> Computers, List<string> Skipped);

/// <summary>Import a export. Heslá sa nikdy nečítajú ani nezapisujú.</summary>
public static class Transfer
{
    private static readonly string[] Header =
        ["nazov", "adresa", "port", "system", "oddelenie", "miestnost", "poznamka", "oblubene"];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string ToJson(IEnumerable<Computer> computers) =>
        JsonSerializer.Serialize(computers.Select(c => c with { Id = 0 }), Json);

    public static ImportResult FromJson(string text)
    {
        var items = JsonSerializer.Deserialize<List<Computer?>>(text, Json) ?? [];
        return Checked(items.Select((c, i) => (c ?? new Computer(), $"záznam {i + 1}")));
    }

    public static string ToCsv(IEnumerable<Computer> computers)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', Header));
        foreach (var c in computers)
            sb.AppendLine(string.Join(';', new[]
            {
                c.Name, c.Address, c.Port.ToString(), c.System, c.Department, c.Room, c.Note, c.Favorite ? "1" : "0",
            }.Select(Escape)));
        return sb.ToString();
    }

    public static ImportResult FromCsv(string text)
    {
        text = text.TrimStart('\uFEFF');
        var firstLine = text.Split('\n')[0];
        var separator = firstLine.Count(ch => ch == ';') >= firstLine.Count(ch => ch == ',') ? ';' : ',';
        var rows = ParseCsv(text, separator);
        if (rows.Count == 0) return new ImportResult([], []);

        var columns = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        if (!columns.Contains("adresa")) throw new FormatException("CSV musí mať v prvom riadku stĺpec „adresa“.");
        string Get(List<string> row, string name)
        {
            var i = columns.IndexOf(name);
            return i >= 0 && i < row.Count ? Unescape(row[i]).Trim() : "";
        }

        return Checked(rows.Skip(1).Select((row, index) =>
        {
            var address = Get(row, "adresa");
            var port = Get(row, "port");
            return (new Computer
            {
                Name = Get(row, "nazov") is { Length: > 0 } n ? n : address,
                Address = address,
                Port = port.Length == 0 ? 5900 : int.TryParse(port, out var p) ? p : 0,
                System = Get(row, "system") is { Length: > 0 } s ? s : "Windows",
                Department = Get(row, "oddelenie"),
                Room = Get(row, "miestnost"),
                Note = Get(row, "poznamka"),
                Favorite = Get(row, "oblubene") == "1",
            }, $"riadok {index + 2}");
        }));
    }

    /// <summary>
    /// Jeden súbor .vnc z RealVNC (riadky kľúč=hodnota). Riadok Password sa ignoruje.
    /// </summary>
    public static Computer? FromVncFile(string content, string fileName, string department = "")
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in content.TrimStart('\uFEFF').Split('\n'))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            if (key.Equals("Host", StringComparison.OrdinalIgnoreCase) || key.Equals("FriendlyName", StringComparison.OrdinalIgnoreCase))
                values[key] = line[(eq + 1)..].Trim();
        }
        if (!values.TryGetValue("Host", out var host) || ParseHost(host) is not var (address, port)) return null;
        var name = values.GetValueOrDefault("FriendlyName") is { Length: > 0 } f ? f : Path.GetFileNameWithoutExtension(fileName);
        var computer = new Computer { Name = name, Address = address, Port = port, Department = department };
        return computer.Validate() is null ? computer : null;
    }

    // Zápisy VNC: host, host:display (port 5900+display), host::port, [IPv6]::port.
    public static (string Address, int Port)? ParseHost(string host)
    {
        var address = host;
        var port = 5900;
        string rest = "";
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']');
            if (end < 0) return null;
            address = host[1..end];
            rest = host[(end + 1)..];
        }
        else if (host.IndexOf(':') is var colon && colon >= 0 &&
                 !(System.Net.IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6))
        {
            address = host[..colon];
            rest = host[colon..];
        }

        if (rest.StartsWith("::"))
        {
            if (!int.TryParse(rest[2..], out port)) return null;
        }
        else if (rest.StartsWith(':'))
        {
            if (!int.TryParse(rest[1..], out var display) || display < 0) return null;
            port = display < 100 ? 5900 + display : display;
        }
        else if (rest.Length > 0) return null;

        return address.Length > 0 && port is >= 1 and <= 65535 ? (address, port) : null;
    }

    /// <summary>Súbor .vnc, .csv, .json alebo .zip s .vnc súbormi (priečinok = oddelenie).</summary>
    public static ImportResult FromFile(string path)
    {
        const long maxBytes = 20 * 1024 * 1024;
        if (new FileInfo(path).Length > maxBytes) throw new FormatException("Súbor je príliš veľký.");
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".csv": return FromCsv(File.ReadAllText(path));
            case ".json": return FromJson(File.ReadAllText(path));
            case ".vnc":
                var one = FromVncFile(File.ReadAllText(path), Path.GetFileName(path));
                return one is null
                    ? new ImportResult([], [$"{Path.GetFileName(path)}: chýba alebo je neplatná adresa (Host)"])
                    : new ImportResult([one], []);
            case ".zip": return FromZip(path);
            default: throw new FormatException("Podporované sú súbory .zip, .vnc, .csv a .json.");
        }
    }

    private const int MaxVncBytes = 64 * 1024;
    private const int MaxFiles = 20000;

    private static ImportResult FromZip(string path)
    {
        var result = new ImportResult([], []);
        using var zip = ZipFile.OpenRead(path);
        var entries = zip.Entries.Where(e => e.Name.EndsWith(".vnc", StringComparison.OrdinalIgnoreCase)).ToList();
        var folders = entries.Select(e => Path.GetDirectoryName(e.FullName.Replace('\\', '/'))?.Replace('\\', '/') ?? "").ToList();
        var common = CommonTop(folders);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            // Nič sa nerozbaľuje na disk; obmedzí sa len veľkosť čítaného obsahu.
            if (result.Computers.Count >= MaxFiles) { result.Skipped.Add($"{entry.FullName}: priveľa súborov"); continue; }
            if (entry.Length > MaxVncBytes) { result.Skipped.Add($"{entry.FullName}: súbor je príliš veľký"); continue; }
            using var reader = new StreamReader(entry.Open());
            Add(result, reader.ReadToEnd(), entry.Name, entry.FullName, Department(folders[i], common));
        }
        return result;
    }

    /// <summary>
    /// Všetky súbory .vnc v priečinku a jeho podpriečinkoch. Podpriečinok (cesta od vybraného priečinka) je oddelenie.
    /// Skryté, systémové a prepojené priečinky (odkazy) sa preskočia.
    /// </summary>
    public static ImportResult FromFolder(string folder)
    {
        var result = new ImportResult([], []);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        var root = Path.GetFullPath(folder);
        foreach (var file in Directory.EnumerateFiles(root, "*.vnc", options).Order(StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (result.Computers.Count + result.Skipped.Count >= MaxFiles) { result.Skipped.Add($"{relative}: priveľa súborov"); break; }
            var info = new FileInfo(file);
            if (info.Length > MaxVncBytes) { result.Skipped.Add($"{relative}: súbor je príliš veľký"); continue; }
            string text;
            try { text = File.ReadAllText(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result.Skipped.Add($"{relative}: nedá sa prečítať");
                continue;
            }
            var dir = Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? "";
            Add(result, text, info.Name, relative, dir);
        }
        return result;
    }

    /// <summary>Viac súborov naraz (.vnc, .zip, .csv, .json). Chyba jedného súboru nezastaví ostatné.</summary>
    public static ImportResult FromFiles(IEnumerable<string> paths)
    {
        var result = new ImportResult([], []);
        foreach (var path in paths)
        {
            try
            {
                var one = FromFile(path);
                result.Computers.AddRange(one.Computers);
                result.Skipped.AddRange(one.Skipped);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
                                           or InvalidDataException or JsonException)
            {
                result.Skipped.Add($"{Path.GetFileName(path)}: {e.Message}");
            }
        }
        return result;
    }

    private static void Add(ImportResult result, string content, string fileName, string shownName, string department)
    {
        var computer = FromVncFile(content, fileName, department);
        if (computer is null) result.Skipped.Add($"{shownName}: chýba alebo je neplatná adresa (Host)");
        else result.Computers.Add(computer);
    }

    // Ak sú všetky súbory v jednom spoločnom priečinku (napr. zbalený celý priečinok), ten sa za oddelenie nepovažuje.
    private static string CommonTop(List<string> folders)
    {
        if (folders.Count == 0 || folders.Any(f => f.Length == 0)) return "";
        var first = folders[0].Split('/')[0];
        return folders.All(f => f == first || f.StartsWith(first + "/", StringComparison.Ordinal)) ? first : "";
    }

    private static string Department(string folder, string common) =>
        common.Length == 0 ? folder : folder.Length > common.Length ? folder[(common.Length + 1)..] : "";

    private static ImportResult Checked(IEnumerable<(Computer Computer, string Where)> items)
    {
        var result = new ImportResult([], []);
        foreach (var (c, where) in items)
        {
            if (c.Validate() is { } error) result.Skipped.Add($"{where}: {error}");
            else result.Computers.Add(c);
        }
        return result;
    }

    // Ochrana proti vzorcom v Exceli: hodnota začínajúca =, +, -, @ dostane apostrof.
    private static bool LooksLikeFormula(string v) => v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static string Escape(string value)
    {
        if (LooksLikeFormula(value)) value = "'" + value;
        return value.IndexOfAny([';', ',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    private static string Unescape(string value) =>
        value.StartsWith('\'') && LooksLikeFormula(value[1..]) ? value[1..] : value;

    private static List<List<string>> ParseCsv(string text, char separator)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == separator) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n') EndRow();
            else if (ch != '\r') cell.Append(ch);
        }
        if (quoted) throw new FormatException("CSV má neukončené úvodzovky.");
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;

        void EndRow()
        {
            row.Add(cell.ToString());
            cell.Clear();
            if (row.Any(v => v.Length > 0)) rows.Add(row);
            row = [];
        }
    }
}

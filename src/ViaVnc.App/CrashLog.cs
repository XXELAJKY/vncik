using ViaVnc.Core;

namespace ViaVnc.App;

/// <summary>Neočakávané chyby sa zapisujú vedľa databázy, aby sa dali dohľadať. Heslá sa nezapisujú.</summary>
internal static class CrashLog
{
    public static string FilePath => Path.Combine(Path.GetDirectoryName(Database.DefaultPath)!, "chyby.log");

    public static void Write(Exception e)
    {
        try
        {
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} " +
                $"{System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}\n{e}\n\n");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}

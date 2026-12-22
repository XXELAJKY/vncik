using System.IO.Compression;
using ViaVnc.Core;
using Xunit;

namespace ViaVnc.Tests;

public sealed class CoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("viavnc").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private Database NewDb() => new(Path.Combine(_dir, "t.db"));

    private static Computer Demo(string name = "PC-DEMO-01", string address = "192.0.2.21") =>
        new() { Name = name, Address = address };

    [Fact]
    public void SavesUpdatesAndDeletes()
    {
        var db = NewDb();
        var id = db.Save(Demo() with { Room = "A 1" });
        db.Save(db.Computers().Single() with { Note = "pozn", Favorite = true });
        var c = db.Computers().Single();
        Assert.Equal((id, "A 1", "pozn", true), (c.Id, c.Room, c.Note, c.Favorite));
        db.Delete(id);
        Assert.Empty(db.Computers());
    }

    [Fact]
    public void ImportMergesSameAddressAndKeepsFilledValues()
    {
        var db = NewDb();
        db.Save(Demo() with { Note = "stará", Favorite = true });
        var result = db.Import([Demo("Nový názov"), Demo("PC-DEMO-02", "192.0.2.22")]);
        Assert.Equal((1, 1), result);
        var first = db.Computers().Single(c => c.Address == "192.0.2.21");
        Assert.Equal(("Nový názov", "stará", true), (first.Name, first.Note, first.Favorite));
    }

    [Theory]
    [InlineData("-listen")]
    [InlineData("pc 1")]
    [InlineData("a;b")]
    [InlineData("")]
    public void RejectsDangerousAddress(string address) => Assert.NotNull(Demo(address: address).Validate());

    [Fact]
    public void CsvAndJsonRoundTrip()
    {
        var c = Demo("=1+1") with { Note = "a;b \"c\"\nd", Department = "Oddelenie A", Port = 5901, Favorite = true };
        var csv = Transfer.ToCsv([c]);
        Assert.Contains("'=1+1", csv);
        Assert.Equal(c, Transfer.FromCsv(csv).Computers.Single());
        Assert.Equal(c, Transfer.FromJson(Transfer.ToJson([c])).Computers.Single());
    }

    [Fact]
    public void CsvWithCommaAndBadRow()
    {
        var r = Transfer.FromCsv("adresa,port\n192.0.2.5,\n192.0.2.6,abc\n");
        Assert.Equal("192.0.2.5", r.Computers.Single().Address);
        Assert.Single(r.Skipped);
    }

    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1", 5900)]
    [InlineData("pc-demo:2", "pc-demo", 5902)]
    [InlineData("pc-demo::5950", "pc-demo", 5950)]
    [InlineData("[2001:db8::1]::5901", "2001:db8::1", 5901)]
    [InlineData("2001:db8::1", "2001:db8::1", 5900)]
    public void ParsesVncHost(string host, string address, int port) =>
        Assert.Equal((address, port), Transfer.ParseHost(host));

    [Fact]
    public void ImportsVncZipWithoutPasswords()
    {
        var path = Path.Combine(_dir, "export.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(zip, "Oddelenie A/x.vnc", "FriendlyName=PC-DEMO-07\r\nHost=192.0.2.7\r\nPassword=00112233\r\n");
            Write(zip, "prazdny.vnc", "Quality=High\n");
        }
        var r = Transfer.FromFile(path);
        var c = r.Computers.Single();
        Assert.Equal(("PC-DEMO-07", "192.0.2.7", "Oddelenie A"), (c.Name, c.Address, c.Department));
        Assert.DoesNotContain("00112233", Transfer.ToJson(r.Computers) + Transfer.ToCsv(r.Computers));
        Assert.Equal("prazdny.vnc", r.Skipped.Single());

        static void Write(ZipArchive zip, string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open());
            w.Write(text);
        }
    }

    [Theory]
    [InlineData("tvnviewer.exe", "-viewonly=yes")]
    [InlineData("vncviewer", "-ViewOnly=1")]
    public void BuildsViewerArguments(string exe, string flag)
    {
        var info = Viewer.StartInfo(exe, Demo() with { Port = 5901 }, viewOnly: true);
        Assert.Equal(["192.0.2.21::5901", flag], info.ArgumentList);
        Assert.False(info.UseShellExecute);
    }

    [Theory]
    [InlineData("192.0.2.5", "192.0.2.5", 5900)]
    [InlineData(" pc-demo-01 ", "pc-demo-01", 5900)]
    [InlineData("192.0.2.5:1", "192.0.2.5", 5901)]
    [InlineData("192.0.2.5:5902", "192.0.2.5", 5902)]
    [InlineData("192.0.2.5::80", "192.0.2.5", 80)]
    [InlineData("2001:db8::5", "2001:db8::5", 5900)]
    [InlineData("[2001:db8::5]:5901", "2001:db8::5", 5901)]
    public void ParsesQuickConnectInput(string input, string host, int port)
    {
        var target = Computer.ParseTarget(input);
        Assert.NotNull(target);
        Assert.Equal((host, port), (target.Address, target.Port));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("pc demo")]
    [InlineData("192.0.2.5:abc")]
    [InlineData("192.0.2.5:70000")]
    [InlineData("[2001:db8::5")]
    public void RejectsBadQuickConnectInput(string input) => Assert.Null(Computer.ParseTarget(input));

    [Fact]
    public void UpgradesHistoryFromOlderVersion()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viavnc-old-{Guid.NewGuid():N}.db");
        try
        {
            using (var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
            {
                old.Open();
                using var cmd = old.CreateCommand();
                cmd.CommandText = "CREATE TABLE history(id INTEGER PRIMARY KEY, time_utc TEXT NOT NULL, computer TEXT NOT NULL, " +
                                  "address TEXT NOT NULL, reason TEXT NOT NULL, view_only INTEGER NOT NULL);" +
                                  "INSERT INTO history VALUES(1,'2026-01-01T10:00:00.0000000Z','PC-DEMO-01','192.0.2.21','',0)";
                cmd.ExecuteNonQuery();
            }
            var db = new Database(path);
            Assert.Equal(5900, Assert.Single(db.History()).Port);
            db.AddHistory(new HistoryEntry(DateTime.UtcNow, "192.0.2.5", "192.0.2.5", "", false, 5901));
            Assert.Equal(5901, new Database(path).History()[0].Port);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("v0.4.0", "0.4.0")]
    [InlineData("0.5", "0.5.0")]
    [InlineData("V1.2.3", "1.2.3")]
    public void ReadsReleaseVersions(string tag, string expected)
    {
        Assert.True(Updates.TryVersion(tag, out var v));
        Assert.Equal(Version.Parse(expected), v);
    }

    [Fact]
    public void ParsesReleaseAndIgnoresForeignLinks()
    {
        var release = Updates.Parse("""
            {"tag_name":"v0.5.0","html_url":"https://github.com/XXELAJKY/vncik/releases/tag/v0.5.0","assets":[
              {"name":"Via.VNC-win-arm64.zip","browser_download_url":"https://github.com/XXELAJKY/vncik/releases/download/v0.5.0/Via.VNC-win-arm64.zip"},
              {"name":"Via.VNC-win-x64.zip","browser_download_url":"https://example.com/zle.zip"}]}
            """);
        Assert.NotNull(release);
        Assert.Equal(new Version(0, 5, 0), release.Version);
        Assert.Single(release.Assets);
        Assert.True(release.Assets.ContainsKey(Updates.AssetName("win-arm64")));
        Assert.Null(Updates.Parse("""{"tag_name":"latest"}"""));
    }

    [Fact]
    public void KeepsHistoryAndSettings()
    {
        var db = NewDb();
        db.AddHistory(new HistoryEntry(DateTime.UtcNow, "PC-DEMO-01", "192.0.2.21", "HD-1", false));
        db.SetSetting("viewer", "a");
        db.SetSetting("viewer", "b");
        Assert.Equal("HD-1", db.History().Single().Reason);
        Assert.Equal("b", db.GetSetting("viewer"));
    }
}

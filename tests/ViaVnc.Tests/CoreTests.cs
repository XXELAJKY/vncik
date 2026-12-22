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

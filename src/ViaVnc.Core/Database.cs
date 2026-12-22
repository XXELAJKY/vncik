using Microsoft.Data.Sqlite;

namespace ViaVnc.Core;

public sealed class Database
{
    private readonly string _connectionString;

    public Database(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        using var db = Open();
        Run(db, """
            CREATE TABLE IF NOT EXISTS computers(
              id INTEGER PRIMARY KEY, name TEXT NOT NULL, address TEXT NOT NULL, port INTEGER NOT NULL,
              system TEXT NOT NULL, department TEXT NOT NULL, room TEXT NOT NULL, note TEXT NOT NULL,
              favorite INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS history(
              id INTEGER PRIMARY KEY, time_utc TEXT NOT NULL, computer TEXT NOT NULL, address TEXT NOT NULL,
              reason TEXT NOT NULL, view_only INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
        // Databázy z verzie 0.2 a starších nemajú v histórii port.
        using var check = db.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('history') WHERE name='port'";
        if ((long)check.ExecuteScalar()! == 0)
            Run(db, "ALTER TABLE history ADD COLUMN port INTEGER NOT NULL DEFAULT 5900", null);
    }

    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("VIAVNC_DB") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                  Environment.SpecialFolderOption.Create), "ViaVnc", "viavnc.db");

    public List<Computer> Computers()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,name,address,port,system,department,room,note,favorite FROM computers";
        using var r = cmd.ExecuteReader();
        var list = new List<Computer>();
        while (r.Read())
            list.Add(new Computer
            {
                Id = r.GetInt64(0), Name = r.GetString(1), Address = r.GetString(2), Port = r.GetInt32(3),
                System = r.GetString(4), Department = r.GetString(5), Room = r.GetString(6),
                Note = r.GetString(7), Favorite = r.GetInt64(8) != 0,
            });
        return list.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public long Save(Computer c)
    {
        if (c.Validate() is { } error) throw new ArgumentException(error);
        using var db = Open();
        return Save(db, c);
    }

    /// <summary>
    /// Importuje v jednej transakcii. Záznam s rovnakou adresou a portom sa aktualizuje;
    /// prázdne hodnoty z importu neprepíšu to, čo už je vyplnené.
    /// </summary>
    public (int Added, int Updated) Import(IEnumerable<Computer> computers)
    {
        var existing = Computers().ToDictionary(Key);
        using var db = Open();
        using var tx = db.BeginTransaction();
        int added = 0, updated = 0;
        foreach (var c in computers)
        {
            if (c.Validate() is { } error) throw new ArgumentException($"{c.Name}: {error}");
            if (existing.TryGetValue(Key(c), out var old))
            {
                var merged = c with
                {
                    Id = old.Id,
                    Department = c.Department.Length > 0 ? c.Department : old.Department,
                    Room = c.Room.Length > 0 ? c.Room : old.Room,
                    Note = c.Note.Length > 0 ? c.Note : old.Note,
                    Favorite = c.Favorite || old.Favorite,
                };
                Save(db, merged, tx);
                existing[Key(c)] = merged;
                updated++;
            }
            else
            {
                existing[Key(c)] = c with { Id = Save(db, c with { Id = 0 }, tx) };
                added++;
            }
        }
        tx.Commit();
        return (added, updated);
    }

    public void Delete(long id)
    {
        using var db = Open();
        Run(db, "DELETE FROM computers WHERE id=$id", null, ("$id", id));
    }

    public void AddHistory(HistoryEntry e)
    {
        using var db = Open();
        Run(db, "INSERT INTO history(time_utc,computer,address,reason,view_only,port) VALUES($t,$c,$a,$r,$v,$p)", null,
            ("$t", e.TimeUtc.ToString("O")), ("$c", e.Computer), ("$a", e.Address), ("$r", e.Reason), ("$v", e.ViewOnly ? 1 : 0), ("$p", e.Port));
    }

    public List<HistoryEntry> History(int limit = 200)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT time_utc,computer,address,reason,view_only,port FROM history ORDER BY id DESC LIMIT $n";
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryEntry>();
        while (r.Read())
            list.Add(new HistoryEntry(DateTime.Parse(r.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind),
                r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.GetInt32(5)));
        return list;
    }

    public string GetSetting(string key)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string ?? "";
    }

    public void SetSetting(string key, string value)
    {
        using var db = Open();
        Run(db, "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", null,
            ("$k", key), ("$v", value));
    }

    private static (string, int) Key(Computer c) => (c.Address.ToLowerInvariant(), c.Port);

    private static long Save(SqliteConnection db, Computer c, SqliteTransaction? tx = null)
    {
        var sql = c.Id == 0
            ? "INSERT INTO computers(name,address,port,system,department,room,note,favorite) VALUES($n,$a,$p,$s,$d,$r,$o,$f) RETURNING id"
            : "UPDATE computers SET name=$n,address=$a,port=$p,system=$s,department=$d,room=$r,note=$o,favorite=$f WHERE id=$id RETURNING id";
        using var cmd = Command(db, sql, tx, ("$n", c.Name), ("$a", c.Address), ("$p", c.Port), ("$s", c.System),
            ("$d", c.Department), ("$r", c.Room), ("$o", c.Note), ("$f", c.Favorite ? 1 : 0), ("$id", c.Id));
        return (long)(cmd.ExecuteScalar() ?? throw new InvalidOperationException("Záznam už neexistuje."));
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, SqliteTransaction? tx, params (string, object)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private static void Run(SqliteConnection db, string sql, SqliteTransaction? tx = null, params (string, object)[] args)
    {
        using var cmd = Command(db, sql, tx, args);
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }
}

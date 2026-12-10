using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

namespace Octopus.Board;

public sealed class Problem(int status, string message) : Exception(message)
{
    public int Status => status;
}
public sealed class Store
{
    private readonly string connectionString;
    public Store(string directory)
    {
        connectionString = new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(directory, "board.db"), ForeignKeys = true, DefaultTimeout = 8
        }.ToString();
        using var db = Open();
        db.Exec("PRAGMA journal_mode=WAL");
        db.Exec(Schema.Sql);
        if(!db.Rows("PRAGMA table_info(teams)").Any(col=>col.S("name")=="bindingApproved"))
            db.Exec("ALTER TABLE teams ADD COLUMN bindingApproved INTEGER NOT NULL DEFAULT 0");
        if(!db.Rows("PRAGMA table_info(publications)").Any(col=>col.S("name")=="requestedTitle")){
            using var migration=db.Connection.BeginTransaction(deferred:false);
            db.Transaction=migration;
            db.Exec("ALTER TABLE publications ADD COLUMN requestedTitle TEXT NOT NULL DEFAULT ''");
            db.Exec("ALTER TABLE publications ADD COLUMN requestedAssignee TEXT NOT NULL DEFAULT ''");
            migration.Commit();db.Transaction=null;
        }
        if(!db.Rows("PRAGMA table_info(deliveries)").Any(col=>col.S("name")=="displayed"))
            db.Exec("ALTER TABLE deliveries ADD COLUMN displayed INTEGER NOT NULL DEFAULT 0");
    }
    public Db Open() => new(connectionString);
    public T Write<T>(Func<Db,T> action)
    {
        using var db = Open();
        using var transaction = db.Connection.BeginTransaction(deferred:false);
        db.Transaction = transaction;
        var value = action(db);
        transaction.Commit();
        return value;
    }
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static string Id() => Guid.NewGuid().ToString("N");
    public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
public sealed class Row : Dictionary<string,object?>
{
    public string S(string key) => Convert.ToString(this[key]) ?? "";
    public long N(string key) => Convert.ToInt64(this[key]);
}
public sealed class Db : IDisposable
{
    public SqliteConnection Connection { get; }
    public SqliteTransaction? Transaction {get; set;}
    public Db(string connectionString)
    {
        Connection = new(connectionString);
        Connection.Open();
    }
    private SqliteCommand Command(string sql, object?[] args)
    {
        var cmd = Connection.CreateCommand();
        cmd.Transaction = Transaction;
        cmd.CommandText = sql;
        for(int i=0;i<args.Length;i++) cmd.Parameters.AddWithValue("$"+i, args[i] ?? DBNull.Value);
        return cmd;
    }
    public int Exec(string sql, params object?[] args)
    { using var cmd=Command(sql,args); return cmd.ExecuteNonQuery(); }
    public List<Row> Rows(string sql, params object?[] args)
    {
        using var cmd=Command(sql,args); using var reader=cmd.ExecuteReader();
        var rows=new List<Row>();
        while(reader.Read())
        {
            var row=new Row();
            for(int i=0;i<reader.FieldCount;i++) row[reader.GetName(i)]=reader.IsDBNull(i)?null:reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }
    public Row? One(string sql, params object?[] args) => Rows(sql,args).FirstOrDefault();
    public Row Need(string sql, params object?[] args) => One(sql,args) ?? throw new Problem(404,"No se encontró el registro.");
    public void Dispose()=>Connection.Dispose();
}
public static class Input
{
    public static string Str(this JsonElement e,string key,int max=200,string fallback="")
    {
        if(e.ValueKind!=JsonValueKind.Object || !e.TryGetProperty(key,out var v) || v.ValueKind==JsonValueKind.Null) return fallback;
        if(v.ValueKind!=JsonValueKind.String) throw new Problem(400,"Texto inválido en "+key);
        var s=v.GetString()!.Trim();
        if(s.Length>max || s.Any(char.IsControl)) throw new Problem(400,"Texto inválido en "+key);
        return s;
    }
    public static string Required(this JsonElement e,string key,int max=200)
    {
        var s=e.Str(key,max);
        return s.Length>0?s:throw new Problem(400,"Falta "+key);
    }
    public static int Num(this JsonElement e,string key,int min,int max,int fallback)
    {
        if(!e.TryGetProperty(key,out var v)) return fallback;
        if(v.ValueKind!=JsonValueKind.Number || !v.TryGetInt32(out var n) || n<min || n>max) throw new Problem(400,"Valor inválido en "+key);
        return n;
    }
    public static string Choice(this JsonElement e,string key,string fallback,params string[] choices)
    {
        var s=e.Str(key,100,fallback);
        return choices.Contains(s)?s:throw new Problem(400,"Opción inválida en "+key);
    }
}

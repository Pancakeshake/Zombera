using Microsoft.Data.Sqlite;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Storage;

public sealed record HubAuditEntry(
    long Id,
    string Utc,
    string Actor,
    string RemoteIp,
    string Action,
    string Target,
    int StatusCode,
    string Summary);

public sealed class HubAuditStore
{
    private readonly string _connString;
    private readonly object _sync = new();

    public HubAuditStore(HubOptions options)
    {
        Directory.CreateDirectory(options.HubDataDir);
        var dbPath = Path.Combine(options.HubDataDir, "hub.db");
        _connString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        InitializeSchema();
    }

    public void Record(string actor, string remoteIp, string action, string target, int statusCode, string summary)
    {
        lock (_sync)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO audit_log (utc, actor, remote_ip, action, target, status_code, summary)
                VALUES ($utc, $actor, $ip, $action, $target, $status, $summary);
                """;
            cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"));
            cmd.Parameters.AddWithValue("$actor", Truncate(actor, 64));
            cmd.Parameters.AddWithValue("$ip", Truncate(remoteIp, 64));
            cmd.Parameters.AddWithValue("$action", Truncate(action, 64));
            cmd.Parameters.AddWithValue("$target", Truncate(target, 128));
            cmd.Parameters.AddWithValue("$status", statusCode);
            cmd.Parameters.AddWithValue("$summary", Truncate(summary, 320));
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<HubAuditEntry> ReadRecent(int limit = 50)
    {
        var take = Math.Clamp(limit, 1, 200);
        lock (_sync)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, utc, actor, remote_ip, action, target, status_code, summary
                FROM audit_log ORDER BY id DESC LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", take);
            var list = new List<HubAuditEntry>(take);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new HubAuditEntry(
                    r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetString(7)));
            }
            return list;
        }
    }

    private void InitializeSchema()
    {
        lock (_sync)
        {
            using var conn = new SqliteConnection(_connString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS audit_log (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    utc TEXT NOT NULL,
                    actor TEXT NOT NULL,
                    remote_ip TEXT NOT NULL,
                    action TEXT NOT NULL,
                    target TEXT NOT NULL,
                    status_code INTEGER NOT NULL,
                    summary TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_audit_utc ON audit_log(id DESC);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    private static string Truncate(string? value, int max)
    {
        var s = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length <= max ? s : s[..max];
    }
}

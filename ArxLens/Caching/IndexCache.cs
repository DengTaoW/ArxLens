using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArxLens.Caching;

internal sealed record FileIndex(List<Hit> Hits, Dictionary<string, List<string>> Methods, List<Hit> Expansions);

internal sealed class IndexCache(Sqlite db)
{
    // Bump when the parser or serialized representation changes.
    private const string Version = "2";
    private static readonly JsonSerializerOptions Options = new() { IgnoreReadOnlyProperties = true };
    private readonly HashSet<string> stale = new(StringComparer.Ordinal);
    public int Reused { get; private set; }
    public int Removed => stale.Count;

    public static string DatabasePath(string root, string folder)
    {
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).ToUpperInvariant();
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".sqlite3");
    }

    public void Begin(bool rebuild)
    {
        db.Execute("BEGIN IMMEDIATE");
        db.Execute("PRAGMA trusted_schema=OFF");

        string? check = null;
        db.Query("PRAGMA quick_check(1)", (value, _) => check = value);

        if (check != "ok")
        {
            throw new Sqlite.Failure(11, "SQLite 完整性检查失败");
        }

        string? version = null;
        db.Query("PRAGMA user_version", (value, _) => version = value);
        if (version != Version || rebuild)
        {
            db.Execute("DROP TABLE IF EXISTS files");
        }

        db.Execute("CREATE TABLE IF NOT EXISTS files(path TEXT PRIMARY KEY, fingerprint TEXT NOT NULL, digest TEXT NOT NULL, payload BLOB NOT NULL)");
        if (version != Version)
        {
            db.Execute("PRAGMA user_version=" + Version);
        }

        db.Query("SELECT path FROM files", (path, _) => stale.Add(path));
    }

    public FileIndex? Read(string path, string fingerprint)
    {
        if (!stale.Contains(path))
        {
            return null;
        }

        FileIndex? result = null;
        db.Query("SELECT digest,payload FROM files WHERE path=? AND fingerprint=?", (digest, bytes) =>
        {
            if (digest != Convert.ToHexString(SHA256.HashData(bytes)))
            {
                return;
            }

            try
            {
                result = JsonSerializer.Deserialize<FileIndex>(bytes, Options);
            }
            catch (JsonException)
            {
                /* Replace this row from the SDK. */
            }

        }, path, fingerprint);

        if (result != null)
        {
            Reused++;
            stale.Remove(path);
        }

        return result;
    }

    public void Write(string path, string fingerprint, FileIndex result)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(result, Options);
        var hexStr = Convert.ToHexString(SHA256.HashData(bytes));

        db.Execute("INSERT OR REPLACE INTO files VALUES(?,?,?,?)", path, fingerprint, hexStr, bytes);
        stale.Remove(path);
    }

    public void Commit()
    {
        foreach (var path in stale)
        {
            db.Execute("DELETE FROM files WHERE path=?", path);
        }

        db.Execute("COMMIT");
    }
}


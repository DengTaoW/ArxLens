using ArxLens.Caching;
using System.Security.Cryptography;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

namespace ArxLens;

public record Hit(string Name, string Kind, string File, int? Line, string Evidence)
{
    public string Display => Line.HasValue ? CopyText : Path.GetFileName(File);
    public string Description => Line.HasValue ? $"{Kind} · 第 {Line} 行" : Kind;
    public string CopyText => Line.HasValue ? $"#include \"{Path.GetFileName(File)}\"" : Path.GetFileName(File);
}

public class SdkIndex
{
    private readonly List<Hit> hits = [];
    private readonly HashSet<(string, string, string)> libraryKeys = [];
    public int Headers { get; private set; }
    public int Libraries { get; private set; }
    public List<string> Errors { get; } = [];

    public record SymbolGroup(string Name, Hit[] Sources)
    {
        internal int MemberOffset { get; } = Name.LastIndexOf(':') + 1;
        internal string Abbreviation { get; } = SymbolSearch.Initials(Name);
        internal int SourceRank { get; } = Sources.Any(h => h.Line.HasValue)
            ? (Sources.Any(h => !h.Line.HasValue) ? 0 : 1) : 2;
    }
    private SymbolGroup[] symbols = [];

    public IEnumerable<SymbolGroup> Find(string query, bool exact) =>
        SymbolSearch.Find(symbols, query, exact);

    public int Reused { get; private set; }
    public int Parsed => Headers + Libraries - Reused;
    public int Removed { get; private set; }
    public string CacheStatus { get; private set; } = "";
    public string? CacheError { get; private set; }

    public static SdkIndex LoadCached(string root, string cacheFolder, bool rebuild = false)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string path = IndexCache.DatabasePath(root, cacheFolder);
        SdkIndex Run(bool reset)
        {
            using var db = new Sqlite(path);
            var cache = new IndexCache(db);
            cache.Begin(reset);
            var result = LoadCore(root, cache);
            cache.Commit();
            result.Reused = cache.Reused;
            result.Removed = cache.Removed;
            result.CacheStatus = reset ? "已重建" : "SQLite";
            return result;
        }

        try
        {
            Directory.CreateDirectory(cacheFolder);
            try 
            { 
                return Run(rebuild); 
            }
            catch (Sqlite.Failure ex) when (ex.Corrupt)
            {
                File.Move(path, path + "." + Guid.NewGuid().ToString("N") + ".corrupt");
                var restored = Run(true);
                restored.CacheStatus = "已修复索引";
                return restored;
            }
        }
        catch (Exception ex) when (ex is Sqlite.Failure or IOException or UnauthorizedAccessException
            or DllNotFoundException or EntryPointNotFoundException or InvalidDataException)
        {
            var fallback = Load(root);
            fallback.CacheStatus = "缓存不可用，已在内存加载";
            fallback.CacheError = ex.Message;
            return fallback;
        }
    }

    public static SdkIndex Load(string root) => LoadCore(root, null);

    private static SdkIndex LoadCore(string root, IndexCache? cache)
    {
        var index = new SdkIndex();
        var scanner = new HeaderScanner(index.hits);
        foreach (var folder in new[] { "inc", "inc-x64", "lib-x64" })
        {
            var path = Path.Combine(root, folder);
            if (!Directory.Exists(path)) continue;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".h" or ".hpp" or ".lib")) continue;
                try
                {
                    // Hold a read share through parsing so the hash describes exactly this file.
                    using var input = cache == null ? null : File.OpenRead(file);
                    string fingerprint = input == null ? "" : Convert.ToHexString(SHA256.HashData(input));
                    var part = cache?.Read(file, fingerprint);
                    if (part == null)
                    {
                        var unit = new SdkIndex();
                        var local = new HeaderScanner(unit.hits);
                        if (ext == ".lib") unit.ReadLibrary(file);
                        else local.Read(file);
                        part = local.Snapshot();
                        cache?.Write(file, fingerprint, part);
                    }
                    scanner.Merge(part);
                    if (ext == ".lib") index.Libraries++;
                    else index.Headers++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    index.Errors.Add($"{file} — {e.Message}");
                }
            }
        }
        scanner.Finish();
        index.symbols = index.hits.GroupBy(h => h.Name, StringComparer.Ordinal)
            .Select(g => new SymbolGroup(g.Key, g.OrderBy(h => h.File).ThenBy(h => h.Line).ToArray()))
            .OrderBy(g => g.Name.Length).ThenBy(g => g.Name, StringComparer.Ordinal).ToArray();
        index.hits.Clear();
        index.libraryKeys.Clear();
        index.libraryKeys.TrimExcess();
        return index;
    }

    [DllImport("dbghelp.dll", EntryPoint = "UnDecorateSymbolNameW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint UnDecorateSymbolName(string name, StringBuilder result, uint capacity, uint flags);
    private static readonly Lock DemangleLock = new();

    // First COFF linker member: big-endian count, offsets, then NUL-terminated names.
    void ReadLibrary(string file)
    {
        ReadOnlySpan<byte> data = File.ReadAllBytes(file);
        if (data.Length < 72 || !data.StartsWith("!<arch>\n/ "u8) ||
            !int.TryParse(Encoding.ASCII.GetString(data.Slice(56, 10)), out int size) ||
            size < 4 || size > data.Length - 68)
        {
            throw new InvalidDataException("无法读取 COFF 符号表");
        }

        int count = BinaryPrimitives.ReadInt32BigEndian(data[68..]);
        if (count < 0 || count > (size - 4) / 4)
        {
            throw new InvalidDataException();
        }

        var names = data.Slice(68, size)[(4 + count * 4)..];
        var signatures = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var unique = new HashSet<string>(StringComparer.Ordinal);
        var buffer = new StringBuilder(4096);
        for (int i = 0; i < count; i++)
        {
            int end = names.IndexOf((byte)0);
            if (end < 0)
            {
                throw new InvalidDataException();
            }

            string raw = Encoding.ASCII.GetString(names[..end]);
            names = names[(end + 1)..];
            string name = raw.StartsWith("__imp_", StringComparison.Ordinal) ? raw[6..] : raw;
            if (!unique.Add(name))
            {
                continue;
            }
            if (!name.StartsWith('?'))
            {
                if (!name.StartsWith("__", StringComparison.Ordinal) && !name.Contains('?'))
                {
                    if (!signatures.TryGetValue(name, out var plain))
                    {
                        signatures[name] = plain = [];
                    }
                    plain.Add(raw);
                }
                continue;
            }


            int stop = name.IndexOf("@@", StringComparison.Ordinal);
            if (stop < 2)
            {
                continue;
            }

            var parts = name[1..stop].Split('@');
            bool special = parts[0].StartsWith("?0") || parts[0].StartsWith("?1");
            if (special)
            {
                string owner = parts[0][2..];
                parts = [(parts[0][1] == '1' ? "~" : "") + owner, owner, .. parts.Skip(1)];
            }

            if (parts.Any(p => p.Length == 0 || char.IsDigit(p[0]) || p.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '~')))
            {
                continue;
            }

            var scope = string.Join("::", parts.Skip(1).Reverse());
            var key = scope.Length == 0 ? parts[0] : scope + "::" + parts[0];
            if (scope.Length > 0)
            {
                Add(scope, "作用域关联 · 成员示例", raw);
            }

            string signature;
            lock (DemangleLock)
            {
                buffer.Clear();
                signature = UnDecorateSymbolName(name, buffer, (uint)buffer.Capacity, 0) == 0 ? raw : buffer.ToString();
            }

            if (!signatures.TryGetValue(key, out var group))
            {
                signatures[key] = group = [];
            }

            group.Add(signature == raw ? raw : signature + "\n" + raw);
        }

        foreach (var (key, group) in signatures)
        {
            var kind = (key.Contains("::") ? "限定名匹配" : "同名公开符号") + $" · {group.Count} 个符号";
            Add(key, kind , string.Join("\n\n", group));
        }

        void Add(string key, string kind, string raw)
        {
            if (libraryKeys.Add((key, kind, file)))
            {
                hits.Add(new(key, kind, file, null, raw));
            }
        }
    }
}





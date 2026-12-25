using System.IO;
using System.Text.Json;

namespace ArxLens.Services;

public sealed record SdkProfile(string Name, string Root, bool IsEnvironment = false)
{
    public string Location => string.IsNullOrWhiteSpace(Root) ? "未设置 %ObjectARX%" : Root;
    public static SdkProfile FromFolder(string path)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return new(Path.GetFileName(root), root);
    }

    public static bool Available(string root) => !string.IsNullOrWhiteSpace(root)
        && Directory.Exists(Path.Combine(root, "inc"));
}

public sealed record SdkCatalog(SdkProfile[] Profiles, SdkProfile Active);

// The environment entry follows the current process. Only explicit paths are persisted.
public sealed class CatalogStore(string directory, Func<string?> environment)
{
    private sealed record Settings(SdkProfile[] Entries, string? ActivePath);
    private readonly string config = Path.Combine(directory, "sdks.json");

    public SdkCatalog Read()
    {
        string root = environment()?.Trim() ?? "";
        var env = new SdkProfile(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) + " · 环境变量", root, true);
        if (root.Length == 0) env = env with { Name = "环境变量 · 未设置" };
        if (!File.Exists(config))
        {
            string legacy = Path.Combine(directory, "sdk.txt");
            string path = File.Exists(legacy) ? File.ReadAllText(legacy).Trim() : "";
            if (path.Length == 0) return new([env], env);
            var old = SdkProfile.FromFolder(path);
            return new([env, old], old);
        }
        Settings? settings;
        try { settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(config)); }
        catch (JsonException) { settings = null; }
        if (settings?.Entries == null || settings.Entries.Any(p => p == null || p.IsEnvironment ||
            string.IsNullOrWhiteSpace(p.Name) || !Path.IsPathFullyQualified(p.Root)))
        {
            // Preserve the damaged file before trying the older path or environment.
            File.Move(config, config + "." + Guid.NewGuid().ToString("N") + ".invalid");
            return Read();
        }
        var active = settings.Entries.FirstOrDefault(p => p.Root == settings.ActivePath) ?? env;
        return new([env, ..settings.Entries], active);
    }

    public void Save(SdkCatalog catalog)
    {
        if (!catalog.Profiles.Contains(catalog.Active) || !SdkProfile.Available(catalog.Active.Root))
            throw new DirectoryNotFoundException("该 SDK 不可用，请检查目录和 inc 文件夹。");
        var entries = catalog.Profiles.Where(p => !p.IsEnvironment).ToArray();
        var settings = new Settings(entries, catalog.Active.IsEnvironment ? null : catalog.Active.Root);
        Directory.CreateDirectory(directory);
        var temp = config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, config, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}


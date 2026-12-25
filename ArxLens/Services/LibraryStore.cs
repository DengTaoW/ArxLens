using System.IO;
using System.Text.Json;

namespace ArxLens.Services;

public sealed record SearchEntry(string Symbol);
public sealed record SearchLibrary(SearchEntry[] Favorites)
{
    public static readonly SearchLibrary Empty = new([]);
}
// Keep personal data separate from disposable SDK indexes.
public sealed class LibraryStore(string file)
{
    public SearchLibrary Read()
    {
        if (!File.Exists(file)) return SearchLibrary.Empty;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var data = doc.Deserialize<SearchLibrary>();
            if (data?.Favorites != null && data.Favorites.All(x => x != null && !string.IsNullOrWhiteSpace(x.Symbol)))
            {
                // Strip legacy search data without touching the order of saved symbols.
                if (doc.RootElement.TryGetProperty("History", out _)) Save(data);
                return data;
            }
        }
        catch (JsonException) { }
        File.Move(file, file + "." + Guid.NewGuid().ToString("N") + ".invalid");
        return SearchLibrary.Empty;
    }

    public void Save(SearchLibrary library)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(library));
            File.Move(temp, file, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}


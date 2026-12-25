using ArxLens.Services;

namespace ArxLens.ViewModels;

public sealed partial class MainViewModel
{
    private readonly LibraryStore? store;
    private SearchLibrary library = SearchLibrary.Empty;
    public SearchEntry[] Favorites => library.Favorites;
    public int Tab { get; set { if (SetProperty(ref field, value)) NotifyPropertyChanged(nameof(ShortcutHint)); } }
    public string ShortcutHint => Tab switch
    {
        1 => "Ctrl+D  切换收藏    Ctrl+K  搜索",
        _ => "↑ ↓  选择    Ctrl+Enter  复制头文件    Ctrl+Shift+Enter  复制库名"
    };
    public string StarText => Favorites.Any(f => f.Symbol == Selected?.Name) ? "★ 已收藏" : "☆ 收藏";
    public Command Star { get; }
    public Command OpenEntry { get; }
    public Command RemoveFavorite { get; }

    private void SaveLibrary(SearchLibrary updated)
    {
        try
        {
            if (libraryError != null) { Status = libraryError; return; }
            store?.Save(updated);
            library = updated;
            NotifyPropertyChanged(nameof(Favorites));
            NotifyPropertyChanged(nameof(StarText));
        }
        catch (Exception ex) { Status = "无法保存收藏：" + ex.Message; }
    }

    private void ToggleStar()
    {
        if (Selected == null) return;
        string name = Selected.Name;
        var items = Favorites.Any(x => x.Symbol == name)
            ? Favorites.Where(x => x.Symbol != name).ToArray()
            : Favorites.Prepend(new SearchEntry(name)).ToArray();
        SaveLibrary(library with { Favorites = items });
    }

    private void Restore(SearchEntry entry)
    {
        if (!Ready || index == null) return;
        Tab = 0;
        restoring = true;
        try
        {
            Exact = true;
            Query = entry.Symbol;
        }
        finally { restoring = false; }
        Search();
        Selected = Results.FirstOrDefault(g => g.Name == entry.Symbol);
        if (Selected == null)
        {
            Empty = $"当前 SDK 中未找到 {entry.Symbol}。可切换 SDK 再查。";
            return;
        }
    }
}




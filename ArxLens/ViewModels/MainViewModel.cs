using ArxLens.Services;
using static ArxLens.SdkIndex;

namespace ArxLens.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ISdkService sdk;
    private readonly IDesktop desktop;
    private SdkIndex? index;
    private bool restoring;
    private readonly string? libraryError;
    public string SearchHint { get; private set => SetProperty(ref field, value); } = "";

    public MainViewModel(ISdkService sdk, IDesktop desktop, LibraryStore? store = null)
    {
        this.sdk = sdk;
        this.store = store;
        try { if (store != null) library = store.Read(); }
        catch (Exception ex) { libraryError = ex.Message; }
        Star = new(_ => ToggleStar());
        OpenEntry = new(value => { if (value is SearchEntry entry) Restore(entry); });
        RemoveFavorite = new(value => SaveLibrary(library with { Favorites = Favorites.Where(f => !Equals(f, value)).ToArray() }));
        this.desktop = desktop;
        Rebuild = new(parameter => _ = ReloadAsync(true), () => Ready);
        Refresh = new(parameter => _ = ReloadAsync(), () => Ready);
        Manage = new(_ => ManageProfiles(), () => Ready);
        Copy = new(value => UseHit(value, true));
        Reveal = new(value => UseHit(value, false));
    }

    public Command Rebuild { get; }
    public Command Refresh { get; }
    public Command Manage { get; }
    public SdkProfile[] Profiles { get; private set => SetProperty(ref field, value); } = [];
    private SdkProfile? active;
    public SdkProfile? Active
    {
        get => active;
        set
        {
            if (!Ready || value == null || value == active) return;
            _ = SwitchAsync(new(Profiles, value));
        }
    }
    public Command Copy { get; }
    public Command Reveal { get; }
    public bool Ready { get; private set => SetProperty(ref field, value); } = true;
    public string Folder { get; private set => SetProperty(ref field, value); } = "";
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public string? Errors { get; private set => SetProperty(ref field, value); }
    public string Count { get; private set => SetProperty(ref field, value); } = "符号";
    public string Empty { get; private set => SetProperty(ref field, value); } = "";
    public string Query { get; set { if (SetProperty(ref field, value) && !restoring) { Tab = 0; Search(); } } } = "";
    public bool Exact { get; set { if (SetProperty(ref field, value) && !restoring) { Tab = 0; Search(); } } }
    public SymbolGroup[] Results { get; private set => SetProperty(ref field, value); } = [];
    public Hit[] Headers { get; private set => SetProperty(ref field, value); } = [];
    public Hit[] Libraries { get; private set => SetProperty(ref field, value); } = [];
    public string HeaderLabel => Headers.Length == 0 ? "头文件 · 未找到声明" : $"头文件 · {Headers.Length} 处";
    public string LibraryLabel => Libraries.Length == 0 ? "库文件 · 未找到关联" : $"库文件 · {Libraries.Length} 项";
    public bool HasSelection => Selected != null;
    public bool IsEmpty => Selected == null;

    public SymbolGroup? Selected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
            {
                return;
            }

            Headers = value?.Sources.Where(h => h.Line.HasValue).ToArray() ?? [];
            Libraries = value?.Sources.Where(h => !h.Line.HasValue).ToArray() ?? [];
            NotifyPropertyChanged(nameof(StarText));
            NotifyPropertyChanged(nameof(HeaderLabel));
            NotifyPropertyChanged(nameof(LibraryLabel));
            NotifyPropertyChanged(nameof(HasSelection));
            NotifyPropertyChanged(nameof(IsEmpty));
        }
    }

    private async void ManageProfiles()
    {
        try
        {
            var catalog = desktop.Manage(sdk.ReadCatalog());
            if (catalog != null)
            {
                await SwitchAsync(catalog);
            }
        }
        catch (Exception ex) 
        { 
            Status = ex.Message; 
        }
    }

    private async Task SwitchAsync(SdkCatalog catalog)
    {
        try
        {
            sdk.SaveCatalog(catalog);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            // Restore the ComboBox after its source update completes.
            await Task.Yield();
            NotifyPropertyChanged(nameof(Active));
        }
    }
    private void SetReady(bool ready)
    {
        Ready = ready;
        Rebuild.Update();
        Refresh.Update();
        Manage.Update();

    }

    public async Task ReloadAsync(bool rebuild = false)
    {
        if (!Ready)
        {
            return;
        }

        SetReady(false);

        try
        {
            index = null;
            Selected = null;
            Results = [];
            Errors = null;
            SearchHint = "";
            Count = "符号";
            Empty = "等待 SDK 索引";
            Status = rebuild ? "正在重建当前 SDK 的索引…" : "正在校验 SDK 文件并加载索引…";

            var catalog = sdk.ReadCatalog();
            Profiles = catalog.Profiles;
            active = catalog.Active;
            NotifyPropertyChanged(nameof(Active));
            var path = active.Root;
            Folder = string.IsNullOrWhiteSpace(path) ? "未设置 %ObjectARX%" : path;
            index = await sdk.LoadAsync(path, rebuild);

            if (libraryError != null)
            {
                index.Errors.Add("收藏：" + libraryError);
            }

            if (index.CacheError != null)
            {
                index.Errors.Add("SQLite: " + index.CacheError);
            }

            Errors = index.Errors.Count == 0 ? null : string.Join(Environment.NewLine, index.Errors);
            Search();
        }
        catch (Exception ex)
        {
            Empty = Status = ex.Message;
        }
        finally
        {
            SetReady(true);
        }
    }

    private void Search()
    {
        if (index == null)
        {
            return;
        }

        var query = Query.Trim();
        var normalized = SymbolSearch.Normalize(query);

        SearchHint = normalized.Length > 0 && normalized != query ? $"按名称查找  {normalized}" : "";
        Selected = null;
        Results = index.Find(query, Exact).ToArray();
        Count = $"匹配符号 · {Results.Length:N0}";
        Empty = query.Length == 0 ? "输入类型或函数名，查找头文件和关联库。" :
            Exact ? "没有同名符号。取消精确匹配可搜索成员名和缩写。" : "未找到匹配符号，请检查拼写或 SDK 目录。";

        Selected = Results.FirstOrDefault();
        Status = $"{index.Headers} 个头文件 · {index.Libraries} 个库" +
            (index.CacheStatus.Length == 0 ? "" : $"    {index.CacheStatus} · 复用 {index.Reused} · 解析 {index.Parsed} · 移除 {index.Removed}") +
            (index.Errors.Count > 0 ? $"    {index.Errors.Count} 项警告" : "");
    }

    public void CopySelected(bool library)
    {
        var candidates = library ? Libraries : Headers;
        var first = candidates.FirstOrDefault();
        if (first == null)
        {
            Status = library ? "当前符号没有关联库。" : "当前符号没有头文件。";
            return;
        }

        if (candidates.Any(h => !string.Equals(h.File, first.File, StringComparison.OrdinalIgnoreCase)))
        {
            Status = "有多个候选文件，请在详情中选择要复制的项。";
            return;
        }

        UseHit(first, true);
    }

    private void UseHit(object? value, bool copy)
    {
        if (value is not Hit hit)
        {
            return;
        }

        try
        {
            if (copy)
            {
                desktop.Copy(hit.CopyText);
                Status = "已复制 " + hit.CopyText;
            }
            else
            {
                desktop.Reveal(hit.File);
            }
        }
        catch (System.Runtime.InteropServices.ExternalException) when (copy)
        {
            Status = "剪贴板被占用，请重试。";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }
}








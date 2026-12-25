using ArxLens.Services;
using System.Collections.ObjectModel;

namespace ArxLens.ViewModels;

public sealed class CatalogEditor : ObservableObject
{
    public ObservableCollection<SdkProfile> Profiles { get; }
    public SdkProfile? Selected
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            Name = value?.Name ?? "";
            NotifyPropertyChanged(nameof(Editable));
            NotifyPropertyChanged(nameof(Availability));
        }
    }
    public bool Editable => Selected is { IsEnvironment: false };
    public string Availability => SdkProfile.Available(Selected?.Root ?? "") ? "目录可用" : "目录不可用或缺少 inc";
    public string Name { get; set => SetProperty(ref field, value); } = "";

    public CatalogEditor(SdkCatalog source)
    {
        Profiles = new(source.Profiles);
        Selected = source.Active;
    }

    public void Add(string path)
    {
        var item = SdkProfile.FromFolder(path);
        if (!SdkProfile.Available(item.Root)) throw new ArgumentException("请选择包含 inc 的 SDK 根目录。");
        var existing = Profiles.FirstOrDefault(p => !p.IsEnvironment &&
            string.Equals(p.Root, item.Root, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { Selected = existing; return; }
        Profiles.Add(item);
        Selected = item;
    }

    public void Remove()
    {
        if (Selected is not { IsEnvironment: false } item) return;
        Profiles.Remove(item);
        Selected = Profiles.FirstOrDefault(p => SdkProfile.Available(p.Root)) ?? Profiles[0];
    }

    public void Rename()
    {
        if (Selected is not { IsEnvironment: false } item) return;
        if (string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("名称不能为空。");
        var updated = item with { Name = Name.Trim() };
        if (updated == item) return;
        Profiles[Profiles.IndexOf(item)] = updated;
        Selected = updated;
    }

    public SdkCatalog Apply()
    {
        Rename();
        if (Selected == null || !SdkProfile.Available(Selected.Root))
            throw new ArgumentException("请选择可用的 SDK，或添加新的 SDK 目录。");
        return new(Profiles.ToArray(), Selected);
    }
}

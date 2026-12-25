using System.Diagnostics;
using System.IO;
using System.Windows;


namespace ArxLens.Services;

internal sealed class SdkService : ISdkService
{
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ArxLens");
    private readonly CatalogStore store = new(DirectoryPath, () => Environment.GetEnvironmentVariable("ObjectARX"));
    public SdkCatalog ReadCatalog() => store.Read();
    public void SaveCatalog(SdkCatalog catalog) => store.Save(catalog);
    public Task<SdkIndex> LoadAsync(string root, bool rebuild = false)
    {
        if (!SdkProfile.Available(root))
            throw new DirectoryNotFoundException("请先选择有效的 SDK 根目录。");
        var cache = Path.Combine(DirectoryPath, "Indexes");
        return Task.Run(() => SdkIndex.LoadCached(root, cache, rebuild));
    }
}

internal sealed class WindowsDesktop(Window owner) : IDesktop
{
    public SdkCatalog? Manage(SdkCatalog catalog)
    {
        var dialog = new SdkManager(catalog) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
    public void Copy(string text) => Clipboard.SetText(text);

    public void Reveal(string file)
    {
        if (!File.Exists(file)) throw new FileNotFoundException("文件已移动，请刷新索引。");
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe"), $"/select,\"{file}\"");
    }
}



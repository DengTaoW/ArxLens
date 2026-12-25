namespace ArxLens.Services;

public interface ISdkService
{
    SdkCatalog ReadCatalog();
    void SaveCatalog(SdkCatalog catalog);
    Task<SdkIndex> LoadAsync(string root, bool rebuild = false);
}

public interface IDesktop
{
    SdkCatalog? Manage(SdkCatalog catalog);
    void Copy(string text);
    void Reveal(string file);
}




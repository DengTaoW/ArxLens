using ArxLens;
using ArxLens.Services;
using ArxLens.ViewModels;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

var fake = new FakeServices();
var vm = new MainViewModel(fake, fake);
var loading = vm.ReloadAsync();
vm.Refresh.Execute(null);
Check(!vm.Ready && !vm.Manage.CanExecute(null) && fake.Loads == 1, "prevent concurrent scans");
vm.Query = "AcDbLine";
var root = Environment.GetEnvironmentVariable("ObjectARX")
    ?? throw new Exception("Set ObjectARX to the SDK directory.");
fake.Pending.SetResult(SdkIndex.Load(root));
await loading;
Check(vm.Ready && vm.Results.Length > 1 && vm.Selected?.Name == vm.Query, "query during scan");
vm.Selected = vm.Results[1];
Check(vm.Headers.Length + vm.Libraries.Length == vm.Selected.Sources.Length, "selection updates details");
vm.Exact = true;
Check(vm.Results.Length == 1 && vm.Selected?.Name == vm.Query, "exact match");
vm.Copy.Execute(vm.Headers.First());
Check(fake.Copied == "#include \"dbents.h\"", "copy header");
vm.Reveal.Execute(vm.Libraries.First());
Check(fake.Revealed == vm.Libraries.First().File, "reveal library");
vm.Query = "AcGePoint3d AcDbLine::startPoint() const;";
Check(vm.Selected?.Name == "AcDbLine::startPoint" && vm.SearchHint.Contains("AcDbLine::startPoint"), "normalized selection");
vm.CopySelected(true);
Check(fake.Copied == vm.Libraries.First().CopyText, "quick library copy");
vm.CopySelected(false);
Check(fake.Copied == "#include \"dbents.h\"", "quick header copy");
vm.Selected = new SdkIndex.SymbolGroup("same", [new("same","lib","a.lib",null,""), new("same","lib","b.lib",null,"")]);
var prior = fake.Copied;
vm.CopySelected(true);
Check(fake.Copied == prior && vm.Status.Contains("多个"), "avoid ambiguous copy");
vm.Query = "";
Check(vm.IsEmpty && vm.Headers.Length == 0 && vm.Libraries.Length == 0, "clear details");
vm.Manage.Execute(null);
Check(fake.Loads == 1, "cancel folder selection");
fake.Path = "custom";
vm.Manage.Execute(null);
Check(vm.Folder == "custom" && fake.Loads == 2, "switch SDK");
vm.Active = vm.Profiles[0];
Check(vm.Folder == "default" && fake.Loads == 3, "reset SDK");
vm.Rebuild.Execute(null);
Check(fake.Rebuild, "force rebuild command");
vm.Refresh.Execute(null);
Check(!fake.Rebuild, "refresh uses cache");
fake.Pending = new();
fake.Pending.SetException(new IOException("failed scan"));
await vm.ReloadAsync();
Check(vm.Ready && vm.Status == "failed scan" && vm.Refresh.CanExecute(null), "recover after failed scan");

var temp = Directory.CreateTempSubdirectory("ArxLensProfiles-");
try
{
    string a = Directory.CreateDirectory(System.IO.Path.Combine(temp.FullName,"SDK A")).FullName;
    string b = Directory.CreateDirectory(System.IO.Path.Combine(temp.FullName,"SDK B")).FullName;
    foreach(var pair in new[] { (a,"OnlyA"), (b,"OnlyB") })
    {
        var inc = Directory.CreateDirectory(System.IO.Path.Combine(pair.Item1,"inc"));
        File.WriteAllText(System.IO.Path.Combine(inc.FullName,"file.h"), $"class {pair.Item2} {{}};");
    }
    var store = new CatalogStore(temp.FullName, () => a);
    Check(store.Read().Active.IsEnvironment, "environment default");
    File.WriteAllText(System.IO.Path.Combine(temp.FullName,"sdk.txt"),b);
    var old = store.Read();
    Check(old.Active.Root == b && old.Profiles.Length == 2,"legacy migration");
    var edit = new CatalogEditor(old);
    edit.Add(b + System.IO.Path.DirectorySeparatorChar);
    Check(edit.Profiles.Count == 2,"normalized duplicate");
    edit.Name = "项目 B";
    edit.Rename();
    Check(store.Read().Active.Name != edit.Name,"cancel leaves config unchanged");
    store.Save(edit.Apply());
    Check(store.Read().Active.Name == "项目 B","restart restores name");
    var library = new LibraryStore(System.IO.Path.Combine(temp.FullName,"library.json"));
    var second = new MainViewModel(new TestSdk(store,temp.FullName),fake,library) { Query = "Only" };
    await second.ReloadAsync();
    Check(second.Results.Single().Name == "OnlyB","SDK B symbols");
    var file = System.IO.Path.Combine(temp.FullName,"library.json");
    Check(!File.Exists(file),"query does not write to disk");
    second.Star.Execute(null);
    Check(library.Read().Favorites.Single().Symbol == "OnlyB","save favorite");
    File.WriteAllText(file, """{"History":[{"Query":"On","Symbol":"OnlyB","Exact":false}],"Favorites":[{"Query":"OnlyB","Symbol":"OnlyB","Exact":true}]}""");
    var restarted = new MainViewModel(new TestSdk(store,temp.FullName),fake,library);
    await restarted.ReloadAsync();
    var migrated = File.ReadAllText(file);
    Check(!migrated.Contains("History") && !migrated.Contains("Query") && restarted.Favorites.Single().Symbol=="OnlyB","migrate favorites only");
    restarted.OpenEntry.Execute(restarted.Favorites[0]);
    Check(restarted.Exact && restarted.Query == "OnlyB","open favorite");
    Check(File.ReadAllText(file)==migrated,"opening favorites does not write searches");
    restarted.Active = restarted.Profiles[0];
    restarted.OpenEntry.Execute(restarted.Favorites[0]);
    Check(restarted.Selected == null && restarted.Headers.Length == 0 && restarted.Empty.Contains("OnlyB"),"no stale favorite");
    restarted.RemoveFavorite.Execute(restarted.Favorites[0]);
    Check(library.Read().Favorites.Length == 0,"remove unavailable favorite");
    restarted.Query = "OnlyA";
    restarted.Star.Execute(null);
    restarted.Star.Execute(null);
    Check(restarted.Favorites.Length == 0,"toggle favorite");
    second.Active = second.Profiles[0];
    Check(second.Query == "Only" && second.Results.Single().Name == "OnlyA" && store.Read().Active.IsEnvironment,"switch, retain query, isolate symbols");
    second.Active = second.Profiles[1];
    Check(second.Results.Single().Name == "OnlyB" && second.Status.Contains("复用 1"),"reuse per-SDK index");
    edit.Remove();
    store.Save(edit.Apply());
    Check(store.Read().Profiles.Length == 1 && Directory.Exists(b),"remove without deleting SDK");
    edit.Add(b);
    Check(edit.Selected?.Root == b,"add");
    try { edit.Add(temp.FullName); throw new Exception("invalid accepted"); }
    catch(ArgumentException) { Check(true,"reject invalid root"); }
    File.WriteAllText(System.IO.Path.Combine(temp.FullName,"sdks.json"),"{");
    Check(store.Read().Active.Root == b && Directory.GetFiles(temp.FullName,"*.invalid").Length==1,"recover damaged settings");
}
finally { temp.Delete(true); }

sealed class TestSdk(CatalogStore store, string cache) : ISdkService
{
    public SdkCatalog ReadCatalog() => store.Read();
    public void SaveCatalog(SdkCatalog value) => store.Save(value);
    public Task<SdkIndex> LoadAsync(string root,bool rebuild=false) => Task.FromResult(SdkIndex.LoadCached(root,cache,rebuild));
}

sealed class FakeServices : ISdkService, IDesktop
{
    private static readonly SdkProfile Default = new("env","default",true);
    private SdkCatalog catalog = new([Default],Default);
    public string? Path, Copied, Revealed;
    public int Loads;
    public bool Rebuild;
    public TaskCompletionSource<SdkIndex> Pending = new();
    public SdkCatalog ReadCatalog() => catalog;
    public void SaveCatalog(SdkCatalog value) => catalog = value;
    public Task<SdkIndex> LoadAsync(string path, bool rebuild = false) { Loads++; Rebuild = rebuild; return Pending.Task; }
    public SdkCatalog? Manage(SdkCatalog source)
    {
        if (Path == null) return null;
        var custom = new SdkProfile("custom", Path);
        return new([Default, custom],custom);
    }
    public void Copy(string text) => Copied = text;
    public void Reveal(string file) => Revealed = file;
}







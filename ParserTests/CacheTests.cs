using System.Diagnostics;
using ArxLens;

internal static class CacheTests
{
    public static void Run(string sdk)
    {
        var temp = Directory.CreateTempSubdirectory("ArxLens-");
        try { Verify(sdk, temp.FullName); }
        finally { temp.Delete(true); }
    }

    static void Verify(string sdk, string temp)
    {
        string cache = Path.Combine(temp, "缓存");
        string root = Path.Combine(temp,"SDK 'A'");
        string inc = Directory.CreateDirectory(Path.Combine(root,"inc")).FullName;
        string macro = Path.Combine(inc,"macros.h");
        string header = Path.Combine(inc,"test.h");
        File.WriteAllText(macro,"#define TEST_METHODS \\\nvoid run();");
        File.WriteAllText(header,"class Demo {\nTEST_METHODS\n};");
        SdkIndex Load(bool reset = false) => SdkIndex.LoadCached(root,cache,reset);
        void Assert(bool ok,string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }

        var first = Load();
        Assert(first.CacheError == null && first.Parsed == 2 && first.Find("Demo::run",true).Any(), "cold " + first.CacheError);
        Assert(Load().Reused == 2,"warm");
        var time = File.GetLastWriteTimeUtc(macro);
        File.WriteAllText(macro,"#define TEST_METHODS \\\nvoid fly();");
        File.SetLastWriteTimeUtc(macro,time);
        var delta = Load();
        Assert(delta.Reused == 1 && delta.Parsed == 1 && !delta.Find("Demo::run",true).Any()
            && delta.Find("Demo::fly",true).Any(),"same-size macro update");
        File.Move(header,header+"x.hpp");
        var renamed = Load();
        Assert(renamed.Removed == 1 && renamed.Parsed == 1,"rename");
        File.Delete(header+"x.hpp");
        var removed = Load();
        Assert(removed.Removed == 1 && !removed.Find("Demo",true).Any(),"delete");
        Assert(Load(true).Parsed == 1,"manual rebuild");
        var db = Directory.GetFiles(cache,"*.sqlite3").Single();
        File.WriteAllText(db,"This is not a database file");
        var repaired = Load();
        Assert(repaired.CacheError == null && repaired.Parsed == 1 && Load().Reused == 1,"repair");
        Assert(SdkIndex.LoadCached(root,macro).CacheError != null,"fallback");
        var watch = Stopwatch.StartNew();
        var cold = SdkIndex.LoadCached(sdk,cache);
        Console.WriteLine($"cold {watch.ElapsedMilliseconds} ms, {cold.Parsed} parsed");
        watch.Restart();
        var warm = SdkIndex.LoadCached(sdk,cache);
        Console.WriteLine($"warm {watch.ElapsedMilliseconds} ms, {warm.Reused} reused");
        Assert(cold.Reused == 0 && warm.Reused == cold.Parsed && warm.Parsed == 0 && warm.Reused > 0
            && Directory.GetFiles(cache,"*.sqlite3").Length == 2,"SDK isolation and full reuse");
        foreach (var name in new[]{"AcDbLine::startPoint","AcDbLine::isClosed","AcDbBlockTable::getAt","acedGetPoint"})
            Assert(cold.Find(name,true).Single().Sources.SequenceEqual(warm.Find(name,true).Single().Sources),name);
    }
}

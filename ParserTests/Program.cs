using ArxLens;

static void Check(bool ok,string test)
{
    if (!ok) throw new InvalidOperationException(test);
    Console.WriteLine("PASS " + test);
}

var hits = new List<Hit>();
var scanner = new HeaderScanner(hits);
var temp = Path.GetTempFileName();
try
{
    File.WriteAllText(temp, """
        // class Fake {
        namespace Demo {
        struct A {
          /* void phantom(); } */
          using Id = unsigned long;
          enum class State { Idle, Busy };
          void draw(
              int x);
          void draw(double x) { invoke(); }
          typedef void (*Handler)(int);
        };
        class B { public:
          void draw();
        };
        }
        #define DRAW(x) do { call(x); } while (0)
        """);
    scanner.Read(temp);
    scanner.Finish();
}
finally { File.Delete(temp); }
Check(hits.Count(h=>h.Name=="Demo::A::draw")==2,"overloads");
Check(hits.Any(h=>h.Name=="Demo::B::draw"),"independent scopes");
Check(hits.Any(h=>h.Name=="Demo::A::State::Busy"),"enum");
Check(hits.Any(h=>h.Name=="Demo::A::Handler") && hits.Any(h=>h.Name=="Demo::A::Id"),"aliases");
Check(hits.Any(h=>h.Name=="DRAW") && !hits.Any(h=>h.Name.Contains("phantom") || h.Name.Contains("invoke") || h.Name.Contains("call")),"comments, macros and bodies");

var root = args.FirstOrDefault() ?? Environment.GetEnvironmentVariable("ObjectARX");
if (string.IsNullOrEmpty(root)) return;
var sdk = SdkIndex.Load(root);
Console.WriteLine($"{sdk.Headers} headers, {sdk.Libraries} libraries, {sdk.Errors.Count} errors");
Check(sdk.Headers > 0 && sdk.Libraries > 0 && sdk.Errors.Count == 0,"SDK scan");
Hit[] Find(string name) => sdk.Find(name,true).Single(g=>g.Name==name).Sources;
bool FileMatch(string name,string file) => Find(name).Any(h=>Path.GetFileName(h.File)==file);
Check(FileMatch("AcDbLine::startPoint","dbents.h") && Find("AcDbLine::startPoint").Any(h=>!h.Line.HasValue && h.Evidence.Contains("AcDbLine::startPoint")),"demangled member");
Check(Find("AcDbBlockTable::getAt").Count(h=>h.Line.HasValue)==2,"inline overloads");
Check(FileMatch("AcDbBlockTable::RecordType","dbsymtb.h"),"nested typedef");
Check(FileMatch("AcDbBlockTable::desc","dbsymtb.h"),"member macro");
Check(FileMatch("AcDb::OpenMode::kForRead","acdb.h"),"SDK enum");
Check(Find("AcDbLine::isClosed").Any(h=>h.Kind=="宏引入"),"curve macro");
Check(FileMatch("AcRxDbxApp::acrxEntryPoint","dbxEntryPoint.h") && !Find("acrxEntryPoint").Any(h=>h.Line==129),"entry point separation");
Check(Find("acedGetPoint").Count(h=>!h.Line.HasValue)==1 && FileMatch("acedGetPoint","acedads.h"),"library grouping");
Check(Find("AcDbLine::AcDbLine").Count(h=>h.Line.HasValue)>=2,"constructors");
CacheTests.Run(root);
string First(string text) => sdk.Find(text,false).First().Name;
Check(First("AcDbBlockTable") == "AcDbBlockTable","full name priority");
Check(First("ADBT") == "AcDbBlockTable","initials");
Check(First("AcDbLine startPoint") == "AcDbLine::startPoint","ordered keywords");
Check(First("startPoint").EndsWith("::startPoint"),"short member before partial match");
Check(First("AcGePoint3d AcDbLine :: startPoint() const;") == "AcDbLine::startPoint","pasted signature");
Check(First("AcDbLine->startPoint()") == "AcDbLine::startPoint","arrow");
Check(First("AcDbLine.startPoint") == "AcDbLine::startPoint","dot");
Check(sdk.Find("ADBT",true).All(g=>g.Name.Equals("ADBT",StringComparison.OrdinalIgnoreCase)),"strict mode");
Check(sdk.Find("acdbline::startpoint()",true).Single().Name == "AcDbLine::startPoint","case-insensitive exact signature");
Check(!sdk.Find("  ",false).Any(),"blank query");
var matches = sdk.Find("AcDbBlock",false).ToArray();
Check(matches.Length > 200 && matches.DistinctBy(g=>g.Name).Count() == matches.Length,"all unique results");
Check(matches.SequenceEqual(sdk.Find("AcDbBlock",false)),"stable order");

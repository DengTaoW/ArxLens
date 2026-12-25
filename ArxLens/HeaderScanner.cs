using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ArxLens;

// Structural scan of SDK headers. Keep line numbers even inside multiline comments.
internal sealed partial class HeaderScanner(List<Hit> hits)
{
    private static readonly Regex Comments = CommentsRegex();
    private static readonly Regex Define = DefineRegex();
    private static readonly Regex Type = TypeRegex();
    private static readonly Regex Function = FunctionRegex();
    private static readonly Regex Decorators = DecoratorsRegex();
    private static readonly Regex Space = SpaceRegex();
    private readonly Stack<(string Scope, bool Body, bool Enum, bool Alias)> frames = new();
    private readonly Dictionary<string,List<string>> methods = [];
    private readonly List<(string Name,Hit Origin)> expansions = [];
    private string file = "", scope = "";
    private int line;

    internal Caching.FileIndex Snapshot() => new(hits, methods, expansions.Select(x => x.Origin).ToList());

    internal void Merge(Caching.FileIndex part)
    {
        hits.AddRange(part.Hits);
        foreach (var (name, declarations) in part.Methods) methods[name] = declarations;
        foreach (var origin in part.Expansions) expansions.Add((origin.Evidence, origin));
    }

    public void Finish()
    {
        foreach (var (macro, origin) in expansions)
            if (methods.TryGetValue(macro, out var declarations))
                foreach (var declaration in declarations)
                {
                    var match = Function.Match(declaration);
                    if (match.Success)
                        hits.Add(origin with { Name = origin.Name + "::" + match.Groups[1].Value,
                            Evidence = macro + " → " + declaration });
                }
    }

    public void Read(string path)
    {
        file = path;
        scope = "";
        frames.Clear();
        var source = File.ReadAllText(path).ReplaceLineEndings("\n");
        var lines = Comments.Replace(source, m => m.Value.StartsWith('/') ?
            " " + new string('\n', m.Value.Count(c => c == '\n')) : "\"\"").Split('\n');
        var pending = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim();
            if (text.Length == 0) continue;
            if (text.StartsWith('#'))
            {
                var macro = Define.Match(text);
                int first = i;
                while (i + 1 < lines.Length && lines[i].EndsWith('\\')) i++;
                if (macro.Success && !macro.Groups[1].Value.StartsWith("__", StringComparison.Ordinal))
                {
                    string name = macro.Groups[1].Value;
                    hits.Add(new(name, "宏定义", file, first + 1, text));
                    if (name.EndsWith("_METHODS", StringComparison.Ordinal) && first < i)
                        methods[name] = string.Join(" ", lines[first..(i+1)]).TrimStart().Replace("\\","")
                            [macro.Length..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
                }
                continue;
            }
            if (!InBody && scope.Length > 0 && MethodRegex().IsMatch(text))
            {
                expansions.Add((text,new(scope,"宏引入",file,i+1,text)));
                continue;
            }
            if (AccessRegex().IsMatch(text))
            {
                pending.Clear();
                text = text[(text.IndexOf(':')+1)..].Trim();
            }
            if (ExportRegex().IsMatch(text)) continue;
            foreach (char ch in text)
            {
                if (ch is not ('{' or '}' or ';') && !(InEnum && ch == ','))
                {
                    if (InBody || (pending.Length == 0 && char.IsWhiteSpace(ch))) continue;
                    if (pending.Length == 0) line = i+1;
                    pending.Append(ch);
                    continue;
                }
                var statement = Space.Replace(pending.ToString().Trim(), " ");
                pending.Clear();
                if (InEnum && statement.Length > 0)
                {
                    var key = Regex.Match(statement, @"^\w+").Value;
                    if (key.Length > 0) Emit(key,"枚举值",statement);
                }
                if (ch == '}')
                {
                    if (frames.TryPop(out var frame))
                    {
                        scope = frame.Scope;
                        if (frame.Alias) { pending.Append("typedef "); line = i+1; }
                    }
                }
                else if (!InEnum && !InBody) Parse(statement,ch == '{');
                else if (ch == '{') frames.Push((scope,true,false,false));
            }
            if (pending.Length > 8192) pending.Clear();
            if (pending.Length > 0) pending.Append(' ');
        }
    }

    private bool InBody => frames.TryPeek(out var f) && f.Body;
    private bool InEnum => frames.TryPeek(out var f) && f.Enum;
    private string Qualify(string name) => scope.Length == 0 ? name : scope + "::" + name;
    private void Emit(string name,string kind,string evidence) =>
        hits.Add(new(Qualify(name),kind,file,line,evidence));

    private void Parse(string original,bool block)
    {
        original = OriginalRegex().Replace(original, "");
        string s = Decorators.Replace(original,"").Trim();
        if (s.StartsWith("template",StringComparison.Ordinal))
            s = TemplateRegex().Replace(s, "");
        if (block)
        {
            var type = Type.Match(s);
            if (type.Success)
            {
                var name = type.Groups[2].Value;
                var kind = type.Groups[1].Value;
                bool enumeration = kind.StartsWith("enum",StringComparison.Ordinal);
                Emit(name,enumeration ? "枚举定义" : kind + " 定义", original);
                frames.Push((scope,false,enumeration,s.StartsWith("typedef ")));
                scope = Qualify(name);
                return;
            }
            bool anonymous = s is "namespace" or "enum" or "typedef enum" or "typedef struct" or "extern \"\"";
            frames.Push((scope,!anonymous,s.EndsWith("enum"),s.StartsWith("typedef ")));
        }
        if (s.StartsWith("typedef "))
        {
            var alias = AliasRegex().Match(s);
            if (alias.Success) Emit(alias.Groups[1].Success ? alias.Groups[1].Value : alias.Groups[2].Value,"typedef",original);
            return;
        }
        var usingAlias = UsingAliasRegex().Match(s);
        if (usingAlias.Success) { Emit(usingAlias.Groups[1].Value,"using 别名",original); return; }
        // ACDB_DECLARE_MEMBERS delegates to ACRX_DECLARE_MEMBERS_EXPIMP in rxboiler.h.
        if (scope.Length > 0 && DeclareMembersRegex().IsMatch(s))
        {
            foreach (string member in new[] { "isA", "desc", "cast", "rxInit" })
                Emit(member, "成员宏推断", original + " → " + member);
            return;
        }
        var fn = Function.Match(s);
        if (!fn.Success || !s.Contains(')')) return;
        string key = fn.Groups[1].Value;
        string prefix = s[..fn.Index].Trim();
        if (key is "if" or "while" or "for" or "switch" or "static_assert" or "sizeof" or "decltype") return;
        if (prefix.Contains('=') || prefix.Contains("->") || prefix.Contains('.') ||
            PrefixRegex().IsMatch(prefix)) return;
        if (prefix.Length == 0 && key.TrimStart('~') != scope.Split("::")[^1] && !key.Contains("::")) return;
        Emit(key,block ? "函数定义" : "函数声明",original);
    }


    [GeneratedRegex("""//[^\n]*|/\*[\s\S]*?\*/|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+'""", RegexOptions.Compiled)]
    private static partial Regex CommentsRegex();


    [GeneratedRegex(@"^#\s*define\s+(\w+)", RegexOptions.Compiled)]
    private static partial Regex DefineRegex();


    [GeneratedRegex(@"^(?:typedef\s+)?(enum(?:\s+(?:class|struct))?|class|struct|union|namespace)\s+(?:\w+\s+)*?(\w+)(?:\s+final)?\s*(?::(?!:).*|$)", RegexOptions.Compiled)]
    private static partial Regex TypeRegex();


    [GeneratedRegex(@"((?:\w+::)*~?\w+)\s*\(", RegexOptions.Compiled)]
    private static partial Regex FunctionRegex();


    [GeneratedRegex(@"\b(?:__declspec|alignas|__pragma)\s*\([^()]*\)|\[\[.*?\]\]", RegexOptions.Compiled)]
    private static partial Regex DecoratorsRegex();


    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex SpaceRegex();


    [GeneratedRegex(@"^(?:public|private|protected)\s*:\s*")]
    private static partial Regex OriginalRegex();

    [GeneratedRegex(@"^(?:public|private|protected)\s*:")]
    private static partial Regex AccessRegex();


    [GeneratedRegex(@"^template\s*<[^;]*?>\s*")]
    private static partial Regex TemplateRegex();

    [GeneratedRegex(@"^(?:return|throw|if|while|else|switch|case|new|delete|using|friend)\b")]
    private static partial Regex PrefixRegex();


    [GeneratedRegex(@"^using\s+(\w+)\s*=")]
    private static partial Regex UsingAliasRegex();


    [GeneratedRegex(@"\(\s*(?:\w+\s+)?\*\s*(\w+)\s*\)|(\w+)\s*(?:\[.*\])?$")]
    private static partial Regex AliasRegex();


    [GeneratedRegex(@"^[A-Z_0-9]+_METHODS$")]
    private static partial Regex MethodRegex();


    [GeneratedRegex(@"^[A-Z_0-9]+_(?:PORT|API|EXPORT)$")]
    private static partial Regex ExportRegex();


    [GeneratedRegex(@"^(?:ACRX|ACDB)_DECLARE_MEMBERS(?:_ABSTRACT)?(?:_EXPIMP)?\s*\(")]
    private static partial Regex DeclareMembersRegex();
}




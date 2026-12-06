#:project ../../src/MasterWork.Engine/Masterwork.Engine.csproj
#:property Nullable=enable
#:property TreatWarningsAsErrors=false
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property NoWarn=$(NoWarn);CS1591;IDE0005;CA1305;CA1307;CA1309;CA1310;CA1822

// PROTOTYPE, throwaway. Answers "How is a rename applied and verified?" (Masterwork-Modules#46).
// Never merged. The real tool goes in a Masterwork.Authoring library with ModulePacker front ends.
//
//   dotnet run rename.cs -- apply   <map.yaml> <modulesRoot> <module>...
//   dotnet run rename.cs -- check   <map.yaml> <oldRoot> <newRoot> <module>
//   dotnet run rename.cs -- record  <modulesRoot> <module> <locale> <walks> <trace.jsonl>
//   dotnet run rename.cs -- replay  <map.yaml> <modulesRoot> <module> <locale> <trace.jsonl>

using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

var cmd = args[0];
return cmd switch
{
    "apply" => Apply.Run(RenameMap.Load(args[1]), args[2], args[3..]),
    "check" => Check.Run(RenameMap.Load(args[1]), args[2], args[3], args[4]),
    "record" => Harness.Record(args[1], args[2], args[3], int.Parse(args[4]), args[5]),
    "replay" => Harness.Replay(RenameMap.Load(args[1]), args[2], args[3], args[4], args[5]),
    _ => throw new ArgumentException(cmd),
};

// ── Rename map ────────────────────────────────────────────────────────────────────────────────

sealed record RenameMap(Dictionary<string, string> Keys, Dictionary<string, string> Variables)
{
    public static RenameMap Load(string path)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(path)));
        var root = (YamlMappingNode)stream.Documents[0].RootNode;
        Dictionary<string, string> Read(string name) =>
            root.Children.TryGetValue(new YamlScalarNode(name), out var n) && n is YamlMappingNode m
                ? m.Children.ToDictionary(kv => ((YamlScalarNode)kv.Key).Value!, kv => ((YamlScalarNode)kv.Value).Value!, StringComparer.Ordinal)
                : new(StringComparer.Ordinal);
        var map = new RenameMap(Read("keys"), Read("variables"));
        map.Validate();
        return map;
    }

    public RenameMap Inverse() => new(
        Keys.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal),
        Variables.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal));

    public string Var(string name) => Variables.TryGetValue(name, out var n) ? n : name;
    public string Key(string name) => Keys.TryGetValue(name, out var n) ? n : name;

    void Validate()
    {
        foreach (var (kind, m) in new[] { ("key", Keys), ("variable", Variables) })
        {
            foreach (var dup in m.GroupBy(kv => kv.Value).Where(g => g.Count() > 1))
            {
                throw new InvalidOperationException($"Two {kind}s map to '{dup.Key}': {string.Join(", ", dup.Select(kv => kv.Key))}");
            }
        }
        foreach (var (old, @new) in Variables)
        {
            var generated = old.StartsWith("_rnd_") || old.StartsWith("_rpl_");
            if (old.StartsWith('_') && !generated)
            {
                throw new InvalidOperationException($"'{old}' is reserved");
            }
            if (generated && @new[..5] != old[..5])
            {
                throw new InvalidOperationException($"'{old}' -> '{@new}' drops its generated prefix");
            }
        }
    }
}

// ── Expression scanning with positions ─────────────────────────────────────────────────────────

// An identifier in an expression that refers to a variable, at an offset in the scanned text.
readonly record struct VarSpan(int Start, string Name);

static class Scan
{
    static readonly HashSet<string> Keywords = ["true", "false"];

    // Variable references in an expression. Skips property and method names, function names,
    // record-literal field names and keywords, and recurses into "{...}" inside string literals.
    public static List<VarSpan> Expression(string s, int offset = 0)
    {
        var toks = Lex(s);
        var spans = new List<VarSpan>();
        var brackets = new Stack<char>();
        for (var i = 0; i < toks.Count; i++)
        {
            var t = toks[i];
            if (t.Kind == 'p')
            {
                if (t.Text is "(" or "[" or "{") brackets.Push(t.Text[0]);
                else if (t.Text is ")" or "]" or "}" && brackets.Count > 0) brackets.Pop();
                continue;
            }
            if (t.Kind == 's')
            {
                spans.AddRange(Template(s[(t.Start + 1)..(t.End - 1)], offset + t.Start + 1));
                continue;
            }
            if (t.Kind != 'i' || Keywords.Contains(t.Text)) continue;
            var prev = i > 0 ? toks[i - 1] : default;
            var next = i + 1 < toks.Count ? toks[i + 1] : default;
            if (prev.Kind == 'p' && prev.Text == ".") continue;             // property / method
            if (next.Kind == 'p' && next.Text == "(") continue;             // function
            if (next.Kind == 'p' && next.Text == ":" && brackets.TryPeek(out var top) && top == '{'
                && prev.Kind == 'p' && prev.Text is "{" or ",") continue;     // record field
            spans.Add(new VarSpan(offset + t.Start, t.Text));
        }
        return spans;
    }

    // Variable references inside "{...}" placeholders of display text, matching the engine's
    // brace-depth scan and its "{icon:...}" exemption.
    public static List<VarSpan> Template(string s, int offset = 0)
    {
        var spans = new List<VarSpan>();
        foreach (var (start, content) in Placeholders(s))
        {
            if (content.StartsWith("icon:", StringComparison.Ordinal)) continue;
            try { spans.AddRange(Expression(content, offset + start)); }
            catch (ExprParseException) { /* not an expression: left alone, the engine shows it raw too */ }
        }
        return spans;
    }

    public static IEnumerable<(int Start, string Content)> Placeholders(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '{') continue;
            int depth = 1, j = i + 1;
            while (j < s.Length && depth > 0)
            {
                if (s[j] == '{') depth++;
                else if (s[j] == '}') depth--;
                if (depth > 0) j++;
            }
            if (depth != 0) continue;
            yield return (i + 1, s[(i + 1)..j]);
            i = j;
        }
    }

    readonly record struct Tok(char Kind, string Text, int Start, int End);

    // The engine's lexer, with positions. Kinds: i(dent), n(umber), s(tring), p(unct).
    static List<Tok> Lex(string s)
    {
        var toks = new List<Tok>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            var start = i;
            if (char.IsDigit(c)) { while (i < s.Length && char.IsDigit(s[i])) i++; toks.Add(new('n', s[start..i], start, i)); continue; }
            if (c == '"')
            {
                i++;
                while (i < s.Length && s[i] != '"') i += s[i] == '\\' ? 2 : 1;
                if (i >= s.Length) throw new ExprParseException("Unterminated string literal");
                i++;
                toks.Add(new('s', s[start..i], start, i));
                continue;
            }
            if (char.IsLetter(c) || c == '_') { while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++; toks.Add(new('i', s[start..i], start, i)); continue; }
            if (i + 1 < s.Length && s.Substring(i, 2) is "==" or "!=" or "<=" or ">=" or "&&" or "||" or "..") { toks.Add(new('p', s.Substring(i, 2), i, i + 2)); i += 2; continue; }
            if ("(){}[].,:?!<>+-*/%^".IndexOf(c) >= 0) { toks.Add(new('p', c.ToString(), i, i + 1)); i++; continue; }
            throw new ExprParseException($"Unexpected character '{c}' at position {i}");
        }
        return toks;
    }
}

// What a YAML scalar holds, by the field it sits under.
enum ScalarKind { VarName, Expression, Template }

static class Fields
{
    static readonly HashSet<string> ExpressionFields = ["expr", "if", "on", "in"];
    static readonly HashSet<string> NameFields = ["var"];
    static readonly HashSet<string> NameListFields = ["lets"];
    static readonly HashSet<string> Opaque = ["type", "format", "passage_id", "layout", "style", "tags", "id", "align", "match"];

    // Every scalar in a passage/layout document with what it holds; the content to scan, and
    // where that content starts within the scalar's decoded value.
    public static IEnumerable<(YamlScalarNode Node, ScalarKind Kind, string Content, int Offset)> Walk(YamlNode node, string? field = null)
    {
        switch (node)
        {
            case YamlMappingNode m:
                foreach (var (k, v) in m.Children)
                {
                    foreach (var x in Walk(v, ((YamlScalarNode)k).Value)) yield return x;
                }
                break;
            case YamlSequenceNode seq:
                foreach (var v in seq.Children)
                {
                    foreach (var x in Walk(v, field)) yield return x;
                }
                break;
            case YamlScalarNode s when s.Value is { } value:
                if (field is null || Opaque.Contains(field)) yield break;
                if (NameFields.Contains(field) || NameListFields.Contains(field)) yield return (s, ScalarKind.VarName, value, 0);
                else if (ExpressionFields.Contains(field)) yield return (s, ScalarKind.Expression, value, 0);
                else if (value.StartsWith("${") && value.EndsWith('}')) yield return (s, ScalarKind.Expression, value[2..^1], 2);
                else yield return (s, ScalarKind.Template, value, 0);
                break;
        }
    }

    public static List<VarSpan> Spans(ScalarKind kind, string content, int offset) => kind switch
    {
        ScalarKind.VarName => [new VarSpan(offset, content)],
        ScalarKind.Expression => Scan.Expression(content, offset),
        _ => Scan.Template(content, offset),
    };
}

// ── Apply ─────────────────────────────────────────────────────────────────────────────────────

static class Apply
{
    public static int Run(RenameMap map, string root, string[] modules)
    {
        var keyRegex = map.Keys.Count == 0 ? null
            : new Regex(@"(?<![A-Za-z0-9_])(" + string.Join("|", map.Keys.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?![A-Za-z0-9_])");
        var oldVarRegex = new Regex(@"(?<![A-Za-z0-9_])(" + string.Join("|", map.Variables.Keys.Select(Regex.Escape)) + @")(?![A-Za-z0-9_])");
        int files = 0, varEdits = 0, keyEdits = 0;
        var commentMentions = new List<string>();
        foreach (var module in modules)
        {
            var dir = Path.Combine(root, module);
            foreach (var path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Order())
            {
                var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                var name = Path.GetFileName(path);
                if (rel.Contains("/assets/") || name.StartsWith("_") && rel.Contains("/.source/") || name.EndsWith(".cs")) continue;
                if (!(name.EndsWith(".yaml") || name.EndsWith(".restext") || name.EndsWith(".json"))) continue;

                var bytes = File.ReadAllBytes(path);
                var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));

                var edits = name.EndsWith(".restext") ? RestextEdits(text, map)
                    : name.EndsWith(".yaml") ? YamlEdits(text, map, rel)
                    : []; // drafts.fr.json: keys only in the prototype
                var updated = ApplyEdits(text, edits);
                varEdits += edits.Count;

                if (keyRegex is not null)
                {
                    updated = keyRegex.Replace(updated, m => { keyEdits++; return map.Keys[m.Value]; });
                }

                foreach (var (line, n) in updated.Split('\n').Select((l, n) => (l, n + 1)))
                {
                    var hash = line.IndexOf('#');
                    if (hash >= 0 && !name.EndsWith(".json") && oldVarRegex.IsMatch(line[hash..]) && (name.EndsWith(".yaml") || line.TrimStart().StartsWith('#')))
                    {
                        commentMentions.Add($"{rel}:{n}: {line.Trim()}");
                    }
                }

                if (updated != text)
                {
                    files++;
                    File.WriteAllBytes(path, [.. (bom ? new byte[] { 0xEF, 0xBB, 0xBF } : []), .. Encoding.UTF8.GetBytes(updated)]);
                }
            }
        }
        Console.WriteLine($"{files} files changed: {varEdits} variable references, {keyEdits} key references.");
        Console.WriteLine($"{commentMentions.Count} comment lines mention an old variable name (not rewritten):");
        foreach (var c in commentMentions) Console.WriteLine("  " + c);
        return 0;
    }

    sealed record Edit(int Start, int Length, string Text);

    static string ApplyEdits(string text, List<Edit> edits)
    {
        var sb = new StringBuilder(text);
        foreach (var e in edits.OrderByDescending(e => e.Start)) sb.Remove(e.Start, e.Length).Insert(e.Start, e.Text);
        return sb.ToString();
    }

    static List<Edit> RestextEdits(string text, RenameMap map)
    {
        var edits = new List<Edit>();
        var lineStart = 0;
        foreach (var line in text.Split('\n'))
        {
            var eq = line.IndexOf('=');
            if (!line.TrimStart().StartsWith('#') && eq > 0)
            {
                foreach (var span in Scan.Template(line[(eq + 1)..], lineStart + eq + 1))
                {
                    if (map.Variables.TryGetValue(span.Name, out var n)) edits.Add(new(span.Start, span.Name.Length, n));
                }
            }
            lineStart += line.Length + 1;
        }
        return edits;
    }

    static List<Edit> YamlEdits(string text, RenameMap map, string rel)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        var edits = new List<Edit>();
        foreach (var doc in stream.Documents)
        {
            if (doc.RootNode is YamlMappingNode root && root.Children.TryGetValue(new YamlScalarNode("variables"), out var vars) && vars is YamlMappingNode declared)
            {
                foreach (var key in declared.Children.Keys.Cast<YamlScalarNode>())
                {
                    if (map.Variables.TryGetValue(key.Value!, out var n)) edits.AddRange(ScalarEdits(text, key, [new VarSpan(0, key.Value!)], n));
                }
                continue;
            }
            foreach (var (node, kind, content, offset) in Fields.Walk(doc.RootNode))
            {
                List<VarSpan> spans;
                try { spans = Fields.Spans(kind, content, offset); }
                catch (ExprParseException ex) { Console.Error.WriteLine($"{rel}:{node.Start.Line}: unparsed ({ex.Message}): {content}"); continue; }
                foreach (var span in spans)
                {
                    if (map.Variables.TryGetValue(span.Name, out var n)) edits.AddRange(ScalarEdits(text, node, [span], n));
                }
            }
        }
        return edits;
    }

    // Maps offsets in a scalar's decoded value back to the file text by aligning the two:
    // '' and \" escapes, and folded line breaks, are the only places they differ.
    static IEnumerable<Edit> ScalarEdits(string text, YamlScalarNode node, List<VarSpan> spans, string newName)
    {
        var rawStart = (int)node.Start.Index;
        var rawEnd = (int)node.End.Index;
        var quoted = text[rawStart] is '\'' or '"';
        var r = quoted ? rawStart + 1 : rawStart;
        var value = node.Value!;
        var map = new int[value.Length + 1];
        for (var d = 0; d < value.Length;)
        {
            if (text[r] == value[d] && !(value[d] == '\'' && text[r] == '\'' && text[r + 1] == '\'' && quoted)) { map[d++] = r++; }
            else if (value[d] == '\'' && text[r] == '\'') { map[d++] = r; r += 2; }
            else if (text[r] == '\\') { map[d++] = r; r += 2; }
            else if (char.IsWhiteSpace(text[r])) { r++; }
            else throw new InvalidOperationException($"Can't align scalar at line {node.Start.Line}");
        }
        map[value.Length] = r;
        foreach (var span in spans)
        {
            var at = map[span.Start];
            if (at >= rawEnd || text.Substring(at, span.Name.Length) != span.Name) throw new InvalidOperationException($"Misaligned edit at line {node.Start.Line}");
            yield return new Edit(at, span.Name.Length, newName);
        }
    }
}

// ── Static checks ────────────────────────────────────────────────────────────────────────────

static class Check
{
    public static int Run(RenameMap map, string oldRoot, string newRoot, string module)
    {
        var failures = 0;
        var newDir = Path.Combine(newRoot, module);
        var declared = DeclaredNames(newDir);

        // Check 4: every expression and placeholder parses to the same tree once the map is applied.
        var pairs = 0;
        foreach (var newPath in Directory.EnumerateFiles(newDir, "*.mws.yaml", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(newRoot, newPath);
            var oldDoc = LoadYaml(Path.Combine(oldRoot, rel));
            var newDoc = LoadYaml(newPath);
            var olds = Fields.Walk(oldDoc).ToList();
            var news = Fields.Walk(newDoc).ToList();
            if (olds.Count != news.Count) { Console.WriteLine($"FAIL {rel}: shape changed"); failures++; continue; }
            for (var i = 0; i < olds.Count; i++)
            {
                pairs++;
                string o, n;
                try { o = Print(olds[i].Kind, olds[i].Content, map); }
                catch (ExprParseException ex) { o = "UNPARSED " + ex.Message; Console.WriteLine($"UNPARSED {rel}:{olds[i].Node.Start.Line} [{olds[i].Kind}] {olds[i].Content}"); }
                try { n = Print(news[i].Kind, news[i].Content, null); }
                catch (ExprParseException ex) { n = "UNPARSED " + ex.Message; }
                if (o != n) { Console.WriteLine($"FAIL {rel}:{news[i].Node.Start.Line}: {olds[i].Content} -> {news[i].Content}"); failures++; }
            }
        }
        foreach (var locale in new[] { "en-US", "fr" })
        {
            foreach (var file in new[] { $"{locale}.restext", $"{locale}.overrides.restext" })
            {
                var oldEntries = Restext(Path.Combine(oldRoot, module, file));
                var newEntries = Restext(Path.Combine(newDir, file));
                foreach (var (oldKey, oldValue) in oldEntries)
                {
                    pairs++;
                    if (!newEntries.TryGetValue(map.Key(oldKey), out var newValue)) { Console.WriteLine($"FAIL {file}: {oldKey} has no {map.Key(oldKey)}"); failures++; continue; }
                    if (Print(ScalarKind.Template, oldValue, map) != Print(ScalarKind.Template, newValue, null)) { Console.WriteLine($"FAIL {file}: {oldKey}"); failures++; }
                }
                if (oldEntries.Count != newEntries.Count) { Console.WriteLine($"FAIL {file}: {oldEntries.Count} keys became {newEntries.Count}"); failures++; }
            }
        }
        Console.WriteLine($"Check 4 (same tree after the map): {pairs} values compared.");

        // Check 3: every variable reference names a declared variable or a let/loop/input variable.
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(newDir, "*.mws.yaml", SearchOption.AllDirectories))
        {
            foreach (var (node, kind, content, offset) in Fields.Walk(LoadYaml(path)))
            {
                try
                {
                    foreach (var span in Fields.Spans(kind, content, offset))
                    {
                        if (!declared.Contains(span.Name)) unknown.Add($"{span.Name}  ({Path.GetFileName(path)}:{node.Start.Line})");
                    }
                }
                catch (ExprParseException) { }
            }
        }
        foreach (var locale in new[] { "en-US", "fr" })
        {
            foreach (var (key, value) in Restext(Path.Combine(newDir, $"{locale}.restext")).Concat(Restext(Path.Combine(newDir, $"{locale}.overrides.restext"))))
            {
                foreach (var span in Scan.Template(value)) if (!declared.Contains(span.Name)) unknown.Add($"{span.Name}  ({locale}: {key})");
            }
        }
        Console.WriteLine($"Check 3 (references are declared): {unknown.Count} unknown.");
        foreach (var u in unknown.Take(40)) Console.WriteLine("  " + u);
        return failures + unknown.Count > 0 ? 1 : 0;
    }

    // Session variables (this module, the template's files, common assets) plus every name a
    // let/foreach/input binds anywhere. The prototype treats let scope as module-wide.
    static HashSet<string> DeclaredNames(string dir)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var varFiles = new[] { Path.Combine(dir, "_variables.yaml") }
            .Concat(Directory.Exists(Path.Combine(dir, "variables")) ? Directory.EnumerateFiles(Path.Combine(dir, "variables")) : []);
        foreach (var f in varFiles.Where(File.Exists))
        {
            if (LoadYaml(f) is YamlMappingNode root && root.Children.TryGetValue(new YamlScalarNode("variables"), out var v) && v is YamlMappingNode m)
            {
                foreach (var k in m.Children.Keys.Cast<YamlScalarNode>()) names.Add(k.Value!);
            }
        }
        foreach (var path in Directory.EnumerateFiles(dir, "*.mws.yaml", SearchOption.AllDirectories))
        {
            foreach (var (node, kind, content, _) in Fields.Walk(LoadYaml(path)))
            {
                if (kind == ScalarKind.VarName) names.Add(content);
            }
        }
        return names;
    }

    static YamlNode LoadYaml(string path)
    {
        var s = new YamlStream();
        s.Load(new StringReader(File.ReadAllText(path)));
        return s.Documents.Count > 0 ? s.Documents[0].RootNode : new YamlMappingNode();
    }

    static Dictionary<string, string> Restext(string path) => !File.Exists(path) ? []
        : File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith('#') && l.Contains('='))
            .Select(l => (l[..l.IndexOf('=')], l[(l.IndexOf('=') + 1)..])).ToDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);

    // A canonical form of a scalar, independent of the apply code: a VarName is mapped, an
    // expression goes through the engine's own parser, and a template keeps its text with each
    // placeholder printed as a parsed tree. With a map, old names are printed as their new names.
    static string Print(ScalarKind kind, string content, RenameMap? map) => kind switch
    {
        ScalarKind.VarName => map?.Var(content) ?? content,
        ScalarKind.Expression => PrintExpr(new ExpressionParser().Parse(content), map),
        _ => PrintTemplate(content, map),
    };

    static string PrintTemplate(string s, RenameMap? map)
    {
        var sb = new StringBuilder();
        var last = 0;
        foreach (var (start, content) in Scan.Placeholders(s))
        {
            sb.Append(MapKeys(s[last..(start - 1)], map));
            string inner;
            try { inner = content.StartsWith("icon:") ? content : "⟦" + PrintExpr(new ExpressionParser().Parse(content), map) + "⟧"; }
            catch (ExprParseException) { inner = content; }
            sb.Append('{').Append(inner).Append('}');
            last = start + content.Length + 1;
        }
        return sb.Append(MapKeys(s[last..], map)).ToString();
    }

    static string MapKeys(string s, RenameMap? map) => map is null ? s
        : Regex.Replace(s, @"restext://([A-Za-z_][A-Za-z0-9_]*)", m => "restext://" + map.Key(m.Groups[1].Value));

    static string PrintExpr(object? e, RenameMap? map) => e switch
    {
        null => "null",
        Expr.VarRef v => $"Var({map?.Var(v.Name) ?? v.Name})",
        Expr.StringLiteral s => $"Str({PrintTemplate(s.Value, map)})",
        string str => JsonSerializer.Serialize(str),
        IEnumerable list => "[" + string.Join(",", list.Cast<object?>().Select(x => PrintExpr(x, map))) + "]",
        _ when e.GetType().IsPrimitive || e is Enum => e.ToString()!,
        _ => e.GetType().Name + "(" + string.Join(",", e.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.Name != "EqualityContract").Select(p => p.Name + "=" + PrintExpr(p.GetValue(e), map))) + ")",
    };
}

// ── Behaviour check: record and replay traces ───────────────────────────────────────────────────

static class Harness
{
    const int MaxSteps = 400;
    static int FillCounter;
    static readonly FieldInfo StoreField = typeof(GameSession).GetField("_store", BindingFlags.NonPublic | BindingFlags.Instance)!;

    static LoadedModule Load(string root, string module, string locale)
    {
        var dir = Path.Combine(root, module);
        var manifest = new ManifestParser().Parse(File.ReadAllText(Path.Combine(dir, "manifest.yaml")));
        var pkg = ModulePackage.ReadFromBytes(ModulePackage.WriteStandaloneToBytes(dir, [Path.Combine(root, "mwf-common-assets")]));
        var loaded = new ModuleLoader().LoadFromSources(pkg.PassageYamls, pkg.VariablesYaml, pkg.RestextByLocale.GetValueOrDefault(locale),
            pkg.OverridePassageYamls, pkg.RestextOverridesByLocale.GetValueOrDefault(locale), pkg.LayoutYamls, pkg.AdditionalVariableYamls,
            locale == "en-US" ? null : pkg.RestextByLocale["en-US"], locale == "en-US" ? null : pkg.RestextOverridesByLocale.GetValueOrDefault("en-US"));
        return manifest.Entry is { } entry ? loaded with { StartPassageId = entry } : loaded;
    }

    public static int Record(string root, string module, string locale, int walks, string tracePath)
    {
        var m = Load(root, module, locale);
        using var w = new StreamWriter(tracePath);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var steps = 0;
        for (var seed = 1; seed <= walks; seed++)
        {
            var rng = new Random(seed);
            FillCounter = 0;
            var session = new GameSession(m, seed);
            Write(w, new { kind = "start", seed });
            for (var step = 0; step < MaxSteps && !session.IsGameOverRequested; step++)
            {
                seen.Add(session.CurrentRender.PassageId);
                Write(w, new { kind = "render", render = DumpRender(session.CurrentRender, null), state = DumpState(session, null) });
                var choices = Choices(session.CurrentRender.Actions, null).ToList();
                if (choices.Count == 0) break;
                var (action, popup) = choices[rng.Next(choices.Count)];
                FillInputs(session);
                var error = Act(session, action);
                steps++;
                Write(w, new { kind = "act", id = action.Id, error });
                if (error is not null) break;
            }
        }
        // Every passage once from the initial state, so the walks' coverage gaps still render.
        foreach (var pid in m.Passages.Keys.Order(StringComparer.Ordinal))
        {
            string render;
            try { render = DumpRender(new GameSession(m, 1, startPassageIdOverride: pid).CurrentRender, null); }
            catch (Exception ex) { render = "THROWS " + ex.GetType().Name + ": " + ex.Message; }
            Write(w, new { kind = "isolated", pid, render });
        }
        Console.WriteLine($"{module} {locale}: {walks} walks, {steps} actions, {seen.Count}/{m.Passages.Count} passages reached by walks, all {m.Passages.Count} rendered in isolation.");
        return 0;
    }

    public static int Replay(RenameMap map, string root, string module, string locale, string tracePath)
    {
        var m = Load(root, module, locale);
        var back = map.Inverse(); // new names printed as old, so output compares byte for byte
        GameSession? session = null;
        int compared = 0, diffs = 0;
        foreach (var line in File.ReadLines(tracePath))
        {
            var e = JsonDocument.Parse(line).RootElement;
            switch (e.GetProperty("kind").GetString())
            {
                case "start":
                    var seed = e.GetProperty("seed").GetInt32();
                    FillCounter = 0;
                    session = new GameSession(m, seed);
                    break;
                case "render":
                    compared++;
                    diffs += Compare("render", e.GetProperty("render").GetString()!, DumpRender(session!.CurrentRender, back));
                    diffs += Compare("state", e.GetProperty("state").GetString()!, DumpState(session, back));
                    break;
                case "act":
                    FillInputs(session!);
                    var error = Act(session!, FindAction(session!.CurrentRender.Actions, e.GetProperty("id").GetString()!));
                    diffs += Compare("act", e.GetProperty("error").ValueKind == JsonValueKind.Null ? "" : e.GetProperty("error").GetString()!, Unmap(error ?? "", back));
                    break;
                case "isolated":
                    compared++;
                    string render;
                    try { render = DumpRender(new GameSession(m, 1, startPassageIdOverride: e.GetProperty("pid").GetString()).CurrentRender, back); }
                    catch (Exception ex) { render = "THROWS " + ex.GetType().Name + ": " + Unmap(ex.Message, back); }
                    diffs += Compare("isolated " + e.GetProperty("pid").GetString(), e.GetProperty("render").GetString()!, render);
                    break;
            }
        }
        Console.WriteLine($"{module} {locale}: {compared} renders replayed, {diffs} differences.");
        return diffs > 0 ? 1 : 0;
    }

    static int Compare(string what, string expected, string actual)
    {
        if (expected == actual) return 0;
        var el = expected.Split('\n');
        var al = actual.Split('\n');
        if (el.Length > 1 || al.Length > 1)
        {
            Console.WriteLine($"DIFF {what}: expected [{string.Join(" | ", el.Except(al).Take(3))}] got [{string.Join(" | ", al.Except(el).Take(3))}]");
            return 1;
        }
        var i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i]) i++;
        Console.WriteLine($"DIFF {what} at {i}: expected …{Excerpt(expected, i)}… got …{Excerpt(actual, i)}…");
        return 1;
    }

    static string Excerpt(string s, int i) => s.Substring(Math.Max(0, i - 40), Math.Min(s.Length - Math.Max(0, i - 40), 100));

    static string Unmap(string s, RenameMap back) =>
        Regex.Replace(s, @"[A-Za-z_][A-Za-z0-9_]*", m => back.Variables.TryGetValue(m.Value, out var o) ? o : m.Value);

    static void Write(StreamWriter w, object o) => w.WriteLine(JsonSerializer.Serialize(o));

    static IEnumerable<(RenderedAction Action, RenderedPopup? Popup)> Choices(IEnumerable<RenderedAction> actions, RenderedPopup? enclosing)
    {
        foreach (var a in actions)
        {
            if (a is RenderedLink l && (l.Target is not null || l.OnClickRaw.Count > 0)) yield return (a, enclosing);
            if (a is RenderedPopup p)
            {
                yield return (a, enclosing);
                foreach (var c in Choices(p.Actions, p)) yield return c;
            }
        }
    }

    static RenderedAction FindAction(IEnumerable<RenderedAction> actions, string id)
    {
        foreach (var a in actions)
        {
            if (a.Id == id) return a;
            if (a is RenderedPopup p && FindAction(p.Actions, id) is { } inner) return inner;
        }
        return null!;
    }

    // A fixed input policy, so a replay fills every input exactly as the recording did.
    static void FillInputs(GameSession session)
    {
        void Fill(IEnumerable<RenderedAction> actions)
        {
            foreach (var a in actions)
            {
                if (a is RenderedInput input)
                {
                    object draft = input.Options is { Count: > 0 } ? input.Options[0].Value
                        : input.InputType == InputValueType.Number ? (input.Min ?? 2).ToString()
                        : input.InputType == InputValueType.Boolean ? false
                        : "P" + (++FillCounter);
                    session.UpdateInputDraft(input.Id, draft);
                }
                if (a is RenderedPopup p) Fill(p.Actions);
            }
        }
        Fill(session.CurrentRender.Actions);
    }

    static string? Act(GameSession session, RenderedAction action)
    {
        try
        {
            if (action is RenderedPopup) session.ClosePopupAsync(action.Id, accept: true).GetAwaiter().GetResult();
            else session.FollowLinkAsync(action.Id).GetAwaiter().GetResult();
            return null;
        }
        catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
    }

    static string DumpState(GameSession session, RenameMap? back) =>
        DumpStore((VariableStore)StoreField.GetValue(session)!, back);

    static string DumpStore(VariableStore store, RenameMap? back) => string.Join("\n",
        store.SessionSnapshot().Select(kv => (Name: back?.Var(kv.Key) ?? kv.Key, kv.Value))
            .OrderBy(kv => kv.Name, StringComparer.Ordinal).Select(kv => kv.Name + "=" + Value(kv.Value)));

    static string Value(StoryValue v) => v switch
    {
        StoryValue.IntVal i => i.Value.ToString(),
        StoryValue.StringVal s => JsonSerializer.Serialize(s.Value),
        StoryValue.BoolVal b => b.Value ? "true" : "false",
        StoryValue.ArrayVal a => "[" + string.Join(",", a.Items.Select(Value)) + "]",
        StoryValue.RecordVal r => "{" + string.Join(",", r.Properties.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ":" + Value(p.Value))) + "}",
        _ => v.ToString()!,
    };

    // What the player sees: every rendered property, minus the raw node lists a link or popup
    // runs later (they carry variable names, and their effect shows up in the next render).
    // A popup's sandbox is dumped as state; an input's bound variable is printed through the map.
    static string DumpRender(PassageRenderResult r, RenameMap? back)
    {
        var sb = new StringBuilder();
        Dump(r, sb, back);
        return sb.ToString();
    }

    static void Dump(object? o, StringBuilder sb, RenameMap? back)
    {
        switch (o)
        {
            case null: sb.Append("null"); return;
            case string s: sb.Append(JsonSerializer.Serialize(s)); return;
            case StoryValue v: sb.Append(Value(v)); return;
            case VariableStore store: sb.Append('{').Append(DumpStore(store, back)).Append('}'); return;
            case Enum or bool or int or long or double: sb.Append(o); return;
            case IDictionary d:
                sb.Append('{');
                foreach (DictionaryEntry kv in d) { sb.Append(kv.Key).Append(':'); Dump(kv.Value, sb, back); sb.Append(','); }
                sb.Append('}');
                return;
            case IEnumerable list:
                sb.Append('[');
                foreach (var x in list) { Dump(x, sb, back); sb.Append(','); }
                sb.Append(']');
                return;
        }
        var type = o.GetType();
        sb.Append(type.Name).Append('(');
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (p.Name is "EqualityContract" or "OnClickRaw" or "OnCloseRaw" || p.GetIndexParameters().Length > 0) continue;
            sb.Append(p.Name).Append('=');
            var value = p.GetValue(o);
            if (o is RenderedInput && p.Name == "Var" && back is not null) value = back.Var((string)value!);
            // A computed target stays an unevaluated "${...}" until the link is followed.
            if (p.Name == "Target" && value is string t && t.StartsWith("${") && back is not null)
            {
                var spans = Scan.Expression(t[2..^1], 2);
                foreach (var span in spans.OrderByDescending(s => s.Start)) t = t[..span.Start] + back.Var(span.Name) + t[(span.Start + span.Name.Length)..];
                value = t;
            }
            Dump(value, sb, back);
            sb.Append(';');
        }
        sb.Append(')');
    }
}

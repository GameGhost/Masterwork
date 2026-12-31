using System.Text.RegularExpressions;
using Masterwork.Authoring.Renames;
using Masterwork.Engine.Expressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Tokens;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Names;

/// <summary>A variable name at an offset in a module file.</summary>
/// <param name="InPreview">Found in a generated restext preview comment rather than in the content itself.</param>
internal readonly record struct VariableSite(string Path, int Start, string Name, bool InPreview);

/// <summary>What a <see cref="PassageSite"/> is.</summary>
internal enum PassageSiteKind
{
    /// <summary>A passage's own <c>passage_id:</c>.</summary>
    Definition,

    /// <summary>A field that names a passage: a <c>target:</c>, the manifest's <c>entry:</c> and so on.</summary>
    Reference,

    /// <summary>A word in a computed <c>target:</c>.</summary>
    TargetWord,

    /// <summary>A word anywhere else, which may or may not mean the passage of the same name.</summary>
    Word,
}

/// <summary>A passage's ID, or a word that would be one if a passage had that ID, at an offset in a module file.</summary>
/// <param name="InPreview">Found in a generated restext preview comment rather than in the content itself.</param>
internal readonly record struct PassageSite(string Path, int Start, string Name, PassageSiteKind Kind, bool InPreview = false);

/// <summary>A hand-written comment at an offset in a module file.</summary>
internal readonly record struct CommentText(string Path, int Start, string Text);

/// <summary>Where names appear in one module.</summary>
internal sealed class ModuleScan(string moduleId)
{
    public string ModuleId { get; } = moduleId;

    /// <summary>Every place a variable is named: declared, assigned, bound or read.</summary>
    public List<VariableSite> Variables { get; } = [];

    /// <summary>Every place a text map is named: declared, or read.</summary>
    public List<VariableSite> TextMaps { get; } = [];

    /// <summary>The text maps the module declares.</summary>
    public HashSet<string> DeclaredTextMaps { get; } = new(StringComparer.Ordinal);

    /// <summary>Every place a passage is named, and every word that could name one: a string literal, a <c>match:</c> pattern and so on.</summary>
    public List<PassageSite> Passages { get; } = [];

    public List<UnparsedValue> Unparsed { get; } = [];

    /// <summary>Hand-written comments, which may mention a variable in prose.</summary>
    public List<CommentText> Comments { get; } = [];

    /// <summary>Restext keys given a value in a restext file.</summary>
    public HashSet<string> DefinedKeys { get; } = new(StringComparer.Ordinal);

    /// <summary>Restext keys named in a <c>restext://</c> reference.</summary>
    public HashSet<string> ReferencedKeys { get; } = new(StringComparer.Ordinal);

    /// <summary>The names of the types and record fields the module declares or uses as a type.</summary>
    public HashSet<string> TypeAndFieldNames { get; } = new(StringComparer.Ordinal);

    /// <summary>The IDs of the passages the module has.</summary>
    public HashSet<string> PassageIds() =>
        Passages.Where(p => p.Kind == PassageSiteKind.Definition).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>The variable names the module's content uses, previews aside.</summary>
    public HashSet<string> VariableNames() =>
        Variables.Where(v => !v.InPreview).Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
}

/// <summary>Finds where variable names, passage IDs and restext keys appear in a module's source.</summary>
internal static partial class ModuleScanner
{
    public static ModuleScan Scan(ModuleSource module)
    {
        var scan = new ModuleScan(module.Id);
        foreach (var file in module.Files.Values)
        {
            var role = FileRoles.Of(file.Path);
            switch (role)
            {
                case FileRole.Passage or FileRole.Variables or FileRole.Manifest or FileRole.PassageTest:
                    ScanYaml(scan, file, role);
                    break;
                case FileRole.Restext:
                    ScanRestext(scan, file);
                    break;
                case FileRole.Drafts:
                    ScanDrafts(scan, file);
                    break;
            }

            if (role is not FileRole.History)
            {
                scan.ReferencedKeys.UnionWith(RestextReference().Matches(file.Text).Select(m => m.Groups[1].Value));
            }
        }

        return scan;
    }

    /// <summary>The 1-based line of <paramref name="offset"/> in <paramref name="text"/>.</summary>
    public static int LineOf(string text, int offset)
    {
        var line = 1;
        for (var i = 0; i < offset && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    /// <summary>Where the 1-based <paramref name="line"/> of <paramref name="text"/> starts.</summary>
    public static int OffsetOf(string text, int line)
    {
        var offset = 0;
        while (--line > 0 && text.IndexOf('\n', offset) is >= 0 and var end)
        {
            offset = end + 1;
        }

        return offset;
    }

    /// <summary>Parses a module YAML file's documents.</summary>
    /// <exception cref="YamlException">The file isn't valid YAML.</exception>
    public static IEnumerable<YamlNode> Documents(string text)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        return stream.Documents.Select(d => d.RootNode);
    }

    /// <summary>The variable names in a value of the given role, at offsets into <paramref name="value"/>.</summary>
    /// <exception cref="ExprParseException">The value, or a placeholder in it, doesn't parse.</exception>
    public static List<NameAt> NamesIn(ScalarRole role, string value) =>
        role is ScalarRole.Declaration || (role is ScalarRole.VariableName && !IsPath(value)) ? [new NameAt(0, value)]
            : In(role, value, ValueNames.InExpression, ValueNames.InTemplate);

    /// <summary>The names of text maps in a value of the given role, at offsets into <paramref name="value"/>.</summary>
    /// <exception cref="ExprParseException">The value, or a placeholder in it, doesn't parse.</exception>
    public static List<NameAt> TextMapsIn(ScalarRole role, string value) =>
        role is ScalarRole.TextMapDeclaration ? [new NameAt(0, value)] : In(role, value, ValueNames.TextMapsInExpression, ValueNames.TextMapsInTemplate);

    // Names in a value that holds an expression, or text with placeholders.
    private static List<NameAt> In(ScalarRole role, string value, Func<string, List<NameAt>> inExpression, Func<string, List<NameAt>> inTemplate) => role switch
    {
        ScalarRole.VariableName when IsPath(value) => inExpression(value),
        ScalarRole.Expression => inExpression(value),
        ScalarRole.WrappedExpression => inExpression(value[2..^1]).Select(n => n with { Start = n.Start + 2 }).ToList(),
        ScalarRole.Template => inTemplate(value),
        _ => [],
    };

    /// <summary>Whether a <c>var:</c> value is a path to part of a variable rather than a whole one.</summary>
    public static bool IsPath(string value) => value.AsSpan().IndexOfAny('.', '[') >= 0;

    /// <summary>The variable a path is into, or the name itself when it's a plain one.</summary>
    public static string RootOf(string path) => path.Split('.', '[')[0].Trim();

    private static void ScanYaml(ModuleScan scan, SourceFile file, FileRole role)
    {
        List<YamlNode> documents;
        try
        {
            documents = Documents(file.Text).ToList();
        }
        catch (YamlException ex)
        {
            scan.Unparsed.Add(new UnparsedValue(Location(scan, file, (int)ex.Start.Index), "", $"not valid YAML: {ex.Message}"));
            return;
        }

        var visited = new HashSet<long>();
        var seen = new HashSet<long>();
        foreach (var scalar in documents.SelectMany(d => YamlValues.Walk(d, role)))
        {
            var (node, scalarRole) = scalar;
            if (visited.Add(node.Start.Index))
            {
                AddPassageSites(scan, file, scalar);
            }

            if (scalarRole is ScalarRole.TextMapDeclaration)
            {
                scan.DeclaredTextMaps.Add(node.Value ?? "");
            }

            if (scalarRole is ScalarRole.TypeName or ScalarRole.FieldDeclaration)
            {
                scan.TypeAndFieldNames.Add(node.Value ?? "");
            }

            if (!YamlValues.HoldsNames(scalarRole) || !seen.Add(node.Start.Index))
            {
                continue;
            }

            var value = node.Value ?? "";
            List<NameAt> names, textMaps;
            try
            {
                (names, textMaps) = (NamesIn(scalarRole, value), TextMapsIn(scalarRole, value));
            }
            catch (ExprParseException ex)
            {
                scan.Unparsed.Add(new UnparsedValue(Location(scan, file, (int)node.Start.Index), value, ex.Message));
                continue;
            }

            if (names.Count + textMaps.Count == 0)
            {
                continue;
            }

            var offsets = ScalarOffsets.Map(file.Text, node);
            if (offsets is null || !AddNames(scan, file, names, textMaps, n => offsets[n.Start]))
            {
                scan.Unparsed.Add(new UnparsedValue(Location(scan, file, (int)node.Start.Index), value, "its names couldn't be located in the file"));
            }
        }

        ScanYamlComments(scan, file);
    }

    private static void AddPassageSites(ModuleScan scan, SourceFile file, ClassifiedScalar scalar)
    {
        var value = scalar.Node.Value ?? "";
        List<NameAt> words;
        try
        {
            words = scalar.Role == ScalarRole.PassageId ? [new NameAt(0, value)] : WordsIn(scalar.Role, value);
        }
        catch (ExprParseException)
        {
            return; // Reported when variables are looked for.
        }

        if (scalar.IsWord && value.Length > 0)
        {
            words.Add(new NameAt(0, value));
        }

        if (words.Count == 0 || ScalarOffsets.Map(file.Text, scalar.Node) is not { } offsets)
        {
            return;
        }

        var kind = scalar.Role != ScalarRole.PassageId ? scalar.Field == "target" ? PassageSiteKind.TargetWord : PassageSiteKind.Word
            : scalar.Field == "passage_id" ? PassageSiteKind.Definition
            : PassageSiteKind.Reference;
        AddPassageSites(scan, file, words, w => offsets[w.Start], kind);
    }

    // One not spelled out in the file as it is, because of an escape in it, is left out. If the map renames it,
    // the comparison after the rename finds it unchanged.
    private static void AddPassageSites(ModuleScan scan, SourceFile file, List<NameAt> words, Func<NameAt, int> offset, PassageSiteKind kind, bool inPreview = false) =>
        scan.Passages.AddRange(words.Where(w => IsSpelledAt(file, offset(w), w.Name)).Select(w => new PassageSite(file.Path, offset(w), w.Name, kind, inPreview)));

    private static List<NameAt> WordsIn(ScalarRole role, string value) => In(role, value, ValueNames.WordsInExpression, ValueNames.WordsInTemplate);

    private static void ScanYamlComments(ModuleScan scan, SourceFile file)
    {
        var scanner = new Scanner(new StringReader(file.Text), skipComments: false);
        try
        {
            while (scanner.MoveNext())
            {
                if (scanner.Current is Comment comment)
                {
                    var start = file.Text.IndexOf('#', (int)comment.Start.Index);
                    var end = file.Text.IndexOf('\n', start);
                    AddComment(scan, file, start, file.Text[start..(end < 0 ? file.Text.Length : end)].TrimEnd('\r'));
                }
            }
        }
        catch (YamlException)
        {
            // Already reported by the parse.
        }
    }

    // A generated preview ("# ../en-US.restext:108 | "…"") copies a restext value, so its placeholders
    // are names to rename; any other comment is prose.
    private static void AddComment(ModuleScan scan, SourceFile file, int start, string comment)
    {
        var preview = RestextPreview().Match(comment);
        if (!preview.Success)
        {
            scan.Comments.Add(new CommentText(file.Path, start, comment));
            return;
        }

        var text = preview.Groups["text"];
        try
        {
            AddNames(scan, file, ValueNames.InTemplate(text.Value), ValueNames.TextMapsInTemplate(text.Value), n => start + text.Index + n.Start, inPreview: true);
            AddPassageSites(scan, file, ValueNames.WordsInTemplate(text.Value), w => start + text.Index + w.Start, PassageSiteKind.Word, inPreview: true);
        }
        catch (ExprParseException)
        {
            // A preview is cut short, so a placeholder in it may be too.
        }
    }

    private static void ScanRestext(ModuleScan scan, SourceFile file)
    {
        var lineStart = 0;
        foreach (var rawLine in file.Text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (line.StartsWith('#'))
            {
                scan.Comments.Add(new CommentText(file.Path, lineStart, line));
            }
            else if (eq > 0)
            {
                scan.DefinedKeys.Add(line[..eq]);
                var value = line[(eq + 1)..];
                var valueStart = lineStart + eq + 1;
                try
                {
                    AddNames(scan, file, ValueNames.InTemplate(value), ValueNames.TextMapsInTemplate(value), n => valueStart + n.Start);
                    AddPassageSites(scan, file, ValueNames.WordsInTemplate(value), w => valueStart + w.Start, PassageSiteKind.Word);
                }
                catch (ExprParseException ex)
                {
                    scan.Unparsed.Add(new UnparsedValue(Location(scan, file, lineStart), value, ex.Message));
                }
            }

            lineStart += rawLine.Length + 1;
        }
    }

    private static void ScanDrafts(ModuleScan scan, SourceFile file)
    {
        List<JsonString> strings;
        try
        {
            strings = JsonStrings.Find(file.Text);
        }
        catch (FormatException ex)
        {
            scan.Unparsed.Add(new UnparsedValue(Location(scan, file, 0), "", ex.Message));
            return;
        }

        foreach (var s in strings.Where(s => !s.IsName && s.Path is ["strings", _]))
        {
            try
            {
                if (!AddNames(scan, file, ValueNames.InTemplate(s.Value), ValueNames.TextMapsInTemplate(s.Value), n => s.Offsets[n.Start]))
                {
                    scan.Unparsed.Add(new UnparsedValue(Location(scan, file, s.Offsets[0]), s.Value, "its names couldn't be located in the file"));
                    continue;
                }

                AddPassageSites(scan, file, ValueNames.WordsInTemplate(s.Value), w => s.Offsets[w.Start], PassageSiteKind.Word);
            }
            catch (ExprParseException ex)
            {
                scan.Unparsed.Add(new UnparsedValue(Location(scan, file, s.Offsets[0]), s.Value, ex.Message));
            }
        }
    }

    // Adds a value's names at their file offsets: all of them, or none when one isn't spelled out there.
    private static bool AddNames(ModuleScan scan, SourceFile file, List<NameAt> variables, List<NameAt> textMaps, Func<NameAt, int> offset, bool inPreview = false)
    {
        if (Locate(file, variables, offset, inPreview) is not { } variableSites || Locate(file, textMaps, offset, inPreview) is not { } textMapSites)
        {
            return false;
        }

        scan.Variables.AddRange(variableSites);
        scan.TextMaps.AddRange(textMapSites);
        return true;
    }

    // The names at their file offsets, or null if any of them isn't spelled out there as it is: an
    // escape inside a name, which an in-place edit can't keep.
    private static List<VariableSite>? Locate(SourceFile file, List<NameAt> names, Func<NameAt, int> offset, bool inPreview)
    {
        var sites = new List<VariableSite>();
        foreach (var name in names)
        {
            var start = offset(name);
            if (!IsSpelledAt(file, start, name.Name))
            {
                return null;
            }

            sites.Add(new VariableSite(file.Path, start, name.Name, inPreview));
        }

        return sites;
    }

    private static bool IsSpelledAt(SourceFile file, int start, string name) =>
        start + name.Length <= file.Text.Length && string.CompareOrdinal(file.Text, start, name, 0, name.Length) == 0;

    private static SourceLocation Location(ModuleScan scan, SourceFile file, int offset) =>
        new(scan.ModuleId, file.Path, LineOf(file.Text, offset));

    /// <summary>A `restext://` reference; group 1 is the key.</summary>
    [GeneratedRegex(@"restext://([A-Za-z0-9_-]+)")]
    internal static partial Regex RestextReference();

    [GeneratedRegex(@"^#\s*\S+\.restext:\d+\s*\|\s*""(?<text>.*?)""?\s*$")]
    private static partial Regex RestextPreview();
}

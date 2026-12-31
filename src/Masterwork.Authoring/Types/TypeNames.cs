using System.Text.RegularExpressions;
using Masterwork.Authoring.Checks;
using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Types;

/// <summary>A type's name at a place in a variables file.</summary>
internal readonly record struct TypeUse(string Name, bool IsDeclaration, SourcePlace Place);

/// <summary>A choice's word at a place in a module file.</summary>
/// <param name="Type">The choice type it's a value of, or null when that isn't known.</param>
internal readonly record struct ValueUse(string? Type, string Word, SourcePlace Place);

/// <summary>
/// Where a module names its declared types, their fields and their values. Unlike a variable's name, a field's or a
/// value's says nothing alone about whose it is, so each expression is read with the declared types.
/// </summary>
internal sealed partial class TypeNames
{
    private readonly ModuleSource _module;
    private readonly ModuleDeclarations _declared;
    private readonly FieldUses _uses = new();
    private readonly List<TypeUse> _types = [];
    private readonly List<FieldUse> _declaredFields = [];
    private readonly List<ValueUse> _declaredValues = [];
    private readonly List<RestextValue> _restext = [];
    private readonly ILookup<string, RestextValue> _restextByKey;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    // A restext value, in any locale's file or as a draft, and where each of its characters is.
    private sealed record RestextValue(string Key, string Text, string Path, Func<int, int> Offset);

    private TypeNames(ModuleSource module, ModuleDeclarations declared)
    {
        _module = module;
        _declared = declared;
        foreach (var file in module.Files.Values)
        {
            _restext.AddRange(FileRoles.Of(file.Path) switch
            {
                FileRole.Restext => RestextFileValues(file),
                FileRole.Drafts => DraftValues(file),
                _ => [],
            });
        }

        _restextByKey = _restext.ToLookup(r => r.Key, StringComparer.Ordinal);
    }

    /// <summary>Every place a type is named.</summary>
    public IReadOnlyList<TypeUse> Types => _types;

    /// <summary>
    /// Every place a field of a declared type is named, its declaration included, in file order. A place
    /// that reads fields of several types is there once for each.
    /// </summary>
    public IReadOnlyList<FieldUse> Fields { get; private set; } = [];

    /// <summary>The places that name a field of a value whose type isn't known.</summary>
    public IReadOnlyList<FieldUse> UnknownFields { get; private set; } = [];

    /// <summary>
    /// Every place a value of a declared choice type is written, its declaration included, in file order. A place
    /// whose word is a value of several types is there once for each. An inline choice's type is <c>string</c>.
    /// </summary>
    public IReadOnlyList<ValueUse> Values { get; private set; } = [];

    /// <summary>The places that have a word that isn't known to be a value of any choice.</summary>
    public IReadOnlyList<ValueUse> UnknownValues { get; private set; } = [];

    /// <summary>The choice values in generated restext previews, as <see cref="Previews"/> has the fields.</summary>
    public IReadOnlyList<ValueUse> ValuePreviews { get; private set; } = [];

    /// <summary>Where values of one choice type are stored in or compared with another that shares a word with it.</summary>
    public IReadOnlyList<ChoiceMeeting> Meetings { get; private set; } = [];

    /// <summary>The fields in generated restext previews: copies in comments of what <see cref="Fields"/> has in restext.</summary>
    public IReadOnlyList<FieldUse> Previews { get; private set; } = [];

    /// <summary>
    /// Reads <paramref name="module"/>, or gives null when a declaration is invalid, so nothing says which
    /// type a field belongs to.
    /// </summary>
    /// <param name="module">The module.</param>
    /// <param name="modules">Modules that may be the asset packs it depends on, whose variables it can use.</param>
    public static TypeNames? Find(ModuleSource module, IReadOnlyList<ModuleSource> modules)
    {
        var dependencies = Dependencies(module);
        if (new ModuleCheckContext(module, [.. modules.Where(m => dependencies.Contains(m.Id))]).Declarations is not { } declared)
        {
            return null;
        }

        var names = new TypeNames(module, declared);
        names.Read();
        return names;
    }

    private void Read()
    {
        foreach (var file in _module.Files.Values)
        {
            var role = FileRoles.Of(file.Path);
            if (role is FileRole.Passage or FileRole.Variables or FileRole.Manifest)
            {
                foreach (var root in Documents(file.Text))
                {
                    Read(file, role, root);
                }
            }
        }

        // Text no passage uses, such as a leftover draft, still names the fields of session variables.
        foreach (var value in _restext.Where(r => !_read.Contains(r.Key)))
        {
            Typer().Template(value.Text, Site(value), shown: false);
        }

        var found = _uses.All.Concat(_declaredFields).ToList();
        Fields = [.. found.Where(u => u.Type is not null).OrderBy(u => u.Place.Path, StringComparer.Ordinal).ThenBy(u => u.Place.Start).ThenBy(u => u.Type, StringComparer.Ordinal)];
        var known = Fields.Select(u => u.Place).ToHashSet();
        UnknownFields = [.. found.Where(u => u.Type is null && !known.Contains(u.Place))];
        Previews = [.. InPreviews(Fields, f => f.Place, f => f.Field.Length, (f, place) => f with { Place = place })];

        Values = [.. _uses.Words.SelectMany(w => w.Types.Select(t => new ValueUse(t, w.Word, w.Place))).Concat(_declaredValues)
            .OrderBy(u => u.Place.Path, StringComparer.Ordinal).ThenBy(u => u.Place.Start).ThenBy(u => u.Type, StringComparer.Ordinal)];
        UnknownValues = [.. _uses.Words.Where(w => w.Types.Count == 0).Select(w => new ValueUse(null, w.Word, w.Place))];
        ValuePreviews = [.. InPreviews(Values, v => v.Place, v => v.Word.Length, (v, place) => v with { Place = place })];
        Meetings = [.. _uses.Meetings];
    }

    private void Read(SourceFile file, FileRole role, YamlMappingNode root)
    {
        if (role == FileRole.Passage)
        {
            new TypedWalker(root, _declared, Declared, node => Site(file, node), Restext, _uses).Walk();
            return;
        }

        foreach (var scalar in YamlValues.Walk(root, role))
        {
            var node = scalar.Node;
            switch (scalar.Role)
            {
                case ScalarRole.Template:
                    Typer().Template(node.Value ?? "", Site(file, node), shown: false);
                    break;
                case ScalarRole.TypeName:
                    _types.Add(new TypeUse(node.Value ?? "", IsKey(root, node), Site(file, node).Locate(0)!.Value));
                    break;
                case ScalarRole.ChoiceValue when scalar.Owner is { } type:
                    _declaredValues.Add(new ValueUse(type, node.Value ?? "", Site(file, node).Locate(0)!.Value));
                    break;
                case ScalarRole.FieldDeclaration:
                    _declaredFields.Add(new FieldUse(scalar.Owner, node.Value ?? "", Site(file, node).Locate(0)!.Value));
                    break;
            }
        }
    }

    private static bool IsKey(YamlMappingNode root, YamlScalarNode name) =>
        root.Children.TryGetValue(new YamlScalarNode("types"), out var types) && types is YamlMappingNode map && map.Children.Keys.Any(k => ReferenceEquals(k, name));

    private ExpressionTyper Typer() => new(_declared, Declared, _ => null, Restext, _uses);

    private IReadOnlyList<Shape>? Declared(string name) => _declared.Variables.TryGetValue(name, out var type) ? [Shape.Of(type)] : null;

    private IEnumerable<(string, ValueSite)> Restext(string key, ValueSite reference)
    {
        _read.Add(key);
        return _restextByKey[key].Select(value => (value.Text, Site(value)));
    }

    private static ValueSite Site(RestextValue value) => new((_, _) => { }, i => new SourcePlace(value.Path, value.Offset(i)));

    private static ValueSite Site(SourceFile file, YamlScalarNode node)
    {
        var offsets = ScalarOffsets.Map(file.Text, node);
        return new((_, _) => { }, i => offsets is null
            ? new SourcePlace(file.Path, (int)node.Start.Index + i, IsExact: false)
            : new SourcePlace(file.Path, offsets[i]));
    }

    private static IEnumerable<RestextValue> RestextFileValues(SourceFile file) =>
        RestextLine().Matches(file.Text).Select(m => new RestextValue(m.Groups["key"].Value, m.Groups["value"].Value, file.Path, i => m.Groups["value"].Index + i));

    private static IEnumerable<RestextValue> DraftValues(SourceFile file)
    {
        try
        {
            return JsonStrings.Find(file.Text).Where(s => !s.IsName && s.Path is ["strings", _])
                .Select(s => new RestextValue(s.Path[1], s.Value, file.Path, i => s.Offsets[i]));
        }
        catch (FormatException)
        {
            return []; // Reported when variables are looked for.
        }
    }

    // A preview says which line of a restext file it copies, and is cut short when that's long.
    private IEnumerable<T> InPreviews<T>(IReadOnlyList<T> uses, Func<T, SourcePlace> placeOf, Func<T, int> lengthOf, Func<T, SourcePlace, T> at)
    {
        // Only the restext lines that have a use are worth finding.
        var byLine = new Dictionary<(string Path, int Line), List<T>>();
        foreach (var file in uses.Where(u => FileRoles.Of(placeOf(u).Path) == FileRole.Restext).GroupBy(u => placeOf(u).Path))
        {
            var text = _module.Files[file.Key].Text;
            foreach (var line in file.GroupBy(u => ModuleScanner.LineOf(text, placeOf(u).Start)))
            {
                byLine[(file.Key, line.Key)] = [.. line];
            }
        }

        if (byLine.Count == 0)
        {
            yield break;
        }

        foreach (var file in _module.Files.Values.Where(f => FileRoles.Of(f.Path) is FileRole.Passage or FileRole.Variables))
        {
            foreach (Match preview in Preview().Matches(file.Text))
            {
                var path = preview.Groups["file"].Value;
                var text = preview.Groups["text"];
                foreach (var use in byLine.GetValueOrDefault((path, int.Parse(preview.Groups["line"].Value))) ?? [])
                {
                    var restext = _module.Files[path].Text;
                    var start = placeOf(use).Start;
                    var value = restext.IndexOf('=', restext.LastIndexOf('\n', start) + 1) + 1;
                    var length = start - value + lengthOf(use);
                    if (length <= text.Length && string.CompareOrdinal(restext, value, file.Text, text.Index, length) == 0)
                    {
                        yield return at(use, new SourcePlace(file.Path, text.Index + start - value));
                    }
                }
            }
        }
    }

    private static HashSet<string> Dependencies(ModuleSource module)
    {
        var manifest = module.Files.TryGetValue("manifest.yaml", out var file) ? Documents(file.Text).FirstOrDefault() : null;
        var ids = manifest is not null && manifest.Children.TryGetValue(new YamlScalarNode("dependencies"), out var list) && list is YamlSequenceNode entries
            ? entries.Children.OfType<YamlMappingNode>().Select(d => d.Children.TryGetValue(new YamlScalarNode("id"), out var id) ? (id as YamlScalarNode)?.Value : null)
            : [];
        return ids.OfType<string>().ToHashSet(StringComparer.Ordinal);
    }

    // A file that isn't valid YAML is reported when variables are looked for.
    private static List<YamlMappingNode> Documents(string text)
    {
        try
        {
            return [.. ModuleScanner.Documents(text).OfType<YamlMappingNode>()];
        }
        catch (YamlException)
        {
            return [];
        }
    }

    [GeneratedRegex(@"^(?<key>[^#=\r\n][^=\r\n]*)=(?<value>[^\r\n]*)", RegexOptions.Multiline)]
    private static partial Regex RestextLine();

    [GeneratedRegex(@"#[ \t]*(?:\.\./)*(?<file>[^\s:]+\.restext):(?<line>\d{1,9})[ \t]*\|[ \t]*""(?<text>[^\r\n]*)")]
    private static partial Regex Preview();
}

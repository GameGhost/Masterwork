using System.Text.RegularExpressions;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Renames;

/// <summary>A rename map file that isn't shaped like one.</summary>
public sealed class RenameMapFormatException(string message) : Exception(message);

/// <summary>
/// One batch of renames from old restext keys, variables, passage IDs, declared types, their fields and values, and
/// text maps to new names, and of keys, variables, passages and text maps to delete (see <c>docs/renames.md</c>). All but
/// variables and passages are renamed the same way in every module. A variable or passage is either renamed the same way everywhere or
/// given a new name per module id, never both.
/// </summary>
public sealed partial class RenameMap
{
    private const string FieldList = "'keys:', 'variables:', 'passages:', 'types:', 'fields:', 'values:' and 'textMaps:'";

    private static readonly IReadOnlyDictionary<string, string> NoNames = new Dictionary<string, string>();
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> NoNested = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    private RenameMap(string source) => Source = source;

    /// <summary>Where the map came from, for messages.</summary>
    public string Source { get; }

    /// <summary>Old restext key to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> Keys { get; private init; } = NoNames;

    /// <summary>Old variable name to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; private init; } = NoNames;

    /// <summary>Old variable name to its new name in each module, by module id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ModuleVariables { get; private init; } = NoNested;

    /// <summary>Old passage ID to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> Passages { get; private init; } = NoNames;

    /// <summary>Old passage ID to its new one in each module, by module id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ModulePassages { get; private init; } = NoNested;

    /// <summary>Old type name to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> Types { get; private init; } = NoNames;

    /// <summary>Old field name to new for each record type, by the type's old name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Fields { get; private init; } = NoNested;

    /// <summary>Old value to new for each choice type, by the type's old name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Values { get; private init; } = NoNested;

    /// <summary>Old text map name to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> TextMaps { get; private init; } = NoNames;

    /// <summary>Whether the map renames anything that's told apart by the declared types: types, fields or values.</summary>
    internal bool NeedsTypes => Types.Count + Fields.Count + Values.Count > 0;

    /// <summary>The names the map deletes.</summary>
    public IReadOnlyList<DeletedName> Deletions { get; private init; } = [];

    /// <summary>The new name of a type.</summary>
    internal string Type(string name) => Types.GetValueOrDefault(name, name);

    /// <summary>The new name of a field of the type <paramref name="type"/>, given by its old name.</summary>
    internal string Field(string type, string field) => Fields.TryGetValue(type, out var fields) ? fields.GetValueOrDefault(field, field) : field;

    /// <summary>The new form of a value of the choice type <paramref name="type"/>, given by its old name.</summary>
    internal string Value(string type, string value) => Values.TryGetValue(type, out var values) ? values.GetValueOrDefault(value, value) : value;

    /// <summary>Reads the map file at <paramref name="path"/>.</summary>
    /// <exception cref="RenameMapFormatException">The file isn't shaped like a rename map.</exception>
    public static RenameMap Load(string path) => Parse(File.ReadAllText(path), Path.GetFileName(path));

    /// <summary>The map file at <paramref name="path"/>, or every <c>*.yaml</c> map in the directory there, in name order.</summary>
    /// <exception cref="FileNotFoundException">There's no file or directory at <paramref name="path"/>.</exception>
    /// <exception cref="RenameMapFormatException">A file isn't shaped like a rename map.</exception>
    public static IReadOnlyList<RenameMap> LoadAll(string path)
    {
        if (Directory.Exists(path))
        {
            return Directory.EnumerateFiles(path, "*.yaml").Order(StringComparer.Ordinal).Select(Load).ToList();
        }

        return File.Exists(path) ? [Load(path)] : throw new FileNotFoundException($"No rename map at {path}.");
    }

    /// <summary>Reads a rename map from YAML text.</summary>
    /// <exception cref="RenameMapFormatException">The text isn't shaped like a rename map.</exception>
    public static RenameMap Parse(string yaml, string source)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(yaml));
        }
        catch (YamlException ex)
        {
            throw new RenameMapFormatException($"{source}: {ex.Message}");
        }

        if (stream.Documents.Count == 0)
        {
            return new RenameMap(source);
        }

        if (stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            throw new RenameMapFormatException($"{source}: expected a mapping with {FieldList}.");
        }

        var keys = Empty();
        var types = Empty();
        var textMaps = Empty();
        var variables = new ScopedNames(DeletedKind.Variable);
        var passages = new ScopedNames(DeletedKind.Passage);
        var fields = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var values = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var deletions = new List<DeletedName>();
        foreach (var (fieldNode, value) in root.Children)
        {
            var field = Scalar(fieldNode, source);
            if (field is not ("keys" or "variables" or "passages" or "types" or "fields" or "values" or "textMaps"))
            {
                throw new RenameMapFormatException($"{source}:{fieldNode.Start.Line}: unknown field '{field}'; a rename map has {FieldList}.");
            }

            if (value is YamlScalarNode { Value: null or "" })
            {
                continue;
            }

            if (value is not YamlMappingNode entries)
            {
                throw new RenameMapFormatException($"{source}:{value.Start.Line}: '{field}:' must be a mapping of old name to new.");
            }

            foreach (var (oldNode, newNode) in entries.Children)
            {
                if (field == "fields")
                {
                    var (type, name) = FieldName(oldNode, source);
                    Entry(fields, type)[name] = Name(newNode, source);
                    continue;
                }

                if (field == "values")
                {
                    var (choice, word) = ValueName(oldNode, source);
                    Entry(values, choice)[word] = Name(newNode, source);
                    continue;
                }

                // A passage ID written before the naming convention can hold anything, such as a space.
                var old = field == "passages" ? Scalar(oldNode, source) : Name(oldNode, source);
                switch (field, newNode)
                {
                    case ("keys", YamlScalarNode) when IsNull(newNode):
                        deletions.Add(new DeletedName(DeletedKind.Key, old, ModuleId: null));
                        break;
                    case ("keys", YamlScalarNode):
                        keys[old] = Name(newNode, source);
                        break;
                    case ("textMaps", YamlScalarNode) when IsNull(newNode):
                        deletions.Add(new DeletedName(DeletedKind.TextMap, old, ModuleId: null));
                        break;
                    case ("textMaps", YamlScalarNode):
                        textMaps[old] = Name(newNode, source);
                        break;
                    case ("types", YamlScalarNode):
                        types[old] = Name(newNode, source);
                        break;
                    case ("variables", YamlScalarNode or YamlMappingNode):
                        variables.Add(old, newNode, source, deletions);
                        break;
                    case ("passages", YamlScalarNode or YamlMappingNode):
                        passages.Add(old, newNode, source, deletions);
                        break;
                    default:
                        throw new RenameMapFormatException(
                            $"{source}:{newNode.Start.Line}: '{old}' must map to a new name" +
                            (field is "variables" or "passages" ? ", or to a mapping of module id to new name." : "."));
                }
            }
        }

        return new RenameMap(source)
        {
            Keys = keys,
            Variables = variables.Flat,
            ModuleVariables = Nested(variables.PerModule),
            Passages = passages.Flat,
            ModulePassages = Nested(passages.PerModule),
            Types = types,
            Fields = Nested(fields),
            Values = Nested(values),
            TextMaps = textMaps,
            Deletions = deletions,
        };
    }

    /// <summary>
    /// The renames for one module: every flat variable entry, and each per-module entry's name for
    /// <paramref name="moduleId"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> VariablesFor(string moduleId) => For(moduleId, Variables, ModuleVariables);

    /// <summary>
    /// The passage renames for one module: every flat entry, and each per-module entry's ID for
    /// <paramref name="moduleId"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> PassagesFor(string moduleId) => For(moduleId, Passages, ModulePassages);

    /// <summary>The names of one kind that the map deletes from the module <paramref name="moduleId"/>.</summary>
    public IReadOnlySet<string> DeletedFrom(string moduleId, DeletedKind kind) =>
        Deletions.Where(d => d.Kind == kind && (d.ModuleId is null || d.ModuleId == moduleId)).Select(d => d.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The map read backwards, from each new name to its old one. What the map deletes is gone, so it
    /// isn't part of the inverse.
    /// </summary>
    /// <exception cref="InvalidOperationException">The map has problems (<see cref="Validate"/>), so it can't be read backwards.</exception>
    public RenameMap Inverse()
    {
        if (Validate().Count > 0)
        {
            throw new InvalidOperationException($"{Source} can't be inverted until its problems are fixed.");
        }

        return new RenameMap($"{Source} (inverted)")
        {
            Keys = Swap(Keys),
            Variables = Swap(Variables),
            ModuleVariables = SwapNested(ModuleVariables),
            Passages = Swap(Passages),
            ModulePassages = SwapNested(ModulePassages),
            Types = Swap(Types),
            Fields = Fields.ToDictionary(kv => Type(kv.Key), kv => (IReadOnlyDictionary<string, string>)Swap(kv.Value), StringComparer.Ordinal),
            Values = Values.ToDictionary(kv => Type(kv.Key), kv => (IReadOnlyDictionary<string, string>)Swap(kv.Value), StringComparer.Ordinal),
            TextMaps = Swap(TextMaps),
        };
    }

    /// <summary>
    /// The problems that reject the map whatever modules it's applied to: two old names sharing a new
    /// one, a renamed variable that starts with <c>_</c>, and a built-in type's name. (Collisions with names a module already
    /// uses, per-module entries missing a module, and deleted names still used are found by <see cref="Renamer.Plan"/>.)
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        problems.AddRange(SharedNewNames(Keys, "keys"));
        problems.AddRange(SharedNewNames(Types, "types"));
        foreach (var (type, fields) in Fields)
        {
            problems.AddRange(SharedNewNames(fields, $"fields of {type}"));
        }

        foreach (var (type, values) in Values)
        {
            problems.AddRange(SharedNewNames(values, $"values of {type}"));
            problems.AddRange(values.Keys.Where(Keys.ContainsKey).Select(v => $"'{v}' is both a key and a value of '{type}', and a key is replaced as a whole token everywhere."));
        }

        problems.AddRange(SharedNewNames(TextMaps, "textMaps"));
        problems.AddRange(Types.SelectMany(t => new[] { t.Key, t.Value }).Where(n => VarKindText.TryParse(n, out _)).Distinct(StringComparer.Ordinal)
            .Select(n => $"'{n}' is a built-in type, whose name can't change or be given to another."));
        problems.AddRange(SharedNewNames(Variables, ModuleVariables, "variables"));
        problems.AddRange(SharedNewNames(Passages, ModulePassages, "passages"));

        foreach (var (old, name) in Variables.Concat(ModuleVariables.SelectMany(m => m.Value.Values.Select(n => KeyValuePair.Create(m.Key, n)))))
        {
            if (GeneratedLetPrefix().Match(old) is { Success: true } generated)
            {
                if (!name.StartsWith(generated.Value, StringComparison.Ordinal))
                {
                    problems.Add($"Variable '{old}' is a generated let and must keep its '{generated.Value}' prefix, but becomes '{name}'.");
                }
            }
            else if (old.StartsWith('_'))
            {
                problems.Add($"Variable '{old}' starts with '_', which marks a name the tools rely on; it can't be renamed.");
            }
        }

        return problems;
    }

    // Variables or passages: each entry one new name, or one per module id, and either may be a deletion.
    private sealed class ScopedNames(DeletedKind kind)
    {
        public Dictionary<string, string> Flat { get; } = Empty();

        // An entry whose every module deletes the name is kept here, empty, so a module it leaves out is still noticed.
        public Dictionary<string, Dictionary<string, string>> PerModule { get; } = new(StringComparer.Ordinal);

        public void Add(string old, YamlNode value, string source, List<DeletedName> deletions)
        {
            if (value is not YamlMappingNode perModule)
            {
                Add(Flat, old, old, value, moduleId: null, source, deletions);
                return;
            }

            var names = Entry(PerModule, old);
            foreach (var (moduleNode, name) in perModule.Children)
            {
                var moduleId = Scalar(moduleNode, source);
                Add(names, moduleId, old, name, moduleId, source, deletions);
            }
        }

        private void Add(Dictionary<string, string> names, string entry, string old, YamlNode name, string? moduleId, string source, List<DeletedName> deletions)
        {
            if (IsNull(name))
            {
                deletions.Add(new DeletedName(kind, old, moduleId));
            }
            else
            {
                names[entry] = Name(name, source);
            }
        }
    }

    private static Dictionary<string, string> For(string moduleId, IReadOnlyDictionary<string, string> flat, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> perModule)
    {
        var result = new Dictionary<string, string>(flat, StringComparer.Ordinal);
        foreach (var (old, byModule) in perModule)
        {
            if (byModule.TryGetValue(moduleId, out var name))
            {
                result[old] = name;
            }
        }

        return result;
    }

    private static IEnumerable<string> SharedNewNames(IReadOnlyDictionary<string, string> flat, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> perModule, string what)
    {
        foreach (var problem in SharedNewNames(flat, what))
        {
            yield return problem;
        }

        foreach (var moduleId in perModule.Values.SelectMany(m => m.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var entries = perModule
                .Where(kv => kv.Value.ContainsKey(moduleId))
                .ToDictionary(kv => kv.Key, kv => kv.Value[moduleId], StringComparer.Ordinal);
            foreach (var problem in SharedNewNames(entries, $"{what} for {moduleId}"))
            {
                yield return problem;
            }

            foreach (var (old, name) in entries)
            {
                if (flat.FirstOrDefault(v => v.Value == name).Key is { } flatOld)
                {
                    yield return $"{char.ToUpperInvariant(what[0])}{what[1..]} '{flatOld}' and '{old}' (in {moduleId}) both become '{name}'.";
                }
            }
        }
    }

    private static IEnumerable<string> SharedNewNames(IReadOnlyDictionary<string, string> entries, string what) =>
        entries.GroupBy(kv => kv.Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"In {what}, {string.Join(", ", g.Select(kv => $"'{kv.Key}'").Order(StringComparer.Ordinal))} all become '{g.Key}'.");

    // "Old: ~", or YAML's other spelling of it. An entry with nothing after the colon is more likely unfinished.
    private static bool IsNull(YamlNode node) => node is YamlScalarNode { Style: ScalarStyle.Plain, Value: "~" or "null" };

    private static string Scalar(YamlNode node, string source) =>
        node is YamlScalarNode { Value: { Length: > 0 } value }
            ? value
            : throw new RenameMapFormatException($"{source}:{node.Start.Line}: expected a name.");

    private static string Name(YamlNode node, string source)
    {
        var name = Scalar(node, source);
        return NamePattern().IsMatch(name)
            ? name
            : throw new RenameMapFormatException($"{source}:{node.Start.Line}: '{name}' isn't a name (letters, digits and '_', not starting with a digit).");
    }

    // A field's old name, given with its type's: villager.name.
    private static (string Type, string Field) FieldName(YamlNode node, string source)
    {
        var name = Scalar(node, source);
        return name.Split('.') is [var type, var field] && NamePattern().IsMatch(type) && NamePattern().IsMatch(field)
            ? (type, field)
            : throw new RenameMapFormatException($"{source}:{node.Start.Line}: '{name}' isn't a field's name, which is given as type.field.");
    }

    // A choice's old value, given with its type's name: season.spring. A value written before the naming convention can
    // hold anything, such as a space.
    private static (string Type, string Value) ValueName(YamlNode node, string source)
    {
        var name = Scalar(node, source);
        return name.Split('.', 2) is [var type, { Length: > 0 } value] && NamePattern().IsMatch(type)
            ? (type, value)
            : throw new RenameMapFormatException($"{source}:{node.Start.Line}: '{name}' isn't a choice's value, which is given as type.value.");
    }

    private static Dictionary<string, string> Entry(Dictionary<string, Dictionary<string, string>> map, string key)
    {
        if (!map.TryGetValue(key, out var entry))
        {
            map[key] = entry = Empty();
        }

        return entry;
    }

    private static Dictionary<string, IReadOnlyDictionary<string, string>> Nested(Dictionary<string, Dictionary<string, string>> map) =>
        map.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, string>)kv.Value, StringComparer.Ordinal);

    private static Dictionary<string, string> Swap(IReadOnlyDictionary<string, string> map) =>
        map.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);

    private static Dictionary<string, IReadOnlyDictionary<string, string>> SwapNested(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> map)
    {
        var swapped = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (old, byModule) in map)
        {
            foreach (var (moduleId, name) in byModule)
            {
                Entry(swapped, name)[moduleId] = old;
            }
        }

        return Nested(swapped);
    }

    private static Dictionary<string, string> Empty() => new(StringComparer.Ordinal);

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^_(rnd|rpl)_")]
    private static partial Regex GeneratedLetPrefix();
}

using Masterwork.Engine;
using Masterwork.Engine.Session;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.PassageTests;

/// <summary>A value in a passage test that can't be read as what it's for.</summary>
internal sealed class TestValueException(string message) : Exception(message);

/// <summary>
/// Reads the values of a passage test. A mapping gives some of a record's fields or a map's entries and
/// leaves the rest as they are, so the same reading sets a value and checks one: a value matches when
/// writing the expected one over it changes nothing.
/// </summary>
internal sealed class TestValues(LoadedModule module)
{
    private const string RestextPrefix = "restext://";

    /// <summary>The value every variable starts with.</summary>
    public IReadOnlyDictionary<string, StoryValue> StartingValues { get; } =
        module.Variables.ToDictionary(v => v.Key, v => Engine.StartingValues.Default(v.Value), StringComparer.Ordinal);

    /// <summary>The values a <c>vars:</c> gives variables to start with. A field or entry it leaves out has its default.</summary>
    /// <exception cref="TestValueException">A variable isn't declared, or its value doesn't fit it.</exception>
    public IReadOnlyDictionary<string, StoryValue> Given(YamlMappingNode? vars)
    {
        var given = new Dictionary<string, StoryValue>(StringComparer.Ordinal);
        foreach (var (nameNode, value) in vars?.Children ?? Enumerable.Empty<KeyValuePair<YamlNode, YamlNode>>())
        {
            var name = nameNode.ToString();
            given[name] = WithName(name, () => Read(value, Declared(name), StartingValues[name]));
        }

        return given;
    }

    /// <summary>Reads a variable's value, naming the variable in any error.</summary>
    public static StoryValue WithName(string variable, Func<StoryValue> read)
    {
        try
        {
            return read();
        }
        catch (TestValueException ex) when (!ex.Message.StartsWith(variable, StringComparison.Ordinal))
        {
            throw new TestValueException($"{variable}: {ex.Message}");
        }
    }

    /// <summary>The declaration of a variable a test names.</summary>
    /// <exception cref="TestValueException">The module declares no such variable.</exception>
    public VarDef Declared(string variable) =>
        module.Variables.GetValueOrDefault(variable) ?? throw new TestValueException($"{variable} isn't a declared variable");

    /// <summary>The module's text for a key in this locale, its placeholders unexpanded.</summary>
    /// <exception cref="TestValueException">The module has no such key.</exception>
    public string Restext(string key) =>
        module.Locale.GetValueOrDefault(key) ?? throw new TestValueException($"{key} isn't a restext key of this module");

    /// <summary>A scalar's text, a <c>restext://Key</c> looked up in this locale.</summary>
    public string Text(YamlScalarNode scalar) =>
        scalar.Value is { } text && text.StartsWith(RestextPrefix, StringComparison.Ordinal) ? Restext(text[RestextPrefix.Length..]) : scalar.Value ?? "";

    /// <summary>Whether <paramref name="actual"/> has everything <paramref name="expected"/> gives.</summary>
    /// <param name="type">The declared type, or <see langword="null"/> where there's none, as for a loop variable.</param>
    public bool Matches(YamlNode expected, VarDef? type, StoryValue actual) => StoryValue.ValueEquals(Read(expected, type, actual), actual);

    /// <summary>The value <paramref name="node"/> gives.</summary>
    /// <param name="node">The value as written.</param>
    /// <param name="type">The declared type, or <see langword="null"/> where there's none.</param>
    /// <param name="over">The value whose fields and entries stay where the node gives none.</param>
    /// <exception cref="TestValueException">The node doesn't fit the type.</exception>
    public StoryValue Read(YamlNode node, VarDef? type, StoryValue? over) => (node, type?.VarType) switch
    {
        (YamlScalarNode scalar, null) => Natural(scalar),
        (YamlScalarNode scalar, VarKind.Integer) => long.TryParse(scalar.Value, out var number)
            ? StoryValue.Of(number)
            : throw new TestValueException($"'{scalar.Value}' isn't a whole number"),
        (YamlScalarNode scalar, VarKind.Boolean) => bool.TryParse(scalar.Value, out var flag)
            ? StoryValue.Of(flag)
            : throw new TestValueException($"'{scalar.Value}' isn't true or false"),
        (YamlScalarNode scalar, VarKind.String) => Choice(Text(scalar), type!),
        (YamlSequenceNode list, null or VarKind.Array or VarKind.StringArray or VarKind.IntArray or VarKind.BooleanArray or VarKind.RecordArray) =>
            Items(list, type?.ItemType, over),
        (YamlMappingNode map, VarKind.Map) => Entries(map, type!, over),
        (YamlMappingNode map, null or VarKind.Record) => Fields(map, type, over),
        _ => throw new TestValueException($"{Describe(node)} doesn't fit its type, {type!.TypeName ?? type.VarType.ToYaml()}"),
    };

    /// <summary>
    /// The single values in <paramref name="values"/>, each with the path of what it's for:
    /// <c>names: { left: 'Ada' }</c> gives <c>names["left"]</c>.
    /// </summary>
    /// <exception cref="TestValueException">A name isn't declared.</exception>
    public IEnumerable<(string Path, YamlScalarNode Value)> Leaves(YamlMappingNode values) =>
        values.Children.SelectMany(kv => Leaves(new VariablePath(kv.Key.ToString(), []), Declared(kv.Key.ToString()), kv.Value));

    private static IEnumerable<(string Path, YamlScalarNode Value)> Leaves(VariablePath path, VarDef? type, YamlNode node)
    {
        VariablePath Into(VariablePath.Step step) => path with { Steps = [.. path.Steps, step] };
        return node switch
        {
            YamlScalarNode scalar => [(path.ToString(), scalar)],
            YamlSequenceNode list => list.Children.SelectMany((item, i) =>
                Leaves(Into(new VariablePath.Index(StoryValue.Of((long)i), FromEnd: false)), type?.ItemType, item)),
            YamlMappingNode map => map.Children.SelectMany(kv => type?.VarType == VarKind.Map
                ? Leaves(Into(new VariablePath.Index(StoryValue.Of(kv.Key.ToString()), FromEnd: false)), type.ItemType, kv.Value)
                : Leaves(Into(new VariablePath.Field(kv.Key.ToString())), type?.Fields?.GetValueOrDefault(kv.Key.ToString()), kv.Value)),
            _ => [],
        };
    }

    // As a switch case reads its match: only an unquoted number or flag is one.
    private StoryValue Natural(YamlScalarNode scalar) =>
        scalar.Style == ScalarStyle.Plain && long.TryParse(scalar.Value, out var number) ? StoryValue.Of(number)
        : scalar.Style == ScalarStyle.Plain && bool.TryParse(scalar.Value, out var flag) ? StoryValue.Of(flag)
        : StoryValue.Of(Text(scalar));

    private static StoryValue Choice(string value, VarDef type) =>
        type.Values is null || value.Length == 0 || type.Values.Contains(value)
            ? StoryValue.Of(value)
            : throw new TestValueException($"'{value}' isn't one of its values: {string.Join(", ", type.Values)}");

    private StoryValue Items(YamlSequenceNode list, VarDef? itemType, StoryValue? over)
    {
        var present = (over as StoryValue.ArrayVal)?.Items ?? [];
        return StoryValue.Of(list.Children
            .Select((item, i) => Read(item, itemType, i < present.Count ? present[i] : itemType is null ? null : Engine.StartingValues.Default(itemType)))
            .ToList());
    }

    private StoryValue Entries(YamlMappingNode map, VarDef type, StoryValue? over)
    {
        var present = over as StoryValue.MapVal ?? (StoryValue.MapVal)Engine.StartingValues.Default(type);
        var entries = new Dictionary<string, StoryValue>(present.Entries, StringComparer.Ordinal);
        foreach (var (keyNode, value) in map.Children)
        {
            var key = keyNode.ToString();
            entries[key] = entries.TryGetValue(key, out var entry)
                ? Read(value, type.ItemType, entry)
                : throw new TestValueException($"the map has no entry '{key}'; its keys are {string.Join(", ", entries.Keys)}");
        }

        return present with { Entries = entries };
    }

    private StoryValue.RecordVal Fields(YamlMappingNode map, VarDef? type, StoryValue? over)
    {
        var present = over as StoryValue.RecordVal ?? (type is null ? null : Engine.StartingValues.Default(type) as StoryValue.RecordVal);
        var fields = new Dictionary<string, StoryValue>(present?.Properties ?? new Dictionary<string, StoryValue>(), StringComparer.Ordinal);
        foreach (var (nameNode, value) in map.Children)
        {
            var name = nameNode.ToString();
            VarDef? fieldType = null;
            if (type?.Fields is { } declared && !declared.TryGetValue(name, out fieldType))
            {
                throw new TestValueException($"the record has no field '{name}'; its fields are {string.Join(", ", declared.Keys)}");
            }

            fields[name] = Read(value, fieldType, fields.GetValueOrDefault(name));
        }

        return new StoryValue.RecordVal(fields);
    }

    private static string Describe(YamlNode node) => node switch
    {
        YamlScalarNode scalar => $"'{scalar.Value}'",
        YamlSequenceNode => "a list",
        _ => "a mapping",
    };
}

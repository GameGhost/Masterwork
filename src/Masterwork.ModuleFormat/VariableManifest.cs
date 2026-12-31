using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <summary>
/// <inheritdoc cref="IVariableManifest"/> Each entry under <c>variables:</c> is normally a bare
/// <c>name: type</c> line, and the variable starts at its type's own default (see
/// <see cref="VarDef.Default"/>). The expanded <c>name: {type: ..., default: ...}</c> form sets another
/// starting value, inline <c>values:</c>, or an array's or map's <c>itemType</c>/<c>keyType</c>.
/// <c>types:</c> names choice types (<c>values:</c>) and record types (<c>fields:</c>), and <c>textMaps:</c>
/// declares text maps (<see cref="TextMapDef"/>). The format is specified in <c>docs/mws-format-latest.md</c> §2.
///
/// <c>standard_variables:</c> is a legacy-compat read path only — the extractor no longer
/// generates it (every discovered variable, including nameA-E, townname, players, etc., now gets
/// a real inferred type in <c>variables:</c> instead). It's still parsed here so
/// <c>_variables.yaml</c> files from modules not yet re-extracted since that change keep loading:
/// those bare names carry no type of their own, so the engine applies a fixed typing rule —
/// <c>players</c> is <c>int</c>, every other standard variable is <c>string</c> — which was always
/// a guess, not something derived from the source.
/// </summary>
public sealed class VariableManifest : IVariableManifest
{
    private readonly ILogger<VariableManifest> _logger;

    /// <summary>Creates a manifest parser that discards log output.</summary>
    public VariableManifest() : this(NullLogger<VariableManifest>.Instance)
    {
    }

    /// <summary>Creates a manifest parser that logs through <paramref name="logger"/>.</summary>
    public VariableManifest(ILogger<VariableManifest> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    public ModuleDeclarations Parse(IReadOnlyList<string> yamlTexts, ModuleWarnings? warnings = null)
    {
        var ctx = new YamlParseContext(warnings, "variable declarations", _logger);
        var roots = yamlTexts.Select(LoadRoot).ToList();
        var types = ParseTypes(roots, ctx);
        var result = new Dictionary<string, VarDef>(StringComparer.Ordinal);

        foreach (var root in roots)
        {
            // Legacy compat: modules extracted before the extractor stopped special-casing these
            // names may still have a populated standard_variables: list. Re-extracting a module
            // (or hand-writing a fresh _variables.yaml) makes this an empty list — see the class
            // doc comment above.
            foreach (var name in root.GetStringList("standard_variables", ctx))
            {
                result[name] = new VarDef
                {
                    Name = name,
                    VarType = name == "players" ? VarKind.Integer : VarKind.String,
                    IsStandard = true,
                };
            }

            foreach (var (name, node) in Entries(root.GetMapping("variables", ctx)))
            {
                result[name] = ParseDeclaration(name, $"variable '{name}'", node, types, ctx);
            }

            root.WarnUnmatchedFields(ctx, "variable file", "standard_variables", "types", "variables", "textMaps");
        }

        var textMaps = ParseTextMaps(roots, types, result, ctx);
        _logger.LogDebug("Parsed variable manifest: {Count} variables, {TypeCount} types, {TextMapCount} text maps", result.Count, types.Count, textMaps.Count);
        return new ModuleDeclarations(result, textMaps);
    }

    private static YamlMappingNode LoadRoot(string yamlText)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yamlText));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static IEnumerable<(string Name, YamlNode Node)> Entries(YamlMappingNode? map) =>
        map?.Children.Select(c => (c.Key is YamlScalarNode { Value: { } name } ? name : "", c.Value)) ?? [];

    // ── types: ───────────────────────────────────────────────────────────────

    // Choice types come first, since a record's fields may use one declared after it. Records are flat,
    // so a field never needs another record type.
    private static Dictionary<string, VarDef> ParseTypes(List<YamlMappingNode> roots, YamlParseContext ctx)
    {
        var declared = new Dictionary<string, YamlMappingNode>(StringComparer.Ordinal);
        if (roots.Select(r => r.TryGet("types")).FirstOrDefault(t => t is not (null or YamlMappingNode)) is { } misshapen)
        {
            throw Invalid(ctx, "'types'", $"expected a mapping but found a {YamlNodeExtensions.DescribeKind(misshapen)}");
        }

        foreach (var (name, node) in roots.SelectMany(r => Entries(r.GetMapping("types", ctx))))
        {
            var label = $"type '{name}'";
            if (name.Length == 0 || VarKindText.TryParse(name, out _))
            {
                throw Invalid(ctx, label, "a built-in type's name can't name a type");
            }

            if (node is not YamlMappingNode map || map.TryGet("values") is null == map.TryGet("fields") is null)
            {
                throw Invalid(ctx, label, "expected a mapping with either 'values' or 'fields'");
            }

            map.WarnUnmatchedFields(ctx, label, "values", "fields");
            declared[name] = map;
        }

        var types = new Dictionary<string, VarDef>(StringComparer.Ordinal);
        foreach (var (name, map) in declared)
        {
            types[name] = map.TryGet("values") is { } values
                ? new VarDef { Name = name, TypeName = name, VarType = VarKind.String, Values = ParseValues($"type '{name}'", values, ctx) }
                : new VarDef { Name = name, TypeName = name, VarType = VarKind.Record };
        }

        foreach (var (name, map) in declared.Where(d => types[d.Key].VarType == VarKind.Record))
        {
            types[name].Fields = ParseFields(name, map.TryGet("fields")!, types, ctx);
        }

        return types;
    }

    private static List<string> ParseValues(string label, YamlNode node, YamlParseContext ctx)
    {
        var values = (node as YamlSequenceNode)?.Children.Select(c => (c as YamlScalarNode)?.Value).ToList();
        if (values is not { Count: > 0 } || values.Any(string.IsNullOrEmpty))
        {
            throw Invalid(ctx, label, "'values' must be a list of one or more words, none of them empty");
        }

        if (values.GroupBy(v => v, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw Invalid(ctx, label, $"'values' lists '{repeated.Key}' twice");
        }

        return values!;
    }

    private static Dictionary<string, VarDef> ParseFields(
        string typeName, YamlNode node, Dictionary<string, VarDef> types, YamlParseContext ctx)
    {
        if (node is not YamlMappingNode { Children.Count: > 0 } map)
        {
            throw Invalid(ctx, $"type '{typeName}'", "'fields' must be a mapping of one or more field names to types");
        }

        var fields = new Dictionary<string, VarDef>(StringComparer.Ordinal);
        foreach (var (name, fieldNode) in Entries(map))
        {
            var label = $"field '{typeName}.{name}'";
            var field = ParseDeclaration(name, label, fieldNode, types, ctx);
            if ((field.ItemType ?? field).VarType == VarKind.Record)
            {
                throw Invalid(ctx, label, "a record can't hold another record");
            }

            fields[name] = field;
        }

        return fields;
    }

    // ── Declarations ─────────────────────────────────────────────────────────

    // A variable or a record field: a type name, or a mapping with a 'type'.
    private static VarDef ParseDeclaration(
        string name, string label, YamlNode node, Dictionary<string, VarDef> types, YamlParseContext ctx)
    {
        var map = node as YamlMappingNode;
        if (map is null && node is not YamlScalarNode)
        {
            throw Invalid(ctx, label, $"expected a type name or a mapping but found a {YamlNodeExtensions.DescribeKind(node)}");
        }

        var type = map is null ? ResolveType(label, "type", node, types, ctx) : TypeField(label, map, "type", types, ctx);
        var def = new VarDef
        {
            Name = name, TypeName = type.TypeName, VarType = type.VarType, Values = type.Values, Fields = type.Fields, ItemType = type.ItemType,
        };

        if (map?.TryGet("values") is { } values)
        {
            if (type.VarType != VarKind.String || type.Values is not null)
            {
                throw Invalid(ctx, label, "'values' needs the type 'string'");
            }

            def.Values = ParseValues(label, values, ctx);
        }

        if (def.VarType is VarKind.Array or VarKind.Map)
        {
            def.ItemType = TypeField(label, map, "itemType", types, ctx);
            if (def.ItemType.ItemType is not null || def.ItemType.VarType is VarKind.Array or VarKind.Map)
            {
                throw Invalid(ctx, label, $"'itemType' can't be an array or a map, but is '{def.ItemType.Name}'");
            }
        }
        else if (map?.TryGet("itemType") is not null)
        {
            throw Invalid(ctx, label, "'itemType' needs the type 'array' or 'map'");
        }

        if (def.VarType == VarKind.Map)
        {
            def.KeyType = TypeField(label, map, "keyType", types, ctx);
            if (def.KeyType.Values is null)
            {
                throw Invalid(ctx, label, $"'keyType' must be a declared type with 'values', but is '{def.KeyType.Name}'");
            }
        }
        else if (map?.TryGet("keyType") is not null)
        {
            throw Invalid(ctx, label, "'keyType' needs the type 'map'");
        }

        if (map?.TryGet("default") is { } defaultNode)
        {
            def.Default = ParseDefault(label, defaultNode, def, ctx);
        }

        map?.WarnUnmatchedFields(ctx, label, "type", "default", "values", "itemType", "keyType");
        return def;
    }

    private static VarDef TypeField(
        string label, YamlMappingNode? map, string field, Dictionary<string, VarDef> types, YamlParseContext ctx) =>
        map?.TryGet(field) is { } node
            ? ResolveType(label, field, node, types, ctx)
            : throw Invalid(ctx, label, $"missing required field '{field}'");

    private static VarDef ResolveType(
        string label, string field, YamlNode node, Dictionary<string, VarDef> types, YamlParseContext ctx)
    {
        if (node is not YamlScalarNode { Value: { } typeName })
        {
            throw Invalid(ctx, label, $"'{field}' must be a type name but is a {YamlNodeExtensions.DescribeKind(node)}");
        }

        if (VarKindText.TryParse(typeName, out var kind))
        {
            return new VarDef { Name = typeName, TypeName = typeName, VarType = kind, ItemType = OldArrayItemType(kind) };
        }

        return types.TryGetValue(typeName, out var type)
            ? type
            : throw Invalid(ctx, label, $"'{field}' names an unknown type '{typeName}'");
    }

    // The old array names say their item type in the name.
    private static VarDef? OldArrayItemType(VarKind kind) => kind switch
    {
        VarKind.StringArray => new VarDef { Name = "string", TypeName = "string", VarType = VarKind.String },
        VarKind.IntArray => new VarDef { Name = "int", TypeName = "int", VarType = VarKind.Integer },
        VarKind.BooleanArray => new VarDef { Name = "bool", TypeName = "bool", VarType = VarKind.Boolean },
        VarKind.RecordArray => new VarDef { Name = "record", TypeName = "record", VarType = VarKind.Record },
        _ => null,
    };

    // ── textMaps: ────────────────────────────────────────────────────────────

    private static Dictionary<string, TextMapDef> ParseTextMaps(
        List<YamlMappingNode> roots, Dictionary<string, VarDef> types, Dictionary<string, VarDef> variables, YamlParseContext ctx)
    {
        if (roots.Select(r => r.TryGet("textMaps")).FirstOrDefault(t => t is not (null or YamlMappingNode)) is { } misshapen)
        {
            throw Invalid(ctx, "'textMaps'", $"expected a mapping but found a {YamlNodeExtensions.DescribeKind(misshapen)}");
        }

        var declared = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var (name, node) in roots.SelectMany(r => Entries(r.GetMapping("textMaps", ctx))))
        {
            declared[name] = node;
        }

        return declared.ToDictionary(d => d.Key, d => ParseTextMap(d.Key, d.Value, types, variables, ctx), StringComparer.Ordinal);
    }

    private static TextMapDef ParseTextMap(
        string name, YamlNode node, Dictionary<string, VarDef> types, Dictionary<string, VarDef> variables, YamlParseContext ctx)
    {
        var label = $"text map '{name}'";
        if (node is not YamlMappingNode map)
        {
            throw Invalid(ctx, label, $"expected a mapping but found a {YamlNodeExtensions.DescribeKind(node)}");
        }

        if (variables.Keys.FirstOrDefault(v => string.Equals(v, name, StringComparison.OrdinalIgnoreCase)) is { } variable)
        {
            throw Invalid(ctx, label, $"the session variable '{variable}' has the same name");
        }

        var keyType = TypeField(label, map, "keyType", types, ctx);
        if (keyType.Values is null && keyType.VarType is not (VarKind.Integer or VarKind.Boolean))
        {
            throw Invalid(ctx, label, $"'keyType' must be 'int', 'bool' or a declared type with 'values', but is '{keyType.Name}'");
        }

        if (map.TryGet("values") is not YamlMappingNode { Children.Count: > 0 } values)
        {
            throw Invalid(ctx, label, "'values' must be a mapping of one or more keys to their texts");
        }

        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (written, text) in Entries(values))
        {
            if (!TextMapDef.TryParseKey(keyType, written, out var key))
            {
                var expected = keyType.Values is { } words ? $"one of {string.Join(", ", words)}"
                    : keyType.VarType == VarKind.Integer ? "an integer" : "'true' or 'false'";
                throw Invalid(ctx, label, $"a key must be {expected} but is '{written}'");
            }

            if (!texts.TryAdd(key, ParseText(label, $"the text for '{written}'", text, ctx)))
            {
                throw Invalid(ctx, label, $"'values' gives the key '{key}' twice");
            }
        }

        map.WarnUnmatchedFields(ctx, label, "keyType", "values", "default");
        return new TextMapDef
        {
            Name = name,
            KeyType = keyType,
            Texts = texts,
            Default = map.TryGet("default") is { } fallback ? ParseText(label, "'default'", fallback, ctx) : null,
        };
    }

    private static string ParseText(string label, string what, YamlNode node, YamlParseContext ctx) =>
        node is YamlScalarNode text
            ? text.Value ?? ""
            : throw Invalid(ctx, label, $"{what} must be a text value but is a {YamlNodeExtensions.DescribeKind(node)}");

    // ── default: ─────────────────────────────────────────────────────────────

    private static object ParseDefault(string label, YamlNode node, VarDef def, YamlParseContext ctx) =>
        def.ItemType is not { } itemType ? ParseScalarDefault(label, node, def, ctx)
        : def.VarType == VarKind.Map ? ParseScalarDefault(label, node, itemType, ctx)
        : ParseListDefault(label, node, itemType, ctx);

    private static List<object> ParseListDefault(string label, YamlNode node, VarDef itemType, YamlParseContext ctx) =>
        node is YamlSequenceNode list
            ? list.Children.Select(item => ParseScalarDefault(label, item, itemType, ctx)).ToList()
            : throw Invalid(ctx, label, "an array's 'default' must be a list");

    private static object ParseScalarDefault(string label, YamlNode node, VarDef type, YamlParseContext ctx)
    {
        if (type.VarType == VarKind.Record)
        {
            throw Invalid(ctx, label, "a record can't be given in 'default'; it starts with its fields' defaults");
        }

        if (node is not YamlScalarNode { Value: { } text })
        {
            throw Invalid(ctx, label, $"'default' must be a single value but is a {YamlNodeExtensions.DescribeKind(node)}");
        }

        return type.VarType switch
        {
            VarKind.Integer => long.TryParse(text, out var number) ? number : throw Invalid(ctx, label, $"'default' must be an integer but is '{text}'"),
            VarKind.Boolean => bool.TryParse(text, out var flag) ? flag : throw Invalid(ctx, label, $"'default' must be 'true' or 'false' but is '{text}'"),
            _ when type.Values is { } values && !values.Contains(text) =>
                throw Invalid(ctx, label, $"'default' must be one of {string.Join(", ", values)} but is '{text}'"),
            _ => text,
        };
    }

    private static MwsParseException Invalid(YamlParseContext ctx, string label, string problem) =>
        new($"{ctx.Source}: {label}: {problem}");
}

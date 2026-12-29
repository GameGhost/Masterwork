using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Names;

/// <summary>What a YAML scalar holds, which decides how names are found in it.</summary>
internal enum ScalarRole
{
    /// <summary>A mapping key naming a field.</summary>
    FieldName,

    /// <summary>A value with no names in it: a type, id, style and so on.</summary>
    Opaque,

    /// <summary>A whole value that names a passage: its own <c>passage_id:</c>, a <c>target:</c> that isn't computed, the manifest's <c>entry:</c> and so on.</summary>
    PassageId,

    /// <summary>A whole value that names a variable: <c>var:</c> or a <c>lets:</c> entry.</summary>
    VariableName,

    /// <summary>A mapping key that declares a variable, under <c>variables:</c> in a variables file.</summary>
    Declaration,

    /// <summary>An expression field: <c>expr</c>, <c>if</c>, <c>on</c> or <c>in</c>.</summary>
    Expression,

    /// <summary>A <c>${…}</c> value, whose content after the first two characters is an expression.</summary>
    WrappedExpression,

    /// <summary>A <c>match:</c> pattern, which may name a record field (<c>hearts: >=3</c>).</summary>
    Pattern,

    /// <summary>A type's name in a variables file: its declaration under <c>types:</c>, or a <c>type</c>, <c>itemType</c> or <c>keyType</c>.</summary>
    TypeName,

    /// <summary>A mapping key that declares a record type's field, under its <c>fields:</c>.</summary>
    FieldDeclaration,

    /// <summary>Display text, whose <c>{…}</c> placeholders are expressions.</summary>
    Template,
}

/// <summary>A YAML scalar and what it holds.</summary>
internal readonly record struct ClassifiedScalar(YamlScalarNode Node, ScalarRole Role)
{
    /// <summary>For a <see cref="ScalarRole.FieldDeclaration"/>, the type the field belongs to.</summary>
    public string? Owner { get; init; }

    /// <summary>In a passage, the field it's the value of.</summary>
    public string? Field { get; init; }

    /// <summary>
    /// Whether the whole value is a word that content stores or compares, as a string literal in an expression is, so
    /// it can be a passage's ID: a <c>match:</c> pattern, an input option's value or a variable's default.
    /// </summary>
    public bool IsWord { get; init; }
}

/// <summary>Every scalar of a module YAML document, in document order, with what it holds.</summary>
internal static class YamlValues
{
    private static readonly HashSet<string> ExpressionFields = ["expr", "if", "on", "in"];
    private static readonly HashSet<string> NameFields = ["var", "lets"];
    private static readonly HashSet<string> OpaqueFields =
        ["type", "format", "passage_id", "layout_id", "layout", "style", "tags", "id", "align", "check_progress"];
    private static readonly HashSet<string> PassageFields = ["passage_id", "target", "check_progress"];
    private static readonly HashSet<string> TestPassageFields = ["start", "passage", "target"];
    private static readonly HashSet<string> TestValueFields = ["vars", "draws", "input", "with"];
    private static readonly HashSet<string> TypeFields = ["type", "itemType", "keyType"];
    private static readonly HashSet<string> SaveMetadataTemplates = ["label", "value"];

    public static IEnumerable<ClassifiedScalar> Walk(YamlNode root, FileRole role) => role switch
    {
        FileRole.Passage => Passage(root, field: null),
        FileRole.Variables => Fields(root, (field, value) => (field, value) switch
        {
            ("variables", YamlMappingNode declarations) => Declarations(declarations, ScalarRole.Declaration),
            ("types", YamlMappingNode types) => Types(types),
            _ => All(value, ScalarRole.Opaque),
        }),
        FileRole.Manifest => Fields(root, (field, value) => field switch
        {
            "save_metadata" => SaveMetadata(value),
            "entry" => All(value, ScalarRole.PassageId),
            _ => All(value, ScalarRole.Opaque),
        }),
        FileRole.PassageTest => PassageTest(root, field: null),
        FileRole.Project => Project(root),
        _ => All(root, ScalarRole.Opaque),
    };

    /// <summary>Whether a value of this role can hold a variable name.</summary>
    public static bool HoldsNames(ScalarRole role) => role is ScalarRole.VariableName or ScalarRole.Declaration or ScalarRole.Expression or ScalarRole.WrappedExpression or ScalarRole.Template;

    // The value: of an input's option is given its list's field, "options", which tells it from the text of a text node.
    private static IEnumerable<ClassifiedScalar> Passage(YamlNode node, string? field)
    {
        switch (node)
        {
            case YamlMappingNode map:
                foreach (var (key, value) in map.Children)
                {
                    foreach (var scalar in Key(key))
                    {
                        yield return scalar;
                    }

                    foreach (var scalar in Passage(value, (key as YamlScalarNode)?.Value is var name && field == "options" && name == "value" ? "options" : name))
                    {
                        yield return scalar;
                    }
                }

                break;
            case YamlSequenceNode sequence:
                foreach (var scalar in sequence.Children.SelectMany(child => Passage(child, field)))
                {
                    yield return scalar;
                }

                break;
            case YamlScalarNode scalar:
                yield return new ClassifiedScalar(scalar, NamesPassage(PassageFields, field, scalar) ? ScalarRole.PassageId : PassageRole(field, scalar.Value ?? ""))
                {
                    Field = field,
                    IsWord = field is "match" or "options",
                };
                break;
        }
    }

    /// <summary>What a scalar of a passage or layout holds, from the field it is the value of.</summary>
    public static ScalarRole PassageRole(string? field, string value) =>
        field is null || OpaqueFields.Contains(field) ? ScalarRole.Opaque
        : field == "match" ? ScalarRole.Pattern
        : NameFields.Contains(field) ? ScalarRole.VariableName
        : ExpressionFields.Contains(field) ? ScalarRole.Expression
        : value.StartsWith("${", StringComparison.Ordinal) && value.EndsWith('}') ? ScalarRole.WrappedExpression
        : ScalarRole.Template;

    // Variables or a type's fields: each a name and its type, which is a type's name or a mapping with one.
    private static IEnumerable<ClassifiedScalar> Declarations(YamlMappingNode declarations, ScalarRole role, string? owner = null) =>
        declarations.Children.SelectMany(kv => Name(kv.Key, role, owner).Concat(kv.Value is YamlScalarNode type
            ? [new ClassifiedScalar(type, ScalarRole.TypeName)]
            : Fields(kv.Value, (field, value) => All(value, TypeFields.Contains(field) ? ScalarRole.TypeName : ScalarRole.Opaque).Select(s => s with { IsWord = field == "default" && s.Role == ScalarRole.Opaque }))));

    private static IEnumerable<ClassifiedScalar> Types(YamlMappingNode types) =>
        types.Children.SelectMany(kv => Name(kv.Key, ScalarRole.TypeName).Concat(Fields(kv.Value, (field, value) => field == "fields" && value is YamlMappingNode fields
            ? Declarations(fields, ScalarRole.FieldDeclaration, (kv.Key as YamlScalarNode)?.Value)
            : All(value, ScalarRole.Opaque))));

    private static IEnumerable<ClassifiedScalar> Name(YamlNode key, ScalarRole role, string? owner = null) =>
        key is YamlScalarNode name ? [new ClassifiedScalar(name, role) { Owner = owner }] : [];

    // save_metadata's label and value are interpolated, in each locale of a localized list too.
    private static IEnumerable<ClassifiedScalar> SaveMetadata(YamlNode node) => node switch
    {
        YamlSequenceNode items => items.Children.SelectMany(SaveMetadata),
        YamlMappingNode item => Fields(item, (field, value) =>
            All(value, SaveMetadataTemplates.Contains(field) ? ScalarRole.Template : ScalarRole.Opaque)),
        _ => All(node, ScalarRole.Opaque),
    };

    // A test's vars:, draws:, input: and with: hold values under names of the module's own, which may be called anything.
    private static IEnumerable<ClassifiedScalar> PassageTest(YamlNode node, string? field) => node switch
    {
        _ when field is not null && TestValueFields.Contains(field) => All(node, ScalarRole.Opaque).Select(s => s with { IsWord = s.Role == ScalarRole.Opaque }),
        YamlMappingNode map => map.Children.SelectMany(kv => Key(kv.Key).Concat(PassageTest(kv.Value, (kv.Key as YamlScalarNode)?.Value))),
        YamlSequenceNode sequence => sequence.Children.SelectMany(child => PassageTest(child, field)),
        YamlScalarNode scalar => [new ClassifiedScalar(scalar, NamesPassage(TestPassageFields, field, scalar) ? ScalarRole.PassageId : ScalarRole.Opaque)],
        _ => [],
    };

    private static IEnumerable<ClassifiedScalar> Project(YamlNode node) => node switch
    {
        YamlSequenceNode sequence => sequence.Children.SelectMany(Project),
        _ => Fields(node, (field, value) => field == "literals" ? All(value, ScalarRole.Opaque).Select(s => s with { IsWord = true }) : Project(value)),
    };

    // A computed target is an expression, which names passages only in its string literals.
    private static bool NamesPassage(HashSet<string> fields, string? field, YamlScalarNode scalar) =>
        field is not null && fields.Contains(field) && scalar.Value is { Length: > 0 } value && !value.Contains('{');

    private static IEnumerable<ClassifiedScalar> Fields(YamlNode node, Func<string, YamlNode, IEnumerable<ClassifiedScalar>> value)
    {
        if (node is not YamlMappingNode map)
        {
            return All(node, ScalarRole.Opaque);
        }

        return map.Children.SelectMany(kv => Key(kv.Key).Concat(value((kv.Key as YamlScalarNode)?.Value ?? "", kv.Value)));
    }

    private static IEnumerable<ClassifiedScalar> All(YamlNode node, ScalarRole role) => node switch
    {
        YamlMappingNode map => map.Children.SelectMany(kv => Key(kv.Key).Concat(All(kv.Value, role))),
        YamlSequenceNode sequence => sequence.Children.SelectMany(child => All(child, role)),
        YamlScalarNode scalar => [new ClassifiedScalar(scalar, role)],
        _ => [],
    };

    private static IEnumerable<ClassifiedScalar> Key(YamlNode key) =>
        key is YamlScalarNode scalar ? [new ClassifiedScalar(scalar, ScalarRole.FieldName)] : All(key, ScalarRole.Opaque);
}

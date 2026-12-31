using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>What a name in a module's variable files declares.</summary>
internal enum DeclaredNameKind
{
    /// <summary>A session variable.</summary>
    Variable,

    /// <summary>A type.</summary>
    Type,

    /// <summary>A record type's field.</summary>
    Field,

    /// <summary>One of a choice's values, of a declared type or of a variable's own.</summary>
    Value,

    /// <summary>A text map.</summary>
    TextMap,
}

/// <summary>A name a module declares, and where.</summary>
/// <param name="Name">The name; for a field, only its own part.</param>
/// <param name="Owner">For a field, its type; for a value, its type, variable or field; otherwise null.</param>
/// <param name="Type">For a variable or field, the scalar that names its type.</param>
internal sealed record DeclaredName(DeclaredNameKind Kind, string Name, string? Owner, string File, int Line, YamlScalarNode? Type = null);

/// <summary>The names a module's own <c>_variables.yaml</c> and <c>variables/</c> declare. Asset packs' aren't the module's.</summary>
internal static class DeclaredNames
{
    public static IEnumerable<DeclaredName> Of(ModuleCheckContext module)
    {
        foreach (var document in module.Documents.Where(d => d.Kind == DocumentKind.Variables))
        {
            foreach (var name in Types(document).Concat(Declarations(document, Child(document.Root, "variables"), DeclaredNameKind.Variable, null)))
            {
                yield return name;
            }

            foreach (var (key, _) in Entries(Child(document.Root, "textMaps")))
            {
                yield return At(document, DeclaredNameKind.TextMap, key, null);
            }

            // The legacy form: bare names, still loaded by the app.
            foreach (var name in Scalars(Child(document.Root, "standard_variables")))
            {
                yield return At(document, DeclaredNameKind.Variable, name, null);
            }
        }
    }

    private static IEnumerable<DeclaredName> Types(ModuleDocument document)
    {
        foreach (var (key, value) in Entries(Child(document.Root, "types")))
        {
            yield return At(document, DeclaredNameKind.Type, key, null);
            if (value is YamlMappingNode type)
            {
                foreach (var name in Values(document, type, key.Value!).Concat(Declarations(document, Child(type, "fields"), DeclaredNameKind.Field, key.Value)))
                {
                    yield return name;
                }
            }
        }
    }

    private static IEnumerable<DeclaredName> Declarations(ModuleDocument document, YamlNode? declarations, DeclaredNameKind kind, string? owner)
    {
        foreach (var (key, value) in Entries(declarations))
        {
            var map = value as YamlMappingNode;
            yield return At(document, kind, key, owner, (map is null ? value : Child(map, "type")) as YamlScalarNode);
            foreach (var name in map is null ? [] : Values(document, map, key.Value!))
            {
                yield return name;
            }
        }
    }

    private static IEnumerable<DeclaredName> Values(ModuleDocument document, YamlMappingNode map, string owner) =>
        Scalars(Child(map, "values")).Select(v => At(document, DeclaredNameKind.Value, v, owner));

    private static DeclaredName At(ModuleDocument document, DeclaredNameKind kind, YamlScalarNode name, string? owner, YamlScalarNode? type = null) =>
        new(kind, name.Value!, owner, document.File, (int)name.Start.Line, type);

    private static IEnumerable<(YamlScalarNode Key, YamlNode Value)> Entries(YamlNode? node) =>
        (node as YamlMappingNode)?.Children.Where(c => c.Key is YamlScalarNode { Value.Length: > 0 }).Select(c => ((YamlScalarNode)c.Key, c.Value)) ?? [];

    private static IEnumerable<YamlScalarNode> Scalars(YamlNode? node) =>
        (node as YamlSequenceNode)?.Children.OfType<YamlScalarNode>().Where(s => s.Value is { Length: > 0 }) ?? [];

    private static YamlNode? Child(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;
}

using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.PassageTests;

/// <summary>
/// Reads a file of <c>format:</c> and one list, kept with a module's source: passage tests, or the
/// passages to capture. Every mistake is an <see cref="InvalidDataException"/> starting with the file and line.
/// </summary>
/// <param name="path">The file, relative to the module.</param>
internal class ListFileReader(string path)
{
    public InvalidDataException Error(YamlNode at, string message) => new($"{path}:{at.Start.Line}: {message}");

    /// <summary>The items of <paramref name="list"/>, in a file that has nothing but it and <paramref name="format"/>.</summary>
    public IReadOnlyList<YamlNode> Items(string text, string what, string format, string list)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"{path}:{ex.Start.Line}: isn't valid YAML: {ex.Message}", ex);
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            throw new InvalidDataException($"{path}:1: must be a YAML mapping starting with format: '{format}'.");
        }

        var found = Text(root, "format");
        if (found != format)
        {
            throw Error(root, found is null ? $"has no format: '{format}'." : $"has format '{found}'; this version of the tools reads '{format}'.");
        }

        AllowOnly(root, what, "format", list);
        return List(root, list).ToList();
    }

    /// <summary>Requires every item's name to be its own.</summary>
    public void RequireUniqueNames(string what, IEnumerable<(string Name, int Line)> items)
    {
        if (items.GroupBy(i => i.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new InvalidDataException($"{path}:{repeated.Last().Line}: another {what} in this file is named '{repeated.Key}' too.");
        }
    }

    public void AllowOnly(YamlMappingNode map, string what, params string[] fields)
    {
        if (map.Children.Keys.FirstOrDefault(k => !fields.Contains(k.ToString())) is { } unknown)
        {
            throw Error(unknown, $"{what} has no field '{unknown}'; its fields are {string.Join(", ", fields)}.");
        }
    }

    public string? Text(YamlMappingNode map, string field) => Child(map, field) switch
    {
        null => null,
        YamlScalarNode { Value: { Length: > 0 } value } => value,
        var other => throw Error(other, $"{field}: must be a text."),
    };

    public IEnumerable<YamlNode> List(YamlMappingNode map, string field) => Child(map, field) switch
    {
        null => [],
        YamlSequenceNode list => list.Children,
        var other => throw Error(other, $"{field}: must be a list."),
    };

    public YamlMappingNode? OptionalMapping(YamlMappingNode map, string field) =>
        Child(map, field) is { } value ? Mapping(value, $"{field}:") : null;

    public YamlMappingNode Mapping(YamlNode node, string what) =>
        node as YamlMappingNode ?? throw Error(node, $"{what} must be a mapping.");

    public static int Line(YamlNode node) => (int)node.Start.Line;

    public static YamlNode? Child(YamlMappingNode map, string field) =>
        map.Children.TryGetValue(new YamlScalarNode(field), out var value) ? value : null;
}

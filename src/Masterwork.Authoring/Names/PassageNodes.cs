using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Names;

/// <summary>Reads the node tree of a passage or layout from its YAML, which keeps each value's line.</summary>
internal static class PassageNodes
{
    /// <summary>The fields that hold a passage's or layout's own nodes, a layout's regions in the order they render.</summary>
    internal static readonly string[] RootLists = ["nodes", "header", "footer", "before_content", "after_content"];

    /// <summary>The value of a field, or null when it's missing.</summary>
    public static YamlNode? Child(YamlMappingNode map, string field) =>
        map.Children.TryGetValue(new YamlScalarNode(field), out var value) ? value : null;

    /// <summary>A field's value when it's a scalar.</summary>
    public static YamlScalarNode? Scalar(YamlMappingNode map, string field) => Child(map, field) as YamlScalarNode;

    /// <summary>A node's <c>type:</c>.</summary>
    public static string? Type(YamlMappingNode node) => Scalar(node, "type")?.Value;

    /// <summary>The mappings in a field that holds a list.</summary>
    public static IReadOnlyList<YamlMappingNode> List(YamlMappingNode map, string field) =>
        (Child(map, field) as YamlSequenceNode)?.Children.OfType<YamlMappingNode>().ToList() ?? [];

    /// <summary>
    /// The patterns in a <c>match:</c>, as the engine tests them: an unquoted true or false is a bool there, which
    /// matches as 1 or 0.
    /// </summary>
    public static IEnumerable<(YamlScalarNode Node, string Pattern)> Patterns(YamlNode? match) => match switch
    {
        YamlScalarNode { Style: ScalarStyle.Plain } flag when bool.TryParse(flag.Value, out var value) => [(flag, value ? "1" : "0")],
        YamlScalarNode pattern => [(pattern, pattern.Value ?? "")],
        YamlSequenceNode list => list.Children.SelectMany(Patterns),
        _ => [],
    };

    /// <summary>A passage's or layout's own node lists.</summary>
    public static IEnumerable<IReadOnlyList<YamlMappingNode>> Roots(YamlMappingNode root) =>
        RootLists.Select(field => List(root, field)).Where(list => list.Count > 0);

    /// <summary>Every node of a passage or layout, each before those inside it.</summary>
    public static IEnumerable<YamlMappingNode> All(YamlMappingNode root) => Roots(root).SelectMany(All);

    /// <summary>Every node of a list, each before those inside it.</summary>
    public static IEnumerable<YamlMappingNode> All(IReadOnlyList<YamlMappingNode> nodes) =>
        nodes.SelectMany(node => Inside(node).SelectMany(All).Prepend(node));

    /// <summary>The branches of a <c>conditional</c>: its own <c>if:</c> and <c>then:</c> in the flat form, else its <c>conditions:</c>.</summary>
    public static IReadOnlyList<YamlMappingNode> Branches(YamlMappingNode conditional) =>
        Child(conditional, "if") is null ? List(conditional, "conditions") : [conditional];

    /// <summary>
    /// Whether running a node list always reaches a <c>goto</c>, whatever its conditions are. A loop may
    /// have no turns, so it never counts.
    /// </summary>
    public static bool AlwaysLeaves(IReadOnlyList<YamlMappingNode> nodes) => nodes.Any(node => Type(node) switch
    {
        "goto" => true,
        "conditional" => AlwaysLeaves(List(node, "else")) && Branches(node).All(b => AlwaysLeaves(List(b, "then"))),
        "switch" => AlwaysLeaves(List(node, "default")) && List(node, "cases").All(c => AlwaysLeaves(List(c, "nodes"))),
        _ => false,
    });

    /// <summary>The node lists directly inside a node.</summary>
    public static IEnumerable<IReadOnlyList<YamlMappingNode>> Inside(YamlMappingNode node) => Type(node) switch
    {
        "section" => [List(node, "content")],
        "link" => [List(node, "onclick")],
        "popup" => [List(node, "header"), List(node, "content"), List(node, "onclose")],
        "conditional" => [.. Branches(node).Select(b => List(b, "then")), List(node, "else")],
        "switch" => [.. List(node, "cases").Select(c => List(c, "nodes")), List(node, "default")],
        "foreach" => [List(node, "do")],
        _ => [],
    };
}

using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Names;

/// <summary>The fields of a passage or layout that players read.</summary>
internal static class DisplayFields
{
    /// <summary>The fields of a passage's header that players read.</summary>
    public static IEnumerable<YamlScalarNode> OfHeader(YamlMappingNode root) =>
        Present(Scalar(root, "title"), Scalar(root, "subtitle"), Child(root, "location") is YamlMappingNode location ? Scalar(location, "name") : null);

    /// <summary>The fields of one node that players read, leaving out those of the nodes inside it.</summary>
    public static IEnumerable<YamlScalarNode> OfNode(YamlMappingNode node) => Type(node) switch
    {
        "text" => Present(Scalar(node, "value")),
        "link" => Present(Scalar(node, "label"), TimelineLabel(node)),
        "popup" => Present(Scalar(node, "label"), Scalar(node, "okay"), Scalar(node, "cancel"), TimelineLabel(node)),
        "goto" => Present(TimelineLabel(node)),
        "input" => Present([Scalar(node, "label"), .. List(node, "options").Select(o => Scalar(o, "label"))]),
        "section" or "image" or "audio_track" => Present(Scalar(node, "title")),
        "checkpoint" => Present(Scalar(node, "display")),
        _ => [],
    };

    /// <summary>The <c>snapshot:</c> of a link, popup or goto when it's a label rather than true or false.</summary>
    public static YamlScalarNode? TimelineLabel(YamlMappingNode node) =>
        Scalar(node, "snapshot") is { Value: { } value } label && !bool.TryParse(value, out _) ? label : null;

    private static IEnumerable<YamlScalarNode> Present(params YamlScalarNode?[] fields) => fields.OfType<YamlScalarNode>();
}

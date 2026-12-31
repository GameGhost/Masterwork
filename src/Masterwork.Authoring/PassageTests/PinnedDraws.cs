using Masterwork.Authoring.Traces;
using Masterwork.Engine;
using Masterwork.Engine.Session;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.PassageTests;

/// <summary>
/// The draws a passage test pins, by seed key. A pin gives either one result, for every draw with that
/// key, or a list of them, one per draw, the last also for any draw after it.
/// </summary>
internal sealed class PinnedDraws(YamlMappingNode? pins, TestValues values) : IDrawSource
{
    private readonly HashSet<string> _drawn = new(StringComparer.Ordinal);

    /// <summary>The pinned seed keys nothing has drawn with.</summary>
    public IEnumerable<YamlNode> NeverDrawn => pins?.Children.Keys.Where(k => !_drawn.Contains(k.ToString())) ?? [];

    /// <inheritdoc/>
    public long? RandBetween(long min, long max, string seedKey, int occurrence)
    {
        if (Pin(seedKey) is not { } pin)
        {
            return null;
        }

        var result = pin is YamlSequenceNode results ? ForDraw(results, occurrence) : pin;
        return result is YamlScalarNode { Value: { } text } && long.TryParse(text, out var number)
            ? number
            : throw new StoryEvalException($"The draw '{seedKey}' gives a number, but it's pinned to {Written(result)}");
    }

    /// <inheritdoc/>
    public IReadOnlyList<StoryValue>? Shuffled(IReadOnlyList<StoryValue> items, string seedKey, int occurrence)
    {
        if (Pin(seedKey) is not { } pin)
        {
            return null;
        }

        var result = pin is YamlSequenceNode { Children: [YamlSequenceNode, ..] } results ? ForDraw(results, occurrence) : pin;
        if (result is not YamlSequenceNode order)
        {
            throw new StoryEvalException($"The draw '{seedKey}' gives an order, but it's pinned to {Written(result)}");
        }

        var left = items.ToList();
        var ordered = new List<StoryValue>();
        foreach (var node in order.Children)
        {
            var index = left.FindIndex(item => values.Matches(node, type: null, item));
            if (index < 0)
            {
                throw new StoryEvalException($"The draw '{seedKey}' is pinned to an order with {Written(node)}, which isn't among its items still to place: {Listed(left)}");
            }

            ordered.Add(left[index]);
            left.RemoveAt(index);
        }

        return left.Count == 0
            ? ordered
            : throw new StoryEvalException($"The draw '{seedKey}' is pinned to an order that leaves out {Listed(left)}");
    }

    private YamlNode? Pin(string seedKey)
    {
        if (pins is null || !pins.Children.TryGetValue(new YamlScalarNode(seedKey), out var pin))
        {
            return null;
        }

        _drawn.Add(seedKey);
        return pin;
    }

    private static YamlNode ForDraw(YamlSequenceNode results, int occurrence) => results.Children[Math.Min(occurrence, results.Children.Count - 1)];

    private static string Written(YamlNode node) => node is YamlScalarNode scalar ? $"'{scalar.Value}'" : node.ToString();

    private static string Listed(IEnumerable<StoryValue> items) => string.Join(", ", items.Select(i => PlayerView.Value(i, null, NameTranslation.None)));
}

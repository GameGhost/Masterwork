using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Joins;

/// <summary>
/// Follows every path through a passage or layout as it renders in one locale, and reports where two pieces
/// of text join badly on any of them.
/// </summary>
/// <remarks>
/// Paths that know the same and have reached the same text are followed as one, and what nothing later reads
/// is forgotten, so the number followed stays small. Past <see cref="Limit"/> they're merged, which can
/// add paths that can't happen, and loses text held by a variable that only some of them set.
/// </remarks>
/// <param name="reader">Reads the locale's expressions and text.</param>
/// <param name="restext">A restext key's text in the locale, or null when it has none.</param>
/// <param name="setBy">The variables that including a passage can set, by its target, or null when that isn't known.</param>
/// <param name="report">Called with each broken join, once for each path that reaches it.</param>
internal sealed partial class JoinWalker(PathReader reader, Func<string, string?> restext, Func<string, IReadOnlySet<string>?> setBy, Action<BrokenJoin> report)
{
    private const int Limit = 4000;

    private readonly Dictionary<YamlNode, IReadOnlySet<string>> _names = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _naming = new(StringComparer.Ordinal);

    // Whether what a click runs is being followed. It shows only the timeline labels of its gotos.
    private bool _acting;

    // The paths that go one way at a condition, given the paths that reach it.
    private delegate IEnumerable<PathState> Condition(bool outcome, PathState state);

    private sealed record Arm(Condition Condition, IReadOnlyList<YamlMappingNode> Nodes);

    public void Walk(YamlMappingNode root)
    {
        // A passage's title and subtitle are filled in after its nodes, so they see every let.
        var header = DisplayFields.OfHeader(root).ToList();
        var read = header.SelectMany(NamesIn).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<PathState> ends = [PathState.Start];
        foreach (var nodes in Roots(root))
        {
            ends = Run(nodes, [PathState.Start], read);
        }

        header.ForEach(field => Alone(field, ends));
    }

    // Follows the paths through a node list. `later` is what's read after it.
    private IReadOnlyList<PathState> Run(IReadOnlyList<YamlMappingNode> nodes, IReadOnlyList<PathState> states, IReadOnlySet<string> later)
    {
        // What's shown before a goto runs is never seen.
        if (!_acting && AlwaysLeaves(nodes))
        {
            return [];
        }

        var reads = new IReadOnlySet<string>[nodes.Count];
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            reads[i] = later;
            later = later.Union(NamesIn(nodes[i])).ToHashSet(StringComparer.Ordinal);
        }

        for (var i = 0; i < nodes.Count && states.Count > 0; i++)
        {
            var read = reads[i];
            states = Distinct(Step(nodes[i], states, read).Select(s => s.Keep(read)));
        }

        return states;
    }

    private IEnumerable<PathState> Step(YamlMappingNode node, IReadOnlyList<PathState> states, IReadOnlySet<string> later)
    {
        switch (Type(node))
        {
            case "text" when IsInline(node, "default") && Child(node, "align") is null:
                return Show(Scalar(node, "value"), states);

            case "link":
                Act(node, "onclick", Distinct(states.Select(NewLine)));
                return Label(node, IsInline(node, "link"), states);

            case "let" or "assign":
                return states.SelectMany(s => Set(node, s));

            case "conditional":
                return Choose(states, [.. Branches(node).Select(b => new Arm(If(Scalar(b, "if")?.Value ?? ""), List(b, "then")))], List(node, "else"), later);

            case "switch":
                var on = Scalar(node, "on")?.Value ?? "";
                return Choose(states, [.. List(node, "cases").Select(c => new Arm(Matches(on, [.. Patterns(Child(c, "match")).Select(p => p.Pattern)]), List(c, "nodes")))], List(node, "default"), later);

            case "foreach":
                return Loop(node, states, later);

            case "goto":
                Fields(node, states);
                return [];

            case "popup":
                Fields(node, states);
                var opened = Run(List(node, "header"), Distinct(states.Select(NewLine)), NamesIn(node));
                Act(node, "onclose", Run(List(node, "content"), Distinct(opened.Select(NewLine)), NamesIn(node)));

                // One that opens by itself has no button in the text.
                return Child(node, "label") is null ? states : Label(node, IsInline(node, "default"), states);

            case "section":
                Fields(node, states);
                return Run(List(node, "content"), Distinct(states.Select(NewLine)), later).Select(NewLine);

            // Its text isn't followed into, but what it sets is set in the passage's own scope.
            case "include_passage":
                return setBy(Scalar(node, "target")?.Value ?? "") is { } set
                    ? states.Select(s => set.Aggregate(NewLine(s), (path, variable) => path.Set(variable, null)))
                    : [PathState.Start];

            case "checkpoint" or "record" or "unknown":
                Fields(node, states);
                return states;

            default:
                Fields(node, states);
                return states.Select(NewLine);
        }
    }

    // A link or a popup's button, which counts as text when it's inline.
    private IEnumerable<PathState> Label(YamlMappingNode node, bool isInline, IReadOnlyList<PathState> states)
    {
        if (isInline)
        {
            return Show(Scalar(node, "label"), states.Select(s => s.With(s.Line.OpenLink()))).Select(s => s.With(s.Line.CloseLink()));
        }

        Fields(node, states);
        return states.Select(NewLine);
    }

    // Follows what a click runs. The label of the timeline entry it makes is filled in after that.
    private void Act(YamlMappingNode node, string field, IReadOnlyList<PathState> states)
    {
        var wasActing = _acting;
        _acting = true;
        var ends = Run(List(node, field), states, NamesIn(node));
        _acting = wasActing;
        if (DisplayFields.TimelineLabel(node) is { } label)
        {
            Alone(label, ends);
        }
    }

    private static PathState NewLine(PathState state) => state.With(Line.Empty);

    // Another style is laid out by the module's stylesheet, so it's taken to stand on its own.
    private static bool IsInline(YamlMappingNode node, string style) => Scalar(node, "style")?.Value is not { Length: > 0 } own || own == style;

    // ── Text ─────────────────────────────────────────────────────────────────

    private void Fields(YamlMappingNode node, IReadOnlyList<PathState> states)
    {
        // A link's or popup's own timeline label is read once what its click runs has been.
        var later = Type(node) == "goto" ? null : DisplayFields.TimelineLabel(node);
        foreach (var field in DisplayFields.OfNode(node).Where(f => !ReferenceEquals(f, later)))
        {
            Alone(field, states);
        }
    }

    // A field shown apart from the text around it. Only the joins in it matter.
    private void Alone(YamlScalarNode field, IReadOnlyList<PathState> states) => Distinct(Show(field, Distinct(states.Select(NewLine))));

    // Adds a field's text to each path's line.
    private IEnumerable<PathState> Show(YamlScalarNode? field, IEnumerable<PathState> states)
    {
        if (field?.Value is not { } text)
        {
            return states;
        }

        var source = (int)field.Start.Line;
        return states.SelectMany(state => reader.Fill(text, new Piece(null), isOwn: true, state)).SelectMany(filled =>
        {
            HashSet<Line> lines = [filled.State.Line];
            foreach (var slot in filled.Slots)
            {
                lines = [.. lines.SelectMany(line => slot.Select(parts => parts.Aggregate(line, (l, part) => l.Add(part, source, report))))];
            }

            return lines.Select(filled.State.With);
        });
    }

    // ── Paths ────────────────────────────────────────────────────────────────

    private IEnumerable<PathState> Set(YamlMappingNode node, PathState state)
    {
        if (Scalar(node, "var")?.Value is not { } variable)
        {
            return [state];
        }

        // Writing to part of a variable changes the variable, to something that isn't followed.
        return ModuleScanner.IsPath(variable)
            ? [state.Set(ModuleScanner.RootOf(variable), null)]
            : reader.Evaluate(Scalar(node, "expr")?.Value ?? "", state)
                .Select(v => v.State.Set(variable, ReferenceEquals(v.Value, Known.Nothing) ? null : v.Value));
    }

    private Condition If(string condition) => (outcome, state) => reader.Assume(condition, outcome, state);

    private Condition Matches(string variable, IReadOnlyList<string> patterns) => (outcome, state) => reader.Match(variable, patterns, outcome, state);

    // Follows each arm whose condition can hold once the ones before it haven't, and then what's left.
    private IEnumerable<PathState> Choose(IReadOnlyList<PathState> states, IReadOnlyList<Arm> arms, IReadOnlyList<YamlMappingNode> otherwise, IReadOnlySet<string> later)
    {
        var ends = new List<PathState>();
        foreach (var arm in arms)
        {
            ends.AddRange(Run(arm.Nodes, Distinct(states.SelectMany(s => arm.Condition(true, s))), later));
            states = Distinct(states.SelectMany(s => arm.Condition(false, s)));
        }

        return ends.Concat(Run(otherwise, states, later));
    }

    // A loop's text meets that of its next turn, so two turns show every join in it. It's taken to have one at least.
    private List<PathState> Loop(YamlMappingNode node, IReadOnlyList<PathState> states, IReadOnlySet<string> later)
    {
        var variable = Scalar(node, "var")?.Value ?? "";
        var body = List(node, "do");
        var read = later.Union(NamesIn(node)).ToHashSet(StringComparer.Ordinal);
        var ends = new List<PathState>();
        for (var turn = 0; turn < 2; turn++)
        {
            states = [.. Run(body, Distinct(states.Select(s => s.Set(variable, null))), read).Select(s => s.Set(variable, null))];
            ends.AddRange(states);
        }

        return ends;
    }

    private static List<PathState> Distinct(IEnumerable<PathState> states)
    {
        var distinct = new HashSet<PathState>();
        foreach (var state in states)
        {
            if (distinct.Add(state) && distinct.Count > Limit)
            {
                distinct = [.. PathState.Merge([.. distinct])];
            }
        }

        return [.. distinct];
    }

    // ── What's read ──────────────────────────────────────────────────────────

    // Every variable a node could read, anywhere inside it: each word in it that could be a name, and those in
    // the placeholders of the restext it uses. A word that's no variable does no harm.
    private IReadOnlySet<string> NamesIn(YamlNode node)
    {
        if (_names.TryGetValue(node, out var known))
        {
            return known;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        switch (node)
        {
            case YamlMappingNode map:
                names.UnionWith(map.Children.Values.SelectMany(NamesIn));
                break;
            case YamlSequenceNode list:
                names.UnionWith(list.Children.SelectMany(NamesIn));
                break;
            case YamlScalarNode { Value: { } text }:
                AddNames(text, names);
                break;
        }

        return _names[node] = names;
    }

    private void AddNames(string text, HashSet<string> names)
    {
        names.UnionWith(Word().Matches(text).Select(m => m.Value));
        foreach (var key in ModuleScanner.RestextReference().Matches(text).Select(m => m.Groups[1].Value).Where(_naming.Add))
        {
            foreach (var placeholder in TemplatePlaceholders.Find(restext(key) ?? "").Where(p => !p.IsIcon))
            {
                AddNames(placeholder.Content, names);
            }

            _naming.Remove(key);
        }
    }

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Word();
}

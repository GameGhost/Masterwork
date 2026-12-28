using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Names;

/// <summary>
/// Walks one passage or layout in the order it renders, keeping the lets and loop variables in scope,
/// each with a <typeparamref name="T"/> that says what's known about it.
/// </summary>
/// <remarks>
/// A let is in scope from its <c>let</c> node to the end of the passage, out of the branch that sets it
/// too, as the spec hoists it; a loop variable only inside its <c>foreach</c>'s <c>do:</c>. What the arms
/// of a <c>conditional</c> or <c>switch</c> know about a let is merged after them. A link's or popup's own
/// fields are read in the passage's scope, then its <c>header</c>, <c>content</c>, <c>onclick</c> and
/// <c>onclose</c>, and its <c>target</c> and <c>snapshot</c> label last; a let they set stays inside it. A passage's <c>title</c>,
/// <c>subtitle</c> and <c>audio</c> are evaluated after its nodes, so they see every let. Specified in
/// <c>docs/module-project.md</c>.
/// </remarks>
internal abstract class ScopeWalker<T>(YamlMappingNode root)
{
    /// <summary>The field name <see cref="VisitValue"/> gets for the <c>value:</c> of an input's option, which is stored rather than shown.</summary>
    protected const string OptionValueField = "options";

    // A document's node lists render before the fields beside them, and a layout's regions in this order.
    private static readonly string[] NodeLists = ["nodes", "header", "footer", "before_content", "after_content"];

    // The fields of a link or popup the engine evaluates apart from the passage, in the order it does.
    private static readonly string[] DeferredFields = ["header", "content", "onclick", "onclose", "target", "snapshot"];

    /// <summary>The lets and loop variables in scope.</summary>
    protected Dictionary<string, T> Lets { get; private set; } = new(StringComparer.Ordinal);

    public void Walk()
    {
        foreach (var field in NodeLists)
        {
            WalkField(root, field);
        }

        WalkFields(root, [.. NodeLists, "suppress"]);
    }

    /// <summary>A value of a node or of the document itself: an expression, display text or anything else.</summary>
    /// <param name="field">The field it's the value of.</param>
    protected abstract void VisitValue(string? field, YamlScalarNode scalar);

    /// <summary>What a <c>let</c> node's variable holds from here on. Its <c>expr:</c> isn't visited as a value.</summary>
    protected abstract T LetValue(YamlScalarNode? expr);

    /// <summary>What a <c>foreach</c>'s loop variable holds. Its <c>in:</c> isn't visited as a value.</summary>
    protected abstract T LoopValue(YamlScalarNode? source);

    /// <summary>What a let holds after two arms that each may have set it.</summary>
    protected abstract T Merge(T first, T second);

    /// <summary>An <c>assign</c>, with its <c>var:</c> and <c>expr:</c>, neither of which is visited as a value.</summary>
    protected abstract void VisitAssign(YamlScalarNode? variable, YamlScalarNode? expr);

    /// <summary>An <c>input</c>, before its other fields are visited. Its <c>var:</c> isn't visited as a value.</summary>
    protected abstract void VisitInput(YamlScalarNode? variable, IReadOnlyList<YamlScalarNode> optionValues);

    /// <summary>A <c>lets:</c> entry.</summary>
    protected virtual void VisitLetsEntry(YamlScalarNode entry)
    {
    }

    /// <summary>A <c>switch</c>, before its cases are walked. Its <c>on:</c> isn't visited as a value.</summary>
    protected abstract void VisitSwitch(YamlScalarNode? on, YamlMappingNode node);

    protected static YamlNode? Child(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private void Walk(string? field, YamlNode node)
    {
        switch (node)
        {
            case YamlMappingNode map:
                WalkMapping(map);
                break;
            case YamlSequenceNode list when field == "lets":
                foreach (var entry in list.Children.OfType<YamlScalarNode>())
                {
                    VisitLetsEntry(entry);
                }

                break;
            case YamlSequenceNode list:
                foreach (var child in list.Children)
                {
                    Walk(field, child);
                }

                break;
            case YamlScalarNode scalar:
                VisitValue(field, scalar);
                break;
        }
    }

    private void WalkMapping(YamlMappingNode map)
    {
        var variable = Child(map, "var") as YamlScalarNode;
        switch ((Child(map, "type") as YamlScalarNode)?.Value)
        {
            case "let":
                WalkFields(map, ["var", "expr"]);
                var value = LetValue(Child(map, "expr") as YamlScalarNode);
                if (variable?.Value is { } let)
                {
                    Lets[let] = value;
                }

                break;

            case "assign":
                VisitAssign(variable, Child(map, "expr") as YamlScalarNode);
                WalkFields(map, ["var", "expr"]);
                break;

            case "input":
                WalkInput(map, variable);
                break;

            case "conditional":
                WalkFields(map, ["if", "then", "conditions", "else"]);
                // The flat form is its own only branch.
                IEnumerable<YamlMappingNode> branches = Child(map, "if") is null ? Mappings(Child(map, "conditions")) : [map];
                WalkArms([.. branches.Select(b => (Action)(() => WalkFields(b, ["type", "conditions", "else"])))], Child(map, "else"));
                break;

            case "switch":
                VisitSwitch(Child(map, "on") as YamlScalarNode, map);
                WalkFields(map, ["on", "cases", "default"]);
                WalkArms([.. Mappings(Child(map, "cases")).Select(c => (Action)(() => WalkFields(c, [])))], Child(map, "default"));
                break;

            case "foreach":
                WalkLoop(map, variable?.Value);
                break;

            // A link's or popup's own fields (label, okay, cancel) are expanded in the passage's
            // scope. Its content, onclick and onclose run in order apart from the passage, and its
            // target and snapshot label are resolved last, so their lets reach only those.
            case "link" or "popup":
                WalkFields(map, DeferredFields);
                var outer = Copy(Lets);
                foreach (var field in DeferredFields)
                {
                    WalkField(map, field);
                }

                Lets = outer;
                break;

            // Cradle source the extractor couldn't convert, which the engine skips.
            case "unknown":
                break;

            default:
                WalkFields(map, []);
                break;
        }
    }

    private void WalkInput(YamlMappingNode map, YamlScalarNode? variable)
    {
        var options = Mappings(Child(map, "options")).ToList();
        var values = options.Select(o => Child(o, "value")).OfType<YamlScalarNode>().ToList();
        VisitInput(variable, values);
        WalkFields(map, ["var", "options"]);
        foreach (var value in values)
        {
            VisitValue(OptionValueField, value);
        }

        foreach (var option in options)
        {
            WalkFields(option, ["value"]);
        }
    }

    // Each arm starts from what's known before the node. It also sees the names earlier arms set: such a
    // let may be unset when it's read, which the engine reports, but it isn't undeclared.
    private void WalkArms(List<Action> arms, YamlNode? otherwise)
    {
        var before = Lets;
        arms.Add(() =>
        {
            if (otherwise is not null)
            {
                Walk("else", otherwise);
            }
        });

        Dictionary<string, T>? after = null;
        foreach (var arm in arms)
        {
            Lets = Copy(before);
            foreach (var (name, value) in after ?? [])
            {
                Lets.TryAdd(name, value);
            }

            arm();
            after = after is null ? Lets : Merge(after, Lets);
        }

        Lets = after!;
    }

    private void WalkLoop(YamlMappingNode map, string? variable)
    {
        WalkFields(map, ["var", "in", "do"]);
        var item = LoopValue(Child(map, "in") as YamlScalarNode);
        var before = Lets;
        Lets = Copy(before);
        if (variable is not null)
        {
            Lets[variable] = item;
        }

        WalkField(map, "do");
        if (variable is not null)
        {
            Lets.Remove(variable);
        }

        Lets = Merge(before, Lets);
    }

    private void WalkField(YamlMappingNode map, string field)
    {
        if (Child(map, field) is { } value)
        {
            Walk(field, value);
        }
    }

    private void WalkFields(YamlMappingNode map, string[] skipped)
    {
        foreach (var (key, value) in map.Children)
        {
            var field = (key as YamlScalarNode)?.Value;
            if (field is null || !skipped.Contains(field))
            {
                Walk(field, value);
            }
        }
    }

    private Dictionary<string, T> Merge(Dictionary<string, T> first, Dictionary<string, T> second)
    {
        var merged = Copy(first);
        foreach (var (name, value) in second)
        {
            merged[name] = first.TryGetValue(name, out var other) ? Merge(other, value) : value;
        }

        return merged;
    }

    private static Dictionary<string, T> Copy(Dictionary<string, T> lets) => new(lets, StringComparer.Ordinal);

    private static IEnumerable<YamlMappingNode> Mappings(YamlNode? list) =>
        (list as YamlSequenceNode)?.Children.OfType<YamlMappingNode>() ?? [];
}

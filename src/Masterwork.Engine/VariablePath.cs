using Masterwork.ModuleFormat;

namespace Masterwork.Engine;

/// <summary>
/// What an <c>assign</c>'s or <c>input</c>'s <c>var:</c> names: a session variable, or one field, item or
/// entry inside it. Its indexes are already evaluated, so changing the variables they were read from doesn't move it.
/// </summary>
/// <param name="Variable">The session variable's name.</param>
/// <param name="Steps">The way from the variable's value to the place written; empty for the whole variable.</param>
public sealed record VariablePath(string Variable, IReadOnlyList<VariablePath.Step> Steps)
{
    /// <summary>One step into a value.</summary>
    public abstract record Step;

    /// <summary>A record's field.</summary>
    public sealed record Field(string Name) : Step;

    /// <summary>An array's item or a map's entry. Which one depends on the value it's used on.</summary>
    /// <param name="Value">The position or key.</param>
    /// <param name="FromEnd">Whether a position counts from the end (<c>[^1]</c>).</param>
    public sealed record Index(StoryValue Value, bool FromEnd) : Step;

    /// <summary>The path as text, its indexes as values: <c>best["spades"].rank</c>.</summary>
    public override string ToString() => Variable + string.Concat(Steps.Select(step => step switch
    {
        Field field => $".{field.Name}",
        Index index => $"[{(index.FromEnd ? "^" : "")}{Describe(index.Value)}]",
        _ => "",
    }));

    private static string Describe(StoryValue value) => value switch
    {
        StoryValue.IntVal i => i.Value.ToString(),
        StoryValue.StringVal s => $"\"{s.Value}\"",
        StoryValue.BoolVal b => b.Value ? "true" : "false",
        _ => "…",
    };

    /// <summary>The declared type of what the path names, or <see langword="null"/> when it isn't declared.</summary>
    public VarDef? DeclaredType(IReadOnlyDictionary<string, VarDef> declarations) =>
        Steps.Aggregate(declarations.GetValueOrDefault(Variable), (type, step) =>
            step is Field field ? type?.Fields?.GetValueOrDefault(field.Name) : type?.ItemType);

    /// <summary>The value the path names in <paramref name="variables"/>, or <see langword="null"/> when it names nothing there.</summary>
    public StoryValue? ReadFrom(IReadOnlyDictionary<string, StoryValue> variables)
    {
        try
        {
            return Steps.Aggregate(variables.GetValueOrDefault(Variable), (value, step) => value is null ? null : Child(value, step));
        }
        catch (StoryEvalException)
        {
            return null;
        }
    }

    /// <summary>
    /// The variable's new value once <paramref name="value"/> is written at the path. Values are shared
    /// between timeline entries and popup sandboxes, so this builds new containers along the path and
    /// reuses everything beside it.
    /// </summary>
    /// <param name="current">The variable's value now, or <see langword="null"/> if there's no such variable.</param>
    /// <param name="value">The value to write.</param>
    /// <exception cref="StoryEvalException">The path names nothing in <paramref name="current"/>, or the value would nest too deep there.</exception>
    public StoryValue WriteTo(StoryValue? current, StoryValue value)
    {
        return Steps.Count == 0 ? value : NamingThis(() => Replace(Existing(current), 0, value));
    }

    /// <summary>Checks that the path names something in <paramref name="current"/>. The whole variable always passes, since a write creates it.</summary>
    /// <param name="current">The variable's value now, or <see langword="null"/> if there's no such variable.</param>
    /// <exception cref="StoryEvalException">The path names nothing in <paramref name="current"/>.</exception>
    public void RequireExists(StoryValue? current)
    {
        if (Steps.Count > 0)
        {
            NamingThis(() => Steps.Aggregate(Existing(current), Child));
        }
    }

    private StoryValue Existing(StoryValue? current) => current ?? throw new StoryEvalException($"unknown variable '{Variable}'");

    private StoryValue NamingThis(Func<StoryValue> write)
    {
        try
        {
            return write();
        }
        catch (StoryEvalException ex)
        {
            throw new StoryEvalException($"Can't write to '{this}': {ex.Message}");
        }
    }

    private StoryValue Replace(StoryValue container, int depth, StoryValue value)
    {
        if (depth == Steps.Count)
        {
            return value;
        }

        var step = Steps[depth];
        var child = Replace(Child(container, step), depth + 1, value);
        switch (container)
        {
            case StoryValue.RecordVal record:
                if (child.HoldsRecord)
                {
                    throw new StoryEvalException("a record can't hold another record");
                }

                return new StoryValue.RecordVal(With(record.Properties, ((Field)step).Name, child));

            case StoryValue.MapVal map:
                RefuseCollection("a map", child);
                return map with { Entries = With(map.Entries, ((Index)step).Value.AsString(), child) };

            default:
                RefuseCollection("an array", child);
                var items = container.AsArray().ToList();
                items[Position((Index)step, items.Count)] = child;
                return StoryValue.Of(items);
        }
    }

    // The one place that decides whether a step names something that exists.
    private static StoryValue Child(StoryValue container, Step step) => (container, step) switch
    {
        (StoryValue.RecordVal record, Field field) => record.Properties.TryGetValue(field.Name, out var value)
            ? value
            : throw new StoryEvalException($"the record has no field '{field.Name}'"),
        (StoryValue.MapVal, Index { FromEnd: true }) =>
            throw new StoryEvalException("a map is written by key, not by position"),
        (StoryValue.MapVal map, Index index) => Entry(map, index.Value.AsString()),
        (StoryValue.ArrayVal array, Index index) => array.Items[Position(index, array.Items.Count)],
        (_, Field field) => throw new StoryEvalException($"{container.Describe()} has no field '{field.Name}'"),
        _ => throw new StoryEvalException($"{container.Describe()} has no items or entries to write"),
    };

    private static StoryValue Entry(StoryValue.MapVal map, string key) =>
        map.Entries.TryGetValue(key, out var entry) ? entry
        : key.Length == 0 ? throw new StoryEvalException("the key is unset")
        : throw new StoryEvalException($"the map has no entry '{key}'; its keys are {string.Join(", ", map.Entries.Keys)}");

    private static int Position(Index index, int count)
    {
        var raw = index.Value.AsInt();
        var position = index.FromEnd ? count - raw : raw;
        return position >= 0 && position < count
            ? (int)position
            : throw new StoryEvalException($"the array has {count} items");
    }

    private static void RefuseCollection(string container, StoryValue child)
    {
        if (child is StoryValue.ArrayVal or StoryValue.MapVal)
        {
            throw new StoryEvalException($"{container} can't hold an array or a map");
        }
    }

    private static Dictionary<string, StoryValue> With(IReadOnlyDictionary<string, StoryValue> members, string name, StoryValue value) =>
        new(members, StringComparer.Ordinal) { [name] = value };
}

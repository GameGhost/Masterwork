using Masterwork.ModuleFormat;

namespace Masterwork.Engine;

/// <summary>The values a declared type starts with.</summary>
internal static class StartingValues
{
    /// <summary>What a variable, field or item of this type starts as: its declared default, else its type's.</summary>
    public static StoryValue Default(VarDef def) => def.VarType switch
    {
        VarKind.Array when def.Default is IEnumerable<object> items => StoryValue.Of(items.Select(Scalar).ToList()),
        VarKind.Map => Map(def, def.Default is { } value ? Scalar(value) : Default(def.ItemType!)),
        VarKind.Record => Record(def, Default),
        VarKind.String or VarKind.Integer or VarKind.Boolean when def.Default is { } value => Scalar(value),
        _ => Empty(def),
    };

    /// <summary>The type's own empty value, whatever default is declared: a record's fields and a map's entries are all empty too.</summary>
    public static StoryValue Empty(VarDef def) => def.VarType switch
    {
        VarKind.String => StoryValue.Of(""),
        VarKind.Integer => StoryValue.Of(0L),
        VarKind.Boolean => StoryValue.Of(false),
        VarKind.Record => Record(def, Empty),
        VarKind.Map => Map(def, Empty(def.ItemType!)),
        _ => StoryValue.Of(new List<StoryValue>()),
    };

    private static StoryValue.RecordVal Record(VarDef def, Func<VarDef, StoryValue> fieldValue) =>
        new((def.Fields ?? new Dictionary<string, VarDef>()).ToDictionary(f => f.Key, f => fieldValue(f.Value), StringComparer.Ordinal));

    // Entries can share one value, since values are immutable.
    private static StoryValue.MapVal Map(VarDef def, StoryValue entry) =>
        new(def.KeyType!.Values!.ToDictionary(key => key, _ => entry, StringComparer.Ordinal), Empty(def.ItemType!));

    private static StoryValue Scalar(object value) => value switch
    {
        string s => StoryValue.Of(s),
        bool b => StoryValue.Of(b),
        _ => StoryValue.Of(Convert.ToInt64(value)),
    };
}

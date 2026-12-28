using Masterwork.ModuleFormat;

namespace Masterwork.Engine;

/// <summary>The values a declared type starts with.</summary>
internal static class StartingValues
{
    /// <summary>
    /// What a variable, field or item of this type starts as: its declared default, else its type's (a
    /// record's fields at their own defaults, a map's entries at its item type's).
    /// </summary>
    public static StoryValue Default(VarDef def) => def.VarType switch
    {
        VarKind.Map => Map(def),
        VarKind.Record => new StoryValue.RecordVal(
            (def.Fields ?? new Dictionary<string, VarDef>()).ToDictionary(f => f.Key, f => Default(f.Value), StringComparer.Ordinal)),
        VarKind.String => def.Default is { } text ? Scalar(text) : StoryValue.Of(""),
        VarKind.Integer => def.Default is { } number ? Scalar(number) : StoryValue.Of(0L),
        VarKind.Boolean => def.Default is { } flag ? Scalar(flag) : StoryValue.Of(false),
        _ => StoryValue.Of((def.Default as IReadOnlyList<object> ?? []).Select(Scalar).ToList()),
    };

    // Entries can share one value, since values are immutable.
    private static StoryValue.MapVal Map(VarDef def)
    {
        var itemDefault = Default(def.ItemType!);
        var entry = def.Default is { } value ? Scalar(value) : itemDefault;
        return new(def.KeyType!.Values!.ToDictionary(key => key, _ => entry, StringComparer.Ordinal), itemDefault);
    }

    private static StoryValue Scalar(object value) => value switch
    {
        string s => StoryValue.Of(s),
        bool b => StoryValue.Of(b),
        _ => StoryValue.Of(Convert.ToInt64(value)),
    };
}

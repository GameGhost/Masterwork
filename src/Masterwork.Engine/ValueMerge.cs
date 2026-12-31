namespace Masterwork.Engine;

/// <summary>Merges what a popup changed into the live store's values, for <see cref="VariableStore.CommitChangesTo"/>.</summary>
internal static class ValueMerge
{
    /// <summary>
    /// <paramref name="live"/> with the changes that lead from <paramref name="baseline"/> to
    /// <paramref name="changed"/>. Records merge field by field, maps entry by entry, and arrays of
    /// records item by item while their length is unchanged. Any other changed value replaces the live one.
    /// </summary>
    public static StoryValue Merge(StoryValue baseline, StoryValue changed, StoryValue live)
    {
        if (changed == baseline)
        {
            return live;
        }

        return (baseline, changed, live) switch
        {
            (StoryValue.RecordVal b, StoryValue.RecordVal c, StoryValue.RecordVal l) when SameKeys(b.Properties, c.Properties, l.Properties) =>
                new StoryValue.RecordVal(Members(b.Properties, c.Properties, l.Properties)),
            (StoryValue.MapVal b, StoryValue.MapVal c, StoryValue.MapVal l) when SameKeys(b.Entries, c.Entries, l.Entries) =>
                c with { Entries = Members(b.Entries, c.Entries, l.Entries) },
            (StoryValue.ArrayVal b, StoryValue.ArrayVal c, StoryValue.ArrayVal l) when SameRecords(b.Items, c.Items, l.Items) =>
                StoryValue.Of(c.Items.Select((item, i) => Merge(b.Items[i], item, l.Items[i])).ToList()),
            _ => changed,
        };
    }

    private static Dictionary<string, StoryValue> Members(
        IReadOnlyDictionary<string, StoryValue> baseline, IReadOnlyDictionary<string, StoryValue> changed, IReadOnlyDictionary<string, StoryValue> live) =>
        changed.ToDictionary(m => m.Key, m => Merge(baseline[m.Key], m.Value, live[m.Key]), StringComparer.Ordinal);

    private static bool SameKeys(
        IReadOnlyDictionary<string, StoryValue> baseline, IReadOnlyDictionary<string, StoryValue> changed, IReadOnlyDictionary<string, StoryValue> live) =>
        changed.Count == baseline.Count && changed.Count == live.Count &&
        changed.Keys.All(key => baseline.ContainsKey(key) && live.ContainsKey(key));

    private static bool SameRecords(params IReadOnlyList<StoryValue>[] arrays) =>
        arrays.All(items => items.Count == arrays[0].Count && items.All(item => item is StoryValue.RecordVal));
}

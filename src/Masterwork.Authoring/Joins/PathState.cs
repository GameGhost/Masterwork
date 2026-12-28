using System.Collections.Immutable;

namespace Masterwork.Authoring.Joins;

/// <summary>Where one or more paths through a passage are: what they know, and the line of text they've reached.</summary>
internal sealed class PathState : IEquatable<PathState>
{
    public static readonly PathState Start = new(ImmutableSortedDictionary.Create<string, Known>(StringComparer.Ordinal), Facts.None, Line.Empty);

    private readonly string _values;

    private PathState(ImmutableSortedDictionary<string, Known> values, Facts facts, Line line)
    {
        Values = values;
        Facts = facts;
        Line = line;
        _values = string.Join('\u0005', values.Select(v => $"{v.Key}={v.Value.Key}"));
    }

    /// <summary>The variables whose value the path set, and it's known what to.</summary>
    public ImmutableSortedDictionary<string, Known> Values { get; }

    public Facts Facts { get; }

    public Line Line { get; }

    public PathState With(Facts facts) => ReferenceEquals(facts, Facts) ? this : new(Values, facts, Line);

    public PathState With(Line line) => line == Line ? this : new(Values, Facts, line);

    /// <summary>This once <paramref name="variable"/> holds something else; null when it isn't known what.</summary>
    public PathState Set(string variable, Known? value) =>
        new(value is null ? Values.Remove(variable) : Values.SetItem(variable, value), Facts.Forget(variable), Line);

    /// <summary>This once a condition has ruled out some of what <paramref name="variable"/> can hold.</summary>
    public PathState Narrow(string variable, Known value) => new(Values.SetItem(variable, value), Facts, Line);

    /// <summary>This without what nothing after this point reads, so that paths that differ only in that become one.</summary>
    public PathState Keep(IReadOnlySet<string> read)
    {
        var unread = Values.Keys.Where(name => !read.Contains(name)).ToList();
        var facts = Facts.Keep(read);
        return unread.Count == 0 && ReferenceEquals(facts, Facts) ? this : new(Values.RemoveRange(unread), facts, Line);
    }

    /// <summary>
    /// One state per line of text, each knowing only what every path to it could have set. It allows
    /// paths that can't happen, and forgets the value of a variable that only some of them set.
    /// </summary>
    public static IEnumerable<PathState> Merge(IReadOnlyList<PathState> states)
    {
        var values = ImmutableSortedDictionary.CreateBuilder<string, Known>(StringComparer.Ordinal);
        foreach (var name in states.SelectMany(s => s.Values.Keys).Distinct())
        {
            var known = states.Select(s => s.Values.GetValueOrDefault(name)).ToList();
            if (known.All(k => k is not null && k.IsList == known[0]?.IsList))
            {
                values[name] = Known.Of(known.SelectMany(k => k!.Alternatives), known[0]!.IsList);
            }
        }

        var merged = values.ToImmutable();
        return states.Select(s => s.Line).Distinct().Select(line => new PathState(merged, Facts.None, line));
    }

    public bool Equals(PathState? other) => other is not null && _values == other._values && Facts.Text == other.Facts.Text && Line == other.Line;

    public override bool Equals(object? obj) => Equals(obj as PathState);

    public override int GetHashCode() => HashCode.Combine(_values, Facts.Text, Line);
}

using System.Collections.Immutable;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Joins;

/// <summary>One thing a path has established about a value, such as that it's <c>&gt;= 3</c>.</summary>
/// <param name="Text">The test, to tell whether two are the same.</param>
/// <param name="Holds">Whether a value passes.</param>
/// <param name="Mentioned">The values the test compares with.</param>
/// <param name="TestsUnset">Whether it asks if the value is unset: compares it with <c>""</c>, or uses it as a condition.</param>
/// <param name="Names">The variables the test reads besides the value.</param>
internal sealed record Fact(string Text, Func<StoryValue, bool> Holds, IReadOnlyList<StoryValue> Mentioned, bool TestsUnset, IReadOnlySet<string> Names)
{
    /// <summary>The opposite of this.</summary>
    public Fact Not() => this with { Text = $"not {Text}", Holds = value => !Holds(value) };
}

/// <summary>What a path has established about each value its conditions tested, by the expression that reads it.</summary>
internal sealed class Facts
{
    public static readonly Facts None = new(ImmutableSortedDictionary.Create<string, Subject>(StringComparer.Ordinal));

    private readonly ImmutableSortedDictionary<string, Subject> _subjects;

    private Facts(ImmutableSortedDictionary<string, Subject> subjects)
    {
        _subjects = subjects;
        Text = string.Join('\u0001', subjects.Select(s => $"{s.Key}:{string.Join('\u0002', s.Value.Facts.Select(f => f.Text))}"));
    }

    private sealed record Subject(IReadOnlySet<string> Names, ImmutableList<Fact> Facts);

    /// <summary>Everything established, to tell whether two paths know the same.</summary>
    public string Text { get; }

    /// <summary>These with one more about <paramref name="subject"/>, or null when no value passes them all.</summary>
    /// <param name="type">The declared type of the value, when it's known.</param>
    public Facts? With(ExprText subject, VarDef? type, Fact fact)
    {
        var known = _subjects.GetValueOrDefault(subject.Text)?.Facts ?? [];
        if (known.Any(f => f.Text == fact.Text))
        {
            return this;
        }

        known = known.Add(fact).Sort((a, b) => string.CompareOrdinal(a.Text, b.Text));
        return CanHold(type, known)
            ? new Facts(_subjects.SetItem(subject.Text, new Subject(subject.Names, known)))
            : null;
    }

    /// <summary>Whether a value is known to be <c>""</c>, <c>0</c> or false, so that it shows as nothing when it's text.</summary>
    public bool IsUnset(string subject) => _subjects.GetValueOrDefault(subject)?.Facts.Any(f => f.Text is "not set" or "== \"\"") == true;

    /// <summary>These without any that depend on <paramref name="variable"/>, which has changed.</summary>
    public Facts Forget(string variable) => Where(names => !names.Contains(variable), names => !names.Contains(variable));

    /// <summary>These without any about values that nothing after this point reads.</summary>
    public Facts Keep(IReadOnlySet<string> read) => Where(names => names.IsSubsetOf(read), _ => true);

    private Facts Where(Func<IReadOnlySet<string>, bool> subject, Func<IReadOnlySet<string>, bool> fact)
    {
        var kept = _subjects;
        foreach (var (text, about) in _subjects)
        {
            var facts = subject(about.Names) ? about.Facts.RemoveAll(f => !fact(f.Names)) : [];
            if (facts.Count < about.Facts.Count)
            {
                kept = facts.Count == 0 ? kept.Remove(text) : kept.SetItem(text, about with { Facts = facts });
            }
        }

        return ReferenceEquals(kept, _subjects) ? this : new Facts(kept);
    }

    // Another variable may hold any value, so being equal to one rules out nothing but being equal to another.
    private static bool CanHold(VarDef? type, IReadOnlyList<Fact> facts)
    {
        var kinds = facts.ToLookup(f => f.Mentioned.Any(IsVariable));
        return AnyPasses(kinds[true].SelectMany(f => f.Mentioned).Append(StoryValue.Of("\0")), [.. kinds[true]])
            && AnyPasses(Candidates(type, [.. kinds[false]]), [.. kinds[false]]);
    }

    private static bool AnyPasses(IEnumerable<StoryValue> values, IReadOnlyList<Fact> facts) =>
        values.Any(value => facts.All(f => Passes(f.Holds, value)));

    // Enough values that if any value at all passes the facts, one of these does: each value mentioned, the
    // numbers either side of it, and one that's none of them. A choice has only its declared values, and is
    // taken to be set unless a fact asks about that.
    private static IEnumerable<StoryValue> Candidates(VarDef? type, IReadOnlyList<Fact> facts)
    {
        var mentioned = facts.SelectMany(f => f.Mentioned).ToList();
        var numbers = mentioned.Select(Number).OfType<long>().Append(0).SelectMany(n => new[] { n - 1, n, n + 1 }).Distinct().Select(StoryValue.Of);
        return type switch
        {
            { VarType: VarKind.Integer } => numbers,
            { VarType: VarKind.Boolean } => [StoryValue.Of(true), StoryValue.Of(false)],
            { VarType: VarKind.String, Values: { } words } => words
                .Concat(facts.Any(f => f.TestsUnset) ? [""] : []).Select(StoryValue.Of),
            _ => [.. mentioned, .. numbers, StoryValue.Of(""), StoryValue.Of("\0")],
        };
    }

    /// <summary>What another variable holds, when a value is compared with it: something no literal equals, and no other variable either.</summary>
    public static StoryValue Variable(string text) => StoryValue.Of($"\0{text}");

    private static bool IsVariable(StoryValue value) => value is StoryValue.StringVal { Value: ['\0', ..] };

    private static long? Number(StoryValue value) => value switch
    {
        StoryValue.IntVal number => number.Value,
        StoryValue.StringVal text when long.TryParse(text.Value, out var number) => number,
        _ => null,
    };

    /// <summary>Whether a value passes. One a test can't be asked of, such as whether a word is <c>&gt; 3</c>, doesn't.</summary>
    public static bool Passes(Func<StoryValue, bool> holds, StoryValue value)
    {
        try
        {
            return holds(value);
        }
        catch (Exception ex) when (ex is StoryEvalException or FormatException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>That a value counts as true.</summary>
    public static Fact Set { get; } = new("set", v => v.AsBool(), [], true, new HashSet<string>());
}

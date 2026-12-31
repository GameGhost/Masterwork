namespace Masterwork.Authoring.Types;

/// <summary>An offset in a module file.</summary>
/// <param name="IsExact">
/// Whether the character is there. When a value's characters can't be lined up with the file's, its places are
/// counted from where it starts, which only keeps them in order.
/// </param>
internal readonly record struct SourcePlace(string Path, int Start, bool IsExact = true);

/// <summary>A record field's name at a place in a module file.</summary>
/// <param name="Type">The record type the field belongs to, or null when the value's type isn't known.</param>
internal readonly record struct FieldUse(string? Type, string Field, SourcePlace Place);

/// <summary>
/// The fields a record literal names, and where they're read before the record is stored: the literal
/// has no type of its own until it's stored in a variable of one.
/// </summary>
internal sealed class RecordLiteralUse
{
    public List<(string Field, SourcePlace Place)> Fields { get; } = [];

    public HashSet<string> Types { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// A word written at a place in a module file, and the declared choice types it's a value of there: it has none of
/// its own until it's stored in, compared with or used as a key of one.
/// </summary>
internal sealed class WordUse(string word, SourcePlace place)
{
    public string Word { get; } = word;

    public SourcePlace Place { get; } = place;

    public HashSet<string> Types { get; } = new(StringComparer.Ordinal);
}

/// <summary>A place where values of one declared choice type are stored in or compared with another.</summary>
/// <param name="Shared">The words both have.</param>
/// <param name="Path">The file.</param>
/// <param name="Start">The offset of the value there.</param>
internal sealed record ChoiceMeeting(string From, string To, string Shared, string Path, int Start)
{
    public string[] Words => Shared.Split('\n');
}

/// <summary>Where a module names the fields of its records and the words of its choices, collected as its expressions are read.</summary>
internal sealed class FieldUses
{
    private readonly Dictionary<SourcePlace, WordUse> _words = [];
    private readonly HashSet<ChoiceMeeting> _meetings = [];
    private readonly HashSet<FieldUse> _uses = [];
    private readonly List<RecordLiteralUse> _literals = [];

    /// <summary>
    /// Every use found, a record literal's under each type it's stored as. A literal that never meets a
    /// declared type has fields of its own, which aren't uses of any type's.
    /// </summary>
    public IEnumerable<FieldUse> All
    {
        get
        {
            Settle();
            return _uses.Concat(_literals.SelectMany(l => l.Types.SelectMany(t => l.Fields.Select(f => new FieldUse(t, f.Field, f.Place))))).Distinct();
        }
    }

    // One place can read a field of several values, such as a let that is a declared record or a literal. They
    // have to keep the same field name, so a literal read there counts as each of the others' types.
    private void Settle()
    {
        var types = _uses.Where(u => u.Type is not null).GroupBy(u => u.Place).ToDictionary(g => g.Key, g => g.Select(u => u.Type!).ToHashSet(StringComparer.Ordinal));
        bool changed;
        do
        {
            changed = false;
            foreach (var literal in _literals)
            {
                foreach (var (_, place) in literal.Fields)
                {
                    if (!types.TryGetValue(place, out var there))
                    {
                        types[place] = there = new(StringComparer.Ordinal);
                    }

                    var known = literal.Types.Count + there.Count;
                    literal.Types.UnionWith(there);
                    there.UnionWith(literal.Types);
                    changed |= literal.Types.Count + there.Count != known;
                }
            }
        }
        while (changed);
    }

    /// <summary>Every word written where a value can be, whether or not it's a choice's.</summary>
    public IReadOnlyCollection<WordUse> Words => _words.Values;

    /// <summary>Where different choice types that share a word meet.</summary>
    public IReadOnlyCollection<ChoiceMeeting> Meetings => _meetings;

    /// <summary>The use of a word at a place, the same one however often the place is read.</summary>
    public WordUse Word(string word, SourcePlace place)
    {
        if (!_words.TryGetValue(place, out var use))
        {
            _words[place] = use = new WordUse(word, place);
        }

        return use;
    }

    /// <summary>Notes that text is used as a value of a choice type: words written there are its own, and another choice's meet it.</summary>
    /// <param name="values">The text.</param>
    /// <param name="type">The type's name.</param>
    /// <param name="words">The type's words.</param>
    /// <param name="place">Where the text is read.</param>
    public void Meet(IEnumerable<Shape> values, string type, IReadOnlyList<string> words, SourcePlace? place)
    {
        foreach (var text in values.OfType<Shape.Text>())
        {
            text.Literal?.Types.Add(type);
            if (text is { Choice: { } choice, Words: { } others } && choice != type && place is { } at && others.Intersect(words, StringComparer.Ordinal).ToList() is { Count: > 0 } shared)
            {
                _meetings.Add(new ChoiceMeeting(choice, type, string.Join('\n', shared), at.Path, at.Start));
            }
        }
    }

    public void Add(FieldUse use) => _uses.Add(use);

    public void Add(RecordLiteralUse literal) => _literals.Add(literal);
}

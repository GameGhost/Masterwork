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

/// <summary>Where a module names the fields of its records, collected as its expressions are read.</summary>
internal sealed class FieldUses
{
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

    public void Add(FieldUse use) => _uses.Add(use);

    public void Add(RecordLiteralUse literal) => _literals.Add(literal);
}

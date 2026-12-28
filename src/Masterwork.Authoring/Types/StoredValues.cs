using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Types;

/// <summary>
/// What a module stores in each session variable, to find those declared as text that only ever hold
/// numbers, or the reverse. Such a variable is read as what it holds, so a copy of it that's declared
/// wrongly too is found, and one that's declared rightly isn't blamed for it.
/// </summary>
/// <remarks>
/// A copy's contents depend on the original's, so the module is read several times. The first reading
/// knows nothing of any variable's contents, and each later one starts from what the last found, until it
/// finds nothing new. Contents only ever grow, so that always happens.
/// </remarks>
/// <param name="declared">The declared session variables.</param>
internal sealed class StoredValues(IReadOnlyDictionary<string, VarDef> declared)
{
    private Dictionary<string, Contents> _known = new(StringComparer.Ordinal);
    private Dictionary<string, Contents> _found = new(StringComparer.Ordinal);
    private bool _finished;

    // What a variable is given, or an array's items. A 0 or "" may only mean unset, so neither counts.
    [Flags]
    private enum Contents
    {
        None = 0,
        Numbers = 1,
        Text = 2,
        Other = 4,
    }

    /// <summary>
    /// Reads the module until nothing new is found about what its variables hold, then once more, and
    /// returns that last reading, which reads a variable that's never given anything as it's declared.
    /// </summary>
    public T Settle<T>(Func<T> read)
    {
        do
        {
            _known = _found;
            _found = new(_known, StringComparer.Ordinal);
            read();
        }
        while (_found.Any(f => _known.GetValueOrDefault(f.Key) != f.Value));

        _finished = true;
        return read();
    }

    /// <summary>What reading a session variable can give, or null when it isn't declared.</summary>
    public IReadOnlyList<Shape>? Read(string name)
    {
        if (!declared.TryGetValue(name, out var type))
        {
            return null;
        }

        var contents = _known.GetValueOrDefault(name);
        var item = type.VarType is VarKind.Array or VarKind.StringArray or VarKind.IntArray ? type.ItemType! : type;
        if (item.Values is not null || type.Default is not null || item.VarType is not (VarKind.String or VarKind.Integer) || (_finished && contents == Contents.None))
        {
            return [Shape.Of(type)];
        }

        IReadOnlyList<Shape> values = contents switch
        {
            Contents.None => [],
            Contents.Numbers => [new Shape.Number(DeclaredAsText: item.VarType == VarKind.String)],
            Contents.Text => [new Shape.Text()],
            _ => [Shape.Of(item)],
        };
        return item == type ? values : [new Shape.List(values)];
    }

    /// <summary>Notes what's stored in a variable, or in part of one.</summary>
    public void Add(string path, IReadOnlyList<Shape> values)
    {
        if (ModuleScanner.IsPath(path))
        {
            Note(path[..path.AsSpan().IndexOfAny('.', '[')].Trim(), Contents.Other);
        }
        else if (declared.TryGetValue(path, out var type))
        {
            var isArray = type.ItemType is not null;
            foreach (var value in values)
            {
                foreach (var held in isArray && value is Shape.List list ? list.Items : [value])
                {
                    Note(path, isArray && value is not Shape.List ? Contents.Other : Of(held));
                }
            }
        }
    }

    private void Note(string name, Contents contents) => _found[name] = _found.GetValueOrDefault(name) | contents;

    private static Contents Of(Shape value) => value switch
    {
        Shape.Number { Value: 0 } or Shape.Text { Words: [""] } => Contents.None,
        Shape.Number => Contents.Numbers,
        Shape.Text => Contents.Text,
        _ => Contents.Other,
    };
}

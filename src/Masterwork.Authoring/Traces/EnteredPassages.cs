using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// A module's passages, noting each one the engine asks for by ID: those shown, those a <c>goto</c> only
/// passes through, and those included in another.
/// </summary>
internal sealed class EnteredPassages(IReadOnlyDictionary<string, MwsPassageDoc> passages) : IReadOnlyDictionary<string, MwsPassageDoc>
{
    // Far more than a screen enters. Beyond it, passages are going to or including each other without end.
    private const int Most = 1000;

    private readonly HashSet<string> _all = new(StringComparer.Ordinal);
    private List<string> _entered = [];

    /// <summary>Every passage entered so far.</summary>
    public IReadOnlySet<string> All => _all;

    /// <summary><paramref name="module"/> with its passages noted in <paramref name="entered"/>.</summary>
    public static LoadedModule Note(LoadedModule module, out EnteredPassages entered)
    {
        entered = new EnteredPassages(module.Passages);
        return module with { Passages = entered };
    }

    /// <summary>The passages entered since the last call, in order. Call it between actions: too many without a call are taken for a loop.</summary>
    public IReadOnlyList<string> TakeAll()
    {
        var entered = _entered;
        _entered = [];
        return entered;
    }

    /// <inheritdoc/>
    public bool TryGetValue(string key, [MaybeNullWhen(false)] out MwsPassageDoc value)
    {
        if (!passages.TryGetValue(key, out value))
        {
            return false;
        }

        _all.Add(key);
        _entered.Add(key);
        return _entered.Count <= Most
            ? true
            : throw new InvalidOperationException($"{Most} passages were entered without showing a screen; they lead to each other");
    }

    /// <inheritdoc/>
    public MwsPassageDoc this[string key] => passages[key];

    /// <inheritdoc/>
    public IEnumerable<string> Keys => passages.Keys;

    /// <inheritdoc/>
    public IEnumerable<MwsPassageDoc> Values => passages.Values;

    /// <inheritdoc/>
    public int Count => passages.Count;

    /// <inheritdoc/>
    public bool ContainsKey(string key) => passages.ContainsKey(key);

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, MwsPassageDoc>> GetEnumerator() => passages.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

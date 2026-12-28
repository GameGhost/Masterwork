namespace Masterwork.Authoring.Checks;

/// <summary>A restext value that a passage or layout references, in one locale.</summary>
/// <param name="Locale">The locale.</param>
/// <param name="Text">The value.</param>
/// <param name="Entry">The module's own entry, or null when the value comes from an asset pack.</param>
/// <param name="PackId">The asset pack the value comes from, or null for the module's own.</param>
internal sealed record ReferencedText(string Locale, string Text, RestextEntry? Entry, string? PackId);

/// <summary>What each restext key resolves to in every locale: the module's own entry, else an asset pack's, a later pack winning.</summary>
internal sealed class ReferencedTexts
{
    private readonly SortedDictionary<string, Dictionary<string, ReferencedText>> _byLocale = new(StringComparer.Ordinal);

    public ReferencedTexts(ModuleCheckContext module)
    {
        foreach (var (pack, restext) in module.AssetPacks.Zip(module.AssetPackRestext))
        {
            Add(restext, (locale, entry) => new ReferencedText(locale, entry.Value, null, pack.Id));
        }

        Add(module.Restext, (locale, entry) => new ReferencedText(locale, entry.Value, entry, null));
    }

    /// <summary>The key's value in each locale that has it, by locale.</summary>
    public IEnumerable<ReferencedText> Of(string key) =>
        _byLocale.Values.Select(texts => texts.GetValueOrDefault(key)).OfType<ReferencedText>();

    private void Add(IReadOnlyDictionary<string, IReadOnlyList<RestextEntry>> restext, Func<string, RestextEntry, ReferencedText> text)
    {
        foreach (var (locale, entries) in restext)
        {
            if (!_byLocale.TryGetValue(locale, out var texts))
            {
                _byLocale[locale] = texts = new(StringComparer.Ordinal);
            }

            foreach (var entry in entries)
            {
                texts[entry.Key] = text(locale, entry);
            }
        }
    }
}

using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <summary>
/// A manifest field given either as one plain string or as a localized list
/// (<c>- en-US: 'The Cost of Disease'</c>), kept whole so it can be resolved in any locale later.
/// </summary>
public sealed class LocalizedText
{
    // A plain string is stored under this key: it has no locale, so it answers every one.
    private const string Unlocalized = "";

    private readonly KeyValuePair<string, string>[] _entries;

    /// <summary>No text in any locale.</summary>
    public static readonly LocalizedText None = new([]);

    /// <summary>Creates text from (locale, text) pairs, in declaration order. A later duplicate locale replaces an earlier one's text.</summary>
    public LocalizedText(IEnumerable<KeyValuePair<string, string>> entries)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (var entry in entries)
        {
            var index = list.FindIndex(e => string.Equals(e.Key, entry.Key, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                list.Add(entry);
            }
            else
            {
                list[index] = new(list[index].Key, entry.Value);
            }
        }

        _entries = [.. list];
    }

    /// <summary>Text with no locale, which resolves the same in every locale.</summary>
    public static LocalizedText Plain(string text) => new([new(Unlocalized, text)]);

    /// <summary>Whether there's no text at all.</summary>
    public bool IsEmpty => _entries.Length == 0;

    /// <summary>The locales given an entry, in declaration order. Empty for plain text.</summary>
    public IEnumerable<string> Locales => _entries.Where(e => e.Key != Unlocalized).Select(e => e.Key);

    /// <summary>The text declared for exactly <paramref name="locale"/> (ignoring case), with no fallback. Null for plain text.</summary>
    public string? Declared(string locale) =>
        locale.Length == 0 ? null : _entries.FirstOrDefault(e => string.Equals(e.Key, locale, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>
    /// The text for <paramref name="locale"/>, or for a locale sharing its language when it has no
    /// entry of its own (see <see cref="ModuleLocales.MatchLanguage"/>), with no other fallback. Null
    /// for plain text.
    /// </summary>
    public string? In(string locale) =>
        ModuleLocales.MatchLanguage(Locales, locale) is { } key ? Declared(key) : null;

    /// <summary>
    /// The text for <paramref name="locale"/> as <see cref="In"/> finds it, else for
    /// <paramref name="defaultLocale"/> the same way, else the first entry. Null only when there's no
    /// text at all.
    /// </summary>
    public string? Resolve(string? locale, string defaultLocale) =>
        (locale is null ? null : In(locale)) ?? In(defaultLocale) ?? (_entries.Length > 0 ? _entries[0].Value : null);

    /// <summary>
    /// Reads a plain scalar or a localized list. Returns null for any other shape, or for a list
    /// with no usable entries, so the caller decides how to report it.
    /// </summary>
    internal static LocalizedText? Read(YamlNode node, string field, YamlParseContext ctx)
    {
        if (node is YamlScalarNode { Value: { } plain })
        {
            return Plain(plain);
        }

        if (node is not YamlSequenceNode seq)
        {
            return null;
        }

        var entries = new List<KeyValuePair<string, string>>();
        foreach (var child in seq.Children)
        {
            if (child is not YamlMappingNode entry)
            {
                ctx.Warn("wrong_field_type", $"field '{field}' entry: expected a mapping but found a {YamlNodeExtensions.DescribeKind(child)}; skipping it");
                continue;
            }

            foreach (var (k, v) in entry.Children)
            {
                if (k is YamlScalarNode { Value: { Length: > 0 } locale } && v is YamlScalarNode { Value: { } text })
                {
                    entries.Add(new(locale, text));
                }
            }
        }

        return entries.Count == 0 ? null : new LocalizedText(entries);
    }

    /// <summary>Reads required field <paramref name="key"/> as localized text.</summary>
    /// <exception cref="MwsParseException">The field is missing or isn't text.</exception>
    internal static LocalizedText ReadRequired(YamlMappingNode map, string key, YamlParseContext ctx)
    {
        var node = map.TryGet(key) ?? throw new MwsParseException($"{ctx.Source}: missing required field '{key}'");
        return Read(node, key, ctx)
            ?? throw new MwsParseException($"{ctx.Source}: field '{key}' must be a text value or a localized list but found a {YamlNodeExtensions.DescribeKind(node)}");
    }

    /// <summary>Reads optional field <paramref name="key"/> as localized text, warning about and ignoring a wrong shape.</summary>
    internal static LocalizedText ReadOptional(YamlMappingNode map, string key, YamlParseContext ctx)
    {
        if (map.TryGet(key) is not { } node)
        {
            return None;
        }

        if (Read(node, key, ctx) is { } text)
        {
            return text;
        }

        ctx.Warn("wrong_field_type", $"field '{key}' expected a text value or a localized list but found a {YamlNodeExtensions.DescribeKind(node)}; ignoring it");
        return None;
    }
}

/// <summary>
/// A package's display metadata in every locale its manifest gives: title, description and
/// playtime. Resolved when shown, so a change of UI language applies at once.
/// </summary>
/// <param name="Title">The title, in every locale given.</param>
/// <param name="Description">The description, in every locale given.</param>
/// <param name="Playtime">The playtime estimate, in every locale given. Always empty for asset and voice packs.</param>
/// <param name="DefaultLocale">The package's <c>default_locale</c>, the fallback when a locale has no entry.</param>
public sealed record PackageMetadata(LocalizedText Title, LocalizedText Description, LocalizedText Playtime, string DefaultLocale)
{
    /// <summary>No metadata at all, e.g. for a package whose manifest can't be read.</summary>
    public static readonly PackageMetadata None = new(LocalizedText.None, LocalizedText.None, LocalizedText.None, ModuleLocales.Default);

    /// <summary>The title in <paramref name="locale"/>, falling back to the default locale, then the first entry.</summary>
    public string? TitleIn(string? locale) => Title.Resolve(locale, DefaultLocale);

    /// <summary>The description in <paramref name="locale"/>, with the same fallback as <see cref="TitleIn"/>.</summary>
    public string? DescriptionIn(string? locale) => Description.Resolve(locale, DefaultLocale);

    /// <summary>The playtime in <paramref name="locale"/>, with the same fallback as <see cref="TitleIn"/>.</summary>
    public string? PlaytimeIn(string? locale) => Playtime.Resolve(locale, DefaultLocale);

    /// <summary>Every locale any field gives an entry for, in first-seen order.</summary>
    public IReadOnlyList<string> Locales =>
        [.. Title.Locales.Concat(Description.Locales).Concat(Playtime.Locales).Distinct(StringComparer.OrdinalIgnoreCase)];
}

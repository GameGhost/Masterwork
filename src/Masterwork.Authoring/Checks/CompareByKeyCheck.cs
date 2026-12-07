using System.Text;
using System.Text.RegularExpressions;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>compare-by-key</c> check (the logic lint): a module's logic compares restext-sourced values
/// by key, not by their text in one language. It reads the <c>expr</c>, <c>if</c>, <c>target</c> and
/// <c>match</c> fields of every passage and layout the module loads, and reports:
/// <list type="bullet">
/// <item>a quoted literal (or plain <c>target</c>/<c>match</c> value) equal to any restext value of
/// the module or its asset packs, in any locale;</item>
/// <item>two distinct keys referenced from logic that share a default-locale value but differ in
/// another locale.</item>
/// </list>
/// Legitimate hits are exempted by its options: <c>literals:</c>, a list of literals, and
/// <c>shared_keys:</c>, a list of key pairs.
/// </summary>
public sealed partial class CompareByKeyCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "compare-by-key";

    /// <summary>The exemption file this check's options replaced, which is no longer read.</summary>
    public const string RetiredAllowlistFile = ModulePackage.RetiredLogicLintAllowlist;

    private static readonly string[] LogicFields = ["expr", "if", "target", "match"];

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var issues = new List<CheckIssue>();
        if (module.Source.Files.ContainsKey(RetiredAllowlistFile))
        {
            issues.Add(new CheckIssue(RetiredAllowlistFile, 0,
                $"{RetiredAllowlistFile} is no longer read. Move its literals: and shared_keys: into the {CheckId} check's " +
                "options in the module's project file, and delete it."));
        }

        var restext = new RestextSet(module);
        var allowlist = Allowlist.Read(options);
        var uses = module.Documents
            .Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout)
            .SelectMany(d => CollectUses(d))
            .ToList();

        issues.AddRange(CheckLiterals(uses, restext, allowlist));
        issues.AddRange(CheckSharedKeys(module, uses, restext, allowlist));
        return issues;
    }

    private static IEnumerable<CheckIssue> CheckLiterals(IReadOnlyList<LogicUse> uses, RestextSet restext, Allowlist allowlist)
    {
        var reported = new HashSet<(string File, string? Id, string Literal)>();
        foreach (var use in uses)
        {
            foreach (var literal in use.Literals)
            {
                if (literal.Length == 0 || literal.Contains("restext://", StringComparison.Ordinal) ||
                    allowlist.Literals.Contains(literal) || !reported.Add((use.Document.File, use.Document.Id, literal)))
                {
                    continue;
                }

                var matches = restext.KeysWithValue(literal);
                if (matches.Count == 0)
                {
                    continue;
                }

                var keys = string.Join(", ", matches.Select(m => $"{m.Key} ({m.Locale})"));
                yield return new CheckIssue(use.Document.File, use.Line,
                    $"{use.Document.Id ?? use.Document.File}: the literal {Quote(literal)} in '{use.Field}' equals the restext value of {keys}. " +
                    $"Compare by key instead (\"restext://{matches[0].Key}\"), or, if the match is intended, add " +
                    $"`- {YamlQuote(literal)}` to the {CheckId} check's literals: option in the project file.",
                    use.Document.Kind == DocumentKind.Passage ? use.Document.Id : null);
            }
        }
    }

    // Reported at the first key's default-locale entry, when the module has it: the finding is about
    // two keys, not about one place that uses them, so no passage can suppress it.
    private static IEnumerable<CheckIssue> CheckSharedKeys(ModuleCheckContext module, IReadOnlyList<LogicUse> uses, RestextSet restext, Allowlist allowlist)
    {
        var referenced = uses.SelectMany(u => u.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var groups = referenced
            .Select(k => (Key: k, Value: restext.Resolve(restext.DefaultLocale, k)))
            .Where(k => k.Value is not null)
            .GroupBy(k => k.Value!, StringComparer.Ordinal);
        var defaultEntries = module.Restext.GetValueOrDefault(restext.DefaultLocale) ?? [];

        foreach (var group in groups)
        {
            var keys = group.Select(g => g.Key).ToList();
            for (var i = 0; i < keys.Count; i++)
            {
                for (var j = i + 1; j < keys.Count; j++)
                {
                    var (a, b) = (keys[i], keys[j]);
                    if (allowlist.SharedKeys.Contains((a, b)))
                    {
                        continue;
                    }

                    var locale = restext.Locales.FirstOrDefault(l =>
                        !string.Equals(restext.Resolve(l, a), restext.Resolve(l, b), StringComparison.Ordinal));
                    if (locale is null)
                    {
                        continue;
                    }

                    var at = defaultEntries.FirstOrDefault(e => e.Key == a);
                    yield return new CheckIssue(at?.File ?? "", at?.Line ?? 0,
                        $"The restext keys {a} and {b} are both used in logic and share the {restext.DefaultLocale} value " +
                        $"{Quote(group.Key)}, but differ in {locale} ({Quote(restext.Resolve(locale, a)!)} vs " +
                        $"{Quote(restext.Resolve(locale, b)!)}), so a value stored through one won't equal the other there. " +
                        $"Use one key at every site, or, if that's intended, add `- [{YamlQuote(a)}, {YamlQuote(b)}]` to the " +
                        $"{CheckId} check's shared_keys: option in the project file.");
                }
            }
        }
    }

    private static string Quote(string value) => $"\"{value}\"";

    private static string YamlQuote(string value) => $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    // One logic field's value, with the string literals it compares against and the restext keys it names.
    private sealed record LogicUse(ModuleDocument Document, int Line, string Field, IReadOnlyList<string> Literals, IReadOnlyList<string> Keys);

    private static List<LogicUse> CollectUses(ModuleDocument document)
    {
        var uses = new List<LogicUse>();
        Walk(document.Root, document, uses);
        return uses;
    }

    private static void Walk(YamlNode node, ModuleDocument document, List<LogicUse> uses)
    {
        switch (node)
        {
            case YamlMappingNode map:
                foreach (var (keyNode, value) in map.Children)
                {
                    if (keyNode is YamlScalarNode { Value: { } key } && LogicFields.Contains(key))
                    {
                        foreach (var scalar in Scalars(value))
                        {
                            uses.Add(ReadUse(document, key, scalar));
                        }

                        if (value is YamlScalarNode)
                        {
                            continue;
                        }
                    }

                    Walk(value, document, uses);
                }

                break;

            case YamlSequenceNode sequence:
                foreach (var child in sequence.Children)
                {
                    Walk(child, document, uses);
                }

                break;
        }
    }

    // A logic field holds one scalar, except `match`, which may also hold a list of them.
    private static IEnumerable<YamlScalarNode> Scalars(YamlNode value) => value switch
    {
        YamlScalarNode { Value: not null } s => [s],
        YamlSequenceNode seq => seq.Children.OfType<YamlScalarNode>().Where(c => c.Value is not null),
        _ => [],
    };

    private static LogicUse ReadUse(ModuleDocument document, string field, YamlScalarNode scalar)
    {
        var value = scalar.Value!;
        var keys = RestextKeyPattern().Matches(value).Select(m => m.Groups[1].Value).ToList();

        var isExpression = value.StartsWith("${", StringComparison.Ordinal) && value.EndsWith('}');
        List<string> literals;
        if (field is "expr" or "if")
        {
            literals = QuotedLiterals(isExpression ? value[2..^1] : value);
        }
        else if (isExpression)
        {
            literals = QuotedLiterals(value[2..^1]);
        }
        else if (field == "match")
        {
            // A match value is a pattern; its operator (`=yes`, `!=yes`) isn't part of the compared text,
            // and a numeric pattern compares numbers, not display text.
            var operand = PatternOperatorPattern().Replace(value, "");
            literals = int.TryParse(operand, out _) ? [] : [operand];
        }
        else
        {
            literals = [value];
        }

        return new LogicUse(document, (int)scalar.Start.Line, field, literals.Distinct(StringComparer.Ordinal).ToList(), keys);
    }

    private static List<string> QuotedLiterals(string expression)
    {
        var literals = new List<string>();
        for (var i = 0; i < expression.Length; i++)
        {
            if (expression[i] != '"')
            {
                continue;
            }

            var literal = new StringBuilder();
            for (i++; i < expression.Length && expression[i] != '"'; i++)
            {
                if (expression[i] == '\\' && i + 1 < expression.Length)
                {
                    i++;
                }

                literal.Append(expression[i]);
            }

            literals.Add(literal.ToString());
        }

        return literals;
    }

    [GeneratedRegex(@"restext://([A-Za-z0-9_]+)")]
    private static partial Regex RestextKeyPattern();

    [GeneratedRegex(@"^(?:!=|>=|<=|=|>|<)")]
    private static partial Regex PatternOperatorPattern();

    // Every restext value the module could resolve, per locale: the module's own (overrides applied),
    // then its asset packs (a later pack wins), falling back to the module's default locale.
    private sealed class RestextSet
    {
        private readonly Dictionary<string, List<IReadOnlyDictionary<string, string>>> _tiersByLocale = new(StringComparer.Ordinal);

        public RestextSet(ModuleCheckContext module)
        {
            DefaultLocale = module.DefaultLocale;
            foreach (var source in module.AssetPackRestext.Reverse().Prepend(module.Restext))
            {
                foreach (var (locale, entries) in source.OrderBy(l => l.Key, StringComparer.Ordinal))
                {
                    if (!_tiersByLocale.TryGetValue(locale, out var tiers))
                    {
                        _tiersByLocale[locale] = tiers = [];
                    }

                    tiers.Add(entries.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal));
                }
            }
        }

        public string DefaultLocale { get; }

        public IEnumerable<string> Locales => _tiersByLocale.Keys.Where(l => l != DefaultLocale).Order(StringComparer.Ordinal);

        public string? Resolve(string locale, string key)
        {
            foreach (var l in locale == DefaultLocale ? [locale] : new[] { locale, DefaultLocale })
            {
                if (_tiersByLocale.TryGetValue(l, out var tiers))
                {
                    foreach (var tier in tiers)
                    {
                        if (tier.TryGetValue(key, out var value))
                        {
                            return value;
                        }
                    }
                }
            }

            return null;
        }

        public List<(string Key, string Locale)> KeysWithValue(string value) =>
            [.. _tiersByLocale
                .OrderBy(t => t.Key, StringComparer.Ordinal)
                .SelectMany(t => t.Value.SelectMany(tier => tier).Where(e => e.Value == value).Select(e => (e.Key, Locale: t.Key)))
                .Distinct()];
    }

    private sealed class Allowlist
    {
        public HashSet<string> Literals { get; } = new(StringComparer.Ordinal);

        // Stored with the two keys in ordinal order, the order findings name them in.
        public HashSet<(string, string)> SharedKeys { get; } = [];

        public static Allowlist Read(YamlMappingNode options)
        {
            var allowlist = new Allowlist();
            if (options.Children.TryGetValue(new YamlScalarNode("literals"), out var literals) && literals is YamlSequenceNode literalList)
            {
                foreach (var literal in literalList.Children.OfType<YamlScalarNode>())
                {
                    allowlist.Literals.Add(literal.Value ?? "");
                }
            }

            if (options.Children.TryGetValue(new YamlScalarNode("shared_keys"), out var pairs) && pairs is YamlSequenceNode pairList)
            {
                foreach (var pair in pairList.Children.OfType<YamlSequenceNode>())
                {
                    var keys = pair.Children.OfType<YamlScalarNode>().Select(k => k.Value ?? "").Order(StringComparer.Ordinal).ToList();
                    if (keys.Count == 2)
                    {
                        allowlist.SharedKeys.Add((keys[0], keys[1]));
                    }
                }
            }

            return allowlist;
        }
    }
}

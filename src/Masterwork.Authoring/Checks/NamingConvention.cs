using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>One restext key of a module, where it's written, and what its name says it is.</summary>
/// <param name="Key">The key.</param>
/// <param name="File">The restext file it's reported in: the default locale's when it has the key.</param>
/// <param name="Line">The 1-based line of its entry in <paramref name="File"/>.</param>
/// <param name="Stem">
/// The passage ID the key starts with (the longest that matches), or null for a shared key. A key
/// starts with a passage ID when it equals it or continues it with <c>_</c>.
/// </param>
internal sealed record NamedKey(string Key, string File, int Line, string? Stem)
{
    /// <summary>The <c>_</c>-separated parts after the stem and its <c>_</c>: empty for a shared key or a key that is only its stem.</summary>
    public string[] Parts => Stem is null || Tail.Length == 0 ? [] : Tail.Split('_');

    /// <summary>The part of the key that follows its stem, or the whole key for a shared key.</summary>
    public string Tail => Stem is null ? Key : Key.Length == Stem.Length ? "" : Key[(Stem.Length + 1)..];

    /// <summary>
    /// Whether the key has a run's shape, <c>&lt;PassageId&gt;_&lt;Role&gt;_&lt;digits&gt;</c>, however its
    /// number is padded: <c>run-numbering</c> checks the number.
    /// </summary>
    public bool IsRunMember => Parts is [var role, var number] && NamingConvention.IsRole(role) && number.All(char.IsAsciiDigit) && number.Length > 0;

    /// <summary>
    /// Whether the key has a random-pool member's shape, <c>&lt;PassageId&gt;_&lt;Pool&gt;_&lt;N&gt;</c>: a pool
    /// name that isn't a role word and a number without padding.
    /// </summary>
    public bool IsPoolMember =>
        Parts is [var pool, var number] && pool.Length > 0 && char.IsAsciiLetter(pool[0]) && !NamingConvention.IsRole(pool) &&
        number.Length > 0 && number[0] != '0' && number.All(char.IsAsciiDigit);
}

/// <summary>
/// What the naming checks share: the role words, the module's restext keys classified by stem, and its
/// declared variables. The convention itself is <c>docs/naming-convention.md</c>.
/// </summary>
internal static partial class NamingConvention
{
    /// <summary>Where the convention is written down, for check messages.</summary>
    public const string Doc = "docs/naming-convention.md";

    /// <summary>The role words a passage key's passage ID is followed by, in the convention's order.</summary>
    public static IReadOnlyList<string> Roles { get; } = ["Title", "Subtitle", "Heading", "Narrative", "Directive", "Click", "Choice", "Prompt", "Button"];

    /// <summary>The role words as a list for a message.</summary>
    public static string RoleList { get; } = string.Join(", ", Roles);

    public static bool IsRole(string word) => Roles.Contains(word, StringComparer.Ordinal);

    /// <summary>
    /// Every restext key of the module, once, in every locale: reported at the default locale's entry when
    /// it has the key, else at the first locale (by name) that does. Asset packs' keys aren't the module's.
    /// </summary>
    public static List<NamedKey> Keys(ModuleCheckContext module)
    {
        // Longest first, so a key takes the longest passage ID it starts with.
        var passageIds = PassageIds(module).OrderByDescending(id => id.Length).ToList();
        var locales = module.Restext.Keys
            .OrderBy(l => l == module.DefaultLocale ? 0 : 1)
            .ThenBy(l => l, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keys = new List<NamedKey>();
        foreach (var entry in locales.SelectMany(l => module.Restext[l]))
        {
            if (seen.Add(entry.Key))
            {
                var stem = passageIds.FirstOrDefault(id =>
                    entry.Key.StartsWith(id, StringComparison.Ordinal) && (entry.Key.Length == id.Length || entry.Key[id.Length] == '_'));
                keys.Add(new NamedKey(entry.Key, entry.File, entry.Line, stem));
            }
        }

        return keys;
    }

    /// <summary>The IDs of the passages the module loads.</summary>
    public static HashSet<string> PassageIds(ModuleCheckContext module) =>
        module.Passages.Select(p => p.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The module's own declared session variables, where each is declared: the keys under
    /// <c>variables:</c> and the legacy <c>standard_variables:</c> entries, in <c>_variables.yaml</c> and
    /// <c>variables/</c>. Reserved names (starting with <c>_</c>) are left out.
    /// </summary>
    public static IEnumerable<DeclaredVariable> Variables(ModuleCheckContext module)
    {
        foreach (var document in module.Documents.Where(d => d.Kind == DocumentKind.Variables))
        {
            var names =
                (Child(document.Root, "variables") as YamlMappingNode)?.Children.Keys.OfType<YamlScalarNode>()
                ?? [];
            var standard =
                (Child(document.Root, "standard_variables") as YamlSequenceNode)?.Children.OfType<YamlScalarNode>()
                ?? [];
            foreach (var name in names.Concat(standard).Where(n => n.Value is { Length: > 0 } v && v[0] != '_'))
            {
                yield return new DeclaredVariable(name.Value!, document.File, (int)name.Start.Line);
            }
        }
    }

    /// <summary>
    /// Splits off a variable's allowed suffix: <c>_next</c>, <c>_next2</c> and on (<paramref name="Base"/>
    /// is then a passage ID or camelCase), or <c>_submitted</c> (its base variable).
    /// </summary>
    public static (string Base, string Suffix) SplitSuffix(string name)
    {
        var match = SuffixPattern().Match(name);
        return match.Success ? (match.Groups["base"].Value, match.Groups["suffix"].Value) : (name, "");
    }

    /// <summary>Whether a suffix is a next-passage variable's: <c>_next</c>, <c>_next2</c> and on.</summary>
    public static bool IsNextSuffix(string suffix) => suffix.StartsWith("_next", StringComparison.Ordinal);

    /// <summary>
    /// Whether a split name is <c>&lt;PassageId&gt;_next</c> (or <c>_next2</c> and on) for a passage the
    /// module loads, whose base is that passage's ID rather than a description of the value.
    /// </summary>
    public static bool IsNextPassageVariable(string name, string suffix, IReadOnlySet<string> passageIds) =>
        IsNextSuffix(suffix) && passageIds.Contains(name);

    /// <summary>Whether a name is camelCase: a lower-case ASCII letter, then ASCII letters and digits.</summary>
    public static bool IsCamelCase(string name) => CamelCasePattern().IsMatch(name);

    [GeneratedRegex(@"^(?<base>.+?)(?<suffix>_next(?:[2-9]|[1-9][0-9]+)?|_submitted)$")]
    private static partial Regex SuffixPattern();

    [GeneratedRegex(@"^[a-z][A-Za-z0-9]*$")]
    private static partial Regex CamelCasePattern();

    private static YamlNode? Child(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    /// <summary>A message's closing pointer to one section of the convention.</summary>
    public static string SeeSection(string anchor) => $" See {Doc}#{anchor}.";
}

/// <summary>A session variable the module declares, and where.</summary>
internal sealed record DeclaredVariable(string Name, string File, int Line);

using Masterwork.Authoring.Joins;
using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;
using Masterwork.Translation;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>fragment-join</c> check: where two pieces of text meet, there's a space between them and none
/// before a full stop or comma. It reads the passages and the restext together, in every locale, and follows
/// each path through a passage's conditions. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class FragmentJoinCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "fragment-join";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var declared = module.Variables ?? new Dictionary<string, VarDef>();
        var texts = new ReferencedTexts(module);
        var locales = module.Restext.Keys.DefaultIfEmpty(module.DefaultLocale)
            .OrderBy(l => l == module.DefaultLocale ? 0 : 1).ThenBy(l => l, StringComparer.Ordinal).ToList();
        foreach (var document in module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout))
        {
            // Each join once, with the locales that break it. The first one's text is shown.
            var found = locales
                .SelectMany(locale => BrokenJoins(document.Root, locale, declared, texts, target => SetBy(target, module.PassagesById, [])).Select(join => (Join: join, Locale: locale)))
                .GroupBy(f => (f.Join.MissingSpace, f.Join.Line, f.Join.Before, f.Join.After));
            foreach (var same in found)
            {
                var join = same.First().Join;
                yield return new CheckIssue(document.File, join.Line,
                    $"{document.Id ?? document.File}: {(join.MissingSpace ? "no space between" : "a space before the full stop or comma, between")} " +
                    $"{Describe(join.Before, join.Left, isEnd: true)} and {Describe(join.After, join.Right, isEnd: false)}, " +
                    $"in {string.Join(" and ", same.Select(f => f.Locale).Distinct())}. " +
                    (join.MissingSpace ? "Put a space at the edge of one of them, or join them into one string." : "Move the space, or join them into one string."),
                    document.Kind == DocumentKind.Passage ? document.Id : null);
            }
        }
    }

    private static List<BrokenJoin> BrokenJoins(
        YamlMappingNode root, string locale, IReadOnlyDictionary<string, VarDef> declared, ReferencedTexts texts, Func<string, IReadOnlySet<string>?> setBy)
    {
        string? Restext(string key) => texts.Of(key).FirstOrDefault(t => t.Locale == locale)?.Text;

        var separatesWords = SeparatesWords(locale);
        var broken = new List<BrokenJoin>();
        new JoinWalker(new PathReader(declared, Restext), Restext, setBy, join =>
        {
            if (separatesWords || !join.MissingSpace)
            {
                broken.Add(join);
            }
        }).Walk(root);
        return broken;
    }

    // The variables a passage sets when it's included, with those of the passages it includes itself. Null when a
    // target is computed or names no passage.
    private static HashSet<string>? SetBy(string target, IReadOnlyDictionary<string, ModuleDocument> passages, HashSet<string> reading)
    {
        if (!passages.TryGetValue(target, out var passage))
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.Ordinal);
        if (!reading.Add(target))
        {
            return set;
        }

        foreach (var node in PassageNodes.All(passage.Root))
        {
            switch (PassageNodes.Type(node))
            {
                case "let" or "assign" or "foreach" when PassageNodes.Scalar(node, "var")?.Value is { } variable:
                    set.Add(ModuleScanner.RootOf(variable));
                    break;
                case "include_passage":
                    if (SetBy(PassageNodes.Scalar(node, "target")?.Value ?? "", passages, reading) is not { } inner)
                    {
                        return null;
                    }

                    set.UnionWith(inner);
                    break;
            }
        }

        return set;
    }

    private static bool SeparatesWords(string locale)
    {
        try
        {
            return TranslationLocale.For(locale).SeparatesWords;
        }
        catch (FormatException)
        {
            // Not a locale code, so nothing is known about its language.
            return true;
        }
    }

    // The few words nearest the join, with the key they're from.
    private static string Describe(Piece piece, string text, bool isEnd)
    {
        const int Shown = 25;
        var excerpt = text.Length <= Shown ? text : isEnd ? "…" + text[^Shown..] : text[..Shown] + "…";
        return $"\"{excerpt.Replace(PieceText.Word, "{…}").Replace(PieceText.Number, "{…}")}\"{(piece.Key is null ? "" : $" ({piece.Key})")}";
    }
}

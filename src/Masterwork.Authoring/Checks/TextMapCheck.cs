using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>text-map</c> check: a text map keyed by a choice or a bool has a text for every key or a <c>default:</c>,
/// its texts draw nothing at random and don't lead back to itself, and no let or loop variable has its name, ignoring
/// case. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class TextMapCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "text-map";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        if (module.Declarations is not { TextMaps: { Count: > 0 } textMaps })
        {
            return [];
        }

        var texts = new ReferencedTexts(module);
        var written = textMaps.Values.ToDictionary(m => m.Name, m => Written(m, texts), StringComparer.Ordinal);

        // A later file replaces an earlier one's text map, so only the last declaration of a name counts.
        var own = DeclaredNames.Of(module).Where(n => n.Kind == DeclaredNameKind.TextMap).GroupBy(n => n.Name, StringComparer.Ordinal).Select(g => g.Last()).ToList();
        return own.SelectMany(n => Texts(textMaps[n.Name], written[n.Name]).Select(problem => new CheckIssue(n.File, n.Line, problem)))
            .Concat(Loops(own, written))
            .Concat(module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout).SelectMany(d => Lets(d, textMaps.Keys)));
    }

    private static IEnumerable<string> Texts(TextMapDef textMap, IReadOnlyList<string> written)
    {
        var keys = textMap.KeyType.Values ?? (textMap.KeyType.VarType == VarKind.Boolean ? ["true", "false"] : []);
        if (textMap.Default is null && keys.Where(k => !textMap.Texts.ContainsKey(k)).ToList() is { Count: > 0 } missing)
        {
            yield return $"The text map '{textMap.Name}' has no text for {string.Join(", ", missing)}. Add {(missing.Count == 1 ? "it" : "them")}, or a default: for the keys it leaves out.";
        }

        if (written.Any(DrawsAtRandom))
        {
            yield return $"A text of the text map '{textMap.Name}' draws at random, so it could differ each time it's read. Draw in a passage, and store or show the result there.";
        }
    }

    private static bool DrawsAtRandom(string text)
    {
        try
        {
            return ValueNames.SeedKeysInTemplate(text).Count > 0;
        }
        catch (ExprParseException)
        {
            return false; // undeclared-variable reports it.
        }
    }

    // A text map's texts as written, with the restext they lead to in every locale.
    private static List<string> Written(TextMapDef textMap, ReferencedTexts texts)
    {
        var written = textMap.Texts.Values.Concat(textMap.Default is { } fallback ? [fallback] : []).ToList();
        var followed = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < written.Count; i++)
        {
            foreach (var key in ModuleScanner.RestextReference().Matches(written[i]).Select(m => m.Groups[1].Value).Where(followed.Add))
            {
                written.AddRange(texts.Of(key).Select(t => t.Text));
            }
        }

        return written;
    }

    // Each loop once, at the first of its text maps.
    private static IEnumerable<CheckIssue> Loops(List<DeclaredName> own, Dictionary<string, List<string>> written)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var textMap in own.Where(n => !reported.Contains(n.Name)))
        {
            if (WayBack(textMap.Name, written) is { } loop)
            {
                reported.UnionWith(loop);
                yield return new CheckIssue(textMap.File, textMap.Line,
                    $"The text map '{textMap.Name}' leads back to itself ({string.Join(" → ", loop)} → {textMap.Name}), so reading it could never end.");
            }
        }
    }

    // The shortest way from a text map through the ones its texts read and back to it, or null when there's none.
    private static List<string>? WayBack(string start, Dictionary<string, List<string>> written)
    {
        var ways = new Queue<List<string>>([[start]]);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (ways.TryDequeue(out var way))
        {
            foreach (var next in written.GetValueOrDefault(way[^1], []).SelectMany(t => TextMapNames.In(ScalarRole.Template, t)))
            {
                if (next == start)
                {
                    return way;
                }

                if (seen.Add(next))
                {
                    ways.Enqueue([.. way, next]);
                }
            }
        }

        return null;
    }

    private static IEnumerable<CheckIssue> Lets(ModuleDocument document, IEnumerable<string> textMaps)
    {
        foreach (var node in PassageNodes.All(document.Root).Where(n => PassageNodes.Type(n) is "let" or "foreach"))
        {
            if (PassageNodes.Scalar(node, "var") is { Value: { } name } variable &&
                textMaps.FirstOrDefault(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase)) is { } textMap)
            {
                yield return new CheckIssue(document.File, (int)variable.Start.Line,
                    $"{document.Id ?? document.File}: the {(PassageNodes.Type(node) == "let" ? "let" : "loop variable")} '{name}' has the name of the text map '{textMap}'. Give it another name.",
                    document.Kind == DocumentKind.Passage ? document.Id : null);
            }
        }
    }
}

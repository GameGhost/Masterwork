using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>duplicate-seed-key</c> check: each random call has a seed key of its own. Calls that share one share
/// its stream of draws, so changing one moves the other's. It counts the calls as written, so one that runs
/// many times is fine. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class DuplicateSeedKeyCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "duplicate-seed-key";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var written = module.Documents
            .Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout)
            .SelectMany(InDocument)
            .ToList();

        // Players see one locale, so each is counted on its own with the passages.
        var issues = new Issues();
        var locales = module.Restext.OrderBy(l => l.Key == module.DefaultLocale ? 0 : 1).ThenBy(l => l.Key, StringComparer.Ordinal).Select(l => l.Value);
        foreach (var restext in locales.Prepend([]))
        {
            foreach (var sites in written.Concat(restext.SelectMany(InRestext)).GroupBy(s => s.Key, StringComparer.Ordinal))
            {
                var first = sites.First();
                foreach (var site in sites.Skip(1))
                {
                    issues.Add(new CheckIssue(site.File, site.Line,
                        $"The seed key '{site.Key}' is already used at {first.File}:{first.Line}. Random calls that share a key share its draws, " +
                        "so changing one changes the other. Give each its own key, or draw once and keep the result.", site.Passage));
                }
            }
        }

        return issues.All;
    }

    private static IEnumerable<Site> InDocument(ModuleDocument document) =>
        from scalar in YamlValues.Walk(document.Root, FileRole.Passage).DistinctBy(s => s.Node.Start.Index)
        from key in Keys(scalar.Role, scalar.Node.Value ?? "")
        select new Site(key, document.File, (int)scalar.Node.Start.Line, document.Kind == DocumentKind.Passage ? document.Id : null);

    private static IEnumerable<Site> InRestext(RestextEntry entry) =>
        Keys(ScalarRole.Template, entry.Value).Select(key => new Site(key, entry.File, entry.Line, null));

    private static List<string> Keys(ScalarRole role, string value)
    {
        try
        {
            return role switch
            {
                ScalarRole.VariableName when ModuleScanner.IsPath(value) => ValueNames.SeedKeysInExpression(value),
                ScalarRole.Expression => ValueNames.SeedKeysInExpression(value),
                ScalarRole.WrappedExpression => ValueNames.SeedKeysInExpression(value[2..^1]),
                ScalarRole.Template => ValueNames.SeedKeysInTemplate(value),
                _ => [],
            };
        }
        catch (ExprParseException)
        {
            return []; // undeclared-variable reports it.
        }
    }

    private sealed record Site(string Key, string File, int Line, string? Passage);
}

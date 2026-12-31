using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>stale-preview</c> check: a generated preview comment points at the line its text is on and shows that
/// text. The packer's <c>previews</c> command rewrites them. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class StalePreviewCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "stale-preview";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var entries = ModulePreviews.Entries(module);
        foreach (var document in module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout or DocumentKind.Variables).DistinctBy(d => d.File))
        {
            foreach (var stale in RestextPreviews.FindStale(module.Source.Files[document.File].Text, ModulePreviews.Find(entries, document.File)))
            {
                yield return new CheckIssue(document.File, stale.Line,
                    (stale.Expected.Count == 0
                        ? "This restext preview isn't above a reference to a key the module has. "
                        : $"This restext preview has the wrong line or text. It should be: {string.Join(" and ", stale.Expected)}. ") +
                    "Run ModulePacker's previews command to regenerate them.",
                    document.Kind == DocumentKind.Passage ? document.Id : null);
            }
        }
    }
}

using Masterwork.Authoring.Names;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>unused-text-map</c> check: something reads each text map the module declares. A read in a passage, a
/// layout, save metadata, another text map or any restext counts, but not one in the text map's own texts. An asset
/// pack's text maps are for the modules that use it, so checking the pack alone reports none. Specified in
/// <c>docs/module-project.md</c>.
/// </summary>
public sealed class UnusedTextMapCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "unused-text-map";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var declared = DeclaredNames.Of(module).Where(n => n.Kind == DeclaredNameKind.TextMap).ToList();
        if (declared.Count == 0 || module.Documents.Any(d => d.Kind == DocumentKind.Manifest && PassageNodes.Scalar(d.Root, "type")?.Value == "assets"))
        {
            return [];
        }

        var read = module.Documents.SelectMany(ReadIn)
            .Concat(module.Restext.Values.SelectMany(entries => entries).SelectMany(e => TextMapNames.In(ScalarRole.Template, e.Value)))
            .ToHashSet(StringComparer.Ordinal);
        return declared.Where(n => !read.Contains(n.Name))
            .Select(n => new CheckIssue(n.File, n.Line, $"Nothing reads the text map '{n.Name}'. Delete it, or read it where its text is shown."));
    }

    private static IEnumerable<string> ReadIn(ModuleDocument document) =>
        YamlValues.Walk(document.Root, document.Role)
            .Where(s => s.Role != ScalarRole.TextMapDeclaration)
            .SelectMany(s => TextMapNames.In(s.Role, s.Node.Value ?? "").Where(name => document.Kind != DocumentKind.Variables || name != s.Owner));
}

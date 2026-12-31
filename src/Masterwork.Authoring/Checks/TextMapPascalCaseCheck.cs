using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>text-map-pascal-case</c> naming check: a text map's name is PascalCase, which tells it apart from a
/// variable where it's read. Reported at the declaration. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class TextMapPascalCaseCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "text-map-pascal-case";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options) =>
        NamingConvention.Names(module)
            .Where(n => n.Kind == DeclaredNameKind.TextMap && !NamingConvention.IsPascalCase(n.Name))
            .Select(n => new CheckIssue(n.File, n.Line,
                $"The text map '{n.Name}' isn't PascalCase: a text map starts with a capital letter and has no underscores." + NamingConvention.SeeSection("text-maps")));
}

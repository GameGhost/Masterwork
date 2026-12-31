using Masterwork.Authoring.Types;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>stored-text</c> check: a session variable holds nothing that depends on the language. It reports
/// text from restext or a text map that's stored in a session variable or compared, straight from a
/// <c>restext://</c> reference or a text map or through a let, and a choice value that's shown to players. Specified in
/// <c>docs/module-project.md</c>; the reasons are in <c>docs/adr/0010-session-variables-hold-no-localized-text.md</c>.
/// </summary>
public sealed class StoredTextCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "stored-text";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options) => module.ValuesBreaking(ValueRule.StoredText);
}

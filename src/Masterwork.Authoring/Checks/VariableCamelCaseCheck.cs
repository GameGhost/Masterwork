using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>variable-camel-case</c> naming check: a declared session variable is camelCase. A
/// <c>_next</c>/<c>_next2</c> suffix may follow a passage ID (case kept) or a camelCase name, a
/// <c>_submitted</c> suffix a camelCase base variable, and reserved names (starting with <c>_</c>) aren't
/// checked. Reported at the declaration, so no passage can suppress it. Specified in
/// <c>docs/module-project.md</c>.
/// </summary>
public sealed class VariableCamelCaseCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "variable-camel-case";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var passageIds = NamingConvention.PassageIds(module);
        foreach (var variable in NamingConvention.Variables(module))
        {
            var (name, suffix) = NamingConvention.SplitSuffix(variable.Name);
            if (NamingConvention.IsCamelCase(name) || suffix.StartsWith("_next", StringComparison.Ordinal) && passageIds.Contains(name))
            {
                continue;
            }

            var why = suffix.Length == 0 ? "" : $" before its {suffix} suffix";
            var allowed = suffix.StartsWith("_next", StringComparison.Ordinal)
                ? $" A next-passage variable is <PassageId>{suffix}, and '{name}' isn't the ID of a passage the module loads."
                : "";
            yield return new CheckIssue(variable.File, variable.Line,
                $"'{variable.Name}' isn't camelCase{why}: a variable starts with a lower-case letter and has no underscores, " +
                $"apart from a _next, _next2 or _submitted suffix.{allowed}" + NamingConvention.SeeSection("variables"));
        }
    }
}

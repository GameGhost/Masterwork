using Masterwork.Authoring.Types;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>variable-type</c> check: what a module stores in a session variable, compares it with and reads
/// from it fits the variable's declared type. It works out what each expression can give from the
/// declarations and the lets in scope, and reports only what can't be right, except for the key of a map
/// or a text map, which has to be shown to be one. The old <c>*_array</c> type names are reported too, in a module of format
/// v0.6 or later. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class VariableTypeCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "variable-type";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options) =>
        OldArrayNames(module).Concat(module.ValuesBreaking(ValueRule.VariableType));

    private static IEnumerable<CheckIssue> OldArrayNames(ModuleCheckContext module)
    {
        if (module.IsBeforeDeclaredTypes)
        {
            yield break;
        }

        foreach (var (file, name, type) in DeclaredNames.Of(module).Where(d => d.Kind is DeclaredNameKind.Variable or DeclaredNameKind.Field).Select(d => (d.File, d.Name, d.Type)))
        {
            if (type?.Value is { } old && old.EndsWith("_array", StringComparison.Ordinal) && VarKindText.TryParse(old, out _))
            {
                yield return new CheckIssue(file, (int)type.Start.Line,
                    $"'{name}' has the type '{old}', which v0.6 replaces: use {{ type: 'array', itemType: '{old[..^"_array".Length]}' }}, " +
                    "or a declared type as the itemType.");
            }
        }
    }
}

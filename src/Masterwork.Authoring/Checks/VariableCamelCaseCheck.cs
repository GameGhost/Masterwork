using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>variable-camel-case</c> naming check: a declared session variable, type, field and choice value is
/// camelCase, and a value may also be one capital letter. On a variable, a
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
        foreach (var declared in NamingConvention.Names(module).Where(n => n.Kind != DeclaredNameKind.TextMap))
        {
            var problem = declared.Kind switch
            {
                DeclaredNameKind.Variable => Variable(declared.Name, passageIds),
                DeclaredNameKind.Value => Value(declared),
                _ => Plain(declared),
            };
            if (problem is not null)
            {
                yield return new CheckIssue(declared.File, declared.Line, problem);
            }
        }
    }

    private static string? Variable(string variable, IReadOnlySet<string> passageIds)
    {
        var (name, suffix) = NamingConvention.SplitSuffix(variable);
        if (NamingConvention.IsCamelCase(name) || NamingConvention.IsNextPassageVariable(name, suffix, passageIds))
        {
            return null;
        }

        var why = suffix.Length == 0 ? "" : $" before its {suffix} suffix";
        var allowed = NamingConvention.IsNextSuffix(suffix)
            ? $" A next-passage variable is <PassageId>{suffix}, and '{name}' isn't the ID of a passage the module loads."
            : "";
        return $"'{variable}' isn't camelCase{why}: a variable starts with a lower-case letter and has no underscores, " +
            $"apart from a _next, _next2 or _submitted suffix.{allowed}" + NamingConvention.SeeSection("variables");
    }

    private static string? Plain(DeclaredName declared) => NamingConvention.IsCamelCase(declared.Name) ? null
        : declared.Kind == DeclaredNameKind.Type
            ? $"The type '{declared.Name}' isn't camelCase: a type starts with a lower-case letter and has no underscores." + NamingConvention.SeeSection("types-and-fields")
            : $"The field '{declared.Name}' of '{declared.Owner}' isn't camelCase: a field starts with a lower-case letter and has no underscores." + NamingConvention.SeeSection("types-and-fields");

    private static string? Value(DeclaredName declared) =>
        NamingConvention.IsCamelCase(declared.Name) || NamingConvention.IsCapitalLetter(declared.Name) ? null
            : $"The value '{declared.Name}' of '{declared.Owner}' isn't camelCase: a value starts with a lower-case letter and has no " +
              "spaces or underscores, unless it's one capital letter." + NamingConvention.SeeSection("logic-values");
}

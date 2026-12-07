using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>variable-type-marker</c> naming check: a declared session variable doesn't end in a type marker
/// from <see cref="Markers"/>, before any <c>_next</c>/<c>_submitted</c> suffix, slot digits and player
/// letter. A name that is only a marker (<c>strA</c>, a stat) isn't one. Reserved names (starting with
/// <c>_</c>) aren't checked. Reported at the declaration. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class VariableTypeMarkerCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "variable-type-marker";

    /// <summary>
    /// The type markers, matched case-sensitively at the end of a name. <c>Text</c> isn't one: in
    /// <c>playerCountText</c> it's the meaning. Lower-case <c>int</c> isn't either, since so many words end in it.
    /// </summary>
    public static IReadOnlyList<string> Markers { get; } = ["txt", "Txt", "str", "Str", "String", "arr", "Arr", "Array", "Int", "bool", "Bool"];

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
            if (suffix.StartsWith("_next", StringComparison.Ordinal) && passageIds.Contains(name))
            {
                // A next-passage variable's base is a passage ID, not a description of the value.
                continue;
            }

            if (MarkerAtEnd(name) is { } marker)
            {
                yield return new CheckIssue(variable.File, variable.Line,
                    $"'{variable.Name}' ends in the type marker '{marker}'. A variable's name says what the value means, " +
                    "not how it's stored: an array is a plural noun, a count ends in Count." +
                    NamingConvention.SeeSection("meaning-not-type"));
            }
        }
    }

    // The marker the name ends in, looking past slot digits and then a player letter; null when none,
    // or when the marker is all there is.
    private static string? MarkerAtEnd(string name)
    {
        var withoutDigits = name.TrimEnd("0123456789".ToCharArray());
        var withoutLetter = withoutDigits.Length > 1 && char.IsAsciiLetterUpper(withoutDigits[^1]) && !char.IsAsciiLetterUpper(withoutDigits[^2])
            ? withoutDigits[..^1]
            : withoutDigits;
        foreach (var candidate in new[] { name, withoutDigits, withoutLetter }.Distinct())
        {
            if (Markers.FirstOrDefault(m => candidate.Length > m.Length && candidate.EndsWith(m, StringComparison.Ordinal)) is { } marker)
            {
                return marker;
            }
        }

        return null;
    }
}

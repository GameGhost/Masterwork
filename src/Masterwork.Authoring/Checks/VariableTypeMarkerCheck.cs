using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>variable-type-marker</c> naming check: a declared session variable, type or field doesn't end in a type marker
/// (<c>txt</c>, <c>Str</c>, <c>Arr</c> and others), before any <c>_next</c>/<c>_submitted</c> suffix, slot digits and player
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
    private static readonly string[] Markers = ["txt", "Txt", "str", "Str", "String", "arr", "Arr", "Array", "Int", "bool", "Bool"];

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var passageIds = NamingConvention.PassageIds(module);
        foreach (var declared in NamingConvention.Names(module).Where(n => n.Kind is not (DeclaredNameKind.Value or DeclaredNameKind.TextMap)))
        {
            var name = declared.Name;
            if (declared.Kind == DeclaredNameKind.Variable)
            {
                (name, var suffix) = NamingConvention.SplitSuffix(name);
                if (NamingConvention.IsNextPassageVariable(name, suffix, passageIds))
                {
                    // A next-passage variable's base is a passage ID, not a description of the value.
                    continue;
                }
            }

            if (MarkerAtEnd(name) is { } marker)
            {
                var (what, whose) = declared.Kind switch
                {
                    DeclaredNameKind.Type => ($"The type '{declared.Name}'", "A type's"),
                    DeclaredNameKind.Field => ($"The field '{declared.Name}' of '{declared.Owner}'", "A field's"),
                    _ => ($"'{declared.Name}'", "A variable's"),
                };
                yield return new CheckIssue(declared.File, declared.Line,
                    $"{what} ends in the type marker '{marker}'. {whose} name says what the value means, " +
                    "not how it's stored: an array is a plural noun, a count ends in Count." +
                    NamingConvention.SeeSection("meaning-not-type"));
            }
        }
    }

    // The marker the name ends in, looking past slot digits and a player letter in either order; null
    // when none, or when the marker is all there is.
    private static string? MarkerAtEnd(string name)
    {
        var candidates = new[]
        {
            name,
            WithoutDigits(name),
            WithoutLetter(name),
            WithoutLetter(WithoutDigits(name)),
            WithoutDigits(WithoutLetter(name)),
        };
        foreach (var candidate in candidates.Distinct())
        {
            if (Markers.FirstOrDefault(m => candidate.Length > m.Length && candidate.EndsWith(m, StringComparison.Ordinal)) is { } marker)
            {
                return marker;
            }
        }

        return null;
    }

    private static string WithoutDigits(string name) => name.TrimEnd("0123456789".ToCharArray());

    // A single trailing capital after a non-capital is a player letter.
    private static string WithoutLetter(string name) =>
        name.Length > 1 && char.IsAsciiLetterUpper(name[^1]) && !char.IsAsciiLetterUpper(name[^2]) ? name[..^1] : name;
}

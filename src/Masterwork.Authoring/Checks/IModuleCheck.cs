using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// A module check: one rule run over a module's source, such as "numbered keys only in runs". A module
/// turns each check on and gives it a severity in its project file (<see cref="ProjectFile"/>).
/// </summary>
public interface IModuleCheck
{
    /// <summary>The id a project file and a passage's <c>suppress:</c> name the check by, in kebab case.</summary>
    string Id { get; }

    /// <summary>The severity the check runs at when the project file doesn't set one.</summary>
    CheckSeverity DefaultSeverity { get; }

    /// <summary>Checks <paramref name="module"/>, which reads nothing from disk, and returns what's wrong.</summary>
    /// <param name="module">The module as it loads.</param>
    /// <param name="options">The check's <c>options:</c> from the project file, or an empty mapping.</param>
    IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options);
}

/// <summary>One problem a check found. <see cref="ModuleChecker"/> gives it its check's id and severity.</summary>
/// <param name="File">The file relative to the module, with <c>/</c> separators.</param>
/// <param name="Line">The 1-based line in <paramref name="File"/>, or 0 when the problem has no one line.</param>
/// <param name="Message">What's wrong, worded for the module's author.</param>
/// <param name="Passage">
/// The id of the passage whose <c>suppress:</c> can hide this issue: the passage holding the node it's
/// in, or the passage a restext key's stem names. Null when nothing can suppress it, such as a finding
/// at a variable's declaration.
/// </param>
public sealed record CheckIssue(string File, int Line, string Message, string? Passage = null);

/// <summary>One finding of a module check, at the severity the module gave the check.</summary>
/// <param name="Check">The id of the check that found it.</param>
/// <param name="Severity">The severity it's reported at: never <see cref="CheckSeverity.Off"/>.</param>
/// <param name="File">The file relative to the module, with <c>/</c> separators, or empty for the module as a whole.</param>
/// <param name="Line">The 1-based line in <paramref name="File"/>, or 0 when the finding has no one line.</param>
/// <param name="Message">What's wrong, worded for the module's author.</param>
public sealed record CheckFinding(string Check, CheckSeverity Severity, string File, int Line, string Message);

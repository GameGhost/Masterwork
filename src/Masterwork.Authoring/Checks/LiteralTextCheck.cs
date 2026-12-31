using System.Text;
using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>literal-text</c> check: everything players read is in restext, where translators see it. It
/// reports a display field or a text map's text that holds anything besides <c>restext://</c> references, placeholders, icons
/// and formatting marks, even one space or full stop. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class LiteralTextCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "literal-text";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        foreach (var document in module.Documents.Where(d => d.Kind == DocumentKind.Variables))
        {
            foreach (var text in YamlValues.Walk(document.Root, FileRole.Variables).Where(s => s.Role == ScalarRole.Template))
            {
                if (Issue(document, text.Node, $"text map '{text.Owner}'", passage: null) is { } issue)
                {
                    yield return issue;
                }
            }
        }

        foreach (var document in module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout))
        {
            foreach (var field in DisplayFields.OfHeader(document.Root).Concat(PassageNodes.All(document.Root).SelectMany(DisplayFields.OfNode)))
            {
                if (Issue(document, field, document.Id ?? document.File, document.Kind == DocumentKind.Passage ? document.Id : null) is { } issue)
                {
                    yield return issue;
                }
            }
        }
    }

    private static CheckIssue? Issue(ModuleDocument document, YamlScalarNode field, string where, string? passage) =>
        Literal(field.Value ?? "") is not { Length: > 0 } literal ? null
            : new CheckIssue(document.File, (int)field.Start.Line,
                $"{where}: {Describe(literal)} is written here rather than in restext, so translators never see it. " +
                (string.IsNullOrWhiteSpace(literal)
                    ? "Delete it, or put a space that's needed at the edge of a restext string."
                    : "Give it a key, or move it into the string beside it."),
                passage);

    // What's left of a display field without its placeholders, icons, restext references and formatting marks.
    private static string Literal(string text)
    {
        var literal = new StringBuilder();
        var last = 0;
        foreach (var placeholder in TemplatePlaceholders.Find(text))
        {
            literal.Append(text, last, placeholder.Start - last);
            last = placeholder.End;
        }

        literal.Append(text, last, text.Length - last);
        return ModuleScanner.RestextReference().Replace(literal.ToString(), "").Replace("**", "").Replace("_", "");
    }

    private static string Describe(string literal) =>
        literal.Trim(' ').Length == 0 ? (literal.Length == 1 ? "a space" : "spaces")
        : string.IsNullOrWhiteSpace(literal) ? "a tab or line break"
        : $"'{literal.Trim()}'";
}

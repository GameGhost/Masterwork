using System.Text;
using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>literal-text</c> check: everything players read is in restext, where translators see it. It
/// reports a display field that holds anything besides <c>restext://</c> references, placeholders, icons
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
        foreach (var document in module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout))
        {
            foreach (var field in DisplayFields.OfHeader(document.Root).Concat(PassageNodes.All(document.Root).SelectMany(DisplayFields.OfNode)))
            {
                if (Literal(field.Value ?? "") is { Length: > 0 } literal)
                {
                    yield return new CheckIssue(document.File, (int)field.Start.Line,
                        $"{document.Id ?? document.File}: {Describe(literal)} is written here rather than in restext, so translators never see it. " +
                        (string.IsNullOrWhiteSpace(literal)
                            ? "Delete it, or put a space that's needed at the edge of a restext string."
                            : "Give it a key, or move it into the string beside it."),
                        document.Kind == DocumentKind.Passage ? document.Id : null);
                }
            }
        }
    }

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

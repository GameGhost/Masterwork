using Masterwork.Authoring.Names;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>in-place-popup-write</c> check: a popup that closes without going anywhere writes no session
/// variable. Accepting it makes no timeline entry, so stepping back and forward again loses the write.
/// Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class InPlacePopupWriteCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "in-place-popup-write";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var targets = new PassageTargets(module);
        foreach (var document in module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout))
        {
            foreach (var popup in All(document.Root).Where(n => Type(n) == "popup" && StaysInPlace(n)))
            {
                var written = new[] { "content", "onclose" }.SelectMany(field => Written(List(popup, field), document, targets, [])).Distinct().ToList();
                if (written.Count > 0)
                {
                    yield return new CheckIssue(document.File, (int)popup.Start.Line,
                        $"{document.Id ?? document.File}: this popup writes {string.Join(", ", written.Select(v => $"'{v}'"))} and stays on its passage. " +
                        "Accepting it makes no timeline entry, so stepping back and then forward loses the write. " +
                        "Write it at the passage's top level, in the block that shows the popup, or give the popup a target.",
                        document.Kind == DocumentKind.Passage ? document.Id : null);
                }
            }
        }
    }

    // Without an Okay button there's nothing to accept, but a link in the popup takes its writes along, and may
    // go nowhere itself.
    private static bool StaysInPlace(YamlMappingNode popup) =>
        Child(popup, "target") is null && (Child(popup, "okay") is not null
            ? !AlwaysLeaves(List(popup, "onclose"))
            : Own(List(popup, "content")).Any(n => Type(n) == "link" && Child(n, "target") is null && !AlwaysLeaves(List(n, "onclick"))));

    // What these nodes write, with the passages they include. `reading` holds the ones already being read.
    private static IEnumerable<string> Written(
        IReadOnlyList<YamlMappingNode> nodes, ModuleDocument document, PassageTargets targets, HashSet<string> reading) =>
        Own(nodes).SelectMany(node => Type(node) switch
        {
            "assign" when Scalar(node, "var")?.Value is { } variable => [variable],
            "include_passage" => targets.Of(document, Scalar(node, "target")?.Value ?? "").Where(reading.Add)
                .SelectMany(id => Written(List(targets.Passage(id).Root, "nodes"), targets.Passage(id), targets, reading)),
            _ => Enumerable.Empty<string>(),
        });

    // The nodes a popup runs itself. A popup or link inside it is accepted or followed on its own.
    private static IEnumerable<YamlMappingNode> Own(IReadOnlyList<YamlMappingNode> nodes) =>
        nodes.SelectMany(node => Type(node) is "popup" or "link" ? [node] : Inside(node).SelectMany(Own).Prepend(node));
}

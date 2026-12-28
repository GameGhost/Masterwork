using Masterwork.Authoring.Names;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>snapshot-label-fallback</c> check: every timeline entry has a name. It reports a link, popup or
/// <c>goto</c> that makes an entry with no label of its own on a passage with no title, since the timeline
/// then shows the passage's ID. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class SnapshotLabelFallbackCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "snapshot-label-fallback";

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
            foreach (var action in All(document.Root).Where(n => Type(n) is "link" or "popup"))
            {
                foreach (var (node, target) in UnlabelledEntries(action))
                {
                    var untitled = targets.Of(document, target)
                        .SelectMany(targets.Landings)
                        .Where(id => Scalar(targets.Passage(id).Root, "title")?.Value is null or "")
                        .Distinct()
                        .Order(StringComparer.Ordinal)
                        .ToList();
                    if (untitled.Count > 0)
                    {
                        yield return new CheckIssue(document.File, (int)node.Start.Line,
                            $"{document.Id ?? document.File}: this {Type(node)} makes a timeline entry on {string.Join(", ", untitled.Select(id => $"'{id}'"))}, " +
                            $"which {(untitled.Count == 1 ? "has" : "have")} no title, so the timeline shows the passage ID. " +
                            $"Give the passage a title, or this {Type(node)} a label: snapshot: 'restext://<key>'.",
                            document.Kind == DocumentKind.Passage ? document.Id : null);
                    }
                }
            }
        }
    }

    // The ways a link or popup can make an entry with no label: through its own target, unless a goto always
    // replaces that, and through each goto it runs, whose own snapshot replaces the action's.
    private static IEnumerable<(YamlMappingNode Node, string Target)> UnlabelledEntries(YamlMappingNode action)
    {
        // A popup without an Okay button is never accepted.
        if (Type(action) == "popup" && Child(action, "okay") is null)
        {
            yield break;
        }

        var own = Snapshots(action);
        var labelled = DisplayFields.TimelineLabel(action) is not null;
        var run = List(action, Type(action) == "link" ? "onclick" : "onclose");
        if (own == true && !labelled && !AlwaysLeaves(run) && Scalar(action, "target")?.Value is { } target)
        {
            yield return (action, target);
        }

        foreach (var go in PassageTargets.Gotos(run))
        {
            if ((Snapshots(go) ?? own) == true && !labelled && DisplayFields.TimelineLabel(go) is null && Scalar(go, "target")?.Value is { } next)
            {
                yield return (go, next);
            }
        }
    }

    // Whether a node's snapshot: makes an entry, or null when it has none.
    private static bool? Snapshots(YamlMappingNode node) =>
        Scalar(node, "snapshot")?.Value is { } value ? !bool.TryParse(value, out var makes) || makes : null;
}

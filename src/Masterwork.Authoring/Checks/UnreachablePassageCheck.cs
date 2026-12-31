using Masterwork.Authoring.Names;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>unreachable-passage</c> check: every passage can be reached from the module's start, through any
/// target in any branch. Conditions aren't evaluated, so a passage behind one that's never true counts as
/// reached. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class UnreachablePassageCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "unreachable-passage";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var passages = module.PassagesById;
        if (new PassageTargets(module).First is not { } start)
        {
            return passages.Count == 0 ? [] : [new CheckIssue("manifest.yaml", 0,
                "The module has no start: its manifest's entry: names no passage it has, and no passage is tagged Begins-Here. So no passage can be reached.")];
        }

        var lost = new Issues();
        var reached = ReachedFrom(start, module, lost);
        return lost.All.Count > 0 ? lost.All
            : from passage in passages.Values
              where !reached.Contains(passage.Id!)
              select new CheckIssue(passage.File, passage.IdLine,
                  $"'{passage.Id}' can't be reached from the module's start, '{start}'. Link to it, delete it, or suppress this check in it if it's kept on purpose.",
                  passage.Id);
    }

    /// <summary>The passages the module's start can lead to, or <see langword="null"/> when that can't be worked out.</summary>
    internal static IReadOnlySet<string>? Reachable(ModuleCheckContext module)
    {
        var lost = new Issues();
        return new PassageTargets(module).First is { } start && ReachedFrom(start, module, lost) is var reached && lost.All.Count == 0 ? reached : null;
    }

    // A value counts once a passage that assigns it is reached, which can lead to more passages.
    private static HashSet<string> ReachedFrom(string start, ModuleCheckContext module, Issues lost)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal) { start };
        for (var before = 0; before < reached.Count;)
        {
            before = reached.Count;
            Follow(module, reached, lost);
        }

        return reached;
    }

    // Adds every passage the reached ones, and the layouts drawn around them, lead to. Targets that could lead
    // anywhere go to `lost`.
    private static void Follow(ModuleCheckContext module, HashSet<string> reached, Issues lost)
    {
        var known = reached.ToHashSet(StringComparer.Ordinal);
        var targets = new PassageTargets(module, known.Contains);
        var waiting = new Queue<ModuleDocument>(module.Documents.Where(d => d.Kind == DocumentKind.Layout).Concat(reached.Select(id => module.PassagesById[id])));
        while (waiting.TryDequeue(out var document))
        {
            foreach (var target in All(document.Root).Select(n => Scalar(n, "target")).OfType<YamlScalarNode>())
            {
                var ids = targets.Of(document, target.Value ?? "", out var followed);
                if (!followed)
                {
                    lost.Add(new CheckIssue(document.File, (int)target.Start.Line,
                        $"{document.Id ?? document.File}: where the target {target.Value} leads can't be worked out, so no passage can be called unreachable. " +
                        "Write out the ID of each passage it can go to.",
                        document.Kind == DocumentKind.Passage ? document.Id : null));
                }

                foreach (var id in ids.Where(reached.Add))
                {
                    waiting.Enqueue(module.PassagesById[id]);
                }
            }
        }
    }
}

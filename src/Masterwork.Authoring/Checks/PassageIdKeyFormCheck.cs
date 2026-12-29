using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>passage-id-key-form</c> naming check: a passage ID is a valid restext key (ASCII letters, digits
/// and <c>_</c>, not starting with a digit), so its keys start with the ID itself. Specified in
/// <c>docs/module-project.md</c>.
/// </summary>
public sealed class PassageIdKeyFormCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "passage-id-key-form";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options) =>
        from passage in module.Passages
        where passage.Id is not null && RestextKeys.FromPassageId(passage.Id) != passage.Id
        select new CheckIssue(passage.File, (int)Scalar(passage.Root, "passage_id")!.Start.Line,
            $"The passage ID '{passage.Id}' isn't a valid key: an ID has only ASCII letters, digits and _, and doesn't start with a digit." +
            NamingConvention.SeeSection("passages"), passage.Id);
}

using Masterwork.Authoring.Renames;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>passage-file-name</c> naming check: a passage's file is <c>&lt;PassageId&gt;.mws.yaml</c>, so a
/// passage is found by its ID. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class PassageFileNameCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "passage-file-name";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options) =>
        from passage in module.Passages
        where passage.Id is not null
        let expected = passage.Id + PassageFiles.PassageExtension
        where PassageFiles.NameOf(passage.File) != expected
        select new CheckIssue(passage.File, (int)Scalar(passage.Root, "passage_id")!.Start.Line,
            $"The file of passage '{passage.Id}' isn't named after it: name it {expected}." + NamingConvention.SeeSection("passages"), passage.Id);
}

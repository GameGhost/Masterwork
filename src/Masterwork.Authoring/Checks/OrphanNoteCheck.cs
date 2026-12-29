using Masterwork.Authoring.Renames;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>orphan-note</c> check: a module note in a passage folder that is named after no passage, as when
/// its passage was renamed or deleted by hand. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class OrphanNoteCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "orphan-note";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options) =>
        from folder in module.PassageFolders
        where folder.Length > 0 // Markdown at the module root, such as a README, isn't about a passage.
        from path in module.Source.Files.Keys
        where ModuleCheckContext.InFolder(path, folder, PassageFiles.NoteExtension)
        let stem = path[..^PassageFiles.NoteExtension.Length]
        where !module.PassagesById.ContainsKey(PassageFiles.NameOf(stem)) && !module.Source.Files.ContainsKey(stem + PassageFiles.PassageExtension)
        select new CheckIssue(path, 0,
            "This note matches no passage. Name it after its passage, <PassageId>.md, or move it out of the passages folder.");

}

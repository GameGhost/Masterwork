using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Names;

/// <summary>What a module file is, which decides where names can appear in it.</summary>
internal enum FileRole
{
    /// <summary>A passage or layout document (<c>*.mws.yaml</c>).</summary>
    Passage,

    /// <summary><c>_variables.yaml</c> or a file in <c>variables/</c>: variable declarations.</summary>
    Variables,

    /// <summary><c>manifest.yaml</c>, whose <c>save_metadata</c> reads variables.</summary>
    Manifest,

    /// <summary>A <c>.restext</c> file, at the root or in <c>.source/</c>.</summary>
    Restext,

    /// <summary><c>.source/drafts.*.json</c>: draft translations by restext key.</summary>
    Drafts,

    /// <summary>
    /// Anything else in <c>.source/</c>: the original script, dated reports and the term bases, kept
    /// as they were written and never renamed.
    /// </summary>
    History,

    /// <summary>
    /// A passage test (<c>*.mwtest.yaml</c>): restext keys, and the passages it starts on, goes to and
    /// expects. A list of passages to capture (<c>*.mwcaptures.yaml</c>) names them the same way.
    /// </summary>
    PassageTest,

    /// <summary>The project file (<c>*.mwproj</c>): restext keys, and the words a check's <c>literals:</c> allows.</summary>
    Project,

    /// <summary>Any other YAML file, such as an allowlist: restext keys only.</summary>
    OtherYaml,

    /// <summary>Any other text file, such as a README: restext keys only.</summary>
    OtherText,
}

internal static class FileRoles
{
    public static FileRole Of(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        if (path.StartsWith(".source/", StringComparison.Ordinal))
        {
            return name.EndsWith(".restext", StringComparison.Ordinal) ? FileRole.Restext
                : name.StartsWith("drafts.", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal) ? FileRole.Drafts
                : FileRole.History;
        }

        return name.EndsWith(".mws.yaml", StringComparison.Ordinal) ? FileRole.Passage
            : path == "_variables.yaml" || (path.StartsWith("variables/", StringComparison.Ordinal) && name.EndsWith(".yaml", StringComparison.Ordinal)) ? FileRole.Variables
            : path == "manifest.yaml" ? FileRole.Manifest
            : name.EndsWith(".restext", StringComparison.Ordinal) ? FileRole.Restext
            : name.EndsWith(ModulePackage.PassageTestExtension, StringComparison.Ordinal) || name.EndsWith(ModulePackage.CaptureListExtension, StringComparison.Ordinal) ? FileRole.PassageTest
            : name.EndsWith(".mwproj", StringComparison.Ordinal) ? FileRole.Project
            : name.EndsWith(".yaml", StringComparison.Ordinal) || name.EndsWith(".yml", StringComparison.Ordinal) ? FileRole.OtherYaml
            : FileRole.OtherText;
    }
}

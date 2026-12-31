using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <summary>Reads a module manifest's <c>saves:</c> block.</summary>
internal static class SavesBlock
{
    /// <summary>
    /// <c>saves.min_version</c> from <paramref name="root"/>, or <see langword="null"/> when it's
    /// absent or isn't a version, which blocks no save.
    /// </summary>
    public static string? ParseMinVersion(YamlMappingNode root, string moduleVersion, YamlParseContext ctx)
    {
        if (MinVersionBlock.Parse(root, "saves", ctx) is not { } minVersion)
        {
            return null;
        }

        if (SemVer.Compare(minVersion, moduleVersion) > 0)
        {
            ctx.Warn("saves_min_version_above_version", $"saves.min_version '{minVersion}' is newer than the module's own version '{moduleVersion}', so the module refuses the saves it writes");
        }

        return minVersion;
    }
}

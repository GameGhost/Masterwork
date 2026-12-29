using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <summary>Reads the <c>app:</c> block, which every kind of package manifest may have.</summary>
internal static class AppBlock
{
    /// <summary>
    /// <c>app.min_version</c> from <paramref name="root"/>, or <see langword="null"/> when it's
    /// absent or isn't a version, which lets any app install the package.
    /// </summary>
    public static string? ParseMinVersion(YamlMappingNode root, YamlParseContext ctx)
    {
        if (root.GetMapping("app", ctx) is not { } app)
        {
            return null;
        }

        app.WarnUnmatchedFields(ctx, "app", "min_version");
        if (app.GetString("min_version", ctx) is not { } minVersion)
        {
            return null;
        }

        if (!SemVer.IsValid(minVersion))
        {
            ctx.Warn("invalid_app_min_version", $"app.min_version '{minVersion}' isn't a version; ignoring it");
            return null;
        }

        return minVersion;
    }
}

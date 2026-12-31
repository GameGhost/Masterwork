using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <summary>Reads a manifest block whose only field is a <c>min_version</c>, such as <c>app:</c> or <c>saves:</c>.</summary>
internal static class MinVersionBlock
{
    /// <summary>
    /// <c>min_version</c> from the block <paramref name="name"/> of <paramref name="root"/>, or
    /// <see langword="null"/> when it's absent or isn't a version (an <c>invalid_{name}_min_version</c> warning).
    /// </summary>
    public static string? Parse(YamlMappingNode root, string name, YamlParseContext ctx)
    {
        if (root.GetMapping(name, ctx) is not { } block)
        {
            return null;
        }

        block.WarnUnmatchedFields(ctx, name, "min_version");
        if (block.GetString("min_version", ctx) is not { } minVersion)
        {
            return null;
        }

        if (!SemVer.IsValid(minVersion))
        {
            ctx.Warn($"invalid_{name}_min_version", $"{name}.min_version '{minVersion}' isn't a version; ignoring it");
            return null;
        }

        return minVersion;
    }
}

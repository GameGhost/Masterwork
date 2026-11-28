using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>Reads display metadata from a manifest a store kept at install.</summary>
public static class StoredManifests
{
    /// <summary>
    /// The metadata <paramref name="parse"/> reads from <paramref name="yaml"/>, or
    /// <see cref="PackageMetadata.None"/> when there's no manifest or it can't be read, so one bad
    /// manifest leaves its entry titled by id instead of failing the whole listing.
    /// </summary>
    public static PackageMetadata MetadataOf(string? yaml, Func<string, PackageMetadata> parse)
    {
        if (yaml is null)
        {
            return PackageMetadata.None;
        }

        try
        {
            return parse(yaml);
        }
        catch (Exception ex) when (ex is MwsParseException or YamlDotNet.Core.YamlException or InvalidCastException)
        {
            return PackageMetadata.None;
        }
    }
}

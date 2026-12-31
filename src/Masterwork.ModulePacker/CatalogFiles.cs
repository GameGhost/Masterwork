using Masterwork.ModuleFormat;

namespace Masterwork.ModulePacker;

/// <summary>Writes a built catalog to disk, along with the thumbnails published beside it.</summary>
public static class CatalogFiles
{
    // Windows and macOS file systems ignore case, so there a rewritten thumbnail can keep an existing
    // file's casing and must still count as written.
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Writes <paramref name="built"/>'s catalog to <paramref name="catalogPath"/> and its thumbnails
    /// relative to the catalog's directory, then deletes every other thumbnail image in that folder,
    /// so art the catalog no longer references (a retired module, or one whose thumbnail changed
    /// format) stops being published. Files that aren't thumbnail images are left alone.
    /// </summary>
    /// <returns>The full paths of the thumbnails deleted.</returns>
    public static IReadOnlyList<string> Write(string catalogPath, CatalogBuilder.Result built)
    {
        var catalogDirectory = Path.GetDirectoryName(Path.GetFullPath(catalogPath))!;
        Directory.CreateDirectory(catalogDirectory);
        File.WriteAllBytes(catalogPath, CatalogParser.Write(built.Catalog));

        var written = new HashSet<string>(PathComparer);
        foreach (var thumbnail in built.Thumbnails)
        {
            var thumbnailPath = Path.GetFullPath(Path.Combine(catalogDirectory, thumbnail.RelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(thumbnailPath)!);
            File.WriteAllBytes(thumbnailPath, thumbnail.Bytes);
            written.Add(thumbnailPath);
        }

        var thumbnailDirectory = Path.Combine(catalogDirectory, CatalogBuilder.ThumbnailDirectory);
        if (!Directory.Exists(thumbnailDirectory))
        {
            return [];
        }

        var removed = new List<string>();
        foreach (var file in Directory.GetFiles(thumbnailDirectory))
        {
            var isThumbnail = CatalogBuilder.ThumbnailExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
            if (isThumbnail && !written.Contains(Path.GetFullPath(file)))
            {
                File.Delete(file);
                removed.Add(file);
            }
        }

        return removed;
    }
}

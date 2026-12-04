using Masterwork.ModuleFormat;

namespace Masterwork.ModulePacker;

/// <summary>Writes a built catalog to disk, along with the thumbnails published beside it.</summary>
public static class CatalogFiles
{
    /// <summary>
    /// Writes <paramref name="built"/>'s catalog to <paramref name="catalogPath"/> and its thumbnails
    /// relative to the catalog's directory, then deletes every other file in that thumbnails folder,
    /// so art the catalog no longer references (a retired module, or one whose thumbnail changed
    /// format) stops being published.
    /// </summary>
    /// <returns>The full paths of the thumbnails deleted.</returns>
    public static IReadOnlyList<string> Write(string catalogPath, CatalogBuilder.Result built)
    {
        var catalogDirectory = Path.GetDirectoryName(Path.GetFullPath(catalogPath))!;
        Directory.CreateDirectory(catalogDirectory);
        File.WriteAllBytes(catalogPath, CatalogParser.Write(built.Catalog));

        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            if (!written.Contains(Path.GetFullPath(file)))
            {
                File.Delete(file);
                removed.Add(file);
            }
        }

        return removed;
    }
}

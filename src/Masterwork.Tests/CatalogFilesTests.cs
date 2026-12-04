using Masterwork.ModuleFormat;
using Masterwork.ModulePacker;

namespace Masterwork.Tests;

public sealed class CatalogFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mw-catalogfiles-test-" + Guid.NewGuid().ToString("n"));

    public CatalogFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string CatalogPath => Path.Combine(_root, "catalog.json");

    private string ThumbnailPath(string name) => Path.Combine(_root, "thumbnails", name);

    private static CatalogBuilder.Result Built(params CatalogBuilder.ThumbnailOutput[] thumbnails) =>
        new(new CatalogDocument { Format = CatalogFormatVersion.Current, Title = "Test", Entries = [] }, thumbnails);

    private static CatalogBuilder.ThumbnailOutput Thumbnail(string name, byte[] bytes) => new($"thumbnails/{name}", bytes);

    private void WriteExisting(string name, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_root, "thumbnails"));
        File.WriteAllBytes(ThumbnailPath(name), bytes);
    }

    [Fact]
    public void Write_WritesTheCatalogAndItsThumbnails()
    {
        CatalogFiles.Write(CatalogPath, Built(Thumbnail("renegade.cost_of_disease.webp", [1, 2, 3])));

        Assert.Equal("Test", CatalogParser.Parse(File.ReadAllBytes(CatalogPath)).Title);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(ThumbnailPath("renegade.cost_of_disease.webp")));
    }

    [Fact]
    public void Write_RemovesThumbnailsTheCatalogNoLongerWrites()
    {
        WriteExisting("renegade.cost_of_disease.png", [9, 9]);
        WriteExisting("renegade.retired_module.webp", [8, 8]);

        var removed = CatalogFiles.Write(CatalogPath, Built(Thumbnail("renegade.cost_of_disease.webp", [1, 2, 3])));

        Assert.Equal(["renegade.cost_of_disease.webp"], Directory.GetFiles(Path.Combine(_root, "thumbnails")).Select(Path.GetFileName));
        Assert.Equal(
            [ThumbnailPath("renegade.cost_of_disease.png"), ThumbnailPath("renegade.retired_module.webp")],
            removed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Write_KeepsAThumbnailItRewrites()
    {
        WriteExisting("renegade.cost_of_disease.webp", [9, 9]);

        var removed = CatalogFiles.Write(CatalogPath, Built(Thumbnail("renegade.cost_of_disease.webp", [1, 2, 3])));

        Assert.Empty(removed);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(ThumbnailPath("renegade.cost_of_disease.webp")));
    }

    [Fact]
    public void Write_LeavesFilesThatArentThumbnails()
    {
        WriteExisting(".gitkeep", []);
        WriteExisting("README.md", [1]);

        var removed = CatalogFiles.Write(CatalogPath, Built(Thumbnail("renegade.cost_of_disease.webp", [1, 2, 3])));

        Assert.Empty(removed);
        Assert.True(File.Exists(ThumbnailPath(".gitkeep")));
        Assert.True(File.Exists(ThumbnailPath("README.md")));
    }

    [Fact]
    public void Write_WithNoThumbnails_EmptiesAnExistingThumbnailsFolder()
    {
        WriteExisting("renegade.cost_of_disease.png", [9, 9]);

        CatalogFiles.Write(CatalogPath, Built());

        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "thumbnails")));
    }
}

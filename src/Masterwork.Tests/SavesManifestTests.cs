using Masterwork.App.Shared.Services;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class SavesManifestTests
{
    private static string Manifest(string savesYaml) => $"""
        id: 'x'
        title: 'X'
        version: '1.2.0'
        {savesYaml}
        """;

    private static ModuleManifest Parse(string savesYaml, ModuleWarnings? warnings = null) =>
        new ManifestParser().Parse(Manifest(savesYaml), warnings);

    [Fact]
    public void MinVersion_IsRead()
    {
        var warnings = new ModuleWarnings();

        var manifest = Parse("saves:\n  min_version: '1.0.0'", warnings);

        Assert.Equal("1.0.0", manifest.SavesMinVersion);
        Assert.Empty(warnings.Items);
    }

    [Fact]
    public void WithoutTheField_ThereIsNoFloor() => Assert.Null(Parse("").SavesMinVersion);

    [Fact]
    public void AVersionThatCannotBeRead_Warns_AndBlocksNothing()
    {
        var warnings = new ModuleWarnings();

        Assert.Null(Parse("saves:\n  min_version: 'one'", warnings).SavesMinVersion);
        Assert.Contains(warnings.Items, w => w.Kind == "invalid_saves_min_version");
    }

    // Such a module would refuse the very saves it writes.
    [Fact]
    public void AFloorAboveTheModulesOwnVersion_Warns()
    {
        var warnings = new ModuleWarnings();

        Parse("saves:\n  min_version: '1.3.0'", warnings);

        Assert.Contains(warnings.Items, w => w.Kind == "saves_min_version_above_version");
    }

    // The native store's index has no floor for a module installed by an app that predates it.
    [Fact]
    public void AnIndexEntry_TakesItsFloorAndMetadataFromTheStoredManifest()
    {
        var entry = new InstalledModule("x", "1.2.0", ["en-US"], "sha");

        var listed = entry.WithStoredManifest(Manifest("saves:\n  min_version: '1.0.0'"));

        Assert.Equal("1.0.0", listed.SavesMinVersion);
        Assert.Equal("X", listed.Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("title: [unclosed")]
    public void AnIndexEntryWithoutAReadableManifest_HasNoFloor(string? yaml) =>
        Assert.Null(new InstalledModule("x", "1.2.0", ["en-US"], "sha").WithStoredManifest(yaml).SavesMinVersion);
}

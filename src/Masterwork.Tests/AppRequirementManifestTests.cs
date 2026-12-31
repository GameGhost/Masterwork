using System.IO.Compression;
using System.Text;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

/// <summary><c>app: min_version:</c> in each kind of manifest, and in the catalog entry built from it.</summary>
public class AppRequirementManifestTests
{
    private const string ValidSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static string Manifest(string type, string appYaml) =>
        $"type: '{type}'\nid: 'x'\ntitle: 'X'\nversion: '1.0.0'\n"
        + (type == "voices" ? "for:\n  id: 'm'\n  min_version: '1.0.0'\nvoices:\n  en-US:\n  - id: 'reader'\n" : "")
        + appYaml;

    private static string? ParseMinVersion(string type, string appYaml, ModuleWarnings warnings) => type switch
    {
        "assets" => new AssetPackManifestParser().Parse(Manifest(type, appYaml), warnings).AppMinVersion,
        "voices" => new VoicePackManifestParser().Parse(Manifest(type, appYaml), warnings).AppMinVersion,
        _ => new ManifestParser().Parse(Manifest(type, appYaml), warnings).AppMinVersion,
    };

    private static CatalogEntry BuildEntry(string type, string appYaml)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = archive.CreateEntry("manifest.yaml").Open();
            stream.Write(Encoding.UTF8.GetBytes(Manifest(type, appYaml)));
        }

        return Assert.Single(CatalogBuilder.Build("S", [new CatalogBuilder.PackageInput("v1/x.zip", buffer.ToArray())]).Catalog.Entries);
    }

    [Theory]
    [InlineData("module")]
    [InlineData("assets")]
    [InlineData("voices")]
    public void MinVersion_IsReadFromEveryKindOfManifest(string type)
    {
        var warnings = new ModuleWarnings();

        Assert.Equal("1.2.0", ParseMinVersion(type, "app:\n  min_version: '1.2.0'\n", warnings));
        Assert.Empty(warnings.Items);
    }

    [Theory]
    [InlineData("module")]
    [InlineData("assets")]
    [InlineData("voices")]
    public void WithoutTheField_AnyAppWillDo(string type) => Assert.Null(ParseMinVersion(type, "", new ModuleWarnings()));

    [Fact]
    public void AVersionThatCannotBeRead_Warns_AndRequiresNothing()
    {
        var warnings = new ModuleWarnings();

        Assert.Null(ParseMinVersion("module", "app:\n  min_version: 'soon'\n", warnings));
        Assert.Contains(warnings.Items, w => w.Kind == "invalid_app_min_version");
    }

    [Theory]
    [InlineData("module")]
    [InlineData("assets")]
    [InlineData("voices")]
    public void TheCatalogEntry_CarriesTheRequirement(string type)
    {
        Assert.Equal("1.2.0", BuildEntry(type, "app:\n  min_version: '1.2.0'\n").App?.MinVersion);
        Assert.Null(BuildEntry(type, "").App);
    }

    [Fact]
    public void ACatalogWithTheField_ParsesBesideFieldsThisAppDoesNotKnow()
    {
        var json = $$"""
            {
              "format": "{{CatalogFormatVersion.Current}}",
              "title": "S",
              "later_field": { "a": 1 },
              "entries": [{
                "type": "module", "id": "m", "title": "M", "version": "1.0.0", "path": "v1/m.mwm", "sha256": "{{ValidSha}}",
                "app": { "min_version": "1.2.0", "max_version": "3.0.0" },
                "another_later_field": ["b"]
              }]
            }
            """;

        var entry = Assert.Single(CatalogParser.Parse(Encoding.UTF8.GetBytes(json)).Entries);

        Assert.Equal("1.2.0", entry.App?.MinVersion);
    }

    [Fact]
    public void TheRequirement_IsWrittenAsAppMinVersion()
    {
        var document = new CatalogDocument { Format = CatalogFormatVersion.Current, Title = "S", Entries = [BuildEntry("module", "app:\n  min_version: '1.2.0'\n")] };

        using var json = System.Text.Json.JsonDocument.Parse(CatalogParser.Write(document));

        Assert.Equal("1.2.0", json.RootElement.GetProperty("entries")[0].GetProperty("app").GetProperty("min_version").GetString());
    }
}

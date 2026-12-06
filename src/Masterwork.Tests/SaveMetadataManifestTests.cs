using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class SaveMetadataManifestTests
{
    private static ModuleManifest Parse(string saveMetadataYaml, ModuleWarnings? warnings = null) =>
        new ManifestParser().Parse($"""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            {saveMetadataYaml}
            """, warnings);

    [Fact]
    public void ParsesFieldsInOrder_WithPlainOrLocalizedLabelAndValue()
    {
        var warnings = new ModuleWarnings();
        var fields = Parse("""
            save_metadata:
            - key: 'town'
              value: '{townName}'
            - key: 'generation'
              label: [{ en-US: 'Generation' }, { fr: 'Génération' }]
              value: [{ en-US: 'Gen {generation}' }, { fr: 'Gén. {generation}' }]
            - key: 'year'
              label: 'Year'
              value: '{year}'
            """, warnings).SaveMetadata;

        Assert.Equal(["town", "generation", "year"], fields.Select(f => f.Key));
        Assert.True(fields[0].Label.IsEmpty);
        Assert.Equal("{townName}", fields[0].Value.Resolve("fr", "en-US"));
        Assert.Equal("Génération", fields[1].Label.Resolve("fr", "en-US"));
        Assert.Equal("Gen {generation}", fields[1].Value.Resolve("en-US", "en-US"));
        Assert.Equal("Gén. {generation}", fields[1].Value.Resolve("fr-CA", "en-US"));
        Assert.Equal("Year", fields[2].Label.Resolve("fr", "en-US"));
        Assert.Empty(warnings.Items);
    }

    [Fact]
    public void Absent_IsEmpty() => Assert.Empty(Parse("").SaveMetadata);

    [Theory]
    [InlineData("name")]
    [InlineData("date")]
    [InlineData("passage")]
    [InlineData("module")]
    [InlineData("language")]
    public void AWellKnownKey_Warns(string key)
    {
        var warnings = new ModuleWarnings();
        var fields = Parse($"""
            save_metadata:
            - key: '{key}'
              value: 'x'
            """, warnings).SaveMetadata;

        Assert.Contains(warnings.Items, w => w.Kind == "well_known_save_metadata_key" && w.Message.Contains($"'{key}'"));
        Assert.Single(fields);
    }

    [Fact]
    public void AnEntryWithoutAKeyOrValue_WarnsAndIsSkipped()
    {
        var warnings = new ModuleWarnings();
        var fields = Parse("""
            save_metadata:
            - value: '{townName}'
            - key: 'town'
            - key: 'year'
              value: '{year}'
            """, warnings).SaveMetadata;

        Assert.Equal(["year"], fields.Select(f => f.Key));
        Assert.Equal(2, warnings.Items.Count(w => w.Kind == "missing_field"));
    }

    [Fact]
    public void AKeyThatCantBeAClassName_WarnsAndIsSkipped()
    {
        var warnings = new ModuleWarnings();
        var fields = Parse("""
            save_metadata:
            - key: 'town name'
              value: '{townName}'
            """, warnings).SaveMetadata;

        Assert.Empty(fields);
        Assert.Contains(warnings.Items, w => w.Kind == "invalid_save_metadata_key");
    }

    [Fact]
    public void AnUnmatchedField_Warns()
    {
        var warnings = new ModuleWarnings();
        Parse("""
            save_metadata:
            - key: 'town'
              value: '{townName}'
              style: 'bold'
            """, warnings);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("style"));
    }
}

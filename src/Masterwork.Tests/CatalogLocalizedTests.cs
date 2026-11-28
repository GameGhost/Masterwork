using System.Text;
using System.Text.Json;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

/// <summary>A catalog entry's optional per-locale <c>localized</c> block.</summary>
public class CatalogLocalizedTests
{
    private const string ValidSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private const string LocalizedCatalogJson = $$"""
        {
          "format": "mwcatalog/1",
          "title": "Test Source",
          "updated": "2026-11-27T00:00:00Z",
          "entries": [{
            "type": "module",
            "id": "renegade.time_of_war",
            "title": "A Time of War",
            "version": "1.0.0",
            "path": "v1.0.0/time-of-war.mwm",
            "sha256": "{{ValidSha}}",
            "size": 10,
            "description": "The war comes to Bellhaven.",
            "playtime": "180 minutes",
            "localized": {
              "fr-CA": { "title": "Temps de guerre", "playtime": "180 minutes de jeu" }
            }
          }]
        }
        """;

    private static CatalogEntry ParseEntry() =>
        Assert.Single(CatalogParser.Parse(Encoding.UTF8.GetBytes(LocalizedCatalogJson)).Entries);

    [Fact]
    public void LocalizedEntry_ResolvesEachFieldInTheLocaleAskedFor()
    {
        var entry = ParseEntry();

        Assert.Equal("Temps de guerre", entry.TitleIn("fr-CA"));
        Assert.Equal("180 minutes de jeu", entry.PlaytimeIn("fr-ca"));
    }

    [Fact]
    public void LocalizedEntry_WithNoExactLocale_MatchesTheLanguage()
    {
        var entry = ParseEntry();

        Assert.Equal("Temps de guerre", entry.TitleIn("fr"));
        Assert.Equal("180 minutes de jeu", entry.PlaytimeIn("fr-FR"));
        Assert.Equal("The war comes to Bellhaven.", entry.DescriptionIn("fr"));
    }

    [Fact]
    public void LocalizedEntry_AnExactLocaleWins_OverOneSharingItsLanguage()
    {
        var entry = ParseEntry() with
        {
            Localized = new Dictionary<string, CatalogLocalizedText>
            {
                ["fr-CA"] = new("Temps de guerre (Canada)"),
                ["fr"] = new("Temps de guerre"),
            },
        };

        Assert.Equal("Temps de guerre", entry.TitleIn("fr"));
        Assert.Equal("Temps de guerre (Canada)", entry.TitleIn("fr-CA"));
    }

    [Fact]
    public void LocalizedEntry_FallsBackPerField_ToTheTopLevelDefaultLocaleText()
    {
        var entry = ParseEntry();

        // fr-CA gives no description, and de-DE gives nothing at all.
        Assert.Equal("The war comes to Bellhaven.", entry.DescriptionIn("fr-CA"));
        Assert.Equal("A Time of War", entry.TitleIn("de-DE"));
        Assert.Equal("A Time of War", entry.TitleIn(null));
    }

    [Fact]
    public void LocalizedBlock_RoundTrips_KeyedByLocaleOnTheWire()
    {
        var json = Encoding.UTF8.GetString(CatalogParser.Write(CatalogParser.Parse(Encoding.UTF8.GetBytes(LocalizedCatalogJson))));

        Assert.Contains("\"localized\": {", json);
        Assert.Contains("\"fr-CA\": {", json);
        Assert.Equal("Temps de guerre", Assert.Single(CatalogParser.Parse(Encoding.UTF8.GetBytes(json)).Entries).TitleIn("fr-CA"));
    }

    [Fact]
    public void LocalizedNull_FallsBackToTheTopLevelText()
    {
        var json = System.Text.RegularExpressions.Regex.Replace(LocalizedCatalogJson, @"""localized"": \{[^}]*\}\s*\}", "\"localized\": null");
        Assert.Contains("\"localized\": null", json);

        var entry = Assert.Single(CatalogParser.Parse(Encoding.UTF8.GetBytes(json)).Entries);

        Assert.Equal("A Time of War", entry.TitleIn("fr-CA"));
    }

    [Fact]
    public void EntryWithoutLocalizedBlock_WritesNone()
    {
        var entry = ParseEntry() with { Localized = new Dictionary<string, CatalogLocalizedText>() };
        var document = new CatalogDocument { Format = CatalogFormatVersion.Current, Title = "S", Entries = [entry] };

        Assert.DoesNotContain("localized", Encoding.UTF8.GetString(CatalogParser.Write(document)));
    }

    [Fact]
    public void V1_0_0Parser_ReadsALocalizedCatalog_AndKeepsTheDefaultLocaleText()
    {
        // v1.0.0's deserializer, reproduced: its own entry shape and serializer options. It must
        // neither throw on the `localized` block nor let it change the top-level text it shows.
        var document = JsonSerializer.Deserialize<V1_0_0.CatalogDocument>(LocalizedCatalogJson, V1_0_0.Options);

        Assert.NotNull(document);
        Assert.Equal("mwcatalog/1", document!.Format);
        var entry = Assert.Single(document.Entries);
        Assert.Equal("A Time of War", entry.Title);
        Assert.Equal("180 minutes", entry.Playtime);
    }

    // The catalog types and options as v1.0.0 shipped them (src/Masterwork.ModuleFormat/Catalog.cs and CatalogParser.cs at tag v1.0.0).
    private static class V1_0_0
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = true,
            Converters = { new Iso8601DateTimeConverter() },
        };

        public sealed record CatalogPlayers(int? Min, int? Max);

        public sealed record CatalogThumbnail(string Path, string Hash);

        public sealed record CatalogEntry
        {
            public required string Type { get; init; }
            public required string Id { get; init; }
            public required string Title { get; init; }
            public required string Version { get; init; }
            public required string Path { get; init; }
            public required string Sha256 { get; init; }
            public long Size { get; init; }
            public string? Description { get; init; }
            public IReadOnlyList<string> Languages { get; init; } = [];
            public CatalogPlayers? Players { get; init; }
            public string? Playtime { get; init; }
            public CatalogThumbnail? Thumbnail { get; init; }
            public IReadOnlyList<ModuleDependency> Dependencies { get; init; } = [];
        }

        public sealed record CatalogDocument
        {
            public required string Format { get; init; }
            public required string Title { get; init; }
            public DateTimeOffset? Updated { get; init; }
            public IReadOnlyList<CatalogEntry> Entries { get; init; } = [];
        }
    }
}

using System.Globalization;
using Masterwork.App.Shared.Services;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

/// <summary>
/// The merge rules behind both New Game and Manage Modules. Exercised through
/// <see cref="LibraryEntry"/> and a reimplementation-free path: the entries are built by
/// <see cref="ModuleLibrary"/> itself wherever possible, and the state/precedence rules are what's
/// asserted.
/// </summary>
public class ModuleLibraryTests
{
    private static InstalledModule Installed(string id, string version) =>
        new(id, version, [], "sha");

    private static CatalogEntry Published(string id, string version) => new()
    {
        Type = "module",
        Id = id,
        Title = id,
        Version = version,
        Path = $"v{version}/{id}.mwm",
        Sha256 = new string('a', 64),
        Size = 1,
    };

    private static CatalogSnapshot Snapshot(PackageTrustDecision decision = PackageTrustDecision.Trusted) =>
        new(new ContentSource("https://example.com/.catalog/catalog.json", "https://example.com/dl"),
            new CatalogDocument { Format = CatalogFormatVersion.Current, Title = "S", Entries = [] },
            new SignatureVerificationResult(SignatureVerificationOutcome.Valid, "CN=S", "AA", "S"),
            decision,
            DateTimeOffset.UtcNow);

    private static LibraryEntry Entry(InstalledModule? installed, CatalogEntry? published, PackageTrustDecision decision = PackageTrustDecision.Trusted) =>
        new(installed?.ModuleId ?? published!.Id, installed, published, null, published is null ? null : Snapshot(decision));

    [Fact]
    public void InstalledOnly_IsInstalled()
    {
        Assert.Equal(LibraryEntryState.Installed, Entry(Installed("m", "1.0.0"), null).State);
    }

    [Fact]
    public void PublishedOnly_IsAvailable()
    {
        Assert.Equal(LibraryEntryState.Available, Entry(null, Published("m", "1.0.0")).State);
    }

    [Fact]
    public void InstalledAtTheSameVersion_IsNotAnUpdate()
    {
        Assert.Equal(LibraryEntryState.Installed, Entry(Installed("m", "1.0.0"), Published("m", "1.0.0")).State);
    }

    [Fact]
    public void PublishedHigher_IsAnUpdate()
    {
        Assert.Equal(LibraryEntryState.UpdateAvailable, Entry(Installed("m", "1.0.0"), Published("m", "1.1.0")).State);
    }

    [Fact]
    public void PublishedLower_IsNotAnUpdate()
    {
        // A source rolling back its catalog must not offer a downgrade as if it were an upgrade.
        Assert.Equal(LibraryEntryState.Installed, Entry(Installed("m", "2.0.0"), Published("m", "1.0.0")).State);
    }

    [Theory]
    [InlineData(PackageTrustDecision.Unsigned)]
    [InlineData(PackageTrustDecision.UnrecognizedSigner)]
    [InlineData(PackageTrustDecision.Blocked)]
    public void AnEntryFromAnUntrustedCatalog_CannotBeInstalled(PackageTrustDecision decision)
    {
        // The install service refuses these anyway; this is what stops the UI offering a button
        // that could only fail.
        Assert.False(Entry(null, Published("m", "1.0.0"), decision).CanInstall);
    }

    [Fact]
    public void AnEntryWithNoCatalog_CannotBeInstalled()
    {
        // A manually uploaded module with no source publishing it.
        Assert.False(Entry(Installed("m", "1.0.0"), null).CanInstall);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    public void AnUpdateNeedingANewerApp_CannotBeInstalled_AndSaysWhy(string? installedVersion)
    {
        var installed = installedVersion is null ? null : Installed("m", installedVersion);
        var entry = Entry(installed, Published("m", "1.1.0") with { App = new CatalogAppRequirement("999.0.0") });

        Assert.False(entry.CanInstall);
        Assert.Contains("999.0.0", entry.AppBlockReason);

        // Still what it was: an installed older version stays installed and playable.
        Assert.Same(installed, entry.Installed);
    }

    [Fact]
    public void AnEntryThisAppIsNewEnoughFor_CanBeInstalled()
    {
        var entry = Entry(null, Published("m", "1.0.0") with { App = new CatalogAppRequirement(AppVersion.Display) });

        Assert.True(entry.CanInstall);
        Assert.Null(entry.AppBlockReason);
    }

    private static InstalledModule InstalledWithManifest(string manifestYaml) =>
        new("m", "1.0.0", [], "sha") { Metadata = new ManifestParser().Parse(manifestYaml).Metadata };

    private const string LocalizedManifestYaml = """
        id: 'm'
        version: '1.0.0'
        title:
          - en-US: 'A Time of War'
          - fr-CA: 'Temps de guerre'
        description:
          - en-US: 'The war comes.'
        info:
          playtime:
          - en-US: '180 minutes'
          - fr-CA: '180 minutes de jeu'
        """;

    [Fact]
    public void TitleAndDescription_PreferTheInstalledCopy()
    {
        // What's installed is what the player actually has; a catalog's copy can be out of date.
        var entry = new LibraryEntry(
            "m",
            InstalledWithManifest("""
                id: 'm'
                version: '1.0.0'
                title: 'Installed Title'
                description: 'Installed description'
                """),
            Published("m", "1.0.0") with { Title = "Catalog Title", Description = "Catalog description" },
            null, Snapshot());

        Assert.Equal("Installed Title", entry.TitleIn("en-US"));
        Assert.Equal("Installed description", entry.DescriptionIn("en-US"));
    }

    [Fact]
    public void TitleFallsBackToTheCatalog_WhenNothingIsInstalled()
    {
        Assert.Equal("Catalog Title", Entry(null, Published("m", "1.0.0") with { Title = "Catalog Title" }).TitleIn("en-US"));
    }

    [Fact]
    public void AnInstalledCopy_ResolvesInTheLocaleAskedFor_FromItsManifest()
    {
        var entry = Entry(InstalledWithManifest(LocalizedManifestYaml), null);

        Assert.Equal("Temps de guerre", entry.TitleIn("fr-CA"));
        Assert.Equal("180 minutes de jeu", entry.PlaytimeIn("fr-CA"));
        Assert.Equal("The war comes.", entry.DescriptionIn("fr-CA"));
        Assert.Equal("A Time of War", entry.TitleIn("en-US"));
    }

    [Fact]
    public void ACatalogOnlyEntry_ResolvesInTheLocaleAskedFor_FromItsLocalizedBlock()
    {
        var entry = Entry(null, Published("m", "1.0.0") with
        {
            Title = "A Time of War",
            Description = "The war comes.",
            Localized = new Dictionary<string, CatalogLocalizedText> { ["fr-CA"] = new("Temps de guerre") },
        });

        Assert.Equal("Temps de guerre", entry.TitleIn("fr-CA"));
        Assert.Equal("The war comes.", entry.DescriptionIn("fr-CA"));
        Assert.Equal("A Time of War", entry.TitleIn("en-US"));
    }

    [Fact]
    public void Title_FollowsTheUiLanguage_AsSoonAsItChanges()
    {
        var entry = Entry(InstalledWithManifest(LocalizedManifestYaml), null);
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
            Assert.Equal("Temps de guerre", entry.Title);

            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("A Time of War", entry.Title);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }

    [Fact]
    public void AStoredManifestThatCannotBeRead_GivesNoMetadata_RatherThanFailingTheListing()
    {
        var metadata = StoredManifests.MetadataOf("title: [unclosed", y => new ManifestParser().Parse(y).Metadata);

        Assert.Same(PackageMetadata.None, metadata);
        Assert.Same(PackageMetadata.None, StoredManifests.MetadataOf("- just a list", y => new ManifestParser().Parse(y).Metadata));
    }

    [Fact]
    public void AnInstalledCopyWithoutMetadata_IsTitledByItsId()
    {
        // An index entry whose manifest couldn't be read.
        Assert.Equal("m", Entry(Installed("m", "1.0.0"), null).TitleIn("fr-CA"));
    }
}

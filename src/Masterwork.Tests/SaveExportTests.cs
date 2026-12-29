using System.Text.Json;
using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class SaveExportTests
{
    private static readonly JsonElement Session = JsonDocument.Parse("""{"MasterSeed":1}""").RootElement.Clone();

    private static readonly SaveEntry Autosave = new(
        "autosave:m", "m", "1.0.0", IsAutosave: true, DisplayName: "  ", LastStateLabel: "Town",
        new DateTimeOffset(2026, 12, 6, 20, 0, 0, TimeSpan.Zero), "fr-CA", new SessionVoice("fr-CA", "reader"),
        [new ModuleMetadataItem("town", null, "Havre"), new ModuleMetadataItem("generation", "Génération", "2e")]);

    private static SaveExport RoundTrip(SaveExport export) =>
        JsonSerializer.Deserialize<SaveExport>(JsonSerializer.Serialize(export))!;

    [Fact]
    public void AnExport_CarriesTheFrozenModuleMetadata_IntoTheImportedSave()
    {
        var imported = RoundTrip(SaveExport.Of(Autosave, Session)).ToEntry("imported");

        Assert.Equal(Autosave.ModuleMetadata, imported.ModuleMetadata);
        Assert.Equal("Town", imported.LastStateLabel);
        Assert.Equal(Autosave.LastPlayedUtc, imported.LastPlayedUtc);
        Assert.Equal("fr-CA", imported.Language);
        Assert.Equal(new SessionVoice("fr-CA", "reader"), imported.Voice);
    }

    [Fact]
    public void AnImportedSave_IsANewSaveWithTheGivenId_NeverTheAutosave()
    {
        var imported = SaveExport.Of(Autosave, Session).ToEntry("imported");

        Assert.Equal("imported", imported.Id);
        Assert.False(imported.IsAutosave);
    }

    [Fact]
    public void ABlankName_IsExportedAsNone() =>
        Assert.Null(SaveExport.Of(Autosave, Session).DisplayName);

    [Fact]
    public void AnExportMadeBeforeModuleMetadata_StillImports_WithNone()
    {
        var json = """{"ModuleId":"m","ModuleVersion":"1.0.0","DisplayName":"Old","LastStateLabel":"Town","LastPlayedUtc":"2026-01-01T00:00:00+00:00","Language":"en-US","Session":{"MasterSeed":1}}""";

        var imported = JsonSerializer.Deserialize<SaveExport>(json)!.ToEntry("imported");

        Assert.Null(imported.ModuleMetadata);
        Assert.Equal("Old", imported.DisplayName);
    }

    [Fact]
    public void ASaveMadeBeforeModuleMetadata_ExportsWithNone()
    {
        var old = Autosave with { ModuleMetadata = null };

        Assert.Null(RoundTrip(SaveExport.Of(old, Session)).ModuleMetadata);
    }

    [Fact]
    public void TheAppVersionThatWroteTheSave_SurvivesExportAndImport()
    {
        var export = RoundTrip(SaveExport.Of(Autosave with { AppVersion = "1.1.0" }, Session));

        Assert.Equal("1.1.0", export.AppVersion);
        Assert.Equal("1.1.0", export.ToEntry("imported").AppVersion);
    }

    // Exporting an old save doesn't rewrite it, so it must not claim this app wrote it.
    [Fact]
    public void ASaveWithNoRecordedAppVersion_ExportsWithNone() =>
        Assert.Null(RoundTrip(SaveExport.Of(Autosave, Session)).AppVersion);
}

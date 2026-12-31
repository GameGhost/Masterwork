using System.Text.Json;
using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class SaveCompatibilityTests
{
    private static SaveEntry Save(string moduleVersion, string? appVersion = "1.1.0", string id = "named", int day = 1) =>
        new(id, "m", moduleVersion, IsAutosave: id.StartsWith("autosave", StringComparison.Ordinal), null, null,
            new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero), "en-US", AppVersion: appVersion);

    private static InstalledModule Module(string? savesMinVersion) =>
        new("m", "1.2.0", ["en-US"], "sha") { SavesMinVersion = savesMinVersion };

    [Fact]
    public void ASaveOlderThanTheModulesFloor_IsBlocked_NamingBothVersions()
    {
        var reason = SaveCompatibility.BlockReason(Save("0.7.0"), Module("1.0.0"));

        Assert.NotNull(reason);
        Assert.Contains("v0.7.0", reason);
        Assert.Contains("v1.0.0", reason);
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("1.1.0")]
    [InlineData("2.0.0")]
    public void ASaveAtOrAboveTheModulesFloor_IsNotBlocked(string moduleVersion) =>
        Assert.Null(SaveCompatibility.BlockReason(Save(moduleVersion), Module("1.0.0")));

    [Fact]
    public void WithoutAFloor_NoModuleVersionIsBlocked() =>
        Assert.Null(SaveCompatibility.BlockReason(Save("0.0.1"), Module(null)));

    [Fact]
    public void AMissingModule_HasNoFloorToApply() =>
        Assert.Null(SaveCompatibility.BlockReason(Save("0.7.0"), installed: null));

    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    [InlineData("1.1.0")]
    public void ThisAppsOwnFloor_BlocksNothing(string? appVersion) =>
        Assert.Null(SaveCompatibility.BlockReason(Save("1.0.0", appVersion), Module(null)));

    [Theory]
    [InlineData(null, true)]
    [InlineData("1.0.0", true)]
    [InlineData("1.1.0", false)]
    [InlineData("1.2.0", false)]
    public void ASaveWithNoRecordedAppVersion_CountsAsOlderThan11(string? appVersion, bool blocked)
    {
        var reason = SaveCompatibility.BlockReason(Save("1.0.0", appVersion), Module(null), oldestReadableApp: "1.1.0");

        Assert.Equal(blocked, reason is not null);
        if (blocked)
        {
            Assert.Contains("v1.1.0", reason);
        }
    }

    [Fact]
    public void AnImport_IsRefusedForTheSameReasonAsTheSaveItWouldBecome()
    {
        var save = Save("0.7.0");
        var export = SaveExport.Of(save, JsonDocument.Parse("{}").RootElement);

        Assert.Equal(SaveCompatibility.BlockReason(save, Module("1.0.0")), SaveCompatibility.BlockReason(export, Module("1.0.0")));
    }

    [Fact]
    public void ABlockedAutosave_IsNotOfferedWhenStartingANewGame() =>
        Assert.Null(SaveCompatibility.MostRecentReadable([Save("0.7.0", id: "autosave:m")], Module("1.0.0")));

    [Fact]
    public void ABlockedAutosave_DoesNotHideAnOlderSaveThatStillReads()
    {
        var readable = Save("1.0.0", day: 1);

        var offered = SaveCompatibility.MostRecentReadable([Save("0.7.0", id: "autosave:m", day: 9), readable], Module("1.0.0"));

        Assert.Same(readable, offered);
    }

    [Fact]
    public void TheMostRecentSaveOfThisModule_IsOffered()
    {
        var newest = Save("1.0.0", id: "newest", day: 5);

        var offered = SaveCompatibility.MostRecentReadable(
            [Save("1.0.0", day: 1), newest, Save("1.0.0", id: "other", day: 9) with { ModuleId = "other" }], Module(null));

        Assert.Same(newest, offered);
    }
}

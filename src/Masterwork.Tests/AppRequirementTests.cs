using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class AppRequirementTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    [InlineData("1.1.0")]
    [InlineData("not a version")]
    public void AnAppAtOrAboveTheVersion_IsNotBlocked(string? minVersion) =>
        Assert.Null(AppRequirement.BlockReason(minVersion, appVersion: "1.1.0"));

    [Fact]
    public void AnOlderApp_IsBlocked_WithBothVersions()
    {
        var reason = AppRequirement.BlockReason("1.10.0", appVersion: "1.9.0");

        Assert.Contains("1.10.0", reason);
        Assert.Contains("1.9.0", reason);
    }

    [Fact]
    public void TheVersionCompared_IsTheAppsOwn()
    {
        Assert.Null(AppRequirement.BlockReason(AppVersion.Display));
        Assert.Contains(AppVersion.Display, AppRequirement.BlockReason("999.0.0"));
    }
}

using System.Globalization;
using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class SaveHeadingTests
{
    // Built from a local wall-clock time so the heading reads the same in any machine time zone.
    private static readonly DateTimeOffset PlayedAt = new(new DateTime(2026, 12, 6, 15, 4, 0, DateTimeKind.Local));

    private static SaveEntry Save(string? name, bool isAutosave = false) =>
        new("id", "m", "1.0.0", isAutosave, name, "Passage", PlayedAt, "en-US");

    [Fact]
    public void AnUnnamedSave_IsHeadedByItsDate()
    {
        InCulture("en-US", () => Assert.Equal("12/6/2026 3:04 PM", SaveHeading.For(Save(null))));
    }

    [Fact]
    public void ANamedSave_KeepsShowingItsName()
    {
        Assert.Equal("Riverside - 2026-11-30", SaveHeading.For(Save("Riverside - 2026-11-30")));
    }

    [Fact]
    public void TheAutosave_StaysAutosave()
    {
        InCulture("en-US", () => Assert.Equal("Autosave", SaveHeading.For(Save(null, isAutosave: true))));
    }

    [Fact]
    public void ABlankName_CountsAsNoName()
    {
        InCulture("en-US", () => Assert.Equal("12/6/2026 3:04 PM", SaveHeading.For(Save("  "))));
    }

    [Fact]
    public void OnlyAnUnnamedSave_IsHeadedByItsDate()
    {
        Assert.True(SaveHeading.IsDated(Save(null)));
        Assert.False(SaveHeading.IsDated(Save("Riverside")));
        Assert.False(SaveHeading.IsDated(Save(null, isAutosave: true)));
    }

    private static void InCulture(string culture, Action test)
    {
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            test();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }
}

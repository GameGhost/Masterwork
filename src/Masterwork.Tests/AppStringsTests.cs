using System.Globalization;
using System.Xml.Linq;
using Masterwork.App.Shared.Resources;
using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class AppStringsTests
{
    private static readonly string ResourcesDirectory = Path.Combine(TestPaths.SrcDirectory, "Masterwork.App.Shared", "Resources");

    [Fact]
    public void EveryKey_HasAFrenchEntry()
    {
        var english = Keys("AppStrings.resx");
        var french = Keys("AppStrings.fr.resx");

        Assert.Empty(english.Except(french));
        Assert.Empty(french.Except(english));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("fr-CA")]
    [InlineData("fr-FR")]
    public void EveryFrenchCulture_ReadsTheFrenchStrings(string culture)
    {
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.Equal("Nouvelle partie", AppStrings.MainMenu_StartNewGame);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }

    [Fact]
    public void FrenchIsOfferedOnce_AsGenericFrench()
    {
        Assert.Equal([("en-US", "English (United States)"), ("fr", "Français")], AppUiCultures.Supported);
    }

    private static IReadOnlySet<string> Keys(string fileName) =>
        XDocument.Load(Path.Combine(ResourcesDirectory, fileName)).Root!
            .Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
}

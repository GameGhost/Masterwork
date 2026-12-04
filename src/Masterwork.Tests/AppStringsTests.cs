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

    [Fact]
    public void EveryPageTitle_NamesTheFlavorsAppNotMasterwork()
    {
        var pageTitles = Directory.GetFiles(ResourcesDirectory, "AppStrings*.resx")
            .SelectMany(path => XDocument.Load(path).Root!.Elements("data")
                .Where(d => ((string)d.Attribute("name")!).EndsWith("_PageTitle", StringComparison.Ordinal))
                .Select(d => (File: Path.GetFileName(path), Key: (string)d.Attribute("name")!, Value: (string)d.Element("value")!)))
            .ToList();

        Assert.NotEmpty(pageTitles);
        Assert.All(pageTitles, t =>
        {
            Assert.True(t.Value.Contains("{0}", StringComparison.Ordinal), $"{t.File} {t.Key} lacks the {{0}} app-name placeholder: {t.Value}");
            Assert.False(t.Value.Contains("Masterwork", StringComparison.OrdinalIgnoreCase), $"{t.File} {t.Key} names Masterwork: {t.Value}");
        });
    }

    // The default flavor's game and publisher: a string that names them shows in every flavor's app.
    // The game's name comes from WhiteLabelConfig as a placeholder instead.
    [Theory]
    [InlineData("My Father's Work")]
    [InlineData("Le Secret de mon père")]
    [InlineData("Renegade")]
    [InlineData("Origames")]
    public void NoString_NamesTheDefaultFlavorsGameOrPublisher(string name)
    {
        var naming = Directory.GetFiles(ResourcesDirectory, "AppStrings*.resx")
            .SelectMany(path => XDocument.Load(path).Root!.Elements("data")
                .Where(d => ((string)d.Element("value")!).Contains(name, StringComparison.OrdinalIgnoreCase))
                .Select(d => $"{Path.GetFileName(path)} {(string)d.Attribute("name")!}"))
            .ToList();

        Assert.Empty(naming);
    }

    private static IReadOnlySet<string> Keys(string fileName) =>
        XDocument.Load(Path.Combine(ResourcesDirectory, fileName)).Root!
            .Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
}

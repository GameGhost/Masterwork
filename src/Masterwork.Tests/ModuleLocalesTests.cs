using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class ModuleLocalesTests
{
    [Fact]
    public void SelectRestext_PrefersPreferredLocale()
    {
        var byLocale = new Dictionary<string, string> { ["en-US"] = "en", ["es"] = "es-text" };
        Assert.Equal("es-text", ModuleLocales.SelectRestext(byLocale, "es"));
    }

    [Fact]
    public void SelectRestext_FallsBackToDefaultWhenPreferredMissing()
    {
        var byLocale = new Dictionary<string, string> { ["en-US"] = "en", ["es"] = "es-text" };
        Assert.Equal("en", ModuleLocales.SelectRestext(byLocale, "de-DE"));
    }

    [Fact]
    public void SelectRestext_FallsBackToWhateverExistsWhenNoDefault()
    {
        var byLocale = new Dictionary<string, string> { ["es"] = "es-text" };
        Assert.Equal("es-text", ModuleLocales.SelectRestext(byLocale, null));
    }

    [Fact]
    public void SelectRestext_NullWhenNothingAvailable()
    {
        Assert.Null(ModuleLocales.SelectRestext(new Dictionary<string, string>(), "en-US"));
    }

    [Fact]
    public void SelectRestext_CustomDefaultLocale_UsedWhenPreferredMissing()
    {
        var byLocale = new Dictionary<string, string> { ["fr-FR"] = "fr", ["es"] = "es-text" };
        Assert.Equal("fr", ModuleLocales.SelectRestext(byLocale, "de-DE", defaultLocale: "fr-FR"));
    }

    [Fact]
    public void SelectLocale_CustomDefaultLocale_NotFoundInPresentLocales_FallsBackToWhateverExists()
    {
        var byLocale = new Dictionary<string, string> { ["es"] = "es-text" };
        Assert.Equal("es", ModuleLocales.SelectLocale(byLocale, "de-DE", defaultLocale: "fr-FR"));
    }

    [Fact]
    public void SortedLocales_EmptyMapDefaultsToDefaultLocale()
    {
        Assert.Equal([ModuleLocales.Default], ModuleLocales.SortedLocales(new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("fr-CA", "fr")]
    [InlineData("FR", "fr-CA")]
    public void SelectLocale_WithNoExactLocale_MatchesTheLanguage(string preferred, string present)
    {
        var byLocale = new Dictionary<string, string> { ["en-US"] = "en", [present] = "fr" };

        Assert.Equal(present, ModuleLocales.SelectLocale(byLocale, preferred));
    }

    [Fact]
    public void SelectLocale_AnExactMatchWins_ThenTheBareLanguage_ThenASiblingRegion()
    {
        var byLocale = new Dictionary<string, string> { ["fr-CA"] = "ca", ["fr"] = "fr", ["fr-FR"] = "france" };

        Assert.Equal("fr-CA", ModuleLocales.SelectLocale(byLocale, "fr-ca"));
        Assert.Equal("fr", ModuleLocales.SelectLocale(byLocale, "fr-BE"));
        Assert.Equal("fr-CA", ModuleLocales.SelectLocale(new Dictionary<string, string> { ["fr-CA"] = "ca", ["fr-FR"] = "france" }, "fr-BE"));
    }

    [Fact]
    public void SelectLocale_DefaultLocale_AlsoMatchesTheLanguage()
    {
        var byLocale = new Dictionary<string, string> { ["es"] = "es", ["fr"] = "fr" };

        Assert.Equal("fr", ModuleLocales.SelectLocale(byLocale, "de-DE", defaultLocale: "fr-CA"));
    }

    [Fact]
    public void SortedLocales_SortsAlphabetically()
    {
        var byLocale = new Dictionary<string, string> { ["es"] = "x", ["en-US"] = "y", ["de-DE"] = "z" };
        Assert.Equal(["de-DE", "en-US", "es"], ModuleLocales.SortedLocales(byLocale));
    }
}

using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class LanguageNamesTests
{
    [Theory]
    [InlineData("en-US", "English (United States)")]
    [InlineData("fr", "Français")]
    [InlineData("fr-CA", "Français (Canada)")]
    [InlineData("cs-CZ", "Čeština (Česko)")]
    [InlineData("de", "Deutsch")]
    public void Native_IsTheLanguagesOwnNameCapitalized(string code, string expected) =>
        Assert.Equal(expected, LanguageNames.Native(code));

    [Theory]
    [InlineData("xx-YY")]
    [InlineData("not a code")]
    [InlineData("")]
    public void Native_UnknownCode_IsTheCode(string code) =>
        Assert.Equal(code, LanguageNames.Native(code));

    [Theory]
    [InlineData("en-US", "English", "en-US", "fr")]
    [InlineData("en-US", "English", "en-US", "EN-us")]
    [InlineData("en-US", "English (United States)", "en-US", "en-GB")]
    [InlineData("en-GB", "English (United Kingdom)", "en-US", "en-GB")]
    [InlineData("fr", "Français", "en-US", "fr")]
    [InlineData("fr", "Français", "fr", "fr-CA")]
    [InlineData("fr-CA", "Français (Canada)", "fr", "fr-CA")]
    [InlineData("xx-YY", "xx-YY", "xx-YY", "fr")]
    public void InList_ShowsTheRegionOnlyBesideAnotherVariant(string code, string expected, params string[] list) =>
        Assert.Equal(expected, LanguageNames.InList(code, list));
}

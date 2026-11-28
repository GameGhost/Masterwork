using Masterwork.App.Shared.Services;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class WhiteLabelConfigTests
{
    private static readonly WhiteLabelConfig Config = TestWhiteLabel.Config with
    {
        GameName = "My Father's Work",
        LocalizedGameNames = new LocalizedText([new("fr-CA", "Le Secret de mon père")]),
    };

    [Theory]
    [InlineData("fr-CA")]
    [InlineData("FR-ca")]
    public void GameNameIn_ALocaleWithAName_IsThatName(string locale) =>
        Assert.Equal("Le Secret de mon père", Config.GameNameIn(locale));

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    [InlineData("de-DE")]
    public void GameNameIn_ALocaleWithoutAName_IsTheGameName(string locale) =>
        Assert.Equal("My Father's Work", Config.GameNameIn(locale));
}

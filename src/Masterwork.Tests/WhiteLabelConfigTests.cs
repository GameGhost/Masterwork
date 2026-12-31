using Masterwork.App.Shared.Services;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class WhiteLabelConfigTests
{
    private static readonly WhiteLabelConfig Config = TestWhiteLabel.Config with
    {
        GameName = "My Father's Work",
        LocalizedGameNames = new LocalizedText([new("fr", "Le Secret de mon père")]),
    };

    [Theory]
    [InlineData("fr")]
    [InlineData("fr-CA")]
    [InlineData("FR")]
    [InlineData("fr-FR")]
    public void GameNameIn_ALocaleWithAName_IsThatName(string locale) =>
        Assert.Equal("Le Secret de mon père", Config.GameNameIn(locale));

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public void GameNameIn_ALocaleWithoutAName_IsTheGameName(string locale) =>
        Assert.Equal("My Father's Work", Config.GameNameIn(locale));
}

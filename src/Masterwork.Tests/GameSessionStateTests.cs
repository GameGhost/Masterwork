using Masterwork.App.Shared.Services;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class GameSessionStateTests
{
    private static GameSessionState Started(string? language, string defaultLocale)
    {
        var module = new ModuleLoader().LoadFromSources([]) with { DefaultLocale = defaultLocale };
        var state = new GameSessionState();
        state.Start("m", "1.0.0", language,
            new LoadedModuleContent(module, EmptyModuleAssetSource.Instance, [], StyleCss: null),
            session: null!, voice: null);
        return state;
    }

    [Fact]
    public void TextLanguage_IsTheSessionsLanguage() =>
        Assert.Equal("fr-CA", Started("fr-CA", defaultLocale: "en-US").TextLanguage);

    [Fact]
    public void TextLanguage_WithoutASessionLanguage_IsTheModulesDefaultLocale() =>
        Assert.Equal("fr-CA", Started(null, defaultLocale: "fr-CA").TextLanguage);

    [Fact]
    public void TextLanguage_WithNoSession_IsNull() =>
        Assert.Null(new GameSessionState().TextLanguage);
}

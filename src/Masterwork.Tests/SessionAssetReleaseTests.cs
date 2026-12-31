using Masterwork.App.Shared.Services;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

/// <summary>Every blob URL a session creates is released once it ends or another replaces it, and none before.</summary>
public class SessionAssetReleaseTests
{
    private readonly FakeBlobUrls _urls = new();
    private readonly GameSessionState _state = new();
    private readonly AssetResolver _resolver;

    public SessionAssetReleaseTests() => _resolver = new AssetResolver(_state);

    private async Task StartAsync(params IModuleAssetSource[] packs)
    {
        var content = new LoadedModuleContent(
            new ModuleLoader().LoadFromSources([]), _urls.Source("assets/images/a.png", "assets/fonts/b.woff2"), packs, StyleCss: null);
        content = await content.WithPreloadedAssetsAsync(_urls);
        _state.Start("m", "1.0.0", "en-US", content, session: null!, voice: null);
    }

    private static AvailableVoiceTrack Voice(string id, IModuleAssetSource source) =>
        new(new VoiceTrack { Language = "en-US", Id = id }, source);

    [Fact]
    public async Task AClearedSession_ReleasesTheModulesUrls()
    {
        await StartAsync();
        Assert.Equal(2, _urls.Live.Count);

        _state.Clear();
        await _state.ReleaseEndedAssetsAsync(_urls);

        Assert.Empty(_urls.Live);
    }

    [Fact]
    public async Task AClearedSession_ReleasesItsAssetPacksUrls()
    {
        await StartAsync(_urls.Source("assets/icons/coin.png"));
        Assert.NotNull(await _resolver.ResolveAsync("icon://coin"));
        Assert.Equal(3, _urls.Live.Count);

        _state.Clear();
        await _state.ReleaseEndedAssetsAsync(_urls);

        Assert.Empty(_urls.Live);
    }

    [Fact]
    public async Task AClearedSession_ReleasesEveryVoicePacksUrls_AfterAVoiceChange()
    {
        await StartAsync(_urls.Source("assets/icons/coin.png"));
        var male = _urls.Source("assets/audio/vo/en-US/male/hello.mp3");
        var female = _urls.Source("assets/audio/vo/en-US/female/hello.mp3");
        _state.SetVoices([Voice("male", male), Voice("female", female)], "en-US", "male");
        Assert.NotNull(await _resolver.ResolveAsync("audio://vo/hello"));
        _state.SetVoices(_state.Voices, "en-US", "female");
        Assert.NotNull(await _resolver.ResolveAsync("audio://vo/hello"));

        // The packs were read again, as opening Options does.
        _state.SetVoices([Voice("male", _urls.Source("assets/audio/vo/en-US/male/hello.mp3"))], "en-US", "male");
        Assert.NotNull(await _resolver.ResolveAsync("audio://vo/hello"));

        _state.Clear();
        await _state.ReleaseEndedAssetsAsync(_urls);

        Assert.Empty(_urls.Live);
    }

    [Fact]
    public async Task AVoiceChange_KeepsTheUrlsAlreadyInUse()
    {
        await StartAsync(_urls.Source("assets/icons/coin.png"));
        var url = await _resolver.ResolveAsync("icon://coin");

        _state.SetVoices([Voice("male", _urls.Source())], "en-US", "male");

        Assert.Equal(url, await _resolver.ResolveAsync("icon://coin"));
        Assert.Equal(3, _urls.Live.Count);
    }

    [Fact]
    public async Task ASessionStartedOverAnother_ReleasesOnlyThePreviousOnes()
    {
        await StartAsync(_urls.Source("assets/icons/coin.png"));
        await _resolver.ResolveAsync("icon://coin");
        var previous = _urls.Live.ToList();

        await StartAsync();
        Assert.All(previous, url => Assert.Contains(url, _urls.Live));
        await _state.ReleaseEndedAssetsAsync(_urls);

        Assert.Equal(2, _urls.Live.Count);
        Assert.Contains((await _resolver.ResolveAsync("image://a"))!, _urls.Live);
    }

    [Fact]
    public async Task AUrlThatArrivesAfterTheRelease_IsReleasedToo_AndNotKeptForTheNextSession()
    {
        var fetch = new TaskCompletionSource();
        var pack = _urls.Source("assets/icons/coin.png");
        pack.BeforeCreate = _ => fetch.Task;
        await StartAsync(pack);
        var resolving = _resolver.ResolveAsync("icon://coin");

        await StartAsync(_urls.Source("assets/icons/coin.png"));
        await _state.ReleaseEndedAssetsAsync(_urls);
        var current = await _resolver.ResolveAsync("icon://coin");
        fetch.SetResult();
        await resolving;

        Assert.Equal(3, _urls.Live.Count);
        Assert.Equal(current, await _resolver.ResolveAsync("icon://coin"));
        Assert.Contains(current!, _urls.Live);
    }

    [Fact]
    public async Task APreloadThatFails_ReleasesWhatItHadCreated()
    {
        var source = _urls.Source("assets/images/a.png", "assets/images/b.png");
        source.BeforeCreate = path => path.EndsWith("b.png") ? Task.FromException(new IOException("gone")) : Task.CompletedTask;
        var content = new LoadedModuleContent(new ModuleLoader().LoadFromSources([]), source, [], StyleCss: null);

        await Assert.ThrowsAsync<IOException>(() => content.WithPreloadedAssetsAsync(_urls));

        Assert.Empty(_urls.Live);
    }
}

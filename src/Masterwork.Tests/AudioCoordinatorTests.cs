using Masterwork.App.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;

namespace Masterwork.Tests;

public class AudioCoordinatorTests
{
    // Pass-through — every URI resolves to itself, so assertions can compare directly against the
    // URI passed into PlaySfxAsync without an extra resolution-mapping layer to reason about.
    private sealed class FakeAssetResolver : IAssetResolver
    {
        public Task<string?> ResolveAsync(string assetUri) => Task.FromResult<string?>(assetUri);
    }

    private sealed class FakeAudioPlayer : IAudioPlayer
    {
        public List<string> PlayedSfx { get; } = [];

        public Task PlaySfxAsync(string? url)
        {
            if (url is not null)
            {
                PlayedSfx.Add(url);
            }

            return Task.CompletedTask;
        }

        public Task PlayBgmAsync(string? url) => Task.CompletedTask;
        public Task PlayBgmPlaylistAsync(IReadOnlyList<string> urls, string order) => Task.CompletedTask;
        public Task StopBgmAsync() => Task.CompletedTask;
        public Task PauseBgmForBackgroundAsync() => Task.CompletedTask;
        public Task ResumeBgmFromBackgroundAsync() => Task.CompletedTask;
        public Task SetAmbientOnlyAsync(bool ambientOnly) => Task.CompletedTask;
        public Task SetBgmVolumeAsync(double volume) => Task.CompletedTask;
        public Task SetBgmMutedAsync(bool muted) => Task.CompletedTask;
        public Task SetSfxVolumeAsync(double volume) => Task.CompletedTask;
        public Task SetSfxMutedAsync(bool muted) => Task.CompletedTask;
        public Task LoadTrackAsync(string handle, string url, string bgmBehavior) => Task.CompletedTask;
        public Task PlayTrackAsync(string handle) => Task.CompletedTask;
        public Task PauseTrackAsync(string handle) => Task.CompletedTask;
        public Task SeekTrackAsync(string handle, double seconds) => Task.CompletedTask;
        public Task<TrackStatus> GetTrackStatusAsync(string handle) => Task.FromResult(new TrackStatus(false, 0, 0));
        public Task DisposeTrackAsync(string handle) => Task.CompletedTask;

        public Task SetTrackEndedCallbackAsync<T>(string handle, DotNetObjectReference<T> callbackTarget, string callbackMethodName) where T : class =>
            Task.CompletedTask;
    }

    private sealed class FakeMainMenuTheme(string? clickSfxUrl = "audio://theme/click") : IMainMenuTheme
    {
        public Type SceneComponentType => typeof(object);
        public string? MusicUrl => null;
        public string? TransitionSfxUrl => null;
        public string? ClickSfxUrl { get; } = clickSfxUrl;
    }

    private static (AudioCoordinator Coordinator, FakeAudioPlayer Player, FakeTimeProvider Clock) CreateCoordinator(
        string? themeClickSfxUrl = "audio://theme/click")
    {
        var player = new FakeAudioPlayer();
        var clock = new FakeTimeProvider();
        return (new AudioCoordinator(player, new FakeAssetResolver(), new FakeMainMenuTheme(themeClickSfxUrl), clock), player, clock);
    }

    // ── DI registration ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ResolvesFromDI_WithoutARegisteredTimeProvider()
    {
        var player = new FakeAudioPlayer();
        var services = new ServiceCollection()
            .AddScoped<IAudioPlayer>(_ => player)
            .AddScoped<IAssetResolver, FakeAssetResolver>()
            .AddScoped<IMainMenuTheme>(_ => new FakeMainMenuTheme())
            .AddScoped<AudioCoordinator>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();

        var coordinator = scope.ServiceProvider.GetRequiredService<AudioCoordinator>();
        await coordinator.PlaySfxAsync("audio://sfx/node", null, null);

        Assert.Equal(["audio://sfx/node"], player.PlayedSfx);
    }

    // ── 3-tier PlaySfxAsync(node, nodeDelay, layout, layoutDelay, moduleBucket) ────────────────

    [Fact]
    public async Task ThreeTier_NodeOverride_WinsOverLayoutAndModule()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync("audio://sfx/node", null, "audio://sfx/layout", null, ["audio://sfx/module"]);

        Assert.Equal(["audio://sfx/node"], player.PlayedSfx);
    }

    [Fact]
    public async Task ThreeTier_NodeAbsent_LayoutOverride_WinsOverModule()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync(null, null, "audio://sfx/layout", null, ["audio://sfx/module"]);

        Assert.Equal(["audio://sfx/layout"], player.PlayedSfx);
    }

    [Fact]
    public async Task ThreeTier_NodeAndLayoutAbsent_FallsThroughToModuleBucket()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync(null, null, null, null, ["audio://sfx/module"]);

        Assert.Equal(["audio://sfx/module"], player.PlayedSfx);
    }

    [Fact]
    public async Task ThreeTier_NodeEmpty_MeansExplicitSilence_NoFallbackToLayoutOrModule()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync("", null, "audio://sfx/layout", null, ["audio://sfx/module"]);

        Assert.Empty(player.PlayedSfx);
    }

    [Fact]
    public async Task ThreeTier_LayoutEmpty_MeansExplicitSilence_NoFallbackToModule()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync(null, null, "", null, ["audio://sfx/module"]);

        Assert.Empty(player.PlayedSfx);
    }

    [Fact]
    public async Task ThreeTier_NoTierHasACandidate_NothingPlays()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync(null, null, null, null, null);

        Assert.Empty(player.PlayedSfx);
    }

    // ── Delay must travel with whichever tier's URI actually wins ──────────────────────────────

    private const int WinningTierDelayMs = 250;
    private const int LosingTierDelayMs = 999_999;

    // A delayed play resumes on the synchronization context it was scheduled from (Blazor's renderer
    // in the app). Running that context's posts inline makes the play land inside clock.Advance, so
    // every assertion below sees a settled state without waiting on real time.
    private sealed class InlineSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    private sealed class SynchronizationContextScope : IDisposable
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;

        public SynchronizationContextScope(SynchronizationContext context) => SynchronizationContext.SetSynchronizationContext(context);

        public void Dispose() => SynchronizationContext.SetSynchronizationContext(_previous);
    }

    private static void AssertPlaysOnceAfterWinningDelay(FakeTimeProvider clock, FakeAudioPlayer player, string expectedUri)
    {
        Assert.Empty(player.PlayedSfx);

        clock.Advance(TimeSpan.FromMilliseconds(WinningTierDelayMs - 1));
        Assert.Empty(player.PlayedSfx);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([expectedUri], player.PlayedSfx);

        clock.Advance(TimeSpan.FromMilliseconds(LosingTierDelayMs));
        Assert.Equal([expectedUri], player.PlayedSfx);
    }

    [Fact]
    public async Task ThreeTier_LayoutWins_UsesLayoutDelayNotNodeDelay()
    {
        // Node is absent (so layout wins) but still carries a non-null delay of its own — a
        // situation that shouldn't arise from real authored content, but exercises the exact
        // correctness trap the 3-tier resolver has to avoid: the *losing* tier's delay must never
        // leak onto the *winning* tier's playback.
        var (coordinator, player, clock) = CreateCoordinator();
        using var _ = new SynchronizationContextScope(new InlineSynchronizationContext());

        await coordinator.PlaySfxAsync(null, LosingTierDelayMs, "audio://sfx/layout", WinningTierDelayMs, ["audio://sfx/module"]);

        AssertPlaysOnceAfterWinningDelay(clock, player, "audio://sfx/layout");
    }

    [Fact]
    public async Task ThreeTier_NodeWins_UsesNodeDelayNotLayoutDelay()
    {
        var (coordinator, player, clock) = CreateCoordinator();
        using var _ = new SynchronizationContextScope(new InlineSynchronizationContext());

        await coordinator.PlaySfxAsync("audio://sfx/node", WinningTierDelayMs, "audio://sfx/layout", LosingTierDelayMs, ["audio://sfx/module"]);

        AssertPlaysOnceAfterWinningDelay(clock, player, "audio://sfx/node");
    }

    // ── 2-tier overload (RenderedLinkView's click SFX) is unaffected ────────────────────────────

    [Fact]
    public async Task TwoTier_NodeOverride_WinsOverModule()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync("audio://sfx/node", ["audio://sfx/module"], null);

        Assert.Equal(["audio://sfx/node"], player.PlayedSfx);
    }

    [Fact]
    public async Task TwoTier_NodeAbsent_FallsThroughToModuleBucket()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlaySfxAsync(null, ["audio://sfx/module"], null);

        Assert.Equal(["audio://sfx/module"], player.PlayedSfx);
    }

    // ── PlayChromeClickAsync (app-chrome buttons) ───────────────────────────────────────────────

    [Fact]
    public async Task ChromeClick_NoModuleBucket_FallsBackToThemeClick()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlayChromeClickAsync(null);

        Assert.Equal(["audio://theme/click"], player.PlayedSfx);
    }

    [Fact]
    public async Task ChromeClick_ModuleBucketPresent_OverridesTheme()
    {
        var (coordinator, player, _) = CreateCoordinator();

        await coordinator.PlayChromeClickAsync(["audio://sfx/module-click"]);

        Assert.Equal(["audio://sfx/module-click"], player.PlayedSfx);
    }

    [Fact]
    public async Task ChromeClick_NoModuleBucketAndNoThemeClick_NothingPlays()
    {
        var (coordinator, player, _) = CreateCoordinator(themeClickSfxUrl: null);

        await coordinator.PlayChromeClickAsync(null);

        Assert.Empty(player.PlayedSfx);
    }
}

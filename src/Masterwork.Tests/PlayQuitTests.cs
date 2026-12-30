using Masterwork.App.Shared.Chrome;
using Masterwork.App.Shared.Pages;
using Masterwork.App.Shared.Rendering;
using Masterwork.App.Shared.Services;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

// Finding the child component that raises an event means reading render tree frames, which Blazor marks as internal.
#pragma warning disable BL0006

namespace Masterwork.Tests;

/// <summary>Every way of leaving a game on the Play page releases the blob URLs the game created.</summary>
public class PlayQuitTests
{
    [Fact]
    public async Task SaveAndQuit_ReleasesTheGamesAssets()
    {
        await using var play = await PlayPage.OpenAsync();

        await play.RaiseAsync<PauseBar>(bar => bar.OnSaveAndQuit.InvokeAsync("My save"));

        play.AssertLeftFor("continue");
    }

    [Fact]
    public async Task Abandoning_ReleasesTheGamesAssets()
    {
        await using var play = await PlayPage.OpenAsync();

        await play.RaiseAsync<PauseBar>(bar => bar.OnAbandonGame.InvokeAsync());

        play.AssertLeftFor("");
    }

    [Fact]
    public async Task GameOver_ReleasesTheGamesAssets()
    {
        await using var play = await PlayPage.OpenAsync();
        await play.State.Session!.FollowLinkAsync(play.State.Session.CurrentRender.Actions.OfType<RenderedLink>().Single().Id);

        await play.RaiseAsync<PassageView>(view => view.OnStateChanged.InvokeAsync());

        play.AssertLeftFor("");
    }

    private sealed class PlayPage : IAsyncDisposable
    {
        private readonly FakeBlobUrls _urls = new();
        private readonly Navigation _navigation;
        private readonly ServiceProvider _services;
        private readonly PageRenderer _renderer;

        private PlayPage()
        {
            _navigation = new Navigation(_urls);
            _services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IJSRuntime>(_urls)
                .AddSingleton<NavigationManager>(_navigation)
                .AddSingleton<IErrorBoundaryLogger, ThrowingErrorLogger>()
                .AddSingleton(TestWhiteLabel.Config)
                .AddSingleton<IAudioPlayer, FakeAudioPlayer>()
                .AddSingleton<IMainMenuTheme>(new MainMenuTheme(typeof(object)))
                .AddSingleton<AudioCoordinator>()
                .AddSingleton<AudioSettingsState>()
                .AddSingleton<GameSessionState>()
                .AddSingleton<IAssetResolver, AssetResolver>()
                .AddSingleton<IFormattedTextExpander, FormattedTextExpander>()
                .AddSingleton<IModuleStyleInjector, JsModuleStyleInjector>()
                .AddSingleton<IInstalledVoicePacks, NoVoicePacks>()
                .AddSingleton<IAppSettingsStore, DefaultSettings>()
                .AddSingleton<ISaveStore, DiscardingSaveStore>()
                .AddSingleton<NarrationService>()
                .BuildServiceProvider();
            _renderer = new PageRenderer(_services, _services.GetRequiredService<ILoggerFactory>());
        }

        public GameSessionState State => _services.GetRequiredService<GameSessionState>();

        /// <summary>Opens the Play page on a game that shows an image of its own and one of an asset pack's.</summary>
        public static async Task<PlayPage> OpenAsync()
        {
            var page = new PlayPage();
            var module = new ModuleLoader().LoadFromSources(
            [
                """
                format: 'mws/0.6'
                passage_id: 'Town'
                tags: ['Begins-Here']
                layout: 'narration'
                nodes:
                - type: 'image'
                  asset: 'image://own'
                - type: 'image'
                  asset: 'image://shared'
                - type: 'link'
                  label: 'The end'
                  target: 'app::gameover'
                """,
            ]);
            var content = await new LoadedModuleContent(
                module, page._urls.Source("assets/images/own.png"), [page._urls.Source("assets/images/shared.png")], StyleCss: null)
                .WithPreloadedAssetsAsync(page._urls);
            page.State.Start("m", "1.0.0", "en-US", content, new GameSession(module, masterSeed: 1), new SessionVoice(null));
            await page._renderer.Dispatcher.InvokeAsync(
                () => page._renderer.BeginRenderingComponent(typeof(Play), ParameterView.Empty).QuiescenceTask);
            Assert.Equal(2, page._urls.Live.Count);
            return page;
        }

        /// <summary>Raises an event of the one <typeparamref name="T"/> on the page, as its own buttons would.</summary>
        public Task RaiseAsync<T>(Func<T, Task> raise) where T : IComponent =>
            _renderer.Dispatcher.InvokeAsync(() => raise(_renderer.Find<T>()));

        public void AssertLeftFor(string path)
        {
            Assert.Equal(path, _navigation.ToBaseRelativePath(_navigation.Uri));
            Assert.Null(State.Session);
            Assert.Equal(2, _navigation.LiveUrlsOnLeaving);
            Assert.Empty(_urls.Live);
        }

        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync();
            await _services.DisposeAsync();
        }
    }

    private sealed class Navigation : NavigationManager
    {
        private readonly FakeBlobUrls _urls;

        public Navigation(FakeBlobUrls urls)
        {
            _urls = urls;
            Initialize("https://app/", "https://app/play");
        }

        /// <summary>How many URLs still worked when the page was left, while it was on screen.</summary>
        public int? LiveUrlsOnLeaving { get; private set; }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            LiveUrlsOnLeaving ??= _urls.Live.Count;
            Uri = ToAbsoluteUri(uri).ToString();
        }

        protected override void SetNavigationLockState(bool value)
        {
        }
    }

    private sealed class ThrowingErrorLogger : IErrorBoundaryLogger
    {
        public ValueTask LogErrorAsync(Exception exception) => ValueTask.FromException(exception);
    }

    private sealed class NoVoicePacks : IInstalledVoicePacks
    {
        public Task<IReadOnlyList<InstalledVoicePack>> ListAsync() => Task.FromResult<IReadOnlyList<InstalledVoicePack>>([]);
        public Task<IReadOnlyList<InstalledVoicePack>> ListForModuleAsync(string moduleId) => ListAsync();
    }

    private sealed class DefaultSettings : IAppSettingsStore
    {
        public Task<AppSettings> LoadAsync() => Task.FromResult(AppSettings.Default);
        public Task SaveAsync(AppSettings settings) => Task.CompletedTask;
    }

    private sealed class DiscardingSaveStore : ISaveStore
    {
        public Task<IReadOnlyList<SaveEntry>> ListAsync() => Task.FromResult<IReadOnlyList<SaveEntry>>([]);
        public Task<string?> LoadAsync(string id) => Task.FromResult<string?>(null);
        public Task SaveAsync(SaveEntry entry, string json) => Task.CompletedTask;
        public Task DeleteAsync(string id) => Task.CompletedTask;
        public Task ExportAsync(string id, string fileName, string json) => Task.CompletedTask;
    }

    /// <summary>Static HTML rendering, plus finding a component on the page.</summary>
    private sealed class PageRenderer(IServiceProvider services, ILoggerFactory loggerFactory) : StaticHtmlRenderer(services, loggerFactory)
    {
        public T Find<T>() where T : IComponent => FindIn<T>(componentId: 0).Single();

        private IEnumerable<T> FindIn<T>(int componentId) where T : IComponent
        {
            var range = GetCurrentRenderTreeFrames(componentId);
            foreach (var frame in range.Array.Take(range.Count).Where(f => f.FrameType == RenderTreeFrameType.Component).ToList())
            {
                if (frame.Component is T found)
                {
                    yield return found;
                }

                foreach (var inner in FindIn<T>(frame.ComponentId))
                {
                    yield return inner;
                }
            }
        }
    }
}

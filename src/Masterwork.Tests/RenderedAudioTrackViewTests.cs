using Masterwork.App.Shared.Rendering;
using Masterwork.App.Shared.Services;
using Masterwork.Engine.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// The static renderer is in a namespace Blazor marks as internal.
#pragma warning disable BL0006

namespace Masterwork.Tests;

public class RenderedAudioTrackViewTests
{
    private sealed class HeldResolver(Task<string?> url) : IAssetResolver
    {
        public Task<string?> ResolveAsync(string assetUri) => url;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingThePassage_LeavesNoTrackLoaded(bool whileResolving)
    {
        var url = new TaskCompletionSource<string?>();
        var player = new FakeAudioPlayer();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IAssetResolver>(new HeldResolver(url.Task))
            .AddSingleton<IAudioPlayer>(player)
            .AddSingleton<AudioSettingsState>()
            .AddSingleton<GameSessionState>()
            .AddSingleton<IInstalledVoicePacks, NoVoicePacks>()
            .AddSingleton<IAppSettingsStore, DefaultSettings>()
            .AddSingleton<NarrationService>()
            .BuildServiceProvider();
        var renderer = new StaticHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var node = new RenderedAudioTrack("audio://voice") { Autoplay = false, BgmBehavior = "none" };
        var rendered = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent(
            typeof(RenderedAudioTrackView), ParameterView.FromDictionary(new Dictionary<string, object?> { ["Node"] = node })));

        if (!whileResolving)
        {
            url.SetResult("blob:1/voice.ogg");
            await rendered.QuiescenceTask;
            Assert.Single(player.OpenTracks);
        }

        await renderer.DisposeAsync();
        url.TrySetResult("blob:1/voice.ogg");
        await rendered.QuiescenceTask;

        Assert.Empty(player.OpenTracks);
    }
}
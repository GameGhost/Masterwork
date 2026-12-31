using System.Globalization;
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

    private static ServiceProvider Services(IAssetResolver resolver, IAudioPlayer player) => new ServiceCollection()
        .AddLogging()
        .AddSingleton(resolver)
        .AddSingleton(player)
        .AddSingleton<AudioSettingsState>()
        .AddSingleton<GameSessionState>()
        .AddSingleton<IInstalledVoicePacks, NoVoicePacks>()
        .AddSingleton<IAppSettingsStore, DefaultSettings>()
        .AddSingleton<NarrationService>()
        .BuildServiceProvider();

    // HTML numbers have a decimal point in every language; French writes a comma.
    [Theory]
    [InlineData("en-US")]
    [InlineData("fr")]
    public async Task TheScrubber_ShowsAndSeeksToTheRightPosition(string culture)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var player = new FakeAudioPlayer { Status = new(true, 1.5, 143.96) };
        await using var services = Services(new HeldResolver(Task.FromResult<string?>("blob:1/voice.ogg")), player);
        await using var page = new PageRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await page.OpenAsync<RenderedAudioTrackView>(new Dictionary<string, object?>
        {
            ["Node"] = new RenderedAudioTrack("audio://voice") { Autoplay = false, BgmBehavior = "none" },
        });

        var scrubber = Assert.Single(page.Elements("input", "mws-audio-track-scrubber"));
        Assert.Equal("143.96", scrubber["max"]);
        Assert.Equal("1.5", scrubber["value"]);

        await page.ChangeAsync(scrubber, "50.25");
        Assert.Equal(50.25, player.SoughtSeconds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingThePassage_LeavesNoTrackLoaded(bool whileResolving)
    {
        var url = new TaskCompletionSource<string?>();
        var player = new FakeAudioPlayer();
        await using var services = Services(new HeldResolver(url.Task), player);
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
using Masterwork.App.Shared.Rendering;
using Masterwork.App.Shared.Services;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Finding a rendered button to click means reading render tree frames, which Blazor marks as internal.
#pragma warning disable BL0006

namespace Masterwork.Tests;

/// <summary>When a popup with no label opens by itself, across pausing and stepping through the timeline.</summary>
public class AutoDisplayPopupTests
{
    private const string OpenSound = "audio://sfx/open";

    [Fact]
    public async Task SteppedAwayAndReturnedToPresent_OpensOnResume()
    {
        await using var play = await PlayHarness.StartAtPopupAsync();

        await play.PauseAsync();
        await play.StepAsync(s => s.StepBack());
        await play.StepAsync(s => s.JumpToPresent());
        play.ClearSounds();
        await play.ResumeAsync();

        Assert.True(play.PopupIsOpen);
        Assert.Equal(1, play.OpenSoundCount);
    }

    [Fact]
    public async Task SteppedBackToFromLater_OpensOnResumeFromHere()
    {
        await using var play = await PlayHarness.StartAtPopupAsync();
        await play.ClickAsync("mws-popup-okay");

        await play.PauseAsync();
        await play.StepAsync(s => s.StepBack());
        play.ClearSounds();
        await play.StepAsync(s => s.ResumeFromHere());
        await play.ResumeAsync();

        Assert.True(play.PopupIsOpen);
        Assert.Equal(1, play.OpenSoundCount);
    }

    [Fact]
    public async Task WhileReviewingTheTimeline_StaysClosedAndSilent()
    {
        await using var play = await PlayHarness.StartAtPopupAsync();
        await play.ClickAsync("mws-popup-okay");
        play.ClearSounds();

        await play.PauseAsync();
        await play.StepAsync(s => s.StepBack());

        Assert.False(play.PopupIsOpen);
        Assert.Equal(0, play.OpenSoundCount);
    }

    [Fact]
    public async Task OnArrival_OpensOnceAndStaysOpenThroughAPause()
    {
        await using var play = await PlayHarness.StartAtPopupAsync();
        Assert.True(play.PopupIsOpen);

        await play.PauseAsync();
        await play.ResumeAsync();

        Assert.True(play.PopupIsOpen);
        Assert.Equal(1, play.OpenSoundCount);
    }

    [Theory]
    [InlineData("mws-popup-cancel")]
    [InlineData("mws-popup-okay")]
    public async Task ClosedWithoutNavigating_StaysClosedAfterPauseAndResume(string button)
    {
        await using var play = await PlayHarness.StartAtPopupAsync(popupFields: "onclose: []");
        await play.ClickAsync(button);
        Assert.False(play.PopupIsOpen);

        await play.PauseAsync();
        await play.ResumeAsync();

        Assert.False(play.PopupIsOpen);
        Assert.Equal(1, play.OpenSoundCount);
    }

    [Fact]
    public async Task CancelledThenSteppedAwayAndBack_OpensAgainOnResume()
    {
        await using var play = await PlayHarness.StartAtPopupAsync();
        await play.ClickAsync("mws-popup-cancel");

        await play.PauseAsync();
        await play.StepAsync(s => s.StepBack());
        await play.StepAsync(s => s.JumpToPresent());
        await play.ResumeAsync();

        Assert.True(play.PopupIsOpen);
    }

    [Fact]
    public async Task WithALabel_NeverOpensByItself()
    {
        await using var play = await PlayHarness.StartAtPopupAsync(popupFields: "label: 'Open'");
        Assert.False(play.PopupIsOpen);

        await play.PauseAsync();
        await play.StepAsync(s => s.StepBack());
        await play.StepAsync(s => s.JumpToPresent());
        await play.ResumeAsync();

        Assert.False(play.PopupIsOpen);
        Assert.Equal(0, play.OpenSoundCount);
    }

    [Fact]
    public async Task CancelledWhileStillOpening_StaysClosed()
    {
        await using var play = await PlayHarness.StartAtPopupAsync();
        await play.PauseAsync();
        await play.StepAsync(s => s.StepBack());
        await play.StepAsync(s => s.JumpToPresent());
        play.ClearSounds();

        var held = play.HoldSounds();
        await play.ResumeAsync();
        Assert.True(play.PopupIsOpen);
        await play.ClickAsync("mws-popup-cancel");

        Assert.False(play.PopupIsOpen);
        Assert.Equal(1, play.OpenSoundCount);
        held.SetResult();
    }

    /// <summary>Renders the current passage's nodes the way the Play page does, frozen while paused or rewound.</summary>
    private sealed class PlayHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly FakeAudioPlayer _audio;
        private readonly ClickableRenderer _renderer;
        private readonly GameSession _session;
        private readonly PassageHost _host = new();

        private PlayHarness(GameSession session)
        {
            _session = session;
            _audio = new FakeAudioPlayer();
            _services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IAudioPlayer>(_audio)
                .AddSingleton<IAssetResolver, FakeAssetResolver>()
                .AddSingleton<IMainMenuTheme>(new MainMenuTheme(typeof(object)))
                .AddSingleton<AudioCoordinator>()
                .AddSingleton<GameSessionState>()
                .BuildServiceProvider();
            _renderer = new ClickableRenderer(_services, _services.GetRequiredService<ILoggerFactory>());
        }

        public bool PopupIsOpen => _renderer.HasElementWithClass("mws-popup-overlay");

        public int OpenSoundCount => _audio.PlayedSfx.Count(s => s == OpenSound);

        /// <summary>Starts a game and follows the first passage's link to the one holding the popup.</summary>
        public static async Task<PlayHarness> StartAtPopupAsync(string popupFields = "target: 'After'")
        {
            var module = new ModuleLoader().LoadFromSources(
            [
                """
                format: 'mws/0.4'
                passage_id: 'Before'
                tags:
                - 'Begins-Here'
                layout: 'narration'
                nodes:
                - type: 'link'
                  label: 'Go'
                  target: 'Prompt'
                  snapshot: true
                """,
                $"""
                format: 'mws/0.4'
                passage_id: 'Prompt'
                layout: 'narration'
                nodes:
                - type: 'popup'
                  layout: 'prompt'
                  audio:
                    open: '{OpenSound}'
                  content:
                  - type: 'break'
                  okay: 'Okay'
                  cancel: 'Cancel'
                  snapshot: true
                  {popupFields}
                """,
                """
                format: 'mws/0.4'
                passage_id: 'After'
                layout: 'narration'
                nodes:
                - type: 'break'
                """,
            ]);
            var session = new GameSession(module, masterSeed: 1);
            await session.FollowLinkAsync(session.CurrentRender.Actions.OfType<RenderedLink>().Single().Id);

            var harness = new PlayHarness(session);
            harness._host.Session = session;
            await harness._renderer.Dispatcher.InvokeAsync(
                () => harness._renderer.BeginRenderingComponent(harness._host, ParameterView.Empty).QuiescenceTask);
            return harness;
        }

        public Task PauseAsync() => UpdateAsync(() => _host.Paused = true);

        public Task ResumeAsync() => UpdateAsync(() => _host.Paused = false);

        public Task StepAsync(Action<GameSession> step) => UpdateAsync(() => step(_session));

        public Task ClickAsync(string cssClass) => _renderer.Dispatcher.InvokeAsync(async () =>
        {
            await _renderer.ClickAsync(cssClass);
            _host.Refresh();
        });

        public void ClearSounds() => _audio.PlayedSfx.Clear();

        /// <summary>Keeps sounds from finishing until the returned source completes.</summary>
        public TaskCompletionSource HoldSounds()
        {
            var held = new TaskCompletionSource();
            _audio.PlaySfxResult = held.Task;
            return held;
        }

        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync();
            await _services.DisposeAsync();
        }

        // Fakes complete synchronously unless held, so the render has settled when this returns.
        private Task UpdateAsync(Action change) => _renderer.Dispatcher.InvokeAsync(() =>
        {
            change();
            _host.Refresh();
        });
    }

    private sealed class PassageHost : ComponentBase
    {
        public GameSession Session { get; set; } = null!;
        public bool Paused { get; set; }

        public void Refresh() => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<NodeListView>(0);
            builder.AddComponentParameter(1, nameof(NodeListView.Nodes), Session.CurrentRender.Nodes);
            builder.AddComponentParameter(2, nameof(NodeListView.Session), Session);
            builder.AddComponentParameter(3, nameof(NodeListView.IsRewound), Session.IsRewound || Paused);
            builder.CloseComponent();
        }
    }

    /// <summary>Static HTML rendering, plus finding elements by class and clicking them.</summary>
    private sealed class ClickableRenderer(IServiceProvider services, ILoggerFactory loggerFactory)
        : StaticHtmlRenderer(services, loggerFactory)
    {
        private const int RootComponentId = 0;

        public bool HasElementWithClass(string cssClass) => FindElements(RootComponentId, cssClass).Any();

        public Task ClickAsync(string cssClass)
        {
            var element = FindElements(RootComponentId, cssClass).Single();
            var onClick = element.Single(a => a.AttributeName == "onclick");
            return DispatchEventAsync(onClick.AttributeEventHandlerId, null, new MouseEventArgs());
        }

        // The attributes of each element carrying the class, in this component and those inside it.
        private List<RenderTreeFrame[]> FindElements(int componentId, string cssClass)
        {
            var found = new List<RenderTreeFrame[]>();
            var range = GetCurrentRenderTreeFrames(componentId);
            var frames = range.Array.AsSpan(0, range.Count).ToArray();
            for (var i = 0; i < frames.Length; i++)
            {
                if (frames[i].FrameType == RenderTreeFrameType.Component)
                {
                    found.AddRange(FindElements(frames[i].ComponentId, cssClass));
                }
                else if (frames[i].FrameType == RenderTreeFrameType.Element)
                {
                    var attributes = frames.Skip(i + 1).TakeWhile(f => f.FrameType == RenderTreeFrameType.Attribute).ToArray();
                    if (attributes.Any(a => a.AttributeName == "class" && a.AttributeValue is string c && c.Split(' ').Contains(cssClass)))
                    {
                        found.Add(attributes);
                    }
                }
            }

            return found;
        }
    }
}

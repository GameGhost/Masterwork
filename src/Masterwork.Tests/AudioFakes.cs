using Masterwork.App.Shared.Services;
using Microsoft.JSInterop;

namespace Masterwork.Tests;

// Pass-through — every URI resolves to itself, so assertions can compare directly against the
// URI passed into PlaySfxAsync without an extra resolution-mapping layer to reason about.
internal sealed class FakeAssetResolver : IAssetResolver
{
    public Task<string?> ResolveAsync(string assetUri) => Task.FromResult<string?>(assetUri);
}

internal sealed class FakeAudioPlayer : IAudioPlayer
{
    public List<string> PlayedSfx { get; } = [];

    /// <summary>What <see cref="PlaySfxAsync"/> returns; set it to an unfinished task to hold a caller mid-play.</summary>
    public Task PlaySfxResult { get; set; } = Task.CompletedTask;

    public Task PlaySfxAsync(string? url)
    {
        if (url is not null)
        {
            PlayedSfx.Add(url);
        }

        return PlaySfxResult;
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

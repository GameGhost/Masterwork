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

    /// <summary>The sounds opened by <see cref="PrepareSfxAsync"/>, played or not.</summary>
    public List<string> PreparedSfx { get; } = [];

    public Task<Func<Task>> PrepareSfxAsync(string url)
    {
        PreparedSfx.Add(url);
        return Task.FromResult<Func<Task>>(() => PlaySfxAsync(url));
    }

    /// <summary>What <see cref="StopBgmAsync"/> returns.</summary>
    public Task StopBgmResult { get; set; } = Task.CompletedTask;

    /// <summary>The handles of the tracks loaded and not yet disposed.</summary>
    public HashSet<string> OpenTracks { get; } = [];

    public Task PlayBgmAsync(string? url) => Task.CompletedTask;
    public Task PlayBgmPlaylistAsync(IReadOnlyList<string> urls, string order) => Task.CompletedTask;
    public Task StopBgmAsync() => StopBgmResult;
    public Task PauseBgmForBackgroundAsync() => Task.CompletedTask;
    public Task ResumeBgmFromBackgroundAsync() => Task.CompletedTask;
    public Task SetAmbientOnlyAsync(bool ambientOnly) => Task.CompletedTask;
    public Task SetBgmVolumeAsync(double volume) => Task.CompletedTask;
    public Task SetBgmMutedAsync(bool muted) => Task.CompletedTask;
    public Task SetSfxVolumeAsync(double volume) => Task.CompletedTask;
    public Task SetSfxMutedAsync(bool muted) => Task.CompletedTask;

    public Task LoadTrackAsync(string handle, string url, string bgmBehavior)
    {
        OpenTracks.Add(handle);
        return Task.CompletedTask;
    }

    public Task PlayTrackAsync(string handle) => Task.CompletedTask;
    public Task PauseTrackAsync(string handle) => Task.CompletedTask;
    /// <summary>Where <see cref="SeekTrackAsync"/> was last asked to go.</summary>
    public double? SoughtSeconds { get; private set; }

    public Task SeekTrackAsync(string handle, double seconds)
    {
        SoughtSeconds = seconds;
        return Task.CompletedTask;
    }

    /// <summary>What <see cref="GetTrackStatusAsync"/> returns.</summary>
    public TrackStatus Status { get; set; } = new(false, 0, 0);

    public Task<TrackStatus> GetTrackStatusAsync(string handle) => Task.FromResult(Status);

    public Task DisposeTrackAsync(string handle)
    {
        OpenTracks.Remove(handle);
        return Task.CompletedTask;
    }

    public Task SetTrackEndedCallbackAsync<T>(string handle, DotNetObjectReference<T> callbackTarget, string callbackMethodName) where T : class =>
        Task.CompletedTask;
}

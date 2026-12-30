using Masterwork.App.Shared.Services;
using Microsoft.JSInterop;

namespace Masterwork.Tests;

/// <summary>A browser tab's blob URLs: which exist, and the JS runtime that revokes them.</summary>
internal sealed class FakeBlobUrls : IJSRuntime, IJSObjectReference
{
    private int _created;

    /// <summary>Every URL created and not yet revoked.</summary>
    public HashSet<string> Live { get; } = [];

    /// <summary>Thrown instead of revoking anything.</summary>
    public Exception? ReleaseFailure { get; set; }

    public string Create(string path)
    {
        var url = $"blob:{++_created}/{path}";
        Live.Add(url);
        return url;
    }

    /// <summary>A source holding <paramref name="paths"/>, which creates a new URL on every call, as the IndexedDB ones do.</summary>
    public BlobAssetSource Source(params string[] paths) => new(this, paths);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        if (identifier == "releaseObjectUrls")
        {
            if (ReleaseFailure is not null)
            {
                return ValueTask.FromException<TValue>(ReleaseFailure);
            }

            Live.ExceptWith((IEnumerable<string>)args![0]!);
        }

        return ValueTask.FromResult(identifier == "import" ? (TValue)(object)this : default!);
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class BlobAssetSource(FakeBlobUrls urls, IReadOnlyList<string> paths) : IModuleAssetSource
{
    /// <summary>Awaited before each URL is created, to hold a fetch mid-way or fail it.</summary>
    public Func<string, Task> BeforeCreate { get; set; } = _ => Task.CompletedTask;

    public Task<byte[]?> GetAssetAsync(string assetPath) => Task.FromResult<byte[]?>(null);

    public async Task<string?> GetAssetUrlAsync(string assetPath, string mimeType)
    {
        if (!paths.Contains(assetPath))
        {
            return null;
        }

        await BeforeCreate(assetPath);
        return urls.Create(assetPath);
    }

    public Task<IReadOnlyList<string>> ListAssetPathsAsync() => Task.FromResult(paths);
}

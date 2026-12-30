using Microsoft.JSInterop;

namespace Masterwork.App.Shared.Services;

/// <inheritdoc cref="IModuleAssetSource"/>
/// <remarks>
/// One session's view of another <see cref="IModuleAssetSource"/>: the module's own, an asset pack's or
/// a voice pack's. It creates each asset's URL once and keeps it until the session is over, when
/// <see cref="RevokeAllAsync"/> releases them all. <see cref="GameSessionState"/> wraps every source a
/// session uses in one of these.
/// <para>
/// The module's own source is also preloaded (<see cref="PreloadAllAsync"/>) before play starts, so a
/// passage's images/fonts are already resident by the time it first renders, instead of popping in one
/// at a time as lazy fetches complete. Those resolutions run in small concurrent batches — even on
/// single-threaded WASM, multiple in-flight IndexedDB reads let the browser's own I/O overlap instead of
/// serializing strictly one full round-trip after another. This holds URLs, not raw bytes: for an
/// <see cref="IndexedDbModuleAssetSource"/>-backed <paramref name="inner"/>, the actual asset bytes never
/// enter .NET memory at all (see that type's remarks), which keeps the preload step's memory footprint
/// proportionate to the module's asset *count*, not its total asset *size*.
/// </para>
/// </remarks>
public sealed class SessionAssetSource(IModuleAssetSource inner) : IModuleAssetSource
{
    private const int Concurrency = 6;

    private readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);

    // Not just the cache's values: two overlapping requests for one asset each create a URL.
    private readonly HashSet<string> _blobUrls = new(StringComparer.Ordinal);
    private bool _preloaded;

    // Set once released. A fetch still under way then revokes its own URL with it.
    private IJSRuntime? _releasedBy;

    /// <summary>Resolves every asset <paramref name="inner"/> lists, reporting (done, total) as each completes.</summary>
    public async Task PreloadAllAsync(IProgress<(int Done, int Total)>? progress = null)
    {
        var paths = await inner.ListAssetPathsAsync();
        var total = paths.Count;
        progress?.Report((0, total));

        var done = 0;
        foreach (var batch in paths.Chunk(Concurrency))
        {
            await Task.WhenAll(batch.Select(async path =>
            {
                await FetchAsync(path, AssetMimeTypes.ResolveMimeType(path));
                Interlocked.Increment(ref done);
                progress?.Report((done, total));
            }));
        }

        _preloaded = true;
    }

    /// <inheritdoc/>
    /// <remarks>Not cached — used once per module load (style.css), well before preloading happens, so there's nothing to gain by caching it here.</remarks>
    public Task<byte[]?> GetAssetAsync(string assetPath) => inner.GetAssetAsync(assetPath);

    /// <inheritdoc/>
    public async Task<string?> GetAssetUrlAsync(string assetPath, string mimeType)
    {
        if (_cache.TryGetValue(assetPath, out var cached))
        {
            return cached;
        }

        // Once a full preload has completed, ListAssetPathsAsync's result is authoritative — a miss
        // means the path definitively doesn't exist, so there's no need to pay for a live round-trip
        // to confirm it (relevant since AssetResolver tries several candidate extensions per slug,
        // only one of which usually exists).
        return _preloaded || _releasedBy is not null ? null : await FetchAsync(assetPath, mimeType);
    }

    private async Task<string?> FetchAsync(string assetPath, string mimeType)
    {
        var url = await inner.GetAssetUrlAsync(assetPath, mimeType);
        // data: URIs (MAUI's FileModuleAssetSource) have nothing to revoke.
        if (url is not null && url.StartsWith("blob:", StringComparison.Ordinal))
        {
            if (_releasedBy is { } js)
            {
                await RevokeAsync(js, [url]);
                return null;
            }

            _blobUrls.Add(url);
        }

        return _cache[assetPath] = url;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> ListAssetPathsAsync() => inner.ListAssetPathsAsync();

    /// <summary>
    /// Revokes every <c>blob:</c> URL this created, and any it's still creating; without that the browser
    /// keeps each blob's data for as long as the tab is open. The source gives no URLs afterwards. Call
    /// it when nothing on screen uses them any more. A sound still playing keeps its URL until it stops.
    /// </summary>
    public async Task RevokeAllAsync(IJSRuntime js)
    {
        _releasedBy = js;
        _cache.Clear();
        if (_blobUrls.Count > 0)
        {
            await RevokeAsync(js, [.. _blobUrls]);
            _blobUrls.Clear();
        }
    }

    // In audio.js, which knows what is still playing.
    private static async Task RevokeAsync(IJSRuntime js, string[] urls)
    {
        var module = await js.InvokeAsync<IJSObjectReference>("import", "./_content/Masterwork.App.Shared/audio.js");
        await module.InvokeVoidAsync("releaseObjectUrls", (object)urls);
    }
}

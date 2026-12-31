using System.Text.Json;
using Masterwork.App.Shared.Services;
using Microsoft.JSInterop;

namespace Masterwork.Tests;

public class IndexedDbModuleStoreTests
{
    [Fact]
    public async Task ListAsync_AgainKeepsTheCoversAlreadyShown()
    {
        var browser = new FakeBrowser();
        browser.Install("a", sha256: "1");
        var store = new IndexedDbModuleStore(browser, null!, null!);

        var shown = Assert.Single(await store.ListAsync()).ThumbnailImageUrl!;
        // Something else on the page lists the modules, as the voice pack checks do.
        var again = Assert.Single(await store.ListAsync()).ThumbnailImageUrl!;

        Assert.Contains(shown, browser.Urls.Live);
        Assert.Equal(shown, again);
    }

    [Fact]
    public async Task ListAsync_ReleasesTheCoverOfAReplacedOrRemovedModule()
    {
        var browser = new FakeBrowser();
        browser.Install("replaced", sha256: "1");
        browser.Install("removed", sha256: "1");
        var store = new IndexedDbModuleStore(browser, null!, null!);
        await store.ListAsync();

        browser.Install("replaced", sha256: "2");
        browser.Remove("removed");
        var url = Assert.Single(await store.ListAsync()).ThumbnailImageUrl!;

        Assert.Equal([url], browser.Urls.Live);
    }

    /// <summary>The parts of moduleStore.js that listing uses.</summary>
    private sealed class FakeBrowser : IJSRuntime, IJSObjectReference
    {
        private readonly Dictionary<string, object> _modules = [];

        public FakeBlobUrls Urls { get; } = new();

        public void Install(string id, string sha256) => _modules[id] = new
        {
            id,
            version = "1.0.0",
            languages = new[] { "en-US" },
            sha256,
            manifestYaml = $"format: 'mws/0.6'\nid: '{id}'\nversion: '1.0.0'\ntitle: 'T'\nentry: 'Start'\nlanguages: ['en-US']\nthumbnail:\n  image: 'image://cover'\n",
        };

        public void Remove(string id) => _modules.Remove(id);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            object? result = null;
            switch (identifier)
            {
                case "import":
                    result = this;
                    break;
                case "listModuleMeta":
                    result = JsonSerializer.Deserialize<TValue>(JsonSerializer.Serialize(_modules.Values), JsonSerializerOptions.Web);
                    break;
                case "getModuleAssetAsObjectUrl":
                    result = Urls.Create($"{args![0]}/{args[1]}");
                    break;
                case "revokeObjectUrl":
                    Urls.Live.Remove((string)args![0]!);
                    break;
            }

            return ValueTask.FromResult((TValue)result!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

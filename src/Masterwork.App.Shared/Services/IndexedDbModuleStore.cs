using System.Text;
using Masterwork.ModuleFormat;
using Microsoft.JSInterop;

namespace Masterwork.App.Shared.Services;

/// <inheritdoc cref="IModuleStore"/>
/// <remarks>
/// Backed by two IndexedDB stores (<c>wwwroot/moduleStore.js</c>): <c>moduleMeta</c> holds a
/// module's text (passages, restext, manifest/variables YAML) as one record, and <c>moduleAssets</c>
/// holds one record per binary asset — so loading/installing a module never requires holding its
/// entire decompressed package (including every image) in memory at once. Registered for the web
/// heads only.
/// </remarks>
public sealed class IndexedDbModuleStore(IJSRuntime js, IModuleLoader loader, IAssetPackStore assetPackStore) : IModuleStore
{
    // Mirrors moduleStore.js's moduleMeta record shape; JSInterop's default camelCase naming policy
    // maps these PascalCase properties to/from the store's camelCase JSON keys.
    private sealed record ModuleMetaRecord(
        string Id,
        string Version,
        string[] Languages,
        string Sha256,
        string? ManifestYaml,
        string? VariablesYaml,
        string[] PassageYamls,
        string[] OverridePassageYamls,
        string[] LayoutYamls,
        string[] AdditionalVariableYamls,
        Dictionary<string, string> RestextByLocale,
        Dictionary<string, string> RestextOverridesByLocale
    );

    // What ListAsync actually needs -- mirrors listModuleMeta()'s own deliberately-trimmed return
    // shape (see that function's comment for why: the full ModuleMetaRecord above carries a whole
    // module's playable text, multiple MB for a full module, none of which the carousel/list uses).
    private sealed record ModuleMetaSummary(
        string Id,
        string Version,
        string[] Languages,
        string Sha256,
        string? ManifestYaml
    );

    // Thumbnails resolve to blob: object URLs, which the browser keeps in memory until they're revoked.
    // This store lives as long as the app, and pages list the modules while another part of the page still
    // shows the covers of an earlier list. So a module's URL is made once and shared by every list, and is
    // revoked only when that copy of the module has been replaced or removed.
    private readonly Dictionary<string, (string Sha256, string Url)> _thumbnails = [];

    private async Task<IJSObjectReference> ModuleAsync() =>
        await js.InvokeAsync<IJSObjectReference>("import", "./_content/Masterwork.App.Shared/moduleStore.js");

    /// <inheritdoc/>
    public async Task<IReadOnlyList<InstalledModule>> ListAsync()
    {
        var jsModule = await ModuleAsync();

        var rows = await jsModule.InvokeAsync<ModuleMetaSummary[]>("listModuleMeta");

        foreach (var (id, thumbnail) in _thumbnails.ToList())
        {
            if (!rows.Any(m => m.Id == id && m.Sha256 == thumbnail.Sha256))
            {
                // Unless a list running alongside this one has already put the new copy's cover in its place.
                if (_thumbnails.TryGetValue(id, out var current) && current == thumbnail)
                {
                    _thumbnails.Remove(id);
                    await jsModule.InvokeVoidAsync("revokeObjectUrl", thumbnail.Url);
                }
            }
        }

        var result = new List<InstalledModule>(rows.Length);
        foreach (var m in rows)
        {
            var manifest = m.ManifestYaml is null ? null : new ManifestParser().Parse(m.ManifestYaml);

            var thumbnailUrl = manifest is null ? null : await ThumbnailUrlAsync(jsModule, m, manifest);

            result.Add(new InstalledModule(m.Id, m.Version, m.Languages, m.Sha256, thumbnailUrl, manifest?.Dependencies ?? [], manifest?.DefaultLocale ?? ModuleLocales.Default, InstalledModule.VoiceLanguagesOf(manifest))
            {
                Metadata = manifest?.Metadata ?? PackageMetadata.None,
                SavesMinVersion = manifest?.SavesMinVersion,
            });
        }

        return result;
    }

    private async Task<string?> ThumbnailUrlAsync(IJSObjectReference jsModule, ModuleMetaSummary module, ModuleManifest manifest)
    {
        if (_thumbnails.TryGetValue(module.Id, out var known) && known.Sha256 == module.Sha256)
        {
            return known.Url;
        }

        var url = await ModuleThumbnailResolver.ResolveAsync(new IndexedDbModuleAssetSource(jsModule, module.Id), manifest.Thumbnail?.Image);
        if (url is null)
        {
            return null;
        }

        // Another list may have made one in the meantime.
        if (_thumbnails.TryGetValue(module.Id, out known) && known.Sha256 == module.Sha256)
        {
            await jsModule.InvokeVoidAsync("revokeObjectUrl", url);
            return known.Url;
        }

        _thumbnails[module.Id] = (module.Sha256, url);
        return url;
    }

    /// <inheritdoc/>
    public async Task<LoadedModuleContent> LoadAsync(string moduleId, string? locale = null)
    {
        var jsModule = await ModuleAsync();
        var meta = await jsModule.InvokeAsync<ModuleMetaRecord?>("getModuleMeta", moduleId)
            ?? throw new InvalidOperationException($"Module '{moduleId}' is not installed.");

        // Read ahead of restext selection so a module's own manifest-declared default_locale/
        // dependencies: (if any) are what SelectLocale/the per-key fallback below fall back to —
        // see FileModuleStore's own identical block for the full reasoning.
        var manifest = meta.ManifestYaml is not null ? new ManifestParser().Parse(meta.ManifestYaml) : null;
        var defaultLocale = manifest?.DefaultLocale ?? ModuleLocales.Default;

        var resolvedLocale = ModuleLocales.SelectLocale(meta.RestextByLocale, locale, defaultLocale);
        var restext = resolvedLocale is not null ? meta.RestextByLocale[resolvedLocale] : null;
        var restextOverride = resolvedLocale is not null
            ? meta.RestextOverridesByLocale.GetValueOrDefault(resolvedLocale)
            : null;

        // Per-key restext fallback — only meaningful when the resolved locale isn't already the
        // module's own default.
        string? defaultRestext = null;
        string? defaultRestextOverride = null;
        if (resolvedLocale != defaultLocale && meta.RestextByLocale.TryGetValue(defaultLocale, out var defaultText))
        {
            defaultRestext = defaultText;
            defaultRestextOverride = meta.RestextOverridesByLocale.GetValueOrDefault(defaultLocale);
        }

        // See FileModuleStore's own identical block for the full reasoning.
        var dependencyResult = manifest is not null
            ? await ModuleDependencyResolver.ResolveAsync(manifest.Dependencies, assetPackStore, resolvedLocale)
            : new ModuleDependencyResolver.Result([], [], [], [], []);

        var loadedModule = loader.LoadFromSources(
            meta.PassageYamls, meta.VariablesYaml, restext, meta.OverridePassageYamls, restextOverride,
            [.. dependencyResult.LayoutChromeYamls, .. meta.LayoutYamls],
            [.. dependencyResult.AdditionalVariableYamls, .. meta.AdditionalVariableYamls],
            defaultRestext, defaultRestextOverride, dependencyResult.DependencyRestexts);

        foreach (var warning in dependencyResult.MissingDependencyWarnings)
        {
            loadedModule.Warnings.Add("missing_dependency", warning);
        }

        var assets = new IndexedDbModuleAssetSource(jsModule, moduleId);
        return await LoadedModuleContent.BuildAsync(loadedModule, meta.ManifestYaml, assets, dependencyResult.AssetSources);
    }

    /// <inheritdoc/>
    public async Task<InstalledModule> InstallAsync(byte[] mwmBytes, string sha256, IProgress<(int Done, int Total)>? progress = null)
    {
        var manifestYaml = ModulePackage.ReadManifestOnly(mwmBytes)
            ?? throw new InvalidOperationException("This .mwm file has no manifest.yaml and can't be installed.");
        var manifest = new ManifestParser().Parse(manifestYaml);

        string? variablesYaml = null;
        var passageYamls = new List<string>();
        var overridePassageYamls = new List<string>();
        var layoutYamls = new List<string>();
        var additionalVariableYamls = new List<string>();
        var restextByLocale = new Dictionary<string, string>();
        var restextOverridesByLocale = new Dictionary<string, string>();

        var jsModule = await ModuleAsync();

        // No staging/swap — a re-install of an already-installed id clears its old record set first
        // (accepted risk: an interrupted install leaves a half-written module, recoverable by
        // re-uploading), so a re-upload that dropped an asset doesn't leave the old copy orphaned.
        await jsModule.InvokeVoidAsync("clearModule", manifest.Id);

        await ModulePackage.ExtractEntriesAsync(mwmBytes, async entry =>
        {
            switch (entry.Kind)
            {
                case ModulePackageEntryKind.Manifest:
                    break; // already have it from ReadManifestOnly
                case ModulePackageEntryKind.Variables:
                    variablesYaml = Encoding.UTF8.GetString(entry.Bytes);
                    break;
                case ModulePackageEntryKind.Restext:
                    restextByLocale[entry.Locale!] = Encoding.UTF8.GetString(entry.Bytes);
                    break;
                case ModulePackageEntryKind.RestextOverride:
                    restextOverridesByLocale[entry.Locale!] = Encoding.UTF8.GetString(entry.Bytes);
                    break;
                case ModulePackageEntryKind.Passage:
                    passageYamls.Add(Encoding.UTF8.GetString(entry.Bytes));
                    break;
                case ModulePackageEntryKind.PassageOverride:
                    overridePassageYamls.Add(Encoding.UTF8.GetString(entry.Bytes));
                    break;
                case ModulePackageEntryKind.Layout:
                    layoutYamls.Add(Encoding.UTF8.GetString(entry.Bytes));
                    break;
                case ModulePackageEntryKind.AdditionalVariable:
                    additionalVariableYamls.Add(Encoding.UTF8.GetString(entry.Bytes));
                    break;
                case ModulePackageEntryKind.Asset:
                    await jsModule.InvokeVoidAsync("putModuleAsset", manifest.Id, entry.Path, entry.Bytes);
                    break;
            }
        }, progress);

        var languages = ModuleLocales.SortedLocales(restextByLocale);

        var meta = new ModuleMetaRecord(
            manifest.Id, manifest.Version, [.. languages], sha256,
            manifestYaml, variablesYaml, [.. passageYamls], [.. overridePassageYamls], [.. layoutYamls],
            [.. additionalVariableYamls], restextByLocale, restextOverridesByLocale);
        await jsModule.InvokeVoidAsync("putModuleMeta", meta);

        // ThumbnailImageUrl is left null here rather than resolved — StartNewGame.razor's own caller
        // always re-lists right after a successful install (to refresh the whole carousel), so
        // resolving a second blob URL here just to have it immediately superseded (and needing its own
        // tracking to avoid leaking it, on top of ListAsync's) isn't worth it.
        return new InstalledModule(manifest.Id, manifest.Version, languages, sha256, Dependencies: manifest.Dependencies, DefaultLocale: manifest.DefaultLocale, VoiceLanguages: InstalledModule.VoiceLanguagesOf(manifest))
        {
            Metadata = manifest.Metadata,
            SavesMinVersion = manifest.SavesMinVersion,
        };
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(string moduleId)
    {
        var jsModule = await ModuleAsync();
        await jsModule.InvokeVoidAsync("clearModule", moduleId);
    }
}

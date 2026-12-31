using System.Text;
using Masterwork.ModuleFormat;
using Microsoft.JSInterop;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// Everything <see cref="IModuleStore.LoadAsync"/> produces for one module: the parsed
/// <see cref="Module"/> itself, an <see cref="IModuleAssetSource"/> for <see cref="IAssetResolver"/>'s
/// bundle-local tier, its declared asset-pack dependencies' own asset sources for the
/// dependency-pack tier, and its stylesheet text (decoded from the manifest's declared <c>style</c>
/// path, UTF-8) for module-provided CSS injection. <see cref="StyleCss"/> is <see langword="null"/>
/// for a module that doesn't have one.
/// </summary>
public sealed record LoadedModuleContent(
    LoadedModule Module,
    IModuleAssetSource Assets,
    IReadOnlyList<IModuleAssetSource> DependencyAssets,
    string? StyleCss
)
{
    /// <summary>
    /// Builds a <see cref="LoadedModuleContent"/> from an already-parsed <see cref="LoadedModule"/>
    /// and the <see cref="IModuleAssetSource"/> a store's own <c>LoadAsync</c> just constructed for
    /// it — shared by both platform <see cref="IModuleStore"/> implementations so the manifest-driven
    /// style-path and entry-passage resolution both live in one place. Fetches only the one asset the
    /// manifest names (<paramref name="manifestYaml"/>'s <c>style</c> path, default
    /// <c>"assets/style.css"</c>) rather than the whole asset set — the point of
    /// <see cref="IModuleAssetSource"/> being lazy in the first place. Falls back to each of
    /// <paramref name="dependencyAssets"/> in order if the module's own bundle doesn't have it — a
    /// module whose style.css moved into a shared asset pack (see mwf-common-assets) has none of its
    /// own to find here.
    /// </summary>
    public static async Task<LoadedModuleContent> BuildAsync(
        LoadedModule module, string? manifestYaml, IModuleAssetSource assets,
        IReadOnlyList<IModuleAssetSource>? dependencyAssets = null)
    {
        dependencyAssets ??= [];
        string? styleCss = null;
        if (manifestYaml is not null)
        {
            var manifest = new ManifestParser().Parse(manifestYaml);

            // manifest.yaml's entry: is authoritative over the Begins-Here tag scan (ModuleLoader
            // has no manifest awareness at all, so it can only ever produce the tag-based guess) —
            // see ModuleManifest.Entry's own remarks. Falls back to the tag scan's result (already
            // in module.StartPassageId) if entry: names a passage that doesn't actually exist,
            // rather than sending the session somewhere GameSession can't find.
            if (manifest.Entry is not null)
            {
                if (module.Passages.ContainsKey(manifest.Entry))
                {
                    module = module with { StartPassageId = manifest.Entry };
                }
                else
                {
                    module.Warnings.Add("invalid_manifest_entry",
                        $"manifest.yaml declares entry '{manifest.Entry}', but no passage with that id exists — falling back to the 'Begins-Here' tag.");
                }
            }

            var cssBytes = await assets.GetAssetAsync(manifest.StylePath);
            foreach (var dependency in dependencyAssets)
            {
                if (cssBytes is not null)
                {
                    break;
                }

                cssBytes = await dependency.GetAssetAsync(manifest.StylePath);
            }

            if (cssBytes is not null)
            {
                styleCss = Encoding.UTF8.GetString(cssBytes);
            }

            module = module with { Version = manifest.Version, Audio = manifest.Audio, Voices = manifest.Voices, DefaultLocale = manifest.DefaultLocale, SaveMetadata = manifest.SaveMetadata };
        }

        return new LoadedModuleContent(module, assets, dependencyAssets, styleCss);
    }

    /// <summary>
    /// Returns a copy of this content with <see cref="Assets"/> replaced by a
    /// <see cref="SessionAssetSource"/> that has already fetched every asset the module
    /// ships. Called by the Play/Resume flow before navigating so a passage's images/fonts are
    /// already resident on first render rather than popping in as lazy fetches complete. If a fetch
    /// fails, the URLs already created are released through <paramref name="js"/>.
    /// </summary>
    public async Task<LoadedModuleContent> WithPreloadedAssetsAsync(IJSRuntime js, IProgress<(int Done, int Total)>? progress = null)
    {
        var preloaded = new SessionAssetSource(Assets);
        try
        {
            await preloaded.PreloadAllAsync(progress);
        }
        catch
        {
            await preloaded.RevokeAllAsync(js);
            throw;
        }

        return this with { Assets = preloaded };
    }
}

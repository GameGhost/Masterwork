using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// A module ready to play straight from its source, with the asset packs it depends on, in any locale
/// it ships. It loads the way an installed module does: the module's own restext over its default
/// locale's, over each dependency's, and dependency layouts and variables under the module's own.
/// </summary>
public sealed class PlayableModule
{
    private readonly ModuleSource _module;
    private readonly ModuleManifest _manifest;
    private readonly IReadOnlyList<ModuleSource> _dependencies;

    private PlayableModule(ModuleSource module, ModuleManifest manifest, IReadOnlyList<ModuleSource> dependencies)
    {
        _module = module;
        _manifest = manifest;
        _dependencies = dependencies;
        Locales = RestextLocales(module);
    }

    /// <summary>The module's id, as its manifest gives it.</summary>
    public string Id => _module.Id;

    /// <summary>The locales the module ships restext for, in ordinal order.</summary>
    public IReadOnlyList<string> Locales { get; }

    /// <summary>A module from source already in memory.</summary>
    /// <param name="module">The module.</param>
    /// <param name="assetPacks">Asset packs to take its dependencies from, matched by id. Packs it doesn't depend on are ignored.</param>
    /// <exception cref="InvalidDataException">The module depends on an asset pack that isn't among <paramref name="assetPacks"/>.</exception>
    public static PlayableModule FromSource(ModuleSource module, IReadOnlyList<ModuleSource> assetPacks)
    {
        var manifest = new ManifestParser().Parse(module.Files["manifest.yaml"].Text);
        var dependencies = manifest.Dependencies
            .Select(d => assetPacks.FirstOrDefault(p => p.Id == d.Id)
                ?? throw new InvalidDataException($"{module.Id} depends on asset pack {d.Id}; pass its directory too."))
            .ToList();
        return new PlayableModule(module, manifest, dependencies);
    }

    /// <summary>The module in <paramref name="moduleDirectory"/>, with its dependencies among <paramref name="assetPackDirectories"/>.</summary>
    /// <exception cref="InvalidDataException">A directory has no manifest, or the module depends on an asset pack that wasn't given.</exception>
    public static PlayableModule FromDirectory(string moduleDirectory, IReadOnlyList<string> assetPackDirectories) =>
        FromSource(ModuleSource.Load(moduleDirectory), assetPackDirectories.Select(ModuleSource.Load).ToList());

    /// <summary>Loads the module in <paramref name="locale"/>, starting at its manifest's <c>entry</c> passage when it has one.</summary>
    /// <exception cref="ArgumentException">The module doesn't ship <paramref name="locale"/>.</exception>
    public LoadedModule Load(string locale)
    {
        if (!Locales.Contains(locale))
        {
            throw new ArgumentException($"{Id} has no {locale}.restext.", nameof(locale));
        }

        var defaultLocale = _manifest.DefaultLocale;
        var useDefault = locale != defaultLocale && Text(_module, $"{defaultLocale}.restext") is not null;
        var dependencyRestexts = new List<DependencyRestext>();
        var dependencyLayouts = new List<string>();
        var dependencyVariables = new List<string>();
        foreach (var pack in _dependencies)
        {
            var packDefault = Text(pack, "manifest.yaml") is { } packManifest
                ? new AssetPackManifestParser().Parse(packManifest).DefaultLocale
                : ModuleLocales.Default;
            var selected = Text(pack, $"{locale}.restext");
            var fallback = Text(pack, $"{packDefault}.restext");
            if (selected is not null || fallback is not null)
            {
                dependencyRestexts.Add(new DependencyRestext(selected, fallback));
            }

            dependencyLayouts.AddRange(FilesIn(pack, "layouts", ".mws.yaml"));
            if (Text(pack, "_variables.yaml") is { } variables)
            {
                dependencyVariables.Add(variables);
            }
        }

        var module = new ModuleLoader().LoadFromSources(
            FilesIn(_module, _manifest.PassagesPath, ".mws.yaml"),
            Text(_module, "_variables.yaml"),
            Text(_module, $"{locale}.restext"),
            FilesIn(_module, _manifest.PassagesOverridePath, ".mws.yaml"),
            Text(_module, $"{locale}.overrides.restext"),
            [.. dependencyLayouts, .. FilesIn(_module, "layouts", ".mws.yaml")],
            [.. dependencyVariables, .. FilesIn(_module, "variables", ".yaml")],
            useDefault ? Text(_module, $"{defaultLocale}.restext") : null,
            useDefault ? Text(_module, $"{defaultLocale}.overrides.restext") : null,
            dependencyRestexts);
        return _manifest.Entry is { } entry && module.Passages.ContainsKey(entry) ? module with { StartPassageId = entry } : module;
    }

    private static string? Text(ModuleSource source, string path) => source.Files.TryGetValue(path, out var file) ? file.Text : null;

    // The files directly in a folder (not its subfolders), as the app reads them.
    private static List<string> FilesIn(ModuleSource source, string folder, string extension)
    {
        var prefix = folder.TrimEnd('/') + "/";
        return source.Files.Values
            .Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal) && f.Path.IndexOf('/', prefix.Length) < 0 &&
                        f.Path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Text)
            .ToList();
    }

    private static List<string> RestextLocales(ModuleSource source) =>
        source.Files.Keys
            .Where(p => !p.Contains('/') && p.EndsWith(".restext", StringComparison.Ordinal) && !p.EndsWith(".overrides.restext", StringComparison.Ordinal))
            .Select(p => p[..^".restext".Length])
            .Where(l => !l.Contains('.'))
            .Order(StringComparer.Ordinal)
            .ToList();
}

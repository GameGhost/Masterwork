using Masterwork.Authoring.Names;
using Masterwork.Authoring.Types;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>What a YAML document of a module is.</summary>
public enum DocumentKind
{
    /// <summary>A passage, from the passages folder or the overrides folder.</summary>
    Passage,

    /// <summary>A layout, from <c>layouts/</c>.</summary>
    Layout,

    /// <summary>Variable declarations: <c>_variables.yaml</c> or a file in <c>variables/</c>.</summary>
    Variables,

    /// <summary><c>manifest.yaml</c>.</summary>
    Manifest,
}

/// <summary>One YAML document the module loads. Its nodes carry their 1-based lines in <see cref="YamlNode.Start"/>.</summary>
/// <param name="File">The file relative to the module, with <c>/</c> separators.</param>
/// <param name="Kind">What the document is.</param>
/// <param name="Id">The passage's <c>passage_id</c> or the layout's <c>layout_id</c>; null for other documents.</param>
/// <param name="Root">The document's root mapping.</param>
public sealed record ModuleDocument(string File, DocumentKind Kind, string? Id, YamlMappingNode Root)
{
    /// <summary>The 1-based line of a passage's <c>passage_id</c>, or 0 without one.</summary>
    internal int IdLine => (int)(PassageNodes.Scalar(Root, "passage_id")?.Start.Line ?? 0);

    /// <summary>Where names can appear in it.</summary>
    internal FileRole Role => Kind switch
    {
        DocumentKind.Manifest => FileRole.Manifest,
        DocumentKind.Variables => FileRole.Variables,
        _ => FileRole.Passage,
    };
}

/// <summary>One restext entry as the module loads it.</summary>
/// <param name="File">The restext file the value comes from: the locale's overrides file when it replaces the base value.</param>
/// <param name="Line">The 1-based line of the entry in <paramref name="File"/>.</param>
public sealed record RestextEntry(string Key, string Value, string File, int Line);

/// <summary>
/// A module as it loads, for module checks to read. Overrides are applied first: a base passage that a
/// passage of the same id in the overrides folder replaces isn't among <see cref="Documents"/>, and a
/// restext value the locale's <c>.overrides.restext</c> replaces isn't in <see cref="Restext"/>.
/// </summary>
public sealed class ModuleCheckContext
{
    private const string OverridesSuffix = ".overrides.restext";

    private readonly List<CheckFinding> _problems = [];
    private readonly Lazy<IReadOnlyList<(ValueRule Rule, CheckIssue Issue)>> _values;
    private readonly Lazy<IReadOnlyDictionary<string, ModuleDocument>> _byId;

    internal ModuleCheckContext(ModuleSource source, IReadOnlyList<ModuleSource> assetPacks)
    {
        _values = new(() => ValueProblems.Of(this));
        _byId = new(() => Passages.Where(p => p.Id is not null).GroupBy(p => p.Id!).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal));
        Source = source;
        AssetPacks = assetPacks;
        Documents = LoadDocuments();
        LoadDeclarations();
        Restext = LoadRestext(source);
        AssetPackRestext = assetPacks.Select(LoadRestext).ToList();
        DefaultLocale = Documents.FirstOrDefault(d => d.Kind == DocumentKind.Manifest) is { } manifest
            ? Scalar(manifest.Root, "default_locale") ?? ModuleLocales.Default
            : ModuleLocales.Default;
    }

    /// <summary>Every text file of the module, as written, including any its loading leaves out.</summary>
    public ModuleSource Source { get; }

    /// <summary>The asset packs given with the module, which it may depend on.</summary>
    public IReadOnlyList<ModuleSource> AssetPacks { get; }

    /// <summary>
    /// The manifest, the variable declarations, and the passages and layouts the module loads, ordered by
    /// file. Only files directly in each folder count, as in the app.
    /// </summary>
    public IReadOnlyList<ModuleDocument> Documents { get; }

    /// <summary>Each locale's restext as the module loads it, by locale: the base file's entries in order, then those only the overrides file has.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<RestextEntry>> Restext { get; }

    /// <summary>Each asset pack's restext by locale, read as <see cref="Restext"/> is, in the order of <see cref="AssetPacks"/>.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<RestextEntry>>> AssetPackRestext { get; }

    /// <summary>The manifest's <c>default_locale</c>, or the engine's default when it gives none.</summary>
    public string DefaultLocale { get; }

    /// <summary>
    /// The declared session variables and text maps, the asset packs' included, as the app reads them, with the
    /// text maps' texts as written; null when a declaration is invalid, which stops the module from loading.
    /// </summary>
    public ModuleDeclarations? Declarations { get; private set; }

    /// <summary>The variables of <see cref="Declarations"/>, or null when it is.</summary>
    public IReadOnlyDictionary<string, VarDef>? Variables => Declarations?.Variables;

    /// <summary>
    /// Whether the module was written for a format older than v0.6, which added declared types: going by its
    /// manifest's <c>format</c>, or its passages' when the manifest gives none.
    /// </summary>
    public bool IsBeforeDeclaredTypes
    {
        get
        {
            var manifest = Documents.Where(d => d.Kind == DocumentKind.Manifest).Select(d => Scalar(d.Root, "format")).FirstOrDefault();
            var formats = manifest is not null ? [manifest] : Passages.Select(p => Scalar(p.Root, "format")).OfType<string>().ToList();
            return formats.Count > 0 && formats.All(f => f.StartsWith("mws/", StringComparison.Ordinal) && System.Version.TryParse(f[4..], out var v) && v < new System.Version(0, 6));
        }
    }

    /// <summary>The module's passages as it loads them.</summary>
    public IEnumerable<ModuleDocument> Passages => Documents.Where(d => d.Kind == DocumentKind.Passage);

    /// <summary>The folders passages load from: the passages folder, empty for the module root, and the overrides folder.</summary>
    internal IReadOnlyList<string> PassageFolders { get; private set; } = [];

    /// <summary>The module's passages by id.</summary>
    internal IReadOnlyDictionary<string, ModuleDocument> PassagesById => _byId.Value;

    /// <summary>Files that couldn't be read and invalid declarations, as <see cref="ModuleChecker.SourceCheck"/> errors.</summary>
    internal IReadOnlyList<CheckFinding> Problems => _problems;

    /// <summary>The values that break a rule about them. Worked out once for every check that asks.</summary>
    internal IEnumerable<CheckIssue> ValuesBreaking(ValueRule rule) => _values.Value.Where(p => p.Rule == rule).Select(p => p.Issue);

    private List<ModuleDocument> LoadDocuments()
    {
        var manifest = Source.Files.TryGetValue("manifest.yaml", out var manifestFile) ? Parse(manifestFile).FirstOrDefault() : null;
        var passagesFolder = (manifest is null ? null : Scalar(manifest, "passages")) ?? "passages";
        var overridesFolder = (manifest is null ? null : Scalar(manifest, "passages_override")) ?? "passages-override";
        if (!Source.Files.Keys.Any(p => p.StartsWith(passagesFolder.TrimEnd('/') + "/", StringComparison.Ordinal)))
        {
            // Without a passages folder the app reads passages from the module root.
            passagesFolder = "";
        }

        PassageFolders = [passagesFolder, overridesFolder];

        var documents = new List<ModuleDocument>();
        if (manifest is not null)
        {
            documents.Add(new ModuleDocument("manifest.yaml", DocumentKind.Manifest, null, manifest));
        }

        var basePassages = new List<ModuleDocument>();
        foreach (var file in Source.Files.Values)
        {
            var isBasePassage = InFolder(file.Path, passagesFolder, ".mws.yaml");
            DocumentKind? kind =
                isBasePassage || InFolder(file.Path, overridesFolder, ".mws.yaml") ? DocumentKind.Passage
                : InFolder(file.Path, "layouts", ".mws.yaml") ? DocumentKind.Layout
                : file.Path == "_variables.yaml" || InFolder(file.Path, "variables", ".yaml") ? DocumentKind.Variables
                : null;
            if (kind is not { } documentKind)
            {
                continue;
            }

            foreach (var root in Parse(file))
            {
                var id = documentKind switch
                {
                    DocumentKind.Passage => Scalar(root, "passage_id"),
                    DocumentKind.Layout => Scalar(root, "layout_id"),
                    _ => null,
                };
                (isBasePassage ? basePassages : documents).Add(new ModuleDocument(file.Path, documentKind, id, root));
            }
        }

        // An override replaces the base passage of the same id, so the base never loads.
        var overrideIds = documents.Where(d => d.Kind == DocumentKind.Passage).Select(d => d.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return documents
            .Concat(basePassages.Where(d => d.Id is null || !overrideIds.Contains(d.Id)))
            .OrderBy(d => d.File, StringComparer.Ordinal)
            .ToList();
    }

    // An invalid type, variable or text map stops the module from loading. The declarations are read together, as the
    // app does: the module's own file, its asset packs', then variables/.
    private void LoadDeclarations()
    {
        var own = Documents.Where(d => d.Kind == DocumentKind.Variables).Select(d => d.File).Distinct().ToList();
        var texts = own.Where(f => f == "_variables.yaml").Select(f => Source.Files[f].Text)
            .Concat(AssetPacks.Select(p => p.Files.GetValueOrDefault("_variables.yaml")?.Text).OfType<string>())
            .Concat(own.Where(f => f != "_variables.yaml").Select(f => Source.Files[f].Text));
        try
        {
            Declarations = new VariableManifest().Parse(texts.ToList());
        }
        catch (MwsParseException ex)
        {
            _problems.Add(new CheckFinding(ModuleChecker.SourceCheck, CheckSeverity.Error, own.Count == 1 ? own[0] : "", 0, ex.Message));
        }
        catch (YamlException)
        {
            // An asset pack's file that isn't valid YAML; the module's own are reported as they're read.
        }
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<RestextEntry>> LoadRestext(ModuleSource source)
    {
        var restext = new Dictionary<string, IReadOnlyList<RestextEntry>>(StringComparer.Ordinal);
        foreach (var file in source.Files.Values.Where(f => IsBaseRestext(f.Path)))
        {
            var locale = file.Path[..^".restext".Length];
            var entries = ParseRestext(file).ToList();
            if (source.Files.TryGetValue(locale + OverridesSuffix, out var overrides))
            {
                foreach (var entry in ParseRestext(overrides))
                {
                    var index = entries.FindIndex(e => e.Key == entry.Key);
                    if (index >= 0)
                    {
                        entries[index] = entry;
                    }
                    else
                    {
                        entries.Add(entry);
                    }
                }
            }

            restext[locale] = entries;
        }

        return restext;
    }

    // A {locale}.restext at the module root; not an overrides file, and not one under .source/.
    private static bool IsBaseRestext(string path) =>
        !path.Contains('/') && path.EndsWith(".restext", StringComparison.Ordinal) &&
        !path.EndsWith(OverridesSuffix, StringComparison.Ordinal) && !path[..^".restext".Length].Contains('.');

    // The same reading as the app's RestextFile: blank lines and # comments skipped, a line without '=' ignored.
    private static IEnumerable<RestextEntry> ParseRestext(SourceFile file)
    {
        var lines = file.Text.Split('\n');
        var entries = new Dictionary<string, RestextEntry>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (line.Length == 0 || line.StartsWith('#') || eq < 0)
            {
                continue;
            }

            // A repeated key keeps its first place with its last value, as a dictionary assignment does.
            var key = line[..eq];
            entries[key] = new RestextEntry(key, line[(eq + 1)..], file.Path, i + 1);
        }

        return entries.Values;
    }

    private List<YamlMappingNode> Parse(SourceFile file)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(file.Text));
        }
        catch (YamlException ex)
        {
            _problems.Add(new CheckFinding(ModuleChecker.SourceCheck, CheckSeverity.Error, file.Path, (int)ex.Start.Line, $"Isn't valid YAML: {ex.Message}"));
            return [];
        }

        var roots = new List<YamlMappingNode>();
        foreach (var document in stream.Documents)
        {
            if (document.RootNode is YamlMappingNode map)
            {
                roots.Add(map);
            }
            else
            {
                _problems.Add(new CheckFinding(ModuleChecker.SourceCheck, CheckSeverity.Error, file.Path, (int)document.RootNode.Start.Line,
                    "Isn't a YAML mapping, so the module can't load it."));
            }
        }

        return roots;
    }

    internal static bool InFolder(string path, string folder, string extension)
    {
        var prefix = folder.Length == 0 ? "" : folder.TrimEnd('/') + "/";
        return path.StartsWith(prefix, StringComparison.Ordinal) && path.IndexOf('/', prefix.Length) < 0 &&
               path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Scalar(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode { Value: { Length: > 0 } text } ? text : null;
}

using System.IO.Compression;
using System.Text;

namespace Masterwork.ModuleFormat;

/// <summary>
/// A <c>.mwm</c> package's raw contents, read directly from zip bytes — no filesystem access
/// needed, so this works identically on a browser upload (<c>byte[]</c> from an <c>&lt;InputFile&gt;</c>)
/// and a MAUI <c>FilePicker</c> read. Resolve a locale with <see cref="ModuleLocales.SelectLocale"/>
/// against <see cref="RestextByLocale"/>, then feed <see cref="PassageYamls"/>/<see cref="VariablesYaml"/>,
/// <see cref="OverridePassageYamls"/>, the chosen <see cref="RestextByLocale"/> entry, and (if present)
/// the matching <see cref="RestextOverridesByLocale"/> entry straight into
/// <see cref="IModuleLoader.LoadFromSources"/>.
/// </summary>
public sealed record ModulePackageContents(
    string? ManifestYaml,
    string? VariablesYaml,
    IReadOnlyDictionary<string, string> RestextByLocale,
    IReadOnlyList<string> PassageYamls,
    IReadOnlyDictionary<string, byte[]> Assets,
    IReadOnlyList<string> OverridePassageYamls,
    IReadOnlyDictionary<string, string> RestextOverridesByLocale,
    IReadOnlyList<string> LayoutYamls,
    IReadOnlyList<string> AdditionalVariableYamls
);

/// <summary>What kind of <c>.mwm</c> entry a <see cref="ModulePackageEntry"/> represents — see <see cref="ModulePackage.ExtractEntriesAsync"/>.</summary>
public enum ModulePackageEntryKind
{
    Manifest,
    Variables,
    Restext,
    RestextOverride,
    Passage,
    PassageOverride,
    Layout,
    AdditionalVariable,
    Asset,
}

/// <summary>
/// One classified, decompressed entry from a <c>.mwm</c> zip, as streamed by
/// <see cref="ModulePackage.ExtractEntriesAsync"/>. <see cref="Path"/> is the full in-zip path
/// (e.g. <c>"assets/icons/village.png"</c>); <see cref="Locale"/> is set only for
/// <see cref="ModulePackageEntryKind.Restext"/>/<see cref="ModulePackageEntryKind.RestextOverride"/>
/// (the culture name parsed from the filename, e.g. <c>"en-US"</c>).
/// </summary>
public readonly record struct ModulePackageEntry(ModulePackageEntryKind Kind, string Path, string? Locale, byte[] Bytes);

/// <summary>
/// Reads/writes the <c>.mwm</c> zip format. Layout mirrors what the extractor and
/// <c>Masterwork-Modules/&lt;id&gt;</c> module directories already produce: extractor-owned
/// passages under <c>passages/</c> (or flat at the root, for older packages built before that split),
/// hand-authored replacements/additions under <c>passages-override/</c>, module-authored layout
/// chrome under <c>layouts/</c>, <c>_variables.yaml</c> and <c>manifest.yaml</c> at the root, and an
/// <c>assets/</c> folder for whatever an asset pack contributes (Milestone C). Any root-level
/// <c>{locale}.restext</c> file is picked up — a module
/// can ship as many as it has translations for (<c>en-US.restext</c>, <c>es.restext</c>, ...) — and a
/// sibling <c>{locale}.overrides.restext</c>, if present, is exposed separately in
/// <see cref="ModulePackageContents.RestextOverridesByLocale"/> for the same add/override-by-key
/// merge <see cref="IModuleLoader.LoadFromSources"/> applies to passage overrides.
/// </summary>
public static partial class ModulePackage
{
    /// <summary>Reads a <c>.mwm</c> package's contents from raw zip bytes.</summary>
    public static ModulePackageContents ReadFromBytes(byte[] zipBytes)
    {
        using var stream = new MemoryStream(zipBytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        string? manifestYaml = null;
        string? variablesYaml = null;
        var restextByLocale = new Dictionary<string, string>();
        var restextOverridesByLocale = new Dictionary<string, string>();
        var passageYamls = new List<string>();
        var overridePassageYamls = new List<string>();
        var assets = new Dictionary<string, byte[]>();
        var layoutYamls = new List<string>();
        var additionalVariableYamls = new List<string>();

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue; // directory entry
            }

            var path = entry.FullName.Replace('\\', '/');
            var classified = Classify(path);
            if (classified is not { } c)
            {
                continue;
            }

            switch (c.Kind)
            {
                case ModulePackageEntryKind.Manifest:
                    manifestYaml = ReadText(entry);
                    break;
                case ModulePackageEntryKind.Variables:
                    variablesYaml = ReadText(entry);
                    break;
                case ModulePackageEntryKind.RestextOverride:
                    restextOverridesByLocale[c.Locale!] = ReadText(entry);
                    break;
                case ModulePackageEntryKind.Restext:
                    restextByLocale[c.Locale!] = ReadText(entry);
                    break;
                case ModulePackageEntryKind.Passage:
                    passageYamls.Add(ReadText(entry));
                    break;
                case ModulePackageEntryKind.PassageOverride:
                    overridePassageYamls.Add(ReadText(entry));
                    break;
                case ModulePackageEntryKind.Layout:
                    layoutYamls.Add(ReadText(entry));
                    break;
                case ModulePackageEntryKind.AdditionalVariable:
                    additionalVariableYamls.Add(ReadText(entry));
                    break;
                case ModulePackageEntryKind.Asset:
                    assets[path] = ReadBytes(entry);
                    break;
            }
        }

        return new ModulePackageContents(
            manifestYaml, variablesYaml, restextByLocale, passageYamls, assets, overridePassageYamls,
            restextOverridesByLocale, layoutYamls, additionalVariableYamls);
    }

    /// <summary>
    /// Reads only <c>manifest.yaml</c> from zip bytes, via <see cref="ZipArchive.GetEntry"/> rather
    /// than iterating/decompressing every entry — safe to call even against a 60+MB package with a
    /// large <c>assets/</c> folder, since nothing outside <c>manifest.yaml</c> itself is ever touched.
    /// Used wherever only the manifest is needed (an upload's pre-install conflict check) instead of
    /// the full <see cref="ReadFromBytes"/>.
    /// </summary>
    public static string? ReadManifestOnly(byte[] zipBytes)
    {
        using var stream = new MemoryStream(zipBytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.GetEntry("manifest.yaml");
        return entry is null ? null : ReadText(entry);
    }

    /// <summary>
    /// Streams every classified entry in a <c>.mwm</c> zip to <paramref name="onEntryAsync"/> one at
    /// a time, yielding periodically (not per-entry — real overhead against packages with many small
    /// files) so the caller never has to hold the whole decompressed package in memory at once, and
    /// so a single-threaded UI (WASM) stays responsive during a large install. <paramref name="progress"/>,
    /// if given, reports (entries done, total entries) — the total is known upfront
    /// (<see cref="ZipArchive.Entries"/>'s count), so this is a genuine "N of M" count, not an estimate.
    /// Unclassifiable entries (directory entries, anything <see cref="Classify"/> doesn't recognize)
    /// are skipped and not counted in "done" but are counted in "total" (so the bar still reaches 100%).
    /// </summary>
    public static async Task ExtractEntriesAsync(
        byte[] zipBytes, Func<ModulePackageEntry, ValueTask> onEntryAsync, IProgress<(int Done, int Total)>? progress = null)
    {
        const int yieldEveryNEntries = 8;

        using var stream = new MemoryStream(zipBytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        var total = archive.Entries.Count;
        var done = 0;
        progress?.Report((done, total));

        foreach (var entry in archive.Entries)
        {
            if (!string.IsNullOrEmpty(entry.Name))
            {
                var path = entry.FullName.Replace('\\', '/');
                if (Classify(path) is { } c)
                {
                    var bytes = c.Kind == ModulePackageEntryKind.Asset ? ReadBytes(entry) : Encoding.UTF8.GetBytes(ReadText(entry));
                    await onEntryAsync(new ModulePackageEntry(c.Kind, path, c.Locale, bytes));
                }
            }

            done++;
            progress?.Report((done, total));

            if (done % yieldEveryNEntries == 0)
            {
                // Task.Delay(1), not Task.Yield() — see ModuleHasher's remarks on why a bare Yield
                // can resolve as a microtask on WASM without ever handing control back to the
                // browser's event loop, starving input/paint even though the awaited task "yielded".
                await Task.Delay(1);
            }
        }
    }

    /// <summary>Zips an extractor-output-shaped directory (passages + <c>_variables.yaml</c> + one or more <c>{locale}.restext</c> files at its root, plus <c>manifest.yaml</c> and an optional <c>assets/</c> folder) into <c>.mwm</c> bytes. Excludes <c>.source/</c> (a module's own copy of the CC BY-NC-SA Cradle source it was extracted from — never distributable), markdown other than a root licence or notice, a leftover <see cref="RetiredLogicLintAllowlist"/>, any <c>*.mwproj</c> project file, any <c>*.mwtest.yaml</c> passage tests, and any <c>*.mwcaptures.yaml</c> list of passages to capture — none belong in a distributable bundle.</summary>
    /// <param name="sourceDirectory">The module's directory.</param>
    /// <param name="includeMarkdown">Whether to pack a markdown file, by its path relative to the module, that would otherwise be left out: what the module's project file includes.</param>
    public static byte[] WriteToBytes(string sourceDirectory, Func<string, bool>? includeMarkdown = null)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
            {
                var relativeName = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
                if (IsExcludedFromPackage(relativeName, includeMarkdown))
                {
                    continue;
                }

                archive.CreateEntryFromFile(file, relativeName);
            }
        }

        return stream.ToArray();
    }

    /// <summary>The logic lint's old exemption file. No longer read, but kept out of a bundle should a module still have one.</summary>
    public const string RetiredLogicLintAllowlist = "logic-lint.allowlist.yaml";

    /// <summary>The ending of a passage test file's name. Passage tests stay with a module's source and are never packed.</summary>
    public const string PassageTestExtension = ".mwtest.yaml";

    /// <summary>The ending of the name of a list of passages to capture. Like a passage test, never packed.</summary>
    public const string CaptureListExtension = ".mwcaptures.yaml";

    // Packed by convention, from the root of a bundle only.
    private static readonly string[] PackedMarkdown = ["LICENSE.md", "LICENCE.md", "NOTICE.md"];

    /// <summary>
    /// Whether a file at <paramref name="relativeName"/> (relative to a module or asset-pack directory,
    /// <c>/</c>-separated) stays out of a packed bundle. Shared by both packers. Markdown is notes for the
    /// designers, so every <c>*.md</c> stays out except a licence or notice at the root and what
    /// <paramref name="includeMarkdown"/> accepts, which is never asked about <c>.source/</c>.
    /// </summary>
    internal static bool IsExcludedFromPackage(string relativeName, Func<string, bool>? includeMarkdown = null)
    {
        if (relativeName.Split('/')[..^1].Contains(".source", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (relativeName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            return !PackedMarkdown.Contains(relativeName, StringComparer.OrdinalIgnoreCase) && includeMarkdown?.Invoke(relativeName) != true;
        }

        return relativeName.Equals(RetiredLogicLintAllowlist, StringComparison.OrdinalIgnoreCase) ||
               relativeName.EndsWith(PassageTestExtension, StringComparison.OrdinalIgnoreCase) ||
               relativeName.EndsWith(CaptureListExtension, StringComparison.OrdinalIgnoreCase) ||
               relativeName.EndsWith(".mwproj", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Builds a "standalone" <c>.mwm</c>: the module's own content (as <see cref="WriteToBytes"/>)
    /// plus every declared asset-pack dependency's own <c>layouts/</c>, <c>assets/</c>,
    /// <c>_variables.yaml</c>, and <c>{locale}.restext</c> content merged directly in, with
    /// <c>dependencies:</c> blanked out in the packaged <c>manifest.yaml</c> — so the result loads
    /// correctly with no asset pack installed separately. A module-owned file always wins on an
    /// exact relative-path collision; an asset pack's <c>_variables.yaml</c> is merged in as a
    /// synthetic <c>variables/__assetpack_{id}.yaml</c> file (the module's own <c>_variables.yaml</c>
    /// slot is extractor-owned and must not be touched); a locale a module already ships is left
    /// alone rather than key-merged. Used for manual-install testing of a module without also
    /// installing its dependencies separately — not the format modules ship in for real.
    /// </summary>
    /// <param name="moduleSourceDirectory">The module's directory.</param>
    /// <param name="assetPackSourceDirectories">The directories of the asset packs to merge in.</param>
    /// <param name="includeMarkdown">As for <see cref="WriteToBytes"/>, for the module's own files only.</param>
    public static byte[] WriteStandaloneToBytes(string moduleSourceDirectory, IReadOnlyList<string> assetPackSourceDirectories, Func<string, bool>? includeMarkdown = null)
    {
        var manifestPath = Path.Combine(moduleSourceDirectory, "manifest.yaml");
        var manifestYaml = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : null;
        var manifestModuleLocales = manifestYaml is null
            ? []
            : ReadRestextLocalesOnDisk(moduleSourceDirectory);

        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var writtenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in Directory.EnumerateFiles(moduleSourceDirectory, "*", SearchOption.AllDirectories))
            {
                var relativeName = Path.GetRelativePath(moduleSourceDirectory, file).Replace('\\', '/');
                if (IsExcludedFromPackage(relativeName, includeMarkdown))
                {
                    continue;
                }

                if (relativeName.Equals("manifest.yaml", StringComparison.OrdinalIgnoreCase) && manifestYaml is not null)
                {
                    var entry = archive.CreateEntry(relativeName);
                    using var entryStream = entry.Open();
                    using var writer = new StreamWriter(entryStream, Encoding.UTF8);
                    writer.Write(StripDependencies(manifestYaml));
                }
                else
                {
                    archive.CreateEntryFromFile(file, relativeName);
                }

                writtenPaths.Add(relativeName);
            }

            foreach (var assetPackDir in assetPackSourceDirectories)
            {
                var assetPackId = SanitizeForFileName(ReadAssetPackId(assetPackDir) ?? Path.GetFileName(assetPackDir));

                foreach (var subfolder in new[] { "layouts", "assets" })
                {
                    var sourceDir = Path.Combine(assetPackDir, subfolder);
                    if (!Directory.Exists(sourceDir))
                    {
                        continue;
                    }

                    foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
                    {
                        var relativeName = $"{subfolder}/{Path.GetRelativePath(sourceDir, file).Replace('\\', '/')}";
                        if (IsExcludedFromPackage(relativeName))
                        {
                            continue;
                        }

                        if (!writtenPaths.Add(relativeName))
                        {
                            continue; // the module's own file at this path wins
                        }

                        archive.CreateEntryFromFile(file, relativeName);
                    }
                }

                var variablesPath = Path.Combine(assetPackDir, "_variables.yaml");
                if (File.Exists(variablesPath))
                {
                    var relativeName = $"variables/__assetpack_{assetPackId}.yaml";
                    if (writtenPaths.Add(relativeName))
                    {
                        archive.CreateEntryFromFile(variablesPath, relativeName);
                    }
                }

                foreach (var restextFile in Directory.EnumerateFiles(assetPackDir, "*.restext", SearchOption.TopDirectoryOnly))
                {
                    var locale = Path.GetFileNameWithoutExtension(restextFile);
                    if (manifestModuleLocales.Contains(locale))
                    {
                        continue; // the module already ships this locale — its own file wins
                    }

                    var relativeName = Path.GetFileName(restextFile);
                    if (writtenPaths.Add(relativeName))
                    {
                        archive.CreateEntryFromFile(restextFile, relativeName);
                    }
                }
            }
        }

        return stream.ToArray();
    }

    private static HashSet<string> ReadRestextLocalesOnDisk(string moduleSourceDirectory) =>
        [.. Directory.EnumerateFiles(moduleSourceDirectory, "*.restext", SearchOption.TopDirectoryOnly)
            .Select(f => Path.GetFileName(f))
            .Select(f => f.EndsWith(".overrides.restext", StringComparison.OrdinalIgnoreCase)
                ? f[..^".overrides.restext".Length]
                : f[..^".restext".Length])];

    private static string? ReadAssetPackId(string assetPackDir)
    {
        var manifestPath = Path.Combine(assetPackDir, "manifest.yaml");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var match = IdFieldPattern().Match(File.ReadAllText(manifestPath));
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static string SanitizeForFileName(string value) =>
        new([.. value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')]);

    // Blanks a manifest.yaml's `dependencies:` block (and any comment lines directly above it) to
    // `dependencies: []` — every dependency this standalone package declared has just been merged in
    // directly, so nothing should be left for the loader to warn about as missing.
    private static string StripDependencies(string manifestYaml) =>
        DependenciesBlockPattern().Replace(manifestYaml, "dependencies: []\n");

    [System.Text.RegularExpressions.GeneratedRegex(@"^id:\s*['""](?<id>[^'""]+)['""]", System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex IdFieldPattern();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?:^#.*\r?\n)*^dependencies:[ \t]*\r?\n(?:^-.*\r?\n(?:^[ \t]+.*\r?\n)*)*", System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex DependenciesBlockPattern();

    private readonly record struct ClassifiedPath(ModulePackageEntryKind Kind, string? Locale);

    // Single source of truth for "what is this in-zip path" — shared by ReadFromBytes and
    // ExtractEntriesAsync so the two can't drift on which paths mean what.
    private static ClassifiedPath? Classify(string path)
    {
        if (path.Equals("manifest.yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.Manifest, null);
        }

        if (path.Equals("_variables.yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.Variables, null);
        }

        if (!path.Contains('/') && path.EndsWith(".overrides.restext", StringComparison.OrdinalIgnoreCase))
        {
            // Checked before the plain ".restext" branch below, since this also ends with it.
            return new ClassifiedPath(ModulePackageEntryKind.RestextOverride, path[..^".overrides.restext".Length]);
        }

        if (!path.Contains('/') && path.EndsWith(".restext", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.Restext, path[..^".restext".Length]);
        }

        if (!path.Contains('/') && path.EndsWith(".mws.yaml", StringComparison.OrdinalIgnoreCase))
        {
            // Legacy flat layout: passages directly at the zip root.
            return new ClassifiedPath(ModulePackageEntryKind.Passage, null);
        }

        if (path.StartsWith("passages/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".mws.yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.Passage, null);
        }

        if (path.StartsWith("passages-override/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".mws.yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.PassageOverride, null);
        }

        if (path.StartsWith("layouts/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".mws.yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.Layout, null);
        }

        if (path.StartsWith("variables/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.AdditionalVariable, null);
        }

        if (path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassifiedPath(ModulePackageEntryKind.Asset, null);
        }

        return null;
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static byte[] ReadBytes(ZipArchiveEntry entry)
    {
        using var memory = new MemoryStream();
        using (var entryStream = entry.Open())
        {
            entryStream.CopyTo(memory);
        }

        return memory.ToArray();
    }
}

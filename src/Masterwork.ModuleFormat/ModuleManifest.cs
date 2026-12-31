namespace Masterwork.ModuleFormat;

/// <summary>A dependency declaration from a module's <c>manifest.yaml</c> — e.g. an asset pack the module builds on.</summary>
public sealed record ModuleDependency
{
    /// <summary>The dependency's own <see cref="ModuleManifest.Id"/>.</summary>
    public required string Id { get; init; }

    /// <summary>A version requirement string (e.g. <c>">=1.0.0"</c>). Not yet enforced — resolution just matches by id (see Milestone B).</summary>
    public string? Version { get; init; }
}

/// <summary>Module-select thumbnail image/border asset refs (<c>image://</c> URIs), if declared.</summary>
public sealed record ModuleThumbnail
{
    /// <summary>
    /// The thumbnail artwork itself — the only field the app's default rendering currently consumes
    /// (see <c>Masterwork.App.Shared.Services.ModuleThumbnailResolver</c>).
    /// </summary>
    public string? Image { get; init; }

    /// <summary>
    /// Border shown when the module is not the currently-selected one. Kept in the format for a
    /// module that wants to override the theme's own default tile border, but the app's default
    /// carousel rendering doesn't read this yet — that border is theme-owned CSS.
    /// </summary>
    public string? BorderInactive { get; init; }

    /// <summary>Border shown when the module is the currently-selected one. See <see cref="BorderInactive"/>'s remarks.</summary>
    public string? BorderActive { get; init; }
}

/// <summary>Player count / playtime info shown in the Start New Game module detail panel, if declared.</summary>
public sealed record ModuleInfo
{
    /// <summary>Minimum supported player count.</summary>
    public int? PlayersMin { get; init; }

    /// <summary>Maximum supported player count.</summary>
    public int? PlayersMax { get; init; }

    /// <summary>Human-readable playtime estimate, resolved to the requested/default locale (e.g. <c>"180 minutes"</c>).</summary>
    public string? Playtime { get; init; }
}

/// <summary>
/// A module or asset pack's <c>manifest.yaml</c> — identity, versioning, dependency, and
/// display/UI declarations. Distinct from <c>_variables.yaml</c> (variable declarations) and the
/// passage <c>*.mws.yaml</c> files, which keep their own established file layout.
/// </summary>
public sealed record ModuleManifest
{
    /// <summary>Stable identifier, e.g. <c>"original.cost_of_disease"</c> or <c>"MFW_Common_Assets"</c>.</summary>
    public required string Id { get; init; }

    /// <summary>
    /// Display title, resolved to the requested/default locale. <c>title:</c> may be a plain string
    /// or a localized list (<c>- en-US: 'The Cost of Disease'</c>); see <see cref="ManifestParser.Parse"/>'s
    /// <c>preferredLocale</c> parameter.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>Semver-ish version string.</summary>
    public required string Version { get; init; }

    /// <summary>
    /// <c>"module"</c>, <c>"assets"</c> or <c>"voices"</c> — lets a caller tell which manifest type to parse a
    /// <c>manifest.yaml</c> as (<see cref="ManifestParser"/>, <see cref="AssetPackManifestParser"/> or <see cref="VoicePackManifestParser"/>)
    /// before committing to one. Defaults to <c>"module"</c> when the field is absent.
    /// </summary>
    public string ModuleType { get; init; } = "module";

    /// <summary>
    /// This manifest's own declared MWS format version (<c>format:</c>, e.g. <c>"mws/0.7"</c>), if
    /// present — optional, unlike the same field on a passage/layout-chrome file
    /// (<see cref="PassageYamlParser"/>), since every existing manifest predates this field. A value
    /// that doesn't match <see cref="MwsFormatVersion.Current"/> logs a warning, same as those files.
    /// </summary>
    public string? Format { get; init; }

    /// <summary>Human-readable description, resolved to the requested/default locale, shown in the Start New Game module detail panel. <c>description:</c> may be a plain string or a localized list, same as <see cref="Title"/>.</summary>
    public string? Description { get; init; }

    /// <summary>Title, description and playtime in every locale the manifest gives, for resolving in the UI language at display time.</summary>
    public PackageMetadata Metadata { get; init; } = PackageMetadata.None;

    /// <summary>Other modules (typically asset packs) this module depends on.</summary>
    public IReadOnlyList<ModuleDependency> Dependencies { get; init; } = [];

    /// <summary>Content languages this module ships restext for (from the top-level <c>languages:</c> list). Empty if not declared.</summary>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>
    /// This module's own default content locale — the fallback target for both localized-field
    /// resolution (<see cref="Title"/>, <see cref="Description"/>, <see cref="ModuleInfo.Playtime"/>)
    /// and per-key restext fallback when the player's preferred locale is missing an entry.
    /// Declared via the top-level <c>default_locale:</c> field; defaults to
    /// <see cref="ModuleLocales.Default"/> (<c>en-US</c>) when omitted, so a module with no such
    /// field needs no changes.
    /// </summary>
    public string DefaultLocale { get; init; } = ModuleLocales.Default;

    /// <summary>Module-select thumbnail, if declared.</summary>
    public ModuleThumbnail? Thumbnail { get; init; }

    /// <summary>Player count / playtime info, if declared.</summary>
    public ModuleInfo? Info { get; init; }

    /// <summary>Module-level default background music and sound effects, if declared.</summary>
    public ModuleAudioManifest? Audio { get; init; }

    /// <summary>The module's built-in voice tracks (<c>voices:</c>), in manifest order. Empty if not declared.</summary>
    public IReadOnlyList<VoiceTrack> Voices { get; init; } = [];

    /// <summary>The module metadata captured with every save (<c>save_metadata:</c>), in manifest order. Empty if not declared.</summary>
    public IReadOnlyList<ModuleMetadataDefinition> SaveMetadata { get; init; } = [];

    /// <summary>The oldest app version that can install this package (<c>app: min_version:</c>), or <see langword="null"/> when any can.</summary>
    public string? AppMinVersion { get; init; }

    /// <summary>The oldest version of this module whose saves it still reads (<c>saves: min_version:</c>), or <see langword="null"/> when it refuses none.</summary>
    public string? SavesMinVersion { get; init; }

    /// <summary>
    /// Entry passage id, if declared. Authoritative over the <c>Begins-Here</c>
    /// tag scan <see cref="ModuleLoader"/> falls back to — <c>LoadedModuleContent.BuildAsync</c>
    /// (Masterwork.App.Shared) overrides <see cref="LoadedModule.StartPassageId"/> with this value
    /// when it names a real passage, since <see cref="ModuleLoader"/> itself has no manifest
    /// awareness to consume it directly. Declared by every real module's manifest today; the tag
    /// scan remains only as a fallback for a module that omits <c>entry:</c>.
    /// </summary>
    public string? Entry { get; init; }

    /// <summary>Relative path to the extractor-owned passages folder. Defaults to <c>"passages"</c> — see <see cref="ModuleLoader.LoadFromDirectory"/>, which resolves this independently with its own tolerant fallback and does not consume this parsed value directly.</summary>
    public string PassagesPath { get; init; } = "passages";

    /// <summary>Relative path to the hand-maintained passage-overrides folder. Defaults to <c>"passages-override"</c> — see the note on <see cref="PassagesPath"/>.</summary>
    public string PassagesOverridePath { get; init; } = "passages-override";

    /// <summary>
    /// Relative path to this module's stylesheet, applied by the app at module-load time. The
    /// chrome (<c>Masterwork.App.Shared</c>'s Razor components) only ever emits structural class
    /// hooks (<c>layout-{value}</c>, <c>style-{value}</c>) — all layout/style-specific visual
    /// treatment comes from here, not from the app's own CSS. Defaults to <c>"assets/style.css"</c>;
    /// a module with no stylesheet at that path simply gets no custom styling (unstyled structure).
    /// </summary>
    public string StylePath { get; init; } = "assets/style.css";
}

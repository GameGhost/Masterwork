namespace Masterwork.ModuleFormat;

/// <summary>
/// A <c>.mwassets</c> package's <c>manifest.yaml</c> — identity and versioning, plus a title and
/// description that, as in <see cref="ModuleManifest"/>, may be a plain string or a localized list.
/// </summary>
public sealed record AssetPackManifest
{
    /// <summary>Stable identifier, e.g. <c>"MFW_Common_Assets"</c>.</summary>
    public required string Id { get; init; }

    /// <summary>Display title in the pack's <see cref="DefaultLocale"/>.</summary>
    public required string Title { get; init; }

    /// <summary>Human-readable description in the pack's <see cref="DefaultLocale"/>.</summary>
    public string? Description { get; init; }

    /// <summary>Title and description in every locale the manifest gives, for resolving in the UI language at display time.</summary>
    public PackageMetadata Metadata { get; init; } = PackageMetadata.None;

    /// <summary>Semver-ish version string — a dependent module pins one exact value of this (see <see cref="ModuleDependency"/>).</summary>
    public required string Version { get; init; }

    /// <summary>
    /// This asset pack's own default content locale — the fallback target for its own restext keys
    /// when a dependent module resolves to a locale the pack doesn't have. Independent of any
    /// dependent module's own default locale. Defaults to <see cref="ModuleLocales.Default"/> (<c>en-US</c>).
    /// </summary>
    public string DefaultLocale { get; init; } = ModuleLocales.Default;

    /// <summary>
    /// This manifest's own declared MWS format version (<c>format:</c>, e.g. <c>"mws/0.6"</c>), if
    /// present — optional, same as <see cref="ModuleManifest.Format"/>, and for the same reason.
    /// </summary>
    public string? Format { get; init; }

    /// <summary>The oldest app version that can install this package (<c>app: min_version:</c>), or <see langword="null"/> when any can.</summary>
    public string? AppMinVersion { get; init; }
}

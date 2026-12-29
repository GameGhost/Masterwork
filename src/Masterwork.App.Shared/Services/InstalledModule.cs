using System.Text.Json.Serialization;
using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// One entry in <see cref="IModuleStore"/>'s installed-module index — enough metadata for the
/// Start New Game carousel and Manage Modules screen without needing to load the module's full
/// content. Real manifest-driven metadata (dependencies, licensing, etc.) arrives with the
/// <c>.mwm</c> package format in Phase 3 Milestone B; for now this is a thin, hand-populated stand-in.
/// </summary>
/// <param name="Sha256">
/// The installed package's SHA256 (see <see cref="ModuleHasher"/>), computed once at install time and
/// persisted here so a same-version re-upload only ever needs to hash the new upload, never re-fetch
/// and re-hash the already-installed copy.
/// </param>
/// <param name="ThumbnailImageUrl">
/// The module's <c>thumbnail.image</c> (see <see cref="Masterwork.ModuleFormat.ModuleThumbnail"/>),
/// already resolved to a displayable URL by <see cref="ModuleThumbnailResolver"/> — or
/// <see langword="null"/> if the module declares none. The carousel tile's own border/selection
/// chrome is theme-owned CSS, not sourced from the module, so only the raw thumbnail art travels
/// through here — see <c>ModuleThumbnail.BorderInactive</c>/<c>BorderActive</c>'s own remarks.
/// </param>
/// <param name="Dependencies">
/// The module's declared asset-pack dependencies (manifest <c>dependencies:</c>), exact id+version
/// pairs — see <see cref="IAssetPackStore"/>'s own remarks for how these get resolved at load time
/// and enforced at asset-pack delete time. Defaults to empty — including for an index entry
/// persisted (as JSON, on the MAUI heads) before this field existed, since
/// <see cref="System.Text.Json"/> leaves a missing property at its default rather than failing to
/// deserialize.
/// </param>
public sealed record InstalledModule(
    string ModuleId,
    string Version,
    IReadOnlyList<string> AvailableLanguages,
    string Sha256,
    string? ThumbnailImageUrl = null,
    IReadOnlyList<ModuleDependency> Dependencies = null!,
    string DefaultLocale = ModuleLocales.Default,
    IReadOnlyList<string> VoiceLanguages = null!
)
{
    /// <summary>
    /// The manifest's title, description and playtime in every locale it gives. Never persisted:
    /// each store reads it from the stored manifest when listing.
    /// </summary>
    [JsonIgnore]
    public PackageMetadata Metadata { get; init; } = PackageMetadata.None;

    /// <summary>The oldest module version whose saves the module still reads (<see cref="ModuleManifest.SavesMinVersion"/>), or <see langword="null"/> for no floor. Never persisted, like <see cref="Metadata"/>.</summary>
    [JsonIgnore]
    public string? SavesMinVersion { get; init; }

    /// <summary>This entry with everything that isn't persisted read from the module's stored manifest. An unreadable or missing manifest gives none of it.</summary>
    public InstalledModule WithStoredManifest(string? manifestYaml)
    {
        var manifest = StoredManifests.Read(manifestYaml, y => new ManifestParser().Parse(y));
        return this with { Metadata = manifest?.Metadata ?? PackageMetadata.None, SavesMinVersion = manifest?.SavesMinVersion };
    }

    /// <summary>The title in <paramref name="locale"/>, falling back as <see cref="PackageMetadata.TitleIn"/> does, else <see cref="ModuleId"/>.</summary>
    public string TitleIn(string? locale) => Metadata.TitleIn(locale) ?? ModuleId;

    /// <summary>The title in the UI language.</summary>
    [JsonIgnore]
    public string Title => TitleIn(AppUiCultures.Current);

    /// <summary>The description in the UI language, or empty.</summary>
    [JsonIgnore]
    public string Description => Metadata.DescriptionIn(AppUiCultures.Current) ?? "";

    /// <summary>The voice languages of a module's own built-in tracks, in manifest order, for <see cref="VoiceLanguages"/>.</summary>
    public static IReadOnlyList<string> VoiceLanguagesOf(ModuleManifest? manifest) =>
        manifest is null ? [] : [.. manifest.Voices.Select(v => v.Language).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The voice languages the module's own built-in tracks offer. Voice packs aren't included. Empty for an index entry written before this field existed.</summary>
    public IReadOnlyList<string> VoiceLanguages { get; init; } = VoiceLanguages ?? [];

    /// <summary>Ensures <see cref="Dependencies"/> is never null even after JSON deserialization of an older, field-less record.</summary>
    public IReadOnlyList<ModuleDependency> Dependencies { get; init; } = Dependencies ?? [];

    /// <summary>The module's own default text language (<see cref="ModuleManifest.DefaultLocale"/>); <see cref="ModuleLocales.Default"/> for an index entry written before this field existed.</summary>
    public string DefaultLocale { get; init; } = DefaultLocale ?? ModuleLocales.Default;
}

using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>Package titles in the UI language (<see cref="AppUiCultures.Current"/>), for everything outside the passage view.</summary>
public static class UiLanguageMetadata
{
    /// <summary>The entry's title in the UI language, else its default-locale title.</summary>
    public static string DisplayTitle(this CatalogEntry entry) => entry.TitleIn(AppUiCultures.Current);

    /// <summary>The module's title in the UI language, else its default-locale title.</summary>
    public static string DisplayTitle(this ModuleManifest manifest) => manifest.Metadata.TitleIn(AppUiCultures.Current) ?? manifest.Title;

    /// <summary>The asset pack's title in the UI language, else its default-locale title.</summary>
    public static string DisplayTitle(this AssetPackManifest manifest) => manifest.Metadata.TitleIn(AppUiCultures.Current) ?? manifest.Title;

    /// <summary>The voice pack's title in the UI language, else its default-locale title.</summary>
    public static string DisplayTitle(this VoicePackManifest manifest) => manifest.Metadata.TitleIn(AppUiCultures.Current) ?? manifest.Title;
}

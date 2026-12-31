using Masterwork.App.Shared.Resources;
using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// Whether this app is new enough for a package that declares the oldest app version it needs
/// (<c>app: min_version:</c>). Checked when installing, never when playing: what's installed stays playable.
/// </summary>
public static class AppRequirement
{
    /// <summary>Why this app can't install a package needing <paramref name="minVersion"/>, in the UI language, or <see langword="null"/> if it can.</summary>
    /// <param name="minVersion">The oldest app version the package works with, or <see langword="null"/> for any.</param>
    /// <param name="appVersion">The app's version, <see cref="AppVersion.Display"/> unless given.</param>
    public static string? BlockReason(string? minVersion, string? appVersion = null)
    {
        appVersion ??= AppVersion.Display;
        return minVersion is null || SemVer.Compare(appVersion, minVersion) >= 0
            ? null
            : string.Format(AppStrings.EffectiveCulture, AppStrings.AppRequirement_NeedsVersion, minVersion, appVersion);
    }

    /// <summary>Why this app can't install <paramref name="entry"/>, or <see langword="null"/> if it can.</summary>
    public static string? BlockReason(CatalogEntry entry) => BlockReason(entry.App?.MinVersion);
}

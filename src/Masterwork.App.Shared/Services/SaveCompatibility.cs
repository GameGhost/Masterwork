using Masterwork.App.Shared.Resources;
using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// Which saves are too old to resume or import. Two floors apply: the module's own
/// (<see cref="InstalledModule.SavesMinVersion"/>) and the app's (<see cref="OldestReadableApp"/>).
/// A save under either is blocked, never migrated.
/// </summary>
public static class SaveCompatibility
{
    /// <summary>
    /// The oldest app version whose saves this app reads. Raise it when a change to the save format
    /// makes earlier saves unreadable. At <see cref="UnrecordedApp"/> it blocks nothing.
    /// </summary>
    public const string OldestReadableApp = "1.0.0";

    // Apps before v1.1 didn't record their version, so their saves all count as this one.
    private const string UnrecordedApp = "1.0.0";

    /// <summary>Why <paramref name="save"/> can't be resumed, in the UI language, or <see langword="null"/> if it isn't too old.</summary>
    /// <param name="save">The save.</param>
    /// <param name="installed">The save's module as installed, or <see langword="null"/> if it isn't.</param>
    /// <param name="oldestReadableApp">The app's floor.</param>
    public static string? BlockReason(SaveEntry save, InstalledModule? installed, string oldestReadableApp = OldestReadableApp) =>
        BlockReason(save.ModuleVersion, save.AppVersion, installed, oldestReadableApp);

    /// <summary>Why <paramref name="export"/> can't be imported: the reason the save it would become can't be resumed.</summary>
    /// <param name="export">The exported save.</param>
    /// <param name="installed">The save's module as installed, or <see langword="null"/> if it isn't.</param>
    public static string? BlockReason(SaveExport export, InstalledModule? installed) =>
        BlockReason(export.ModuleVersion, export.AppVersion, installed, OldestReadableApp);

    /// <summary>
    /// The save of <paramref name="module"/> to offer when starting a new game: the one played most
    /// recently, autosave or not, leaving out blocked ones. <see langword="null"/> if there's none.
    /// </summary>
    public static SaveEntry? MostRecentReadable(IEnumerable<SaveEntry> saves, InstalledModule module) =>
        saves.Where(s => s.ModuleId == module.ModuleId && BlockReason(s, module) is null).MaxBy(s => s.LastPlayedUtc);

    private static string? BlockReason(string moduleVersion, string? appVersion, InstalledModule? installed, string oldestReadableApp)
    {
        if (SemVer.Compare(appVersion ?? UnrecordedApp, oldestReadableApp) < 0)
        {
            return string.Format(AppStrings.EffectiveCulture, AppStrings.ContinueList_Blocked_AppVersion, oldestReadableApp);
        }

        if (installed?.SavesMinVersion is { } moduleFloor && SemVer.Compare(moduleVersion, moduleFloor) < 0)
        {
            return string.Format(AppStrings.EffectiveCulture, AppStrings.ContinueList_Blocked_ModuleVersion, moduleVersion, moduleFloor);
        }

        return null;
    }
}

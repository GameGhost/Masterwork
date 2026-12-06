using Masterwork.App.Shared.Resources;

namespace Masterwork.App.Shared.Services;

/// <summary>The line that heads a save wherever it's shown.</summary>
public static class SaveHeading
{
    /// <summary>The save's name, "Autosave" for the autosave, or when it was played for a save without a name.</summary>
    public static string For(SaveEntry save) =>
        !string.IsNullOrWhiteSpace(save.DisplayName) ? save.DisplayName
        : save.IsAutosave ? AppStrings.Common_Autosave
        : Timestamp(save);

    /// <summary>Whether <see cref="For"/> heads the save with its date, so the date needn't be shown again beside it.</summary>
    public static bool IsDated(SaveEntry save) =>
        string.IsNullOrWhiteSpace(save.DisplayName) && !save.IsAutosave;

    /// <summary>When the save was played, in the UI culture's short date and time.</summary>
    public static string Timestamp(SaveEntry save) =>
        save.LastPlayedUtc.ToLocalTime().ToString("g", AppStrings.EffectiveCulture);
}

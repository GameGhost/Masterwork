using System.Globalization;
using Masterwork.App.Shared.Resources;

namespace Masterwork.App.Shared.Services;

/// <summary>The line that heads a save wherever it's shown.</summary>
public static class SaveHeading
{
    /// <summary>The save's name, "Autosave" for the autosave, or when it was played for a save without a name.</summary>
    public static string For(SaveEntry save) =>
        NameOf(save) ?? (save.IsAutosave ? AppStrings.Common_Autosave : Timestamp(save));

    /// <summary>The name the player gave the save, or <see langword="null"/> when it has none (a blank name counts as none).</summary>
    public static string? NameOf(SaveEntry save) =>
        string.IsNullOrWhiteSpace(save.DisplayName) ? null : save.DisplayName;

    /// <summary>When the save was played, as a sortable local date and time (<c>2026-12-06 15:04</c>) in every language.</summary>
    public static string Timestamp(SaveEntry save) =>
        save.LastPlayedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The <see cref="Timestamp"/> with the colon a filename can't hold replaced (<c>2026-12-06 15-04</c>).</summary>
    public static string FileTimestamp(SaveEntry save) =>
        save.LastPlayedUtc.ToLocalTime().ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The <see cref="Timestamp"/> to show beside the heading, or <see langword="null"/> when the
    /// heading already is the date.
    /// </summary>
    public static string? TimestampBesideHeading(SaveEntry save) =>
        NameOf(save) is null && !save.IsAutosave ? null : Timestamp(save);
}

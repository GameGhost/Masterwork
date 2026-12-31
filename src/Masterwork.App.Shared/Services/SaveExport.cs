using System.Text.Json;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// The file format written by <c>ContinueList.razor</c>'s Export button and read back by its Import
/// button — bundles the <see cref="SaveEntry"/> metadata a bare <see cref="Masterwork.Engine.Session.SessionSave"/>
/// blob doesn't carry (module id/version, display name, language, module metadata, ...) alongside
/// the session JSON itself, so an imported file can be validated against whatever module is
/// installed on the importing machine without the importer needing any other context.
/// <see cref="Session"/> is kept as a raw <see cref="JsonElement"/> (not re-parsed into
/// <see cref="Masterwork.Engine.Session.SessionSave"/> here) purely to avoid a round-trip through
/// that type at export time — <c>ISaveStore</c> only ever deals in save JSON as opaque strings.
/// </summary>
/// <param name="ModuleMetadata">The save's frozen module metadata, or <see langword="null"/> for a save made before module metadata was captured.</param>
/// <param name="AppVersion">The version of the app that wrote the save (<see cref="Services.AppVersion.Display"/>), or <see langword="null"/> for a save made before v1.1. See <see cref="SaveCompatibility"/>.</param>
public sealed record SaveExport(
    string ModuleId,
    string ModuleVersion,
    string? DisplayName,
    string? LastStateLabel,
    DateTimeOffset LastPlayedUtc,
    string? Language,
    JsonElement Session,
    SessionVoice? Voice = null,
    IReadOnlyList<ModuleMetadataItem>? ModuleMetadata = null,
    string? AppVersion = null
)
{
    /// <summary>The export of <paramref name="entry"/> with its session JSON. A save without a name is exported without one.</summary>
    public static SaveExport Of(SaveEntry entry, JsonElement session) =>
        new(entry.ModuleId, entry.ModuleVersion, SaveHeading.NameOf(entry), entry.LastStateLabel,
            entry.LastPlayedUtc, entry.Language, session, entry.Voice, entry.ModuleMetadata, entry.AppVersion);

    /// <summary>
    /// The entry this export imports as, under <paramref name="id"/>. Always a named save, never the
    /// autosave, whatever the exported save was: an imported file silently becoming the autosave
    /// could overwrite play in progress.
    /// </summary>
    public SaveEntry ToEntry(string id) =>
        new(id, ModuleId, ModuleVersion, IsAutosave: false, DisplayName, LastStateLabel,
            LastPlayedUtc, Language, Voice, ModuleMetadata, AppVersion);
}

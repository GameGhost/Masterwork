namespace Masterwork.App.Shared.Services;

/// <summary>
/// Metadata for one save, listable independently of the full <see cref="Masterwork.Engine.Session.SessionSave"/>
/// JSON blob it describes — see <see cref="ISaveStore.ListAsync"/>. Every module has at most one
/// <see cref="IsAutosave"/> entry (id <see cref="SaveIds.Autosave"/>), continuously overwritten
/// while playing; other saves are created only via the in-game "Save and Quit" flow (or Import) and
/// are never touched automatically again.
/// </summary>
/// <param name="DisplayName">The name the player gave the save, or <see langword="null"/>: a name is optional, and <see cref="SaveHeading"/> heads a save without one by its date.</param>
/// <param name="Voice">The playthrough's voice, or <see langword="null"/> for a save made before voices were saved.</param>
/// <param name="ModuleMetadata">The module metadata frozen when the save was written (see <see cref="SaveCapture"/>), or <see langword="null"/> for a save made before module metadata was captured.</param>
/// <param name="AppVersion">The version of the app that wrote the save (<see cref="Services.AppVersion.Display"/>), or <see langword="null"/> for a save made before v1.1. See <see cref="SaveCompatibility"/>.</param>
public sealed record SaveEntry(
    string Id,
    string ModuleId,
    string ModuleVersion,
    bool IsAutosave,
    string? DisplayName,
    string? LastStateLabel,
    DateTimeOffset LastPlayedUtc,
    string? Language,
    SessionVoice? Voice = null,
    IReadOnlyList<ModuleMetadataItem>? ModuleMetadata = null,
    string? AppVersion = null
);

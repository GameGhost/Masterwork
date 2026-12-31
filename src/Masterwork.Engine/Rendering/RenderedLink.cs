using Masterwork.ModuleFormat;

namespace Masterwork.Engine.Rendering;

/// <summary>A rendered player-clickable link.</summary>
public sealed record RenderedLink : RenderedAction
{
    /// <summary>Formatted link label.</summary>
    public required string Label { get; init; }

    /// <summary>
    /// Raw target string, possibly <c>"${expr}"</c> — resolved by <see cref="GameSession.FollowLinkAsync"/>,
    /// not here. Null when every reachable path through <see cref="OnClickRaw"/> is guaranteed to
    /// hit a <c>goto</c> instead.
    /// </summary>
    public string? Target { get; init; }

    /// <summary>Whether following this link creates a new timeline snapshot.</summary>
    public required bool StateAffecting { get; init; }

    /// <summary>
    /// Raw display label for the timeline scrubber, set via <c>link.snapshot</c>'s string form. Its
    /// placeholders are filled by <see cref="GameSession.FollowLinkAsync"/>, not here, so they show what
    /// the player typed and what <see cref="OnClickRaw"/> set.
    /// </summary>
    public string? SnapshotLabel { get; init; }

    /// <summary>
    /// Unevaluated onclick nodes — <see cref="GameSession"/> runs these on
    /// <see cref="GameSession.FollowLinkAsync"/>, before resolving a dynamic target.
    /// </summary>
    public required IReadOnlyList<Node> OnClickRaw { get; init; }

    /// <summary>Click-sound override, or <see langword="null"/> to use the module's <c>click</c> default. Present-but-empty means explicit silence.</summary>
    public string? ClickSfx { get; init; }

    /// <summary>Milliseconds to delay <see cref="ClickSfx"/>.</summary>
    public int? ClickSfxDelayMs { get; init; }
}

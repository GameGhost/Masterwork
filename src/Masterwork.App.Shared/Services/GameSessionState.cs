using Masterwork.Engine;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Masterwork.App.Shared.Services;

/// <summary>
/// Holds the current <see cref="GameSession"/> for the duration of one app session (one browser
/// tab, or one MAUI app instance), so it survives navigation between the app shell and
/// <c>Play</c>. Registered as a scoped DI service — in both the WebAssembly host and MAUI's
/// BlazorWebView, a DI scope lives for the whole app session, so this behaves like a singleton in
/// practice without needing to be one.
/// </summary>
public sealed class GameSessionState(ILogger<GameSessionState>? logger = null)
{
    // Every asset source the session uses, by the one it wraps. Voice packs read again during a session
    // are added to it, so the ones they replace are still released with the rest.
    private readonly Dictionary<IModuleAssetSource, SessionAssetSource> _sources = new(ReferenceEqualityComparer.Instance);

    // Those of sessions that are over, until ReleaseEndedAssetsAsync.
    private readonly Queue<SessionAssetSource> _ended = [];

    /// <summary>The currently loaded module, or <see langword="null"/> if no session has started yet.</summary>
    public LoadedModule? Module { get; private set; }

    /// <summary>The active session, or <see langword="null"/> if no session has started yet.</summary>
    public GameSession? Session { get; private set; }

    /// <summary>The installed-module id the active session belongs to (see <see cref="IModuleStore"/>) — needed to key its autosave (<see cref="SaveIds.Autosave"/>).</summary>
    public string? ModuleId { get; private set; }

    /// <summary>The module version the playthrough started on, which a resumed save keeps even on a newer installed version — recorded into every save (see <see cref="SaveEntry.ModuleVersion"/>) for the Continue List's compatibility check.</summary>
    public string? ModuleVersion { get; private set; }

    /// <summary>
    /// The module-content language chosen when this session started (see <see cref="Masterwork.ModuleFormat.ModuleLocales"/>).
    /// Fixed for the lifetime of the session — no mid-session language switching yet — and carried
    /// into every save for this session so resuming loads the same language back (<see cref="SaveEntry.Language"/>).
    /// </summary>
    public string? Language { get; private set; }

    /// <summary>
    /// The language the passage text is in: <see cref="Language"/>, else the module's own default
    /// locale. <see langword="null"/> when no session has started.
    /// </summary>
    public string? TextLanguage => Language ?? Module?.DefaultLocale;

    /// <summary>
    /// The active module's asset source, for <see cref="IAssetResolver"/>'s bundle-local tier —
    /// fetches an asset's bytes lazily, on first reference, from wherever the module actually lives
    /// at rest. <see cref="EmptyModuleAssetSource.Instance"/> if no session has started yet.
    /// </summary>
    public IModuleAssetSource Assets { get; private set; } = EmptyModuleAssetSource.Instance;

    /// <summary>
    /// The active module's declared asset-pack dependencies' own asset sources, in declaration
    /// order, for <see cref="IAssetResolver"/>'s dependency-pack tier — see
    /// <see cref="LoadedModuleContent.DependencyAssets"/>. Empty if no session has started yet, or
    /// the module declares no dependencies (or none resolved — see <c>missing_dependency</c> warnings).
    /// </summary>
    public IReadOnlyList<IModuleAssetSource> DependencyAssets { get; private set; } = [];

    /// <summary>The active module's stylesheet text, if it has one — see <see cref="LoadedModuleContent.StyleCss"/>.</summary>
    public string? StyleCss { get; private set; }

    /// <summary>The voice tracks offered for the active module: its own and its installed voice packs'. See <see cref="VoiceSelection.Offered"/>.</summary>
    public IReadOnlyList<AvailableVoiceTrack> Voices { get; private set; } = [];

    /// <summary>The voice track narration plays from, or <see langword="null"/> for none.</summary>
    public AvailableVoiceTrack? Voice { get; private set; }

    /// <summary>
    /// The voice this playthrough is narrated in, carried into its saves (<see cref="SaveEntry.Voice"/>).
    /// <see langword="null"/> only for a save made before voices were saved, until narration picks one from the settings.
    /// </summary>
    public SessionVoice? VoiceChoice { get; private set; }

    /// <summary>Sets the offered tracks and selects the one at (<paramref name="language"/>, <paramref name="trackId"/>), or none if that isn't offered.</summary>
    public void SetVoices(IReadOnlyList<AvailableVoiceTrack> voices, string? language, string? trackId)
    {
        Voices = [.. voices.Select(v => v with { Source = WrapForSession(v.Source) })];
        Voice = Voices.FirstOrDefault(v => v.Track.Language == language && v.Track.Id == trackId);
    }

    /// <summary>Sets <see cref="VoiceChoice"/>; narration follows it on its next selection.</summary>
    public void SetVoiceChoice(SessionVoice voice) => VoiceChoice = voice;

    /// <summary>
    /// Starts tracking a newly created or restored session narrated in <paramref name="voice"/>. Follow with
    /// <see cref="ReleaseEndedAssetsAsync"/> once its styles have replaced the previous session's.
    /// </summary>
    public void Start(string moduleId, string moduleVersion, string? language, LoadedModuleContent content, GameSession session, SessionVoice? voice)
    {
        EndAssets();
        ModuleId = moduleId;
        ModuleVersion = moduleVersion;
        Language = language;
        Module = content.Module;
        Assets = WrapForSession(content.Assets);
        DependencyAssets = [.. content.DependencyAssets.Select(WrapForSession)];
        StyleCss = content.StyleCss;
        Voices = [];
        Voice = null;
        VoiceChoice = voice;
        Session = session;
    }

    /// <summary>
    /// Clears the active session (e.g. after "Abandon Game" returns to the Main App Menu). Follow with
    /// <see cref="ReleaseEndedAssetsAsync"/> once the game has left the screen.
    /// </summary>
    public void Clear()
    {
        EndAssets();
        ModuleId = null;
        ModuleVersion = null;
        Language = null;
        Module = null;
        Assets = EmptyModuleAssetSource.Instance;
        DependencyAssets = [];
        StyleCss = null;
        Voices = [];
        Voice = null;
        VoiceChoice = null;
        Session = null;
    }

    /// <summary>
    /// Releases every asset URL created for the sessions that <see cref="Clear"/> ended or
    /// <see cref="Start"/> replaced. Separate from both, because the page still shows that session's
    /// images and styles when they're called. One that can't be released is logged and tried again next
    /// time, since no caller should fail over it.
    /// </summary>
    public async Task ReleaseEndedAssetsAsync(IJSRuntime js)
    {
        for (var left = _ended.Count; left > 0 && _ended.TryDequeue(out var source); left--)
        {
            try
            {
                await source.RevokeAllAsync(js);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Couldn't release the assets of a session that has ended");
                _ended.Enqueue(source);
            }
        }
    }

    private void EndAssets()
    {
        foreach (var source in _sources.Values.Distinct())
        {
            _ended.Enqueue(source);
        }

        _sources.Clear();
    }

    // A source that is already wrapped is returned as it is: SetVoices is also given the current Voices.
    private SessionAssetSource WrapForSession(IModuleAssetSource source)
    {
        if (!_sources.TryGetValue(source, out var owned))
        {
            owned = source as SessionAssetSource ?? new SessionAssetSource(source);
            _sources[source] = owned;
            _sources[owned] = owned;
        }

        return owned;
    }
}

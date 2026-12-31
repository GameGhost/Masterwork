using Masterwork.ModuleFormat;

namespace Masterwork.App.Shared.Services;

/// <summary>A voice track offered for the loaded module, with the asset source its files come from (the module's own, or a voice pack's).</summary>
public sealed record AvailableVoiceTrack(VoiceTrack Track, IModuleAssetSource Source);

/// <summary>
/// Picks a playthrough's text language, voice language and voice track from the player's settings
/// and what the module offers. Text and voice language are chosen independently. Only best match
/// tries other languages for narration; every other choice plays that language or nothing.
/// </summary>
public static class VoiceSelection
{
    /// <summary>The <see cref="AppSettings.VoiceLanguage"/> value meaning "no narration".</summary>
    public const string None = "none";

    /// <summary>The <see cref="AppSettings.VoiceLanguage"/> value meaning "the text language only".</summary>
    public const string SameAsText = "text";

    /// <summary>
    /// The text language for a new playthrough. An explicit <paramref name="preferred"/> language is
    /// used if <paramref name="available"/> has it, else <paramref name="moduleDefault"/>. With no
    /// preference ("same as app"), <paramref name="uiLocale"/> is used if available, else
    /// <paramref name="moduleDefault"/>. If neither is available, the first available language. A
    /// language is available when <see cref="ModuleLocales.MatchLanguage"/> finds it, so <c>fr</c>
    /// plays <c>fr-CA</c> text and the reverse; the result is spelled as <paramref name="available"/> spells it.
    /// </summary>
    public static string SelectTextLanguage(IReadOnlyList<string> available, string? preferred, string? uiLocale, string moduleDefault) =>
        ModuleLocales.MatchLanguage(available, preferred ?? uiLocale)
        ?? ModuleLocales.MatchLanguage(available, moduleDefault)
        ?? (available.Count > 0 ? available[0] : moduleDefault);

    /// <summary>
    /// The effective voice language, or <see langword="null"/> for None. Each choice only counts a
    /// language some track is in:
    /// <list type="bullet">
    /// <item>Best match (<see langword="null"/>): <paramref name="textLanguage"/>, else <paramref name="uiLocale"/>, else <paramref name="moduleDefault"/>, else None.</item>
    /// <item><see cref="SameAsText"/>: <paramref name="textLanguage"/>, else None.</item>
    /// <item><see cref="None"/>: None.</item>
    /// <item>A language code: that language, else None.</item>
    /// </list>
    /// Matching is <see cref="ModuleLocales.MatchLanguage"/>'s, so a language with no track of its own
    /// is served by one sharing its language (<c>fr</c> by <c>fr-CA</c>); the result is spelled as the
    /// tracks spell it.
    /// </summary>
    public static string? SelectVoiceLanguage(
        string? preference, string? textLanguage, string? uiLocale, string? moduleDefault, IEnumerable<VoiceTrack> tracks) =>
        SelectVoiceLanguage(preference, textLanguage, uiLocale, moduleDefault, tracks.Select(t => t.Language));

    /// <summary>As <see cref="SelectVoiceLanguage(string?, string?, string?, string?, IEnumerable{VoiceTrack})"/>, over the languages tracks are in.</summary>
    public static string? SelectVoiceLanguage(
        string? preference, string? textLanguage, string? uiLocale, string? moduleDefault, IEnumerable<string> languages)
    {
        string?[] candidates = preference switch
        {
            null => [textLanguage, uiLocale, moduleDefault],
            SameAsText => [textLanguage],
            None => [],
            _ => [preference],
        };

        var languageList = languages as IReadOnlyCollection<string> ?? [.. languages];
        foreach (var candidate in candidates)
        {
            if (ModuleLocales.MatchLanguage(languageList, candidate) is { } match)
            {
                return match;
            }
        }

        return null;
    }

    /// <summary>
    /// The tracks a playthrough narrated in <paramref name="voice"/> can choose between: every one in
    /// its language, matched as <see cref="Select(SessionVoice, AppSettings, string, IReadOnlyList{VoiceTrack})"/>
    /// matches it. Empty for no narration.
    /// </summary>
    public static IReadOnlyList<VoiceTrack> Choices(SessionVoice voice, IReadOnlyList<VoiceTrack> tracks)
    {
        var language = SelectVoiceLanguage(voice.Language ?? None, null, null, null, tracks);
        return [.. tracks.Where(t => t.Language == language)];
    }

    /// <summary>The track to play in <paramref name="voiceLanguage"/>: <paramref name="preferredTrackId"/> if that language has it, else its first track. <see langword="null"/> under None.</summary>
    public static VoiceTrack? SelectTrack(string? voiceLanguage, IEnumerable<VoiceTrack> tracks, string? preferredTrackId)
    {
        if (voiceLanguage is null)
        {
            return null;
        }

        var inLanguage = tracks.Where(t => t.Language == voiceLanguage).ToList();
        return inLanguage.FirstOrDefault(t => t.Id == preferredTrackId) ?? inLanguage.FirstOrDefault();
    }

    /// <summary>The track to play for <paramref name="moduleId"/>, from <paramref name="settings"/>, or <see langword="null"/> for no narration.</summary>
    public static VoiceTrack? Select(AppSettings settings, string moduleId, string? textLanguage, string? moduleDefault, IReadOnlyList<VoiceTrack> tracks)
    {
        var language = SelectVoiceLanguage(settings.VoiceLanguage, textLanguage, settings.UiLocale, moduleDefault, tracks);
        return SelectTrack(language, tracks, PreferredTrackId(settings, moduleId, language));
    }

    /// <summary>
    /// The track to play for a playthrough narrated in <paramref name="voice"/>: its track, else the
    /// one <paramref name="settings"/> remember for <paramref name="moduleId"/>, else that language's
    /// first. <see langword="null"/> when no track is in that language, or for no narration.
    /// </summary>
    public static VoiceTrack? Select(SessionVoice voice, AppSettings settings, string moduleId, IReadOnlyList<VoiceTrack> tracks)
    {
        var language = SelectVoiceLanguage(voice.Language ?? None, null, null, null, tracks);
        return SelectTrack(language, tracks, voice.TrackId ?? PreferredTrackId(settings, moduleId, language));
    }

    /// <summary>The track id the player picked for <paramref name="moduleId"/> in <paramref name="language"/>, if any.</summary>
    public static string? PreferredTrackId(AppSettings settings, string moduleId, string? language) =>
        settings.VoiceTrackPreferences.LastOrDefault(p => p.ModuleId == moduleId && p.Language == language)?.TrackId;

    /// <summary>A copy of <paramref name="settings"/> remembering <paramref name="trackId"/> for <paramref name="moduleId"/> in <paramref name="language"/>.</summary>
    public static AppSettings WithTrackPreference(AppSettings settings, string moduleId, string language, string trackId) =>
        settings with
        {
            VoiceTrackPreferences =
            [
                .. settings.VoiceTrackPreferences.Where(p => !(p.ModuleId == moduleId && p.Language == language)),
                new VoiceTrackPreference(moduleId, language, trackId),
            ],
        };

    /// <summary>
    /// The tracks offered for a module at <paramref name="moduleVersion"/>: its own tracks first, then
    /// each installed pack's, in order. A pack needing a newer module is left out. A pack track with
    /// the (language, id) of one of the module's own replaces it in place; between packs, the first
    /// pack's track is kept.
    /// </summary>
    public static IReadOnlyList<AvailableVoiceTrack> Offered(
        string moduleVersion, IReadOnlyList<VoiceTrack> moduleTracks, IModuleAssetSource moduleAssets, IReadOnlyList<InstalledVoicePack> packs)
    {
        var offered = new List<AvailableVoiceTrack>();
        var fromModule = new HashSet<int>();
        foreach (var track in moduleTracks)
        {
            if (IndexOf(track) < 0)
            {
                fromModule.Add(offered.Count);
                offered.Add(new AvailableVoiceTrack(track, moduleAssets));
            }
        }

        foreach (var pack in packs.Where(p => SupportsModuleVersion(p.Manifest, moduleVersion)))
        {
            foreach (var track in pack.Manifest.Voices)
            {
                var index = IndexOf(track);
                if (index < 0)
                {
                    offered.Add(new AvailableVoiceTrack(track, pack.Assets));
                }
                else if (fromModule.Remove(index))
                {
                    offered[index] = new AvailableVoiceTrack(track, pack.Assets);
                }
            }
        }

        return offered;

        int IndexOf(VoiceTrack track) => offered.FindIndex(o =>
            string.Equals(o.Track.Language, track.Language, StringComparison.OrdinalIgnoreCase) && o.Track.Id == track.Id);
    }

    /// <summary>Whether <paramref name="pack"/> works with a module at <paramref name="moduleVersion"/>. Only the minimum is checked.</summary>
    public static bool SupportsModuleVersion(VoicePackManifest pack, string moduleVersion) =>
        SupportsModuleVersion(pack.For, moduleVersion);

    /// <summary>Whether a pack voicing <paramref name="target"/> works with a module at <paramref name="moduleVersion"/>. Only the minimum is checked.</summary>
    public static bool SupportsModuleVersion(VoicePackTarget target, string moduleVersion) =>
        SemVer.Compare(moduleVersion, target.MinVersion) >= 0;
}

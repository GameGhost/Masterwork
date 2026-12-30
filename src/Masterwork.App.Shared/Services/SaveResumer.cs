using System.Text.Json;
using Masterwork.App.Shared.Resources;
using Masterwork.Engine;
using Masterwork.Engine.Session;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Masterwork.App.Shared.Services;

/// <summary>Resumes a save, for every page that offers it.</summary>
public sealed class SaveResumer(
    ISaveStore saves, IModuleStore modules, GameSessionState state, IModuleStyleInjector styles, IAudioPlayer audio,
    IJSRuntime js, ILogger<GameSession> sessionLogger, ILogger<SaveResumer> logger)
{
    /// <summary>
    /// Makes <paramref name="entry"/>'s playthrough the active session, ready for the caller to
    /// navigate to <c>/play</c>. Returns <see langword="null"/>, or on any failure the message to
    /// show, having logged it. Restoring renders the save's whole timeline again, so a save that
    /// names a passage or variable the module no longer has fails here.
    /// </summary>
    /// <param name="entry">The save. Callers check <see cref="SaveCompatibility"/> first.</param>
    /// <param name="assetProgress">Told (done, total) as the module's assets are fetched.</param>
    public async Task<string?> ResumeAsync(SaveEntry entry, IProgress<(int Done, int Total)>? assetProgress = null)
    {
        var started = false;
        try
        {
            var json = await saves.LoadAsync(entry.Id) ?? throw new InvalidOperationException("The save's data is missing.");
            var save = JsonSerializer.Deserialize<SessionSave>(json) ?? throw new JsonException("The save's data is empty.");

            var loaded = await modules.LoadAsync(entry.ModuleId, entry.Language);
            var session = GameSession.Restore(loaded.Module, save, logger: sessionLogger);

            // Every asset is fetched before play, so images and fonts don't pop in one at a time.
            loaded = await loaded.WithPreloadedAssetsAsync(js, assetProgress);

            // The save's own module version, not the installed one: its earlier passages were played
            // on that version, which is what a module's saves floor is about.
            state.Start(entry.ModuleId, entry.ModuleVersion, entry.Language, loaded, session, entry.Voice);
            started = true;
            await styles.ApplyAsync(loaded.StyleCss);
            // Stopped here rather than waiting for MainLayout's own route-change handler to catch up
            // a tick later. See MainLayout.SyncThemeMusicAsync's remarks.
            await audio.StopBgmAsync();
            // Last, since the previous session's styles used its assets until this one's replaced them.
            await state.ReleaseEndedAssetsAsync(js);
            return null;
        }
        catch (Exception ex)
        {
            if (started)
            {
                state.Clear();
                try
                {
                    await styles.ApplyAsync(null);
                }
                catch (Exception stylesError)
                {
                    logger.LogWarning(stylesError, "Couldn't remove the styles of a save that failed to resume");
                }

                await state.ReleaseEndedAssetsAsync(js);
            }

            logger.LogError(ex, "Couldn't resume save {Id} of {ModuleId} v{ModuleVersion}, written by app {AppVersion}",
                entry.Id, entry.ModuleId, entry.ModuleVersion, entry.AppVersion ?? "(not recorded)");
            // ex.Message is internal English text, though it shows in the player's dialog.
            return string.Format(AppStrings.EffectiveCulture, AppStrings.ContinueList_ResumeError_Exception, ex.Message);
        }
    }
}

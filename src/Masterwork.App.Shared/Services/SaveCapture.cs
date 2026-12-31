using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;

namespace Masterwork.App.Shared.Services;

/// <summary>One module metadata value frozen on a save: its manifest key, its label (if any) and its value, both in the playthrough's text language.</summary>
public sealed record ModuleMetadataItem(string Key, string? Label, string Value);

/// <summary>Builds the <see cref="SaveEntry"/> for every save write: each autosave write and Save and Quit.</summary>
public static class SaveCapture
{
    /// <summary>
    /// The entry for a save of the active session: the well-known metadata (name, date, passage,
    /// module, language) and the module metadata, captured now.
    /// </summary>
    /// <exception cref="InvalidOperationException">No session is active.</exception>
    public static SaveEntry Entry(GameSessionState state, string id, bool isAutosave, string? name, DateTimeOffset playedUtc, ILogger logger)
    {
        if (state.Session is not { } session || state.ModuleId is not { } moduleId)
        {
            throw new InvalidOperationException("No session is active.");
        }

        return new SaveEntry(
            Id: id,
            ModuleId: moduleId,
            ModuleVersion: state.ModuleVersion ?? "",
            IsAutosave: isAutosave,
            DisplayName: name,
            LastStateLabel: session.Current.DisplayLabel ?? session.CurrentRender.PassageId,
            LastPlayedUtc: playedUtc,
            Language: state.Language,
            Voice: state.VoiceChoice,
            ModuleMetadata: ModuleMetadata(state, logger),
            AppVersion: AppVersion.Display);
    }

    /// <summary>
    /// The module's <c>save_metadata:</c> evaluated now, in the playthrough's text language. A value
    /// that is blank or fails to evaluate is left out; a label that fails is left off. Failures are
    /// logged. Empty when no session is active.
    /// </summary>
    public static IReadOnlyList<ModuleMetadataItem> ModuleMetadata(GameSessionState state, ILogger logger)
    {
        if (state.Session is not { } session || state.Module is not { } module)
        {
            return [];
        }

        var items = new List<ModuleMetadataItem>();
        foreach (var field in module.SaveMetadata)
        {
            var value = Expand(session, field.Key, "value", field.Value.Resolve(state.TextLanguage, module.DefaultLocale), logger);
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var label = Expand(session, field.Key, "label", field.Label.Resolve(state.TextLanguage, module.DefaultLocale), logger);
            items.Add(new ModuleMetadataItem(field.Key, string.IsNullOrWhiteSpace(label) ? null : label, value));
        }

        return items;
    }

    private static string? Expand(GameSession session, string key, string part, string? template, ILogger logger)
    {
        if (template is null)
        {
            return null;
        }

        try
        {
            return session.ExpandTemplate(template);
        }
        catch (Exception ex) when (ex is StoryEvalException or ExprParseException or ArithmeticException)
        {
            logger.LogWarning("Save metadata '{Key}': its {Part} '{Template}' failed to evaluate and is left out: {Error}", key, part, template, ex.Message);
            return null;
        }
    }
}

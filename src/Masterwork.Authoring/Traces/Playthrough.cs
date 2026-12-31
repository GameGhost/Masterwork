using System.Globalization;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// One walk through a module: a <see cref="GameSession"/> with the fixed policy for filling inputs that a
/// recording, its replay and the play check share, so the same choices fill the same inputs the same way.
/// </summary>
internal sealed class Playthrough(LoadedModule module, int seed, EngineWarnings? warnings = null)
{
    private int _textInputs;

    public GameSession Session { get; } = warnings?.Start(module, seed) ?? new GameSession(module, seed);

    /// <summary>
    /// What the player can choose now: each link that goes somewhere or does something, and each
    /// popup (accepting it), including those inside a popup.
    /// </summary>
    public List<RenderedAction> Choices()
    {
        var choices = new List<RenderedAction>();
        Collect(Session.CurrentRender.Actions, choices);
        return choices;
    }

    /// <summary>
    /// Fills every showing input by the fixed policy and takes <paramref name="choice"/>: follows a
    /// link, or accepts a popup.
    /// </summary>
    /// <returns>The exception taking it threw, or <see langword="null"/>.</returns>
    public Exception? Choose(RenderedAction choice)
    {
        FillInputs();
        return Take(choice);
    }

    /// <summary>Takes <paramref name="choice"/> with the inputs as they are.</summary>
    /// <returns>The exception taking it threw, or <see langword="null"/>.</returns>
    public Exception? Take(RenderedAction choice)
    {
        try
        {
            if (choice is RenderedPopup)
            {
                Session.ClosePopupAsync(choice.Id, accept: true).GetAwaiter().GetResult();
            }
            else
            {
                Session.FollowLinkAsync(choice.Id).GetAwaiter().GetResult();
            }

            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    /// <summary>Whether following <paramref name="link"/> goes somewhere or has any effect.</summary>
    public static bool DoesSomething(RenderedLink link) => link.Target is not null || link.OnClickRaw.Count > 0;

    private static void Collect(IEnumerable<RenderedAction> actions, List<RenderedAction> choices)
    {
        foreach (var action in actions)
        {
            switch (action)
            {
                case RenderedLink link when DoesSomething(link):
                    choices.Add(link);
                    break;
                case RenderedPopup popup:
                    choices.Add(popup);
                    Collect(popup.Actions, choices);
                    break;
            }
        }
    }

    /// <summary>Fills every showing input by the fixed policy.</summary>
    public void FillInputs() => FillInputs(Session.CurrentRender.Actions);

    // The first option of a choice, the lowest allowed number (2 when there's no minimum, a usual
    // player count), an unchecked box, and P1, P2, … for text, counted per walk.
    private void FillInputs(IEnumerable<RenderedAction> actions)
    {
        foreach (var action in actions)
        {
            if (action is RenderedInput input)
            {
                object draft = input.Options is { Count: > 0 } options ? options[0].Value
                    : input.InputType == InputValueType.Number ? Math.Min(input.Min ?? 2, input.Max ?? long.MaxValue).ToString(CultureInfo.InvariantCulture)
                    : input.InputType == InputValueType.Boolean ? false
                    : $"P{++_textInputs}";
                Session.UpdateInputDraft(input.Id, draft);
            }
            else if (action is RenderedPopup popup)
            {
                FillInputs(popup.Actions);
            }
        }
    }
}

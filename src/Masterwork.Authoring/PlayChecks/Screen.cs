using Masterwork.Authoring.Traces;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.PlayChecks;

/// <summary>What pressing something on the screen does.</summary>
internal enum PressKind
{
    /// <summary>Follows a link.</summary>
    Follow,

    /// <summary>Opens a popup by its label.</summary>
    Open,

    /// <summary>Accepts the open popup.</summary>
    Accept,

    /// <summary>Closes the open popup without accepting it.</summary>
    Close,
}

/// <summary>Something the player can press now.</summary>
/// <param name="Kind">What pressing it does.</param>
/// <param name="Action">The link or popup.</param>
internal sealed record Press(PressKind Kind, RenderedAction Action)
{
    /// <summary>What tells it apart from the screen's others.</summary>
    public (PressKind, string) Key => (Kind, Action.Id);

    /// <summary>The label pressed.</summary>
    public string Label => (Kind, Action) switch
    {
        (PressKind.Open, RenderedPopup popup) => popup.Label,
        (PressKind.Accept, RenderedPopup popup) => popup.Okay,
        (PressKind.Close, RenderedPopup popup) => popup.Cancel,
        _ => ((RenderedLink)Action).Label,
    } ?? "";
}

/// <summary>
/// The screen of a session as the app shows it: popups without a label open by themselves, and an open popup
/// covers everything behind it. Which popups are open is the session's own view state, as in the app.
/// </summary>
internal sealed class Screen
{
    private readonly GameSession _session;
    private PassageRenderResult? _render;

    // Popups that opened by themselves on this render, open or closed since. They don't open again.
    private readonly HashSet<string> _selfOpened = new(StringComparer.Ordinal);

    /// <summary>The screen <paramref name="session"/> is on.</summary>
    public Screen(GameSession session)
    {
        _session = session;
        Refresh();
    }

    /// <summary>Whether the last <see cref="Refresh"/> found another render than the one before it.</summary>
    public bool IsNew { get; private set; }

    /// <summary>Everything the player can press now, in the order it's written. Only the topmost open popup's when there is one.</summary>
    public IReadOnlyList<Press> Presses()
    {
        var top = Open().LastOrDefault();
        var presses = new List<Press>();
        foreach (var action in top?.Actions ?? _session.CurrentRender.Actions)
        {
            switch (action)
            {
                case RenderedLink link when Playthrough.DoesSomething(link):
                    presses.Add(new Press(PressKind.Follow, link));
                    break;
                case RenderedPopup { AutoDisplay: false } popup:
                    presses.Add(new Press(PressKind.Open, popup));
                    break;
            }
        }

        if (top?.Okay is not null)
        {
            presses.Add(new Press(PressKind.Accept, top));
        }

        if (top?.Cancel is not null)
        {
            presses.Add(new Press(PressKind.Close, top));
        }

        return presses;
    }

    /// <summary>Opens <paramref name="popup"/>, and any inside it that open by themselves.</summary>
    public void OpenPopup(RenderedPopup popup)
    {
        _session.ViewState.ExpandedPopups.Add(popup.Id);
        OpenBySelf(popup.Actions);
    }

    /// <summary>Closes <paramref name="popup"/> without accepting it.</summary>
    public void ClosePopup(RenderedPopup popup) => _session.ViewState.ExpandedPopups.Remove(popup.Id);

    /// <summary>Catches up with the session after an action, opening the popups of a new render that open by themselves.</summary>
    public void Refresh()
    {
        IsNew = !ReferenceEquals(_render, _session.CurrentRender);
        if (IsNew)
        {
            _render = _session.CurrentRender;
            _selfOpened.Clear();
            OpenBySelf(_render.Actions);
        }
    }

    /// <summary>
    /// Whether something here leads to another screen or the end of the game, pressing through whatever popups
    /// that takes. A <c>goto</c> under a condition counts, since what's pressed before it can change that.
    /// </summary>
    public bool HasWayForward()
    {
        foreach (var popup in Enumerable.Reverse(Open()))
        {
            if (PopupLeads(popup, isOpen: true))
            {
                return true;
            }

            if (popup.Okay is null && popup.Cancel is null)
            {
                return false;
            }
        }

        return AnyLeads(_session.CurrentRender.Actions, areShown: true);
    }

    /// <summary>Whether the passage has nothing on it now, whatever its layout puts around it.</summary>
    public bool IsBlank()
    {
        return IsNothing(_session.CurrentRender.Nodes);

        bool IsNothing(IEnumerable<RenderedNode> nodes) => nodes.All(node => node switch
        {
            RenderedBreak => true,
            RenderedText text => text.Value.Length == 0,
            RenderedSection section => string.IsNullOrEmpty(section.Title) && IsNothing(section.Content),
            RenderedPopup popup => _selfOpened.Contains(popup.Id) && !_session.ViewState.ExpandedPopups.Contains(popup.Id),
            _ => false,
        });
    }

    // The open popups, the topmost last: the app draws them in the order they're written, an inner one over its outer.
    private List<RenderedPopup> Open()
    {
        var open = new List<RenderedPopup>();
        Collect(_session.CurrentRender.Actions);
        return open;

        void Collect(IEnumerable<RenderedAction> actions)
        {
            foreach (var popup in actions.OfType<RenderedPopup>().Where(p => _session.ViewState.ExpandedPopups.Contains(p.Id)))
            {
                open.Add(popup);
                Collect(popup.Actions);
            }
        }
    }

    private void OpenBySelf(IEnumerable<RenderedAction> actions)
    {
        foreach (var popup in actions.OfType<RenderedPopup>().Where(p => p.AutoDisplay))
        {
            _selfOpened.Add(popup.Id);
            OpenPopup(popup);
        }
    }

    // A shown popup that opened by itself is either open, and looked at on its own, or gone.
    private bool AnyLeads(IEnumerable<RenderedAction> actions, bool areShown) => actions.Any(action => action switch
    {
        RenderedLink link => link.Target is not null || CanGo(link.OnClickRaw),
        RenderedPopup popup => !(areShown && _selfOpened.Contains(popup.Id)) && PopupLeads(popup, isOpen: false),
        _ => false,
    });

    private bool PopupLeads(RenderedPopup popup, bool isOpen) =>
        (popup.Okay is not null && (popup.Target is not null || CanGo(popup.OnCloseRaw))) || AnyLeads(popup.Actions, areShown: isOpen);

    // An included passage could hold a goto, so it counts as one.
    private static bool CanGo(IEnumerable<Node> nodes) => nodes.Any(node => node switch
    {
        GotoNode or IncludePassageNode => true,
        ConditionalNode conditional => conditional.Conditions.Any(c => CanGo(c.Then)) || CanGo(conditional.Else ?? []),
        SwitchNode choice => choice.Cases.Any(c => CanGo(c.Nodes)) || CanGo(choice.Default ?? []),
        ForEachNode loop => CanGo(loop.Do),
        SectionNode section => CanGo(section.Content),
        _ => false,
    });
}

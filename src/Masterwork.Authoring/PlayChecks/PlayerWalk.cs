using System.Globalization;
using Masterwork.Authoring.Traces;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.PlayChecks;

/// <summary>How a walk ended.</summary>
internal enum WalkEnd
{
    /// <summary>The game ended.</summary>
    GameOver,

    /// <summary>It made as many choices as it may, and reached another screen.</summary>
    MaxSteps,

    /// <summary>Its screen has no way forward.</summary>
    DeadEnd,

    /// <summary>The module threw, partway through its last step.</summary>
    Exception,
}

/// <summary>One thing a walk ran into.</summary>
/// <param name="Kind">What kind of failure it is.</param>
/// <param name="Passage">The passage it's about.</param>
/// <param name="Found">What was found.</param>
/// <param name="Steps">How many of the walk's steps lead to it.</param>
internal sealed record WalkProblem(PlayFailureKind Kind, string Passage, string Found, int Steps);

/// <summary>One step of a walk.</summary>
/// <param name="From">The passage whose screen it was taken on.</param>
/// <param name="Taken">What was entered and pressed.</param>
/// <param name="Entered">The passages it entered, in order; none when it stayed on its screen.</param>
internal sealed record WalkStep(string From, string Taken, IReadOnlyList<string> Entered)
{
    /// <inheritdoc/>
    public override string ToString() => $"{From}: {Taken}";
}

/// <summary>
/// One seeded random walk that presses only what the app would let a player press, filling inputs as a recording
/// does. On each screen it takes what it hasn't taken there yet before it repeats anything.
/// </summary>
internal sealed class PlayerWalk
{
    /// <summary>The most choices made on one screen before it's called a dead end.</summary>
    private const int MostOnOneScreen = 200;

    private readonly EngineWarnings _warnings = new();
    private readonly LoadedModule _module;
    private readonly EnteredPassages _entered;
    private readonly int _maxSteps;
    private readonly List<WalkStep> _steps = [];
    private readonly List<WalkProblem> _problems = [];

    private PlayerWalk(LoadedModule module, int seed, int maxSteps)
    {
        _module = EnteredPassages.Note(module, out _entered);
        Seed = seed;
        _maxSteps = maxSteps;
    }

    /// <summary>The walk's seed, for the module's draws and for its own choices.</summary>
    public int Seed { get; }

    /// <summary>The steps taken.</summary>
    public IReadOnlyList<WalkStep> Steps => _steps;

    /// <summary>What it ran into.</summary>
    public IReadOnlyList<WalkProblem> Problems => _problems;

    /// <summary>How it ended.</summary>
    public WalkEnd End { get; private set; }

    /// <summary>The passages the start led through before anything was pressed.</summary>
    public IReadOnlyList<string> Started { get; private set; } = [];

    /// <summary>Walks through <paramref name="module"/>.</summary>
    public static PlayerWalk Take(LoadedModule module, int seed, int maxSteps)
    {
        var walk = new PlayerWalk(module, seed, maxSteps);
        walk.End = walk.Play();
        return walk;
    }

    private WalkEnd Play()
    {
        Playthrough play;
        try
        {
            play = new Playthrough(_module, Seed, _warnings);
        }
        catch (Exception ex)
        {
            Started = _entered.TakeAll();
            var start = Started.LastOrDefault() ?? _module.StartPassageId ?? "";
            NoteWarnings(start);
            return Fail(PlayFailureKind.Exception, start, Describe(ex));
        }

        Started = _entered.TakeAll();
        NoteWarnings(play.Session.CurrentRender.PassageId);

        var random = new Random(Seed);
        var screen = new Screen(play.Session);
        var taken = new HashSet<(PressKind, string)>();
        var here = 0;
        while (true)
        {
            var session = play.Session;
            var passage = session.CurrentRender.PassageId;
            if (session.IsGameOverRequested)
            {
                return WalkEnd.GameOver;
            }

            if (screen.IsNew)
            {
                taken.Clear();
                here = 0;
            }

            if (!screen.HasWayForward())
            {
                return Fail(PlayFailureKind.DeadEnd, passage, screen.IsBlank()
                    ? "the page is blank, with no way forward"
                    : "nothing on the screen leads to another one");
            }

            if (here == MostOnOneScreen)
            {
                return Fail(PlayFailureKind.DeadEnd, passage, $"{MostOnOneScreen} choices on the screen didn't lead to another one");
            }

            if (_steps.Count >= _maxSteps && screen.IsNew)
            {
                return WalkEnd.MaxSteps;
            }

            var presses = screen.Presses();
            var untaken = presses.Where(p => !taken.Contains(p.Key)).ToList();
            var from = untaken.Count > 0 ? untaken : presses;
            var press = from[random.Next(from.Count)];
            taken.Add(press.Key);
            here++;

            var error = Do(play, screen, press);
            var entered = _entered.TakeAll();
            _steps[^1] = _steps[^1] with { Entered = entered };
            NoteWarnings(entered.LastOrDefault() ?? passage);
            if (error is not null)
            {
                return Fail(PlayFailureKind.Exception, entered.LastOrDefault() ?? passage, Describe(error));
            }

            screen.Refresh();
        }
    }

    private Exception? Do(Playthrough play, Screen screen, Press press)
    {
        var typed = "";
        switch (press.Kind)
        {
            case PressKind.Follow or PressKind.Accept:
                play.FillInputs();
                typed = Typed(play.Session, press);
                break;
            case PressKind.Open:
                screen.OpenPopup((RenderedPopup)press.Action);
                break;
            case PressKind.Close:
                screen.ClosePopup((RenderedPopup)press.Action);
                break;
        }

        var label = string.Join(' ', press.Label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        _steps.Add(new WalkStep(play.Session.CurrentRender.PassageId,
            $"{typed}{press.Kind.ToString().ToLowerInvariant()} \"{label}\" ({press.Action.Id})", []));
        return press.Kind is PressKind.Follow or PressKind.Accept ? play.Take(press.Action) : null;
    }

    // The inputs the press submits.
    private static string Typed(GameSession session, Press press)
    {
        var submitted = press.Action is RenderedPopup popup ? popup.Actions
            : session.CurrentRender.Actions.Concat(ActionsAround(session.CurrentRender.Actions, press.Action) ?? []);
        var values = submitted.OfType<RenderedInput>()
            .Select(i => $"{i.Var} = {Convert.ToString(session.ViewState.InputDrafts[i.Id], CultureInfo.InvariantCulture)}")
            .ToList();
        return values.Count == 0 ? "" : $"enter {string.Join(", ", values)}, ";
    }

    // The actions of the popup `action` is in, or null when it's on the page itself.
    private static IReadOnlyList<RenderedAction>? ActionsAround(IEnumerable<RenderedAction> actions, RenderedAction action) =>
        actions.OfType<RenderedPopup>()
            .Select(p => p.Actions.Contains(action, ReferenceEqualityComparer.Instance) ? p.Actions : ActionsAround(p.Actions, action))
            .FirstOrDefault(found => found is not null);

    private WalkEnd Fail(PlayFailureKind kind, string passage, string found)
    {
        _problems.Add(new WalkProblem(kind, passage, found, _steps.Count));
        return kind == PlayFailureKind.Exception ? WalkEnd.Exception : WalkEnd.DeadEnd;
    }

    private void NoteWarnings(string passage) =>
        _problems.AddRange(_warnings.TakeAll().Select(w => new WalkProblem(PlayFailureKind.Warning, passage, w, _steps.Count)));

    private static string Describe(Exception ex) => PlayerView.Error(ex, NameTranslation.None);
}

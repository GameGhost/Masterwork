using Masterwork.Authoring.Names;
using Masterwork.Authoring.Traces;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.PassageTests;

/// <summary>Plays one passage test in one locale, up to its first step that fails.</summary>
internal sealed class PassageTestRun
{
    /// <summary>The seed of every draw a test doesn't pin.</summary>
    private const long MasterSeed = 1;

    private const string GameOver = "app::gameover";

    private readonly PassageTest _test;
    private readonly LoadedModule _module;
    private readonly string _locale;
    private readonly TestValues _values;
    private readonly PinnedDraws _draws;
    private readonly UnsetKeyLog _unsetKeys = new();
    private readonly List<PassageTestFailure> _failures = [];

    // Popups that display by themselves close when accepted, though the render still holds them.
    private readonly HashSet<string> _closedPopups = new(StringComparer.Ordinal);

    private GameSession _session = null!;
    private string _step = "";
    private int _line;

    private PassageTestRun(PassageTest test, LoadedModule module, string locale)
    {
        _test = test;
        _module = module;
        _locale = locale;
        _values = new TestValues(module);
        _draws = new PinnedDraws(test.Draws, _values);
    }

    /// <summary>What failed: every failure of the first step that has one, or nothing when the test passes.</summary>
    public static IReadOnlyList<PassageTestFailure> Play(PassageTest test, LoadedModule module, string locale)
    {
        var run = new PassageTestRun(test, module, locale);
        run.Play();
        return run._failures;
    }

    private void Play()
    {
        At($"start ({_test.Start})", _test.Line, Start);
        for (var i = 0; i < _test.Steps.Count && _failures.Count == 0; i++)
        {
            var step = _test.Steps[i];
            At($"step {i + 1} ({Describe(step)})", step.Line, () => Take(step));
        }

        if (_failures.Count == 0)
        {
            foreach (var key in _draws.NeverDrawn)
            {
                At("draws", (int)key.Start.Line, () => Fail($"nothing drew with the pinned seed key '{key}'"));
            }
        }
    }

    // A module's own error can be of any type, as when a passage divides by zero, and is the test's finding.
    private void At(string step, int line, Action action)
    {
        _step = step;
        _line = line;
        try
        {
            action();
        }
        catch (TestValueException ex)
        {
            Fail(ex.Message);
        }
        catch (Exception ex)
        {
            Fail($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Fail(string found) => _failures.Add(new PassageTestFailure(_test.File, _line, _test.Name, _locale, _step, found));

    private void Start()
    {
        var variables = new Dictionary<string, StoryValue>(StringComparer.Ordinal);
        foreach (var (nameNode, value) in Entries(_test.Vars))
        {
            var name = nameNode.ToString();
            variables[name] = Naming(name, () => _values.Read(value, _values.Declared(name), _values.StartingValues[name]));
        }

        _session = new GameSession(_module, MasterSeed, variables, _test.Start, logger: _unsetKeys, draws: _draws);
        FailOnUnsetKeys();
    }

    private void Take(TestStep step)
    {
        switch (step)
        {
            case InputStep input:
                foreach (var (path, value) in _values.Leaves(input.Values))
                {
                    Fill(path, value);
                }

                break;
            case FollowStep follow:
                Act(follow.Link, a => a.Action is RenderedLink, a => _session.FollowLinkAsync(a.Action.Id));
                break;
            case AcceptStep accept:
                Act(accept.Popup, a => a.Action is RenderedPopup { Okay: not null }, a => _session.ClosePopupAsync(a.Action.Id, accept: true));
                break;
            case ExpectStep expect:
                Check(expect);
                break;
        }
    }

    // ── Actions ──────────────────────────────────────────────────────────────

    private void Fill(string path, YamlScalarNode value)
    {
        var shown = Actions().Select(a => a.Action).OfType<RenderedInput>().ToList();
        var inputs = shown.Where(i => i.Var == path).ToList();
        if (inputs.Count == 0)
        {
            Fail($"no input for {path} is shown; {Listed("inputs shown", shown.Select(i => i.Var))}");
            return;
        }

        var text = _values.Text(value);
        foreach (var input in inputs)
        {
            if (input.Options is { Count: > 0 } options && options.All(o => o.Value != text))
            {
                Fail($"{path}: '{text}' isn't one of its options: {string.Join(", ", options.Select(o => o.Value))}");
                return;
            }

            var isCheckbox = input.InputType == InputValueType.Boolean && input.Options is not { Count: > 0 };
            _session.UpdateInputDraft(input.Id, isCheckbox
                ? bool.TryParse(text, out var flag) ? flag : throw new TestValueException($"{path}: '{text}' isn't true or false")
                : text);
            if (!_session.IsInputValid(input))
            {
                Fail($"{path}: '{text}' isn't accepted{(input.InputType == InputValueType.Number ? $"; it takes a whole number{Range(input)}" : "")}");
                return;
            }
        }
    }

    private void Act(TestReference reference, Func<Offered, bool> canTake, Func<Offered, Task<PassageRenderResult>> take)
    {
        var matches = Actions().Where(a => canTake(a) && IsNamed(a, reference)).ToList();
        if (matches.Count != 1)
        {
            Fail($"{(matches.Count == 0 ? "not offered" : $"{matches.Count} match; tell them apart with target: or with:")}; {OfferedNow()}");
            return;
        }

        var match = matches[0];
        KeepChosenOptions();

        // The app disables the button until these are filled.
        var required = match.Action is RenderedPopup accepted
            ? accepted.Actions
            : _session.CurrentRender.Actions.Concat(match.Popup?.Actions ?? []);
        var unfilled = required.OfType<RenderedInput>().Where(i => !_session.IsInputValid(i)).Select(i => i.Var).ToList();
        if (unfilled.Count > 0)
        {
            Fail($"can't be taken until its inputs are filled: {string.Join(", ", unfilled)}");
            return;
        }

        var render = _session.CurrentRender;
        take(match).GetAwaiter().GetResult();
        if (!ReferenceEquals(render, _session.CurrentRender))
        {
            _closedPopups.Clear();
        }
        else if (match.Action is RenderedPopup { AutoDisplay: true })
        {
            _closedPopups.Add(match.Action.Id);
        }

        FailOnUnsetKeys();
    }

    // As the app does, an input with options starts on the one its variable already holds.
    private void KeepChosenOptions()
    {
        foreach (var input in Actions().Select(a => a.Action).OfType<RenderedInput>())
        {
            if (input.Options is { Count: > 0 } options && !_session.IsInputValid(input) &&
                input.Path.ReadFrom(_session.Current.Variables) is { } value && options.FirstOrDefault(o => o.Value == value.AsString()) is { } chosen)
            {
                _session.UpdateInputDraft(input.Id, chosen.Value);
            }
        }
    }

    private void FailOnUnsetKeys()
    {
        foreach (var warning in _unsetKeys.TakeAll())
        {
            Fail(warning);
        }
    }

    // ── Expectations ─────────────────────────────────────────────────────────

    private void Check(ExpectStep expect)
    {
        var passage = _session.IsGameOverRequested ? GameOver : _session.CurrentRender.PassageId;
        if (expect.Passage is { } expected && expected != passage)
        {
            Fail($"passage: expected {expected}, found {passage}");
        }

        var variables = _session.Variables;
        foreach (var (nameNode, value) in Entries(expect.Vars))
        {
            var name = nameNode.ToString();
            Each(() => Naming(name, () =>
            {
                var type = _values.Declared(name);
                var actual = variables[name];
                if (!_values.Matches(value, type, actual))
                {
                    Fail($"{name}: expected {Shown(_values.Read(value, type, actual))}, found {Shown(actual)}");
                }

                return actual;
            }));
        }

        var texts = Texts(_session.CurrentRender).Where(t => t.Length > 0).ToList();
        foreach (var reference in expect.Shows)
        {
            Each(() =>
            {
                var text = Expand(reference);
                if (!texts.Any(t => t.Contains(text, StringComparison.Ordinal)))
                {
                    Fail($"{reference} isn't shown: \"{text}\"; shown now:{string.Concat(texts.Select(t => $"\n    \"{t}\""))}");
                }
            });
        }

        foreach (var reference in expect.Hides)
        {
            Each(() =>
            {
                var text = Expand(reference);
                if (texts.FirstOrDefault(t => t.Contains(text, StringComparison.Ordinal)) is { } found)
                {
                    Fail($"{reference} is shown: \"{found}\"");
                }
            });
        }

        foreach (var reference in expect.Offers)
        {
            Each(() =>
            {
                if (!Offers().Any(a => IsNamed(a, reference)))
                {
                    Fail($"{reference} isn't offered; {OfferedNow()}");
                }
            });
        }

        // The test's own texts can read a map by a role nobody holds, which says nothing about the module.
        _unsetKeys.TakeAll();
    }

    // One expectation that can't be read doesn't hide the others.
    private void Each(Action check)
    {
        try
        {
            check();
        }
        catch (TestValueException ex)
        {
            Fail(ex.Message);
        }
    }

    private string Expand(TestReference reference)
    {
        var lets = _session.PassageLets.ToDictionary(StringComparer.Ordinal);
        foreach (var (name, value) in Entries(reference.With))
        {
            lets[name.ToString()] = _values.Read(value, type: null, over: null);
        }

        var text = Expand(reference.Key!, lets);
        return text.Trim().Length > 0 ? text : throw new TestValueException($"{reference} is blank here, so whether it's shown can't be told");
    }

    private string Expand(string key, IReadOnlyDictionary<string, StoryValue> lets)
    {
        var template = _values.Restext(key);
        try
        {
            return _session.ExpandTemplate(template, lets);
        }
        catch (Exception ex) when (ex is StoryEvalException or ExprParseException or ArithmeticException)
        {
            throw new TestValueException($"{key} can't be expanded here: {ex.Message}. Give the value of a let or loop variable it reads in with:");
        }
    }

    // ── What the render holds ────────────────────────────────────────────────

    /// <summary>An action the player can reach now.</summary>
    /// <param name="Action">The action.</param>
    /// <param name="Popup">The popup it's in, if any.</param>
    /// <param name="Lets">The variables in scope where it was rendered, those around its popup included.</param>
    private sealed record Offered(RenderedAction Action, RenderedPopup? Popup, IReadOnlyDictionary<string, StoryValue> Lets);

    private List<Offered> Actions()
    {
        var found = new List<Offered>();
        if (!_session.IsGameOverRequested)
        {
            Collect(_session.CurrentRender.Actions, null, new Dictionary<string, StoryValue>());
        }

        return found;

        void Collect(IEnumerable<RenderedAction> actions, RenderedPopup? popup, IReadOnlyDictionary<string, StoryValue> outer)
        {
            foreach (var action in actions.Where(a => !_closedPopups.Contains(a.Id)))
            {
                var lets = outer.ToDictionary(StringComparer.Ordinal);
                foreach (var (name, value) in action.Lets)
                {
                    lets[name] = value;
                }

                found.Add(new Offered(action, popup, lets));
                if (action is RenderedPopup inner)
                {
                    Collect(inner.Actions, inner, lets);
                }
            }
        }
    }

    // A link that goes nowhere and does nothing isn't offered, and neither is a popup with nothing to press.
    private IEnumerable<Offered> Offers() => Actions().Where(a => a.Action switch
    {
        RenderedLink link => link.Target is not null || link.OnClickRaw.Count > 0,
        RenderedPopup popup => popup.Label is not null || popup.Okay is not null,
        _ => false,
    });

    private bool IsNamed(Offered offered, TestReference reference)
    {
        var (_, label, target) = Naming(offered.Action);
        var keys = KeysOf(offered.Action);
        return (reference.Target is null || reference.Target == target) &&
            (reference.Key is null || (keys.Contains(reference.Key) && (keys.Count == 1 || label.Contains(Expand(reference.Key, offered.Lets), StringComparison.Ordinal)))) &&
            Entries(reference.With).All(w => offered.Lets.TryGetValue(w.Key.ToString(), out var value) && _values.Matches(w.Value, type: null, value));
    }

    // A label as the passage writes it, as shown, and where the action goes. A popup that displays by
    // itself has no label, so it goes by its okay.
    private static (string? Source, string Label, string? Target) Naming(RenderedAction action) => action switch
    {
        RenderedLink { Source: LinkNode node } link => (node.LabelSource, link.Label, link.Target),
        RenderedPopup { Source: PopupNode node } popup => (node.LabelSource ?? node.OkaySource, popup.Label ?? popup.Okay ?? "", popup.Target),
        _ => (null, "", null),
    };

    // A label can choose between several keys.
    private static List<string> KeysOf(RenderedAction action) =>
        ModuleScanner.RestextReference().Matches(Naming(action).Source ?? "").Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    private string OfferedNow()
    {
        var offers = Offers().Select(a => (Offered: a, Name: Describe(a.Action))).ToList();
        return Listed("offered now", offers.Select(o => offers.Count(other => other.Name == o.Name) > 1 && o.Offered.Lets.Count > 0
            ? $"{o.Name} with {string.Join(", ", o.Offered.Lets.Select(l => $"{l.Key}: {Shown(l.Value)}"))}"
            : o.Name));

        static string Describe(RenderedAction action)
        {
            var (_, label, target) = Naming(action);
            var keys = KeysOf(action);
            var kind = action is RenderedPopup popup ? popup.Okay is null ? "popup without an okay, " : "popup " : "";
            return $"{kind}{(keys.Count > 0 ? string.Join("/", keys) : $"\"{label}\"")}{(target is null ? "" : $" -> {target}")}";
        }
    }

    private IEnumerable<string> Texts(PassageRenderResult render) =>
        new[] { render.Title, render.Subtitle, render.LocationName }.OfType<string>()
            .Concat(render.Nodes.SelectMany(Texts))
            .Concat(Texts(render.Chrome));

    private IEnumerable<string> Texts(RenderedLayoutChrome chrome) =>
        new[] { chrome.Header, chrome.BeforeContent, chrome.AfterContent, chrome.Footer }.SelectMany(region => region.SelectMany(Texts));

    private IEnumerable<string> Texts(RenderedNode node) => node switch
    {
        RenderedText text => [text.Value],
        RenderedSection section => section.Content.SelectMany(Texts).Prepend(section.Title ?? ""),
        RenderedImage image => [image.Title ?? ""],
        RenderedAudioTrack track => [track.Title ?? ""],
        RenderedLink link => [link.Label],
        RenderedInput input => (input.Options ?? []).Select(o => o.Label).Prepend(input.Label),
        RenderedPopup popup when _closedPopups.Contains(popup.Id) => [],
        RenderedPopup popup => new[] { popup.Label, popup.Okay, popup.Cancel }.OfType<string>()
            .Concat(popup.Header.SelectMany(Texts))
            .Concat(popup.Content.SelectMany(Texts))
            .Concat(Texts(popup.Chrome)),
        _ => [],
    };

    // ── Words ────────────────────────────────────────────────────────────────

    private static string Describe(TestStep step) => step switch
    {
        InputStep input => $"input {string.Join(", ", input.Values.Children.Keys)}",
        FollowStep follow => $"follow {follow.Link}",
        AcceptStep accept => $"accept {accept.Popup}",
        _ => "expect",
    };

    private static string Range(RenderedInput input) => (input.Min, input.Max) switch
    {
        ({ } min, { } max) => $" from {min} to {max}",
        ({ } min, null) => $" of {min} or more",
        (null, { } max) => $" of {max} or less",
        _ => "",
    };

    private static string Listed(string what, IEnumerable<string> items)
    {
        var list = items.ToList();
        return $"{what}: {(list.Count == 0 ? "none" : string.Join(", ", list))}";
    }

    private static string Shown(StoryValue value) => PlayerView.Value(value, null, NameTranslation.None);

    private static IEnumerable<KeyValuePair<YamlNode, YamlNode>> Entries(YamlMappingNode? map) =>
        map?.Children ?? Enumerable.Empty<KeyValuePair<YamlNode, YamlNode>>();

    private static StoryValue Naming(string variable, Func<StoryValue> read)
    {
        try
        {
            return read();
        }
        catch (TestValueException ex) when (!ex.Message.StartsWith(variable, StringComparison.Ordinal))
        {
            throw new TestValueException($"{variable}: {ex.Message}");
        }
    }

    /// <summary>Keeps the engine's warnings about a map read with an unset key, and drops everything else it logs.</summary>
    private sealed class UnsetKeyLog : ILogger<GameSession>
    {
        private readonly List<string> _warnings = [];

        public List<string> TakeAll()
        {
            var warnings = _warnings.Distinct(StringComparer.Ordinal).ToList();
            _warnings.Clear();
            return warnings;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (eventId == ExpressionEvaluator.UnsetMapKey)
            {
                _warnings.Add(formatter(state, exception));
            }
        }
    }
}

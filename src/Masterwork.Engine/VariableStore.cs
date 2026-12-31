using Masterwork.ModuleFormat;
using Masterwork.Engine.Expressions;
using Masterwork.Engine.Session;

namespace Masterwork.Engine;

/// <summary>
/// Two-tier variable storage: session variables (persistent, saved in timeline snapshots) and let
/// variables (passage-scoped, cleared before each render). Implements <see cref="IStoryEvalContext"/>
/// directly so it can be handed straight to <see cref="ExpressionEvaluator"/>.
/// </summary>
public sealed class VariableStore : IStoryEvalContext
{
    private readonly Dictionary<string, StoryValue> _session = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StoryValue> _let = new(StringComparer.Ordinal);
    private readonly SessionPrng _prng;
    private readonly IExpressionEvaluator _evaluator;
    private readonly IReadOnlyDictionary<string, TextMapDef> _textMaps;

    // Session state as of Clone() — only set on a clone (a sandbox), never on a "real" store. Lets
    // CommitChangesTo find what THIS sandbox itself changed, as opposed to what the live store may
    // have picked up independently after the clone point — see that method's own remarks.
    private IReadOnlyDictionary<string, StoryValue>? _cloneBaseline;

    // Session state as of this sandbox's last commit. A popup that stays on its passage can be accepted
    // again, and an answer changed back to the baseline's value is still a change from the last one.
    private IReadOnlyDictionary<string, StoryValue>? _lastCommit;

    /// <summary>Creates a store with session variables initialized from the manifest's declared defaults.</summary>
    /// <param name="manifest">Variable declarations used to seed session defaults.</param>
    /// <param name="prng">Seeded PRNG backing <see cref="RandBetween"/>/<see cref="Shuffled"/>.</param>
    /// <param name="evaluator">Evaluator used by <see cref="ExpandTemplate"/>. Defaults to a new <see cref="ExpressionEvaluator"/> if omitted.</param>
    /// <param name="textMaps">The module's text maps, which expressions read beside the variables. They're never part of the session state.</param>
    public VariableStore(IReadOnlyDictionary<string, VarDef> manifest, SessionPrng prng, IExpressionEvaluator? evaluator = null,
        IReadOnlyDictionary<string, TextMapDef>? textMaps = null)
    {
        _prng = prng;
        _evaluator = evaluator ?? new ExpressionEvaluator();
        _textMaps = textMaps ?? new Dictionary<string, TextMapDef>();
        foreach (var (name, def) in manifest)
        {
            _session[name] = StartingValues.Default(def);
        }
    }

    /// <inheritdoc/>
    public StoryValue GetVariable(string name)
    {
        if (_let.TryGetValue(name, out var letVal))
        {
            return letVal;
        }

        return GetSessionVariable(name);
    }

    /// <inheritdoc/>
    public StoryValue GetSessionVariable(string name)
    {
        if (_session.TryGetValue(name, out var value))
        {
            return value;
        }

        throw new StoryEvalException(_textMaps.ContainsKey(name)
            ? $"'{name}' is a text map, which is read with a key in double brackets: {name}[[key]]"
            : $"Unknown variable '{name}'");
    }

    /// <inheritdoc/>
    public TextMapDef? FindTextMap(string name) => _textMaps.GetValueOrDefault(name);

    /// <summary>Sets a persistent session variable.</summary>
    public void SetSessionVariable(string name, StoryValue value) => _session[name] = value;

    /// <summary>Writes one field, item or entry of a session variable, or the whole variable.</summary>
    /// <exception cref="StoryEvalException">The path names nothing that exists; the message holds the path.</exception>
    public void Write(VariablePath path, StoryValue value)
    {
        RequireNotTextMap(path.Variable);
        _session[path.Variable] = path.WriteTo(_session.GetValueOrDefault(path.Variable), value);
    }

    /// <summary>Checks that <paramref name="path"/> can be written, for reporting a wrong path before anything else about the write fails.</summary>
    /// <exception cref="StoryEvalException">The path names nothing that exists; the message holds the path.</exception>
    public void RequireExists(VariablePath path)
    {
        RequireNotTextMap(path.Variable);
        path.RequireExists(_session.GetValueOrDefault(path.Variable));
    }

    private void RequireNotTextMap(string name)
    {
        if (_textMaps.ContainsKey(name))
        {
            throw new StoryEvalException($"'{name}' is a text map, so nothing can be assigned to it");
        }
    }

    /// <summary>Sets a passage-scoped let variable.</summary>
    public void SetLetVariable(string name, StoryValue value) => _let[name] = value;

    /// <summary>Copy of the let variables set so far.</summary>
    public IReadOnlyDictionary<string, StoryValue> LetSnapshot() => new Dictionary<string, StoryValue>(_let, StringComparer.Ordinal);

    /// <summary>Replaces all let variables with a prior <see cref="LetSnapshot"/> capture.</summary>
    public void RestoreLets(IReadOnlyDictionary<string, StoryValue> lets)
    {
        _let.Clear();
        foreach (var (name, value) in lets)
        {
            _let[name] = value;
        }
    }

    /// <summary>Clears all let variables, e.g. before rendering a new passage.</summary>
    public void ClearLetScope() => _let.Clear();

    /// <inheritdoc/>
    public long RandBetween(long min, long max, string seedKey) => _prng.RandBetween(min, max, seedKey);

    /// <inheritdoc/>
    public IReadOnlyList<StoryValue> Shuffled(IReadOnlyList<StoryValue> items, string seedKey) => _prng.Shuffled(items, seedKey);

    /// <summary>Full point-in-time copy of session state, for timeline snapshots.</summary>
    public IReadOnlyDictionary<string, StoryValue> SessionSnapshot() => new Dictionary<string, StoryValue>(_session, StringComparer.Ordinal);

    /// <summary>Replaces all session state with a prior <see cref="SessionSnapshot"/> capture.</summary>
    public void RestoreSession(IReadOnlyDictionary<string, StoryValue> snapshot)
    {
        _session.Clear();
        foreach (var (k, v) in snapshot)
        {
            _session[k] = v;
        }
    }

    /// <summary>
    /// Creates a sandbox copy sharing the same PRNG (so seed-key occurrence counters keep
    /// advancing) but with independent session/let state — used for the popup transaction model,
    /// where content evaluation must stay pending until the popup is closed. The copy starts with the
    /// let variables set so far, so popup content reads the passage's own and an enclosing loop's; one
    /// set in the copy stays there, since <see cref="CommitChangesTo"/> commits session variables only.
    /// </summary>
    /// <remarks>
    /// A nested popup (a <c>popup</c> node inside another popup's own <c>content:</c> — see
    /// <c>docs/mws-format-latest.md</c> §6's nested-popup example) clones from its PARENT sandbox,
    /// not the live store directly, so <c>this</c> may itself already be a clone. The tracking
    /// baseline propagates from the OUTERMOST ancestor (<c>_cloneBaseline ?? currentState</c>) —
    /// NOT reset to `this` sandbox's own current state — so <see cref="CommitChangesTo"/> on the
    /// innermost sandbox still detects a change an ANCESTOR sandbox made before the nested clone
    /// point as a real change relative to the true live store, not something already "baked in"
    /// and therefore invisible to a same-level diff. Real occurrence: A Time of War's RumorD2 —
    /// `assign rumor2 = "visited"` sits in the OUTER (`layout: reveal`) popup's own content, ahead
    /// of a nested `layout: setup` popup that is the player's only way to actually leave (the
    /// outer has no `okay` of its own, per the nested-popup pattern). Accepting only the INNER
    /// popup used to never write `rumor2` back to the live store at all — its own baseline, cloned
    /// from the outer sandbox's state AFTER that assign already ran, had "visited" baked in from
    /// the start, so the inner sandbox's own before/after diff saw no change to commit. `rumor2`
    /// never left the abandoned outer sandbox, so the once-per-game rumor kept reappearing forever.
    /// RestoreSession still seeds the clone's WORKING data from `this` (the immediate parent), so
    /// an in-progress ancestor mutation stays visible to the nested popup's own rendering — only
    /// the baseline used for the eventual commit diff changes.
    /// </remarks>
    public VariableStore Clone()
    {
        var clone = new VariableStore(new Dictionary<string, VarDef>(), _prng, _evaluator, _textMaps);
        var currentState = SessionSnapshot();
        clone.RestoreSession(currentState);
        clone.RestoreLets(_let);
        clone._cloneBaseline = _cloneBaseline ?? currentState;
        return clone;
    }

    /// <summary>
    /// Applies only the session variables THIS sandbox itself changed (relative to its own
    /// <see cref="Clone"/>-time baseline) onto <paramref name="live"/> — an overlay, not
    /// <see cref="RestoreSession"/>'s wholesale replace. Matters because a popup's content is
    /// rendered against this sandbox partway through rendering the REST of its own passage (see
    /// <see cref="Rendering.PassageRenderer.RenderPopup"/>) — any top-level <c>assign</c>/<c>let</c>
    /// sibling positioned AFTER that popup node in the same passage's own node list runs directly
    /// against the LIVE store, not this sandbox, and keeps running regardless of whether/when the
    /// player ever accepts the popup. A wholesale <see cref="RestoreSession"/> at accept-time would
    /// silently discard that later sibling's effect, since this sandbox's own snapshot was taken
    /// BEFORE it ran and has no idea it happened — confirmed via a real save file where
    /// AdvancedWeaponryIntro's trailing `sepinc1`/`sepinc2`/... assigns (after its own setup popup)
    /// were wiped the moment that popup's Close was clicked, even though they'd already run against
    /// the live store during the SAME render, well before the popup was ever shown to the player.
    /// Records, maps and arrays of records are merged the same way inside (see <see cref="ValueMerge"/>), so
    /// one player's popup can't overwrite the field or entry another player's has just written.
    /// </summary>
    /// <exception cref="InvalidOperationException"><c>this</c> was not created via <see cref="Clone"/>.</exception>
    public void CommitChangesTo(VariableStore live)
    {
        if (_cloneBaseline is null)
        {
            throw new InvalidOperationException($"{nameof(CommitChangesTo)} can only be called on a store created via {nameof(Clone)}.");
        }

        foreach (var (key, value) in _session)
        {
            if (_cloneBaseline.TryGetValue(key, out var baselineValue) && live._session.TryGetValue(key, out var liveValue))
            {
                var merged = ValueMerge.Merge(baselineValue, value, liveValue);
                live.SetSessionVariable(key, _lastCommit?.TryGetValue(key, out var committed) is true ? ValueMerge.Merge(committed, value, merged) : merged);
            }
            else
            {
                live.SetSessionVariable(key, value);
            }
        }

        _lastCommit = SessionSnapshot();
    }

    /// <summary>
    /// Resolves <c>{varName}</c>, <c>{var.property}</c>, <c>{arr[N]}</c>, <c>{arr[^1]}</c> via the
    /// expression evaluator. <c>{icon:slug}</c> references are passed through unchanged for the
    /// App to render. Delegates to <see cref="IExpressionEvaluator.ExpandTemplate"/> — the same
    /// logic also backs quoted string literals inside expressions (see
    /// <c>Expr.StringLiteral</c>'s evaluation), so display-text templates and expr-context
    /// template strings share one implementation.
    /// </summary>
    public string ExpandTemplate(string template) => _evaluator.ExpandTemplate(template, this);
}

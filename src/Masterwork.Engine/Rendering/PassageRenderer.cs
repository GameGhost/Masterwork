using Masterwork.ModuleFormat;
using Masterwork.Engine.Expressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Masterwork.Engine.Rendering;

/// <summary>
/// <inheritdoc cref="IPassageRenderer"/> Popup content is rendered eagerly, alongside the rest of
/// the passage, against a private sandbox clone of the store (see <see cref="RenderedPopup"/>'s
/// remarks) — <see cref="RenderNodeList"/> is the entry point used for that, and for
/// <c>include_passage</c>.
/// </summary>
public sealed class PassageRenderer : IPassageRenderer
{
    private readonly IExpressionEvaluator _evaluator;
    private readonly ILogger<PassageRenderer> _logger;

    /// <summary>Creates a renderer wired to the default <see cref="ExpressionEvaluator"/>, discarding log output.</summary>
    public PassageRenderer() : this(new ExpressionEvaluator(), NullLogger<PassageRenderer>.Instance)
    {
    }

    /// <summary>Creates a renderer with an explicit evaluator dependency, e.g. for testing with mocks.</summary>
    public PassageRenderer(IExpressionEvaluator evaluator, ILogger<PassageRenderer>? logger = null)
    {
        _evaluator = evaluator;
        _logger = logger ?? NullLogger<PassageRenderer>.Instance;
    }

    /// <inheritdoc/>
    public PassageRenderResult Render(
        MwsPassageDoc passage, VariableStore store, LoadedModule module, IReadOnlySet<string> visitedPassageIds)
    {
        _logger.LogDebug("Rendering passage '{PassageId}'", passage.PassageId);

        if (passage.CheckProgress is not null && !visitedPassageIds.Contains(passage.CheckProgress))
        {
            throw new CheckProgressViolationException(passage.PassageId, passage.CheckProgress);
        }

        var ctx = new RenderContext(store, module);
        var nodes = RenderNodes(passage.Nodes, ctx);
        var chrome = RenderChrome(passage.Layout, store, module, actionIdPrefix: $"{passage.PassageId}_chrome_", ctx.Actions);

        return new PassageRenderResult(
            PassageId: passage.PassageId,
            Layout: passage.Layout,
            Title: ExpandOrNull(passage.Title, ctx.Store),
            Subtitle: ExpandOrNull(passage.Subtitle, ctx.Store),
            LocationName: passage.Location?.Name,
            LocationIcon: passage.Location?.Icon,
            Nodes: nodes,
            Actions: ctx.Actions,
            Checkpoints: ctx.Checkpoints,
            PendingGoto: ctx.PendingGoto,
            Chrome: chrome)
        {
            Music = ResolveAudioField(passage.Audio?.Music, ctx.Store),
            OnDisplaySound = ResolveAudioField(passage.Audio?.OnDisplay, ctx.Store),
            OnDisplaySoundDelayMs = passage.Audio?.OnDisplayDelayMs,
        };
    }

    // Renders a module's layout chrome (see LayoutChromeDoc) for `layout`, against `store` — the
    // live store for a passage, or a popup's sandbox clone for a popup — through the exact same
    // RenderNodeList entry point already used for popup header/content, so chrome nodes get full
    // conditional/switch/expression support with zero new rendering primitives. Actions found within
    // are appended to `actionsSink` (the caller decides where chrome actions should live: the
    // passage's own top-level Actions, or a popup's own Actions, gated behind that popup being
    // open — see RenderPopup). Absent from the module's LayoutChrome table (the common case for most
    // layouts) is not an error — just four empty regions.
    private RenderedLayoutChrome RenderChrome(
        string layout, VariableStore store, LoadedModule module, string actionIdPrefix, List<RenderedAction> actionsSink)
    {
        if (!module.LayoutChrome.TryGetValue(layout, out var chrome))
        {
            return RenderedLayoutChrome.Empty;
        }

        var header = RenderNodeList(chrome.Header, store, module, $"{actionIdPrefix}header_");
        var footer = RenderNodeList(chrome.Footer, store, module, $"{actionIdPrefix}footer_");
        var before = RenderNodeList(chrome.BeforeContent, store, module, $"{actionIdPrefix}before_");
        var after = RenderNodeList(chrome.AfterContent, store, module, $"{actionIdPrefix}after_");

        actionsSink.AddRange(header.Actions);
        actionsSink.AddRange(footer.Actions);
        actionsSink.AddRange(before.Actions);
        actionsSink.AddRange(after.Actions);

        return new RenderedLayoutChrome(header.Nodes, footer.Nodes, before.Nodes, after.Nodes)
        {
            Audio = chrome.Audio is null ? null : new RenderedLayoutAudio
            {
                OnDisplay = ResolveAudioField(chrome.Audio.OnDisplay, store),
                OnDisplayDelayMs = chrome.Audio.OnDisplayDelayMs,
                Open = ResolveAudioField(chrome.Audio.Open, store),
                OpenDelayMs = chrome.Audio.OpenDelayMs,
                Close = ResolveAudioField(chrome.Audio.Close, store),
                CloseDelayMs = chrome.Audio.CloseDelayMs,
            },
        };
    }

    /// <inheritdoc/>
    public NodeListRenderResult RenderNodeList(IReadOnlyList<Node> nodes, VariableStore store, LoadedModule module, string actionIdPrefix = "")
    {
        var ctx = new RenderContext(store, module, actionIdPrefix);
        var rendered = RenderNodes(nodes, ctx);
        return new NodeListRenderResult(rendered, ctx.Actions, ctx.PendingGoto, ctx.PendingGotoLabel, ctx.PendingGotoStateAffecting);
    }

    private sealed class RenderContext(VariableStore store, LoadedModule module, string actionIdPrefix = "")
    {
        public VariableStore Store { get; } = store;
        public LoadedModule Module { get; } = module;
        public List<RenderedAction> Actions { get; } = [];
        public List<RenderedCheckpoint> Checkpoints { get; } = [];
        public string? PendingGoto { get; set; }
        public string? PendingGotoLabel { get; set; }
        public bool? PendingGotoStateAffecting { get; set; }

        private int _actionCounter;
        public string NextActionId(string prefix) => $"{actionIdPrefix}{prefix}_{_actionCounter++}";
    }

    private List<RenderedNode> RenderNodes(IReadOnlyList<Node> nodes, RenderContext ctx)
    {
        var output = new List<RenderedNode>();
        foreach (var node in nodes)
        {
            RenderNode(node, ctx, output);
            if (ctx.PendingGoto is not null)
            {
                break;
            }
        }
        return output;
    }

    private void RenderNode(Node node, RenderContext ctx, List<RenderedNode> output)
    {
        switch (node)
        {
            case TextNode t:
                output.Add(new RenderedText(ctx.Store.ExpandTemplate(t.Value), t.Align) { Style = t.Style });
                break;
            case BreakNode b:
                output.Add(new RenderedBreak { Style = b.Style });
                break;
            case ImageNode img:
                output.Add(new RenderedImage(img.Asset, img.Size, img.Align) { Title = ExpandOrNull(img.Title, ctx.Store), Style = img.Style });
                break;
            case SectionNode s:
                output.Add(new RenderedSection(ExpandOrNull(s.Title, ctx.Store), s.Collapsed, RenderNodes(s.Content, ctx)) { Style = s.Style });
                break;
            case LetNode let:
                ctx.Store.SetLetVariable(let.Var, _evaluator.Evaluate(let.Expr, ctx.Store));
                break;
            case AssignNode assign:
                var path = _evaluator.ResolvePath(assign.Var, ctx.Store);
                // Checked first, because an expression that reads the same path would fail without naming it.
                ctx.Store.RequireExists(path);
                ctx.Store.Write(path, _evaluator.Evaluate(assign.Expr, ctx.Store));
                break;
            case LinkNode link:
                RenderLink(link, ctx, output);
                break;
            case PopupNode popup:
                RenderPopup(popup, ctx, output);
                break;
            case InputNode input:
                RenderInput(input, ctx, output);
                break;
            case GotoNode go:
                ctx.PendingGoto = ResolveTargetNow(go.Target, ctx);
                ctx.PendingGotoLabel = ExpandOrNull(go.SnapshotLabel, ctx.Store);
                ctx.PendingGotoStateAffecting = go.StateAffecting;
                break;
            case IncludePassageNode inc:
                var targetId = ResolveTargetNow(inc.Target, ctx);
                if (ctx.Module.Passages.TryGetValue(targetId, out var includedPassage))
                {
                    output.AddRange(RenderNodes(includedPassage.Nodes, ctx));
                }
                else
                {
                    _logger.LogWarning("include_passage target '{TargetId}' does not exist; nothing was inlined", targetId);
                }

                break;
            case ConditionalNode cond:
                var condBranch = SelectConditionalBranch(cond, ctx.Store);
                if (condBranch is not null)
                {
                    output.AddRange(RenderNodes(condBranch, ctx));
                }

                break;
            case SwitchNode sw:
                var switchCase = SelectSwitchCase(sw, ctx.Store);
                if (switchCase is not null)
                {
                    output.AddRange(RenderNodes(switchCase, ctx));
                }

                break;
            case ForEachNode fe:
                RenderForEach(fe, ctx, output);
                break;
            case CheckpointNode cp:
                ctx.Checkpoints.Add(new RenderedCheckpoint(cp.Id, cp.Display, cp.Diagnostic));
                break;
            case RecordNode rec:
                // Achievement triggers are deferred to Phase 3; no-op at runtime.
                _logger.LogDebug("Skipping 'record' node (achievement triggers deferred to Phase 3): {Id}", rec.Id);
                break;
            case AudioTrackNode track:
                output.Add(new RenderedAudioTrack(ResolveAudioField(track.Asset, ctx.Store)!)
                {
                    Style = track.Style,
                    Title = ExpandOrNull(track.Title, ctx.Store),
                    Autoplay = track.Autoplay,
                    AutoplayDelayMs = track.AutoplayDelayMs,
                    BgmBehavior = track.BgmBehavior,
                });
                break;
        }
    }

    private void RenderLink(LinkNode link, RenderContext ctx, List<RenderedNode> output)
    {
        var rendered = new RenderedLink
        {
            Id = ctx.NextActionId("link"),
            Source = link,
            Lets = ctx.Store.LetSnapshot(),
            Style = link.Style,
            Label = ctx.Store.ExpandTemplate(link.Label),
            Target = link.Target,
            StateAffecting = link.StateAffecting,
            SnapshotLabel = ExpandOrNull(link.SnapshotLabel, ctx.Store),
            OnClickRaw = link.OnClick,
            ClickSfx = ResolveAudioField(link.Audio?.Click, ctx.Store),
            ClickSfxDelayMs = link.Audio?.ClickDelayMs,
        };
        output.Add(rendered);
        ctx.Actions.Add(rendered);
    }

    private void RenderPopup(PopupNode popup, RenderContext ctx, List<RenderedNode> output)
    {
        // Rendered eagerly (not deferred until the popup opens) against a sandboxed clone, so
        // showing/hiding the popup is a pure UI concern — see RenderedPopup's remarks. The sandbox
        // isn't merged into the live store until GameSession.ClosePopupAsync commits it on Accept.
        var id = ctx.NextActionId("popup");
        var sandbox = ctx.Store.Clone();
        var headerResult = RenderNodeList(popup.Header, sandbox, ctx.Module, actionIdPrefix: $"{id}_header_");
        var contentResult = RenderNodeList(popup.Content, sandbox, ctx.Module, actionIdPrefix: $"{id}_");
        var popupActions = new List<RenderedAction>([.. headerResult.Actions, .. contentResult.Actions]);
        var chrome = popup.Layout is null
            ? RenderedLayoutChrome.Empty
            : RenderChrome(popup.Layout, sandbox, ctx.Module, actionIdPrefix: $"{id}_chrome_", popupActions);

        var rendered = new RenderedPopup
        {
            Id = id,
            Source = popup,
            Lets = ctx.Store.LetSnapshot(),
            Style = popup.Style,
            Label = ExpandOrNull(popup.Label, ctx.Store),
            Layout = popup.Layout,
            AutoDisplay = popup.Label is null,
            Header = headerResult.Nodes,
            Content = contentResult.Nodes,
            Actions = popupActions,
            Chrome = chrome,
            Sandbox = sandbox,
            Okay = ExpandOrNull(popup.Okay, ctx.Store),
            Cancel = ExpandOrNull(popup.Cancel, ctx.Store),
            OnCloseRaw = popup.OnClose,
            Target = popup.Target,
            StateAffecting = popup.StateAffecting,
            SnapshotLabel = ExpandOrNull(popup.SnapshotLabel, ctx.Store),
            Audio = popup.Audio is null ? null : new RenderedPopupAudio
            {
                Music = ResolveAudioField(popup.Audio.Music, ctx.Store),
                Open = ResolveAudioField(popup.Audio.Open, ctx.Store),
                OpenDelayMs = popup.Audio.OpenDelayMs,
                Okay = ResolveAudioField(popup.Audio.Okay, ctx.Store),
                OkayDelayMs = popup.Audio.OkayDelayMs,
                Cancel = ResolveAudioField(popup.Audio.Cancel, ctx.Store),
                CancelDelayMs = popup.Audio.CancelDelayMs,
            },
        };
        output.Add(rendered);
        ctx.Actions.Add(rendered);
    }

    private void RenderInput(InputNode input, RenderContext ctx, List<RenderedNode> output)
    {
        var path = _evaluator.ResolvePath(input.Var, ctx.Store);
        var rendered = new RenderedInput
        {
            Id = ctx.NextActionId("input"),
            Source = input,
            Lets = ctx.Store.LetSnapshot(),
            Style = input.Style,
            Label = input.Label is null ? "" : ctx.Store.ExpandTemplate(input.Label),
            Path = path,
            InputType = ResolveInputType(path, ctx),
            Min = input.Min,
            Max = input.Max,
            Options = input.Options?.Select(o => new RenderedInputOption
            {
                Value = ctx.Store.ExpandTemplate(o.Value),
                Label = ctx.Store.ExpandTemplate(o.Label),
            }).ToList(),
        };
        output.Add(rendered);
        ctx.Actions.Add(rendered);
    }

    // input's value type has no YAML field of its own — it's derived from the declared type of what
    // its path names, since the two must agree anyway (there's nowhere else a mismatch could come
    // from). A variable or field that isn't declared falls back to String rather than a hard load
    // error, matching this codebase's general warn-and-degrade-gracefully pattern.
    private InputValueType ResolveInputType(VariablePath path, RenderContext ctx)
    {
        if (path.DeclaredType(ctx.Module.Variables) is not { } type)
        {
            _logger.LogWarning("input node binds to undeclared variable or field '{Path}'; defaulting to string input", path);
            return InputValueType.String;
        }

        return type.VarType switch
        {
            VarKind.Integer => InputValueType.Number,
            VarKind.Boolean => InputValueType.Boolean,
            _ => InputValueType.String,
        };
    }

    private void RenderForEach(ForEachNode fe, RenderContext ctx, List<RenderedNode> output)
    {
        var items = ctx.Store.GetVariable(fe.In).AsArray();
        foreach (var item in items)
        {
            ctx.Store.SetLetVariable(fe.Var, item);
            output.AddRange(RenderNodes(fe.Do, ctx));
            if (ctx.PendingGoto is not null)
            {
                break;
            }
        }
    }

    private IReadOnlyList<Node>? SelectConditionalBranch(ConditionalNode cond, VariableStore store)
    {
        foreach (var branch in cond.Conditions)
        {
            if (_evaluator.Evaluate(branch.If, store).AsBool())
            {
                return branch.Then;
            }
        }

        return cond.Else;
    }

    private IReadOnlyList<Node>? SelectSwitchCase(SwitchNode sw, VariableStore store)
    {
        var onValue = store.GetVariable(sw.On);
        foreach (var c in sw.Cases)
        {
            if (SwitchCaseMatches(onValue, c.Match))
            {
                return c.Nodes;
            }
        }

        return sw.Default;
    }

    private bool SwitchCaseMatches(StoryValue value, object match)
    {
        if (match is List<object> list)
        {
            return list.Any(m => SwitchCaseMatches(value, m));
        }

        var patternStr = match switch
        {
            long l => l.ToString(),
            bool b => b ? "1" : "0",
            string s => s,
            _ => match.ToString() ?? "",
        };
        return _evaluator.MatchesPattern(value, patternStr);
    }

    // "${module::entrypoint}" is a special sentinel, not an ordinary expression — see the same
    // constant/comment on GameSession.ResolveTarget.
    private const string ModuleEntrypointTarget = "${module::entrypoint}";

    // Resolves a target field immediately: strips the "${...}" wrapper and evaluates it if present,
    // otherwise treats it as a literal passage_id. Used for `goto` and `include_passage`, which must
    // resolve at render time. link.Target and popup.Target stay raw in the rendered output —
    // GameSession resolves them at follow/close time (see RenderedLink.Target and friends).
    private string ResolveTargetNow(string raw, RenderContext ctx) =>
        raw switch
        {
            ModuleEntrypointTarget => ctx.Module.StartPassageId
                ?? throw new InvalidOperationException("'module::entrypoint' was used as a target, but this module has no 'Begins-Here' passage."),
            _ when raw.StartsWith("${", StringComparison.Ordinal) && raw.EndsWith('}') =>
                _evaluator.Evaluate(raw[2..^1], ctx.Store).AsString(),
            _ => raw,
        };

    // Resolves an audio field (a URI, or "${expr}") eagerly, at render time — same strip-and-evaluate
    // shape as ResolveTargetNow, but preserving the null (absent, inherit from the enclosing tier)
    // vs. "" (present-but-empty, explicit silence) vs. literal tri-state that YamlNodeExtensions.GetString
    // already produces at parse time, rather than collapsing null/empty together the way
    // ExpandTemplate's plain template expansion would.
    private string? ResolveAudioField(string? raw, VariableStore store) =>
        raw switch
        {
            null => null,
            "" => "",
            _ when raw.StartsWith("${", StringComparison.Ordinal) && raw.EndsWith('}') =>
                _evaluator.Evaluate(raw[2..^1], store).AsString(),
            _ => raw,
        };

    private static string? ExpandOrNull(string? template, VariableStore store) =>
        template is null ? null : store.ExpandTemplate(template);
}

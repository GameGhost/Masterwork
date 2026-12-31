using System.Text;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Masterwork.Engine.Expressions;

/// <summary>
/// <inheritdoc cref="IExpressionEvaluator"/> Expressions are parsed once (see <see cref="GetOrParse"/>)
/// and cached by source text, so repeated evaluation is a pure AST walk with no re-parsing cost.
/// </summary>
public sealed class ExpressionEvaluator : IExpressionEvaluator
{
    private readonly IExpressionParser _parser;
    private readonly ILogger _logger;
    private readonly Dictionary<string, Expr> _cache = new(StringComparer.Ordinal);
    private readonly Lock _cacheLock = new();

    /// <summary>Creates an evaluator wired to the default <see cref="ExpressionParser"/>, discarding log output.</summary>
    public ExpressionEvaluator() : this(new ExpressionParser(), NullLogger<ExpressionEvaluator>.Instance)
    {
    }

    /// <summary>Creates an evaluator with an explicit parser dependency, e.g. for testing with mocks.</summary>
    public ExpressionEvaluator(IExpressionParser parser, ILogger? logger = null)
    {
        _parser = parser;
        _logger = logger ?? NullLogger<ExpressionEvaluator>.Instance;
    }

    /// <summary>Parses <paramref name="source"/> into an <see cref="Expr"/> AST, or returns the cached AST from a prior call with the same source text.</summary>
    public Expr GetOrParse(string source)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(source, out var cached))
            {
                return cached;
            }

            _logger.LogDebug("Expression cache miss, parsing: {Source}", source);
            var expr = _parser.Parse(source);
            _cache[source] = expr;
            return expr;
        }
    }

    /// <inheritdoc/>
    public StoryValue Evaluate(string source, IStoryEvalContext ctx) => Evaluate(GetOrParse(source), ctx);

    /// <inheritdoc/>
    public StoryValue Evaluate(Expr expr, IStoryEvalContext ctx) => expr switch
    {
        Expr.IntLiteral n => StoryValue.Of(n.Value),
        Expr.StringLiteral s => StoryValue.Of(ExpandTemplate(s.Value, ctx)),
        Expr.BoolLiteral b => StoryValue.Of(b.Value),
        Expr.VarRef v => ctx.GetVariable(v.Name),
        Expr.TextMapRead t => EvalTextMap(t, ctx),
        Expr.PropertyAccess p => EvalProperty(p, ctx),
        Expr.IndexAccess ix => EvalIndex(ix, ctx),
        Expr.Unary u => EvalUnary(u, ctx),
        Expr.Binary b => EvalBinary(b, ctx),
        Expr.Ternary t => Evaluate(t.Condition, ctx).AsBool() ? Evaluate(t.WhenTrue, ctx) : Evaluate(t.WhenFalse, ctx),
        Expr.MethodCall m => EvalMethod(m, ctx),
        Expr.FunctionCall f => EvalFunction(f, ctx),
        Expr.ArrayLiteral a => EvalArrayLiteral(a, ctx),
        Expr.RecordLiteral r => EvalRecordLiteral(r, ctx),
        _ => throw new StoryEvalException($"Unhandled expression node: {expr.GetType().Name}"),
    };

    /// <inheritdoc/>
    // Quoted string literals go through this same expansion (see Evaluate's Expr.StringLiteral
    // case), so a combining assign like newspaper = "The {townname} {newspapername}" evaluates the
    // full sentence in one place instead of needing a bare '+' concatenation built by hand — each
    // {expr} is evaluated fresh against the CURRENT ctx, so re-evaluating the same literal (e.g. on
    // a re-render) always reflects live variable values, not a value baked in at parse time.
    //
    // Each placeholder is the OUTERMOST balanced brace pair (TemplatePlaceholders), so a ternary
    // whose arms are string literals with placeholders of their own, e.g.
    // '{huntresult == "success" ? "A {_rnd_0} Fate" : "Overrun By {_rnd_1}"}', is evaluated as one
    // expression: Expr.Ternary evaluates only its selected branch, and that branch's own
    // Expr.StringLiteral expands its own placeholder, so the other branch's variable, which only
    // that branch's `let` sets, is never read.
    public string ExpandTemplate(string template, IStoryEvalContext ctx)
    {
        var result = new StringBuilder();
        var last = 0;
        foreach (var placeholder in TemplatePlaceholders.Find(template))
        {
            result.Append(template, last, placeholder.Start - last);
            result.Append(placeholder.IsIcon
                ? template[placeholder.Start..placeholder.End]
                : Evaluate(placeholder.Content, ctx).AsString());
            last = placeholder.End;
        }

        return result.Append(template, last, template.Length - last).ToString();
    }

    /// <inheritdoc/>
    public VariablePath ResolvePath(string source, IStoryEvalContext ctx)
    {
        // A plain name needs no parsing, and old modules may use one the parser wouldn't read as a variable.
        if (source.AsSpan().IndexOfAny('.', '[') < 0)
        {
            return new VariablePath(source, []);
        }

        var steps = new List<VariablePath.Step>();
        var expr = GetOrParse(source);
        while (expr is not Expr.VarRef)
        {
            (expr, VariablePath.Step step) = expr switch
            {
                Expr.PropertyAccess p => (p.Target, (VariablePath.Step)new VariablePath.Field(p.Property)),
                Expr.IndexAccess { Arg: IndexArg.Single single } ix =>
                    (ix.Target, new VariablePath.Index(Evaluate(single.Value, ctx), single.FromEnd)),
                Expr.TextMapRead t => throw new StoryEvalException($"'{t.Name}' is a text map, so nothing can be assigned to it"),
                _ => throw new StoryEvalException($"'{source}' isn't a path: only a variable's fields, items and entries can be written"),
            };
            steps.Insert(0, step);
        }

        return new VariablePath(((Expr.VarRef)expr).Name, steps);
    }

    private StoryValue EvalProperty(Expr.PropertyAccess p, IStoryEvalContext ctx)
    {
        var target = Evaluate(p.Target, ctx);
        var record = target.AsRecord();
        if (!record.TryGetValue(p.Property, out var value))
        {
            throw new StoryEvalException($"Property '{p.Property}' not found on record");
        }

        return value;
    }

    // ── Text maps ────────────────────────────────────────────────────────────

    private StoryValue EvalTextMap(Expr.TextMapRead read, IStoryEvalContext ctx)
    {
        var textMap = ctx.FindTextMap(read.Name)
            ?? throw new StoryEvalException($"There's no text map '{read.Name}'; an array or a map is read with single brackets: {read.Name}[key]");
        var key = TextMapKey(Evaluate(read.Key, ctx))
            ?? throw new StoryEvalException($"Text map '{read.Name}' is read with one value, not a list or a record");

        if (!textMap.Texts.TryGetValue(key, out var text) && (text = textMap.Default) is null)
        {
            _logger.LogWarning("Text map '{TextMap}' has no text for '{Key}' and no default, so it gave no text", read.Name, key);
            return StoryValue.Of("");
        }

        return StoryValue.Of(ExpandTemplate(text, TextMapContext.Reading(read.Name, key, ctx)));
    }

    /// <summary>A value as it's written for a key in <see cref="TextMapDef.Texts"/>, or <see langword="null"/> for a list, map or record.</summary>
    public static string? TextMapKey(StoryValue value) => value switch
    {
        StoryValue.BoolVal flag => flag.Value ? "true" : "false",
        StoryValue.IntVal or StoryValue.StringVal => value.AsString(),
        _ => null,
    };

    /// <summary>
    /// What a text map's own text can read: session variables and text maps, but not the lets of the passage
    /// reading it. Holds the texts being read, since one that leads back to itself would never end.
    /// </summary>
    private sealed class TextMapContext(IStoryEvalContext outer, IReadOnlyList<(string Name, string Key)> reading) : IStoryEvalContext
    {
        public static TextMapContext Reading(string name, string key, IStoryEvalContext ctx)
        {
            var (outer, reading) = ctx is TextMapContext nested ? (nested._outer, nested._reading) : (ctx, []);
            return reading.Contains((name, key))
                ? throw new StoryEvalException($"Text map '{name}' leads back to itself: {string.Join(" → ", reading.Select(r => r.Name))} → {name}")
                : new TextMapContext(outer, [.. reading, (name, key)]);
        }

        private readonly IStoryEvalContext _outer = outer;
        private readonly IReadOnlyList<(string Name, string Key)> _reading = reading;

        public StoryValue GetVariable(string name) => _outer.GetSessionVariable(name);

        public StoryValue GetSessionVariable(string name) => _outer.GetSessionVariable(name);

        public TextMapDef? FindTextMap(string name) => _outer.FindTextMap(name);

        public long RandBetween(long min, long max, string seedKey) => _outer.RandBetween(min, max, seedKey);

        public IReadOnlyList<StoryValue> Shuffled(IReadOnlyList<StoryValue> items, string seedKey) => _outer.Shuffled(items, seedKey);
    }

    // ── Indexing ─────────────────────────────────────────────────────────────

    private StoryValue EvalIndex(Expr.IndexAccess ix, IStoryEvalContext ctx)
    {
        var target = Evaluate(ix.Target, ctx);
        return target switch
        {
            StoryValue.ArrayVal arr => EvalArrayIndex(arr.Items, ix.Arg, ctx),
            StoryValue.MapVal map => EvalMapEntry(map, ix, ctx),
            StoryValue.StringVal str => EvalStringIndex(str.Value, ix.Arg, ctx),
            _ => throw new StoryEvalException("Indexing requires an array, map or string target"),
        };
    }

    // An unset choice ('') reads as the item type's default, so a role nobody holds yet doesn't stop a
    // game. Any other unknown key is a mistake in the module.
    private StoryValue EvalMapEntry(StoryValue.MapVal map, Expr.IndexAccess ix, IStoryEvalContext ctx)
    {
        var name = ix.Target is Expr.VarRef v ? $"Map '{v.Name}'" : "A map";
        if (ix.Arg is not IndexArg.Single { FromEnd: false } single)
        {
            throw new StoryEvalException($"{name} is read by one key, not by position");
        }

        var key = Evaluate(single.Value, ctx).AsString();
        if (map.Entries.TryGetValue(key, out var entry))
        {
            return entry;
        }

        if (key.Length > 0)
        {
            throw new StoryEvalException($"{name} has no entry '{key}'; its keys are {string.Join(", ", map.Entries.Keys)}");
        }

        _logger.LogWarning("{Map} was read with an unset key, giving its item type's default", name);
        return map.ItemDefault;
    }

    private StoryValue EvalArrayIndex(IReadOnlyList<StoryValue> items, IndexArg arg, IStoryEvalContext ctx)
    {
        if (arg is IndexArg.Single single)
        {
            var idx = ResolveIndex(single, ctx, items.Count);
            if (idx < 0 || idx >= items.Count)
            {
                throw new StoryEvalException("Array index out of range");
            }

            return items[idx];
        }
        var (start, len) = ResolveRange((IndexArg.Range)arg, ctx, items.Count);
        return StoryValue.Of(items.Skip(start).Take(len).ToList());
    }

    private StoryValue EvalStringIndex(string s, IndexArg arg, IStoryEvalContext ctx)
    {
        if (arg is IndexArg.Single single)
        {
            var idx = ResolveIndex(single, ctx, s.Length);
            if (idx < 0 || idx >= s.Length)
            {
                throw new StoryEvalException("String index out of range");
            }

            return StoryValue.Of(s[idx].ToString());
        }
        var (start, len) = ResolveRange((IndexArg.Range)arg, ctx, s.Length);
        return StoryValue.Of(s.Substring(start, len));
    }

    private int ResolveIndex(IndexArg.Single single, IStoryEvalContext ctx, int length)
    {
        var raw = (int)Evaluate(single.Value, ctx).AsInt();
        return single.FromEnd ? length - raw : raw;
    }

    private (int start, int len) ResolveRange(IndexArg.Range range, IStoryEvalContext ctx, int length)
    {
        int start = range.Start is null ? 0
            : range.StartFromEnd ? length - (int)Evaluate(range.Start, ctx).AsInt()
            : (int)Evaluate(range.Start, ctx).AsInt();
        int end = range.End is null ? length
            : range.EndFromEnd ? length - (int)Evaluate(range.End, ctx).AsInt()
            : (int)Evaluate(range.End, ctx).AsInt();
        start = Math.Clamp(start, 0, length);
        end = Math.Clamp(end, start, length);
        return (start, end - start);
    }

    // ── Operators ────────────────────────────────────────────────────────────

    private StoryValue EvalUnary(Expr.Unary u, IStoryEvalContext ctx)
    {
        var v = Evaluate(u.Operand, ctx);
        return u.Op switch
        {
            "!" => StoryValue.Of(!v.AsBool()),
            "-" => StoryValue.Of(-v.AsInt()),
            _ => throw new StoryEvalException($"Unknown unary operator '{u.Op}'"),
        };
    }

    private StoryValue EvalBinary(Expr.Binary b, IStoryEvalContext ctx)
    {
        // Logical operators short-circuit.
        if (b.Op == "&&")
        {
            return Evaluate(b.Left, ctx).AsBool() ? StoryValue.Of(Evaluate(b.Right, ctx).AsBool()) : StoryValue.Of(false);
        }

        if (b.Op == "||")
        {
            return Evaluate(b.Left, ctx).AsBool() ? StoryValue.Of(true) : StoryValue.Of(Evaluate(b.Right, ctx).AsBool());
        }

        var left = Evaluate(b.Left, ctx);
        var right = Evaluate(b.Right, ctx);

        return b.Op switch
        {
            "==" => StoryValue.Of(StoryValue.ValueEquals(left, right)),
            "!=" => StoryValue.Of(!StoryValue.ValueEquals(left, right)),
            "+" => EvalPlus(left, right),
            "-" => StoryValue.Of(left.AsInt() - right.AsInt()),
            "*" => StoryValue.Of(left.AsInt() * right.AsInt()),
            "/" => StoryValue.Of(left.AsInt() / right.AsInt()),
            "%" => StoryValue.Of(left.AsInt() % right.AsInt()),
            "<" => StoryValue.Of(left.AsInt() < right.AsInt()),
            "<=" => StoryValue.Of(left.AsInt() <= right.AsInt()),
            ">" => StoryValue.Of(left.AsInt() > right.AsInt()),
            ">=" => StoryValue.Of(left.AsInt() >= right.AsInt()),
            _ => throw new StoryEvalException($"Unknown binary operator '{b.Op}'"),
        };
    }

    // If either side is a string, `+` concatenates; otherwise it's integer addition. Variables are
    // typed per their VarDef declaration (VariableStore returns IntVal/StringVal accordingly), so
    // this dispatch matches the spec's "arithmetic on string var requires explicit parseInt()" rule.
    private static StoryValue EvalPlus(StoryValue left, StoryValue right) =>
        left is StoryValue.StringVal || right is StoryValue.StringVal
            ? StoryValue.Of(left.AsString() + right.AsString())
            : StoryValue.Of(left.AsInt() + right.AsInt());

    // ── Method calls (string / array operations) ────────────────────────────

    private StoryValue EvalMethod(Expr.MethodCall m, IStoryEvalContext ctx)
    {
        var target = Evaluate(m.Target, ctx);
        var args = m.Args.Select(a => Evaluate(a, ctx)).ToList();

        return target switch
        {
            StoryValue.StringVal sv => EvalStringMethod(sv.Value, m.Method, args),
            StoryValue.ArrayVal av => EvalArrayMethod(av.Items, m.Method, args, ctx),
            _ => throw new StoryEvalException($"Method '{m.Method}' is not supported on this value"),
        };
    }

    private static StoryValue EvalStringMethod(string s, string method, List<StoryValue> args) => method switch
    {
        "length" => StoryValue.Of((long)s.Length),
        "contains" => StoryValue.Of(s.Contains(args[0].AsString(), StringComparison.Ordinal)),
        "toLower" => StoryValue.Of(s.ToLowerInvariant()),
        "toUpper" => StoryValue.Of(s.ToUpperInvariant()),
        "replace" => StoryValue.Of(s.Replace(args[0].AsString(), args[1].AsString(), StringComparison.Ordinal)),
        "substr" when args.Count == 1 => StoryValue.Of(s[(int)args[0].AsInt()..]),
        "substr" => StoryValue.Of(s[(int)args[0].AsInt()..(int)args[1].AsInt()]),
        _ => throw new StoryEvalException($"Unknown string method '{method}'"),
    };

    private StoryValue EvalArrayMethod(IReadOnlyList<StoryValue> items, string method, List<StoryValue> args, IStoryEvalContext ctx) => method switch
    {
        "count" => StoryValue.Of((long)items.Count),
        "shuffled" => StoryValue.Of(ctx.Shuffled(items, args[0].AsString())),
        "toSorted" => EvalToSorted(items, args),
        "except" => EvalExcept(items, args[0]),
        "countif" => StoryValue.Of((long)items.Count(v => MatchesPattern(v, args[0].AsString()))),
        _ => throw new StoryEvalException($"Unknown array method '{method}'"),
    };

    private static StoryValue EvalToSorted(IReadOnlyList<StoryValue> items, List<StoryValue> args)
    {
        var dir = args[0].AsString();
        string? prop = args.Count > 1 ? args[1].AsString() : null;

        var byValue = Comparer<StoryValue>.Create(CompareValues);
        StoryValue SortKey(StoryValue item) => prop is null ? item : item.AsRecord()[prop];

        // OrderBy and OrderByDescending both keep equal items in their original order; List.Sort doesn't.
        var sorted = dir == "descending" ? items.OrderByDescending(SortKey, byValue) : items.OrderBy(SortKey, byValue);
        return StoryValue.Of(sorted.ToList());
    }

    private static int CompareValues(StoryValue a, StoryValue b) =>
        a is StoryValue.IntVal || b is StoryValue.IntVal
            ? a.AsInt().CompareTo(b.AsInt())
            : string.CompareOrdinal(a.AsString(), b.AsString());

    private static StoryValue EvalExcept(IReadOnlyList<StoryValue> items, StoryValue arg)
    {
        if (arg is StoryValue.ArrayVal excludeArr)
        {
            return StoryValue.Of(items.Where(v => !excludeArr.Items.Any(e => StoryValue.ValueEquals(v, e))).ToList());
        }

        return StoryValue.Of(items.Where(v => !StoryValue.ValueEquals(v, arg)).ToList());
    }

    /// <inheritdoc/>
    public bool MatchesPattern(StoryValue value, string pattern)
    {
        var colonIdx = pattern.IndexOf(':');
        if (colonIdx > 0 && value is StoryValue.RecordVal rv)
        {
            var propName = pattern[..colonIdx].Trim();
            var subPattern = pattern[(colonIdx + 1)..].Trim();
            return rv.Properties.TryGetValue(propName, out var propVal) && MatchesPattern(propVal, subPattern);
        }

        var (op, operand) = ParsePatternOperator(pattern);
        return op switch
        {
            "=" or "" => MatchesEquality(value, operand),
            "!=" => !MatchesEquality(value, operand),
            ">" => value.AsInt() > long.Parse(operand),
            ">=" => value.AsInt() >= long.Parse(operand),
            "<" => value.AsInt() < long.Parse(operand),
            "<=" => value.AsInt() <= long.Parse(operand),
            _ => false,
        };
    }

    private static (string op, string operand) ParsePatternOperator(string pattern)
    {
        pattern = pattern.Trim();
        foreach (var op in new[] { ">=", "<=", "!=", "=", ">", "<" })
        {
            if (pattern.StartsWith(op, StringComparison.Ordinal))
            {
                return (op, pattern[op.Length..].Trim());
            }
        }

        return ("", pattern);
    }

    private static bool MatchesEquality(StoryValue value, string operand)
    {
        if (long.TryParse(operand, out var n))
        {
            return value.AsInt() == n;
        }

        var s = operand.Length >= 2 && operand[0] == '"' && operand[^1] == '"' ? operand[1..^1] : operand;
        return value.AsString() == s;
    }

    // ── Functions ────────────────────────────────────────────────────────────

    private StoryValue EvalFunction(Expr.FunctionCall f, IStoryEvalContext ctx)
    {
        var args = f.Args.Select(a => Evaluate(a, ctx)).ToList();
        return f.Name switch
        {
            "rand_between" => StoryValue.Of(ctx.RandBetween(args[0].AsInt(), args[1].AsInt(), args[2].AsString())),
            "max" => StoryValue.Of(args.Select(a => a.AsInt()).Max()),
            "min" => StoryValue.Of(args.Select(a => a.AsInt()).Min()),
            "parseInt" => StoryValue.Of(args[0].AsInt()),
            _ => throw new StoryEvalException($"Unknown function '{f.Name}'"),
        };
    }

    // ── Literals ─────────────────────────────────────────────────────────────

    private StoryValue EvalArrayLiteral(Expr.ArrayLiteral a, IStoryEvalContext ctx)
    {
        var items = new List<StoryValue>();
        foreach (var el in a.Elements)
        {
            if (el is ArrayElement.Spread sp)
            {
                items.AddRange(Evaluate(sp.Value, ctx).AsArray());
            }
            else if (el is ArrayElement.Item it)
            {
                var item = Evaluate(it.Value, ctx);
                if (item is StoryValue.ArrayVal or StoryValue.MapVal)
                {
                    throw new StoryEvalException($"An array can't hold {(item is StoryValue.MapVal ? "a map" : "another array")}");
                }

                items.Add(item);
            }
        }
        return StoryValue.Of(items);
    }

    private StoryValue EvalRecordLiteral(Expr.RecordLiteral r, IStoryEvalContext ctx)
    {
        var props = r.Properties.ToDictionary(kv => kv.Key, kv => Evaluate(kv.Value, ctx));
        if (props.FirstOrDefault(p => p.Value.HoldsRecord) is { Key: { } nested })
        {
            throw new StoryEvalException($"Field '{nested}' holds a record, but a record can't hold another record");
        }

        return new StoryValue.RecordVal(props);
    }
}

using Masterwork.Authoring.Names;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Joins;

/// <summary>
/// Reads the expressions and text of one locale along a path: which way a condition can go given what the
/// path has established, and which pieces of text a value can show.
/// </summary>
/// <param name="declared">The declared session variables and text maps.</param>
/// <param name="restext">A restext key's text in the locale, or null when it has none.</param>
internal sealed class PathReader(ModuleDeclarations declared, Func<string, string?> restext)
{
    private static readonly ExpressionEvaluator Expressions = new();
    private static readonly HashSet<string> NoNames = [];

    // The restext keys being read, in case one refers to itself.
    private readonly HashSet<string> _reading = new(StringComparer.Ordinal);

    // The text maps being read, in case one leads back to itself.
    private readonly HashSet<string> _readingTextMaps = new(StringComparer.Ordinal);

    // ── Conditions ───────────────────────────────────────────────────────────

    /// <summary>The path once a condition has come out one way: none when it can't, and several when it can in several ways.</summary>
    public IEnumerable<PathState> Assume(string condition, bool outcome, PathState state) =>
        Parse(condition) is { } expr ? Assume(expr, outcome, state) : [state];

    private IEnumerable<PathState> Assume(Expr condition, bool outcome, PathState state)
    {
        switch (condition)
        {
            case Expr.BoolLiteral or Expr.IntLiteral:
                return Constant(condition)!.AsBool() == outcome ? [state] : [];
            case Expr.Unary { Op: "!" } not:
                return Assume(not.Operand, !outcome, state);
            case Expr.Binary { Op: "&&" or "||" } both:
                // The first operand decides alone when it's false for && and true for ||.
                var decides = both.Op == "||";
                var rest = Assume(both.Left, !decides, state).SelectMany(s => Assume(both.Right, outcome, s));
                return outcome == decides ? Assume(both.Left, decides, state).Concat(rest) : rest;
            case Expr.Binary { Op: "==" or "!=" or "<" or "<=" or ">" or ">=" } comparison:
                return Compare(comparison, outcome, state);
            case Expr.Ternary choice:
                return Assume(choice.Condition, true, state).SelectMany(s => Assume(choice.WhenTrue, outcome, s))
                    .Concat(Assume(choice.Condition, false, state).SelectMany(s => Assume(choice.WhenFalse, outcome, s)));
            default:
                return Establish(condition, Facts.Set, outcome, state);
        }
    }

    private IEnumerable<PathState> Compare(Expr.Binary comparison, bool outcome, PathState state)
    {
        var (left, op, right) = (comparison.Left, comparison.Op, comparison.Right);
        if (Constant(left) is not null && Constant(right) is null)
        {
            (left, right) = (right, left);
            op = op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };
        }

        if (op == "!=")
        {
            (op, outcome) = ("==", !outcome);
        }

        var names = NoNames as IReadOnlySet<string>;
        var constant = Constant(right);
        var value = constant;
        string text;
        if (value is not null)
        {
            text = value is StoryValue.StringVal word ? $"\"{word.Value}\"" : value.AsString();
        }
        else if (op == "==" && ExprText.Of(right) is { Draws: false } other)
        {
            // Two variables compared with the same value in turn are taken to differ, as two players' names do.
            (value, text, names) = (Facts.Variable(other.Text), other.Text, other.Names);
        }
        else
        {
            // Two values that aren't known: only the same comparison made again tells anything.
            return Establish(comparison, Facts.Set, comparison.Op == "!=" ? !outcome : outcome, state);
        }

        var fact = new Fact($"{op} {text}", op switch
        {
            "==" => v => StoryValue.ValueEquals(v, value),
            "<" => v => v.AsInt() < value.AsInt(),
            "<=" => v => v.AsInt() <= value.AsInt(),
            ">" => v => v.AsInt() > value.AsInt(),
            _ => v => v.AsInt() >= value.AsInt(),
        }, [value], value is StoryValue.StringVal { Value: "" }, names);
        return Establish(left, fact, outcome, state, comparesVariables: constant is null);
    }

    /// <summary>The path once a <c>switch</c> on a variable has matched one of some patterns, or none of them.</summary>
    public IEnumerable<PathState> Match(string variable, IReadOnlyList<string> patterns, bool outcome, PathState state)
    {
        var mentioned = patterns.Select(p => p.TrimStart('=', '!', '<', '>', ' ').Trim('"')).Select(StoryValue.Of).ToList();
        var fact = new Fact($"matches {string.Join('|', patterns)}",
            // Each pattern is asked on its own, since a word can't be compared with a number.
            value => patterns.Any(p => Facts.Passes(v => Expressions.MatchesPattern(v, p), value)),
            mentioned, mentioned.Any(m => m is StoryValue.StringVal { Value: "" }), NoNames);

        return Establish(new Expr.VarRef(variable), fact, outcome, state);
    }

    private IEnumerable<PathState> Establish(Expr subject, Fact fact, bool outcome, PathState state, bool comparesVariables = false)
    {
        fact = outcome ? fact : fact.Not();
        if (subject is Expr.VarRef variable && state.Values.TryGetValue(variable.Name, out var known))
        {
            if (known.IsList)
            {
                return [state];
            }

            var possible = known.Alternatives.Where(a => a.Constant is null || comparesVariables || Facts.Passes(fact.Holds, a.Constant)).ToList();
            if (possible.Count == 0)
            {
                return [];
            }

            if (possible.Any(a => a.Constant is not null))
            {
                return [state.Narrow(variable.Name, new Known(possible))];
            }
        }

        var text = ExprText.Of(subject);
        return text.Draws ? [state]
            : state.Facts.With(text, TypeOf(subject), fact) is { } facts ? [state.With(facts)]
            : [];
    }

    private VarDef? TypeOf(Expr expression) => expression switch
    {
        Expr.VarRef variable => declared.Variables.GetValueOrDefault(variable.Name),
        Expr.PropertyAccess access => TypeOf(access.Target)?.Fields?.GetValueOrDefault(access.Property),
        Expr.IndexAccess { Arg: IndexArg.Single } access => TypeOf(access.Target)?.ItemType,
        _ => null,
    };

    // A literal with nothing to fill in. A restext reference is compared as written, so by its key.
    private static StoryValue? Constant(Expr expression) => expression switch
    {
        Expr.IntLiteral number => StoryValue.Of(number.Value),
        Expr.Unary { Op: "-", Operand: Expr.IntLiteral number } => StoryValue.Of(-number.Value),
        Expr.BoolLiteral flag => StoryValue.Of(flag.Value),
        Expr.StringLiteral literal when !TemplatePlaceholders.Find(literal.Value).Any() => StoryValue.Of(literal.Value),
        _ => null,
    };

    // ── Values ───────────────────────────────────────────────────────────────

    /// <summary>What an expression can give, with the path once any condition it chose by has come out.</summary>
    public IEnumerable<(PathState State, Known Value)> Evaluate(string expression, PathState state) =>
        Parse(expression) is { } expr ? Evaluate(expr, state, piece: null) : [(state, Known.Nothing)];

    // Text the expression itself holds is a piece of its own, unless it's written in a placeholder of `piece`.
    private IEnumerable<(PathState State, Known Value)> Evaluate(Expr expression, PathState state, Piece? piece)
    {
        switch (expression)
        {
            case Expr.IntLiteral or Expr.BoolLiteral:
                var constant = Constant(expression)!;
                return [(state, new Known([new Alternative(constant, [new Part(constant.AsString(), null)])]))];

            case Expr.StringLiteral literal:
                return Fill(literal.Value, piece ?? new Piece(null), isOwn: piece is null, state)
                    .Select(f => (f.State, Known.Of(Combine(f.Slots).Select(parts => new Alternative(Constant(literal),
                        // An empty text is a piece too: what's on either side of it meets.
                        parts.Count == 0 && piece is null ? [new Part("", new Piece(null))] : parts)))));

            case Expr.VarRef variable:
                return [(state, state.Values.GetValueOrDefault(variable.Name)
                    ?? (state.Facts.IsUnset(variable.Name) && declared.Variables.GetValueOrDefault(variable.Name)?.VarType == VarKind.String
                        ? new Known([new Alternative(StoryValue.Of(""), [])])
                        : TypeOf(variable)?.VarType == VarKind.Integer ? Known.Number
                        : Known.Nothing))];

            case Expr.TextMapRead read:
                return [(state, TextMap(read, state, piece))];

            case Expr.Ternary choice:
                return Assume(choice.Condition, true, state).SelectMany(s => Evaluate(choice.WhenTrue, s, piece))
                    .Concat(Assume(choice.Condition, false, state).SelectMany(s => Evaluate(choice.WhenFalse, s, piece)));

            case Expr.Binary { Op: "+" } sum:
                return Evaluate(sum.Left, state, piece).SelectMany(l => Evaluate(sum.Right, l.State, piece).Select(r => (r.State, Sum(l.Value, r.Value))));

            case Expr.ArrayLiteral array:
                var items = array.Elements.SelectMany(e => e is ArrayElement.Spread spread
                    ? Evaluate(spread.Value, state, piece).SelectMany(v => v.Value.IsList ? v.Value.Alternatives : [Alternative.Unknown])
                    : Evaluate(((ArrayElement.Item)e).Value, state, piece).SelectMany(v => v.Value.IsList ? [Alternative.Unknown] : v.Value.Alternatives));
                return [(state, Known.Of(items, isList: true))];

            // Whichever item it is, it's one of the array's.
            case Expr.IndexAccess access:
                return Evaluate(access.Target, state, piece).Select(v => (v.State,
                    v.Value is { IsList: true, Alternatives.Count: > 0 } ? v.Value with { IsList = access.Arg is IndexArg.Range } : Known.Nothing));

            case Expr.MethodCall { Method: "shuffled" or "toSorted" or "except" } call:
                return Evaluate(call.Target, state, piece).Select(v => (v.State, v.Value.IsList ? v.Value : Known.Nothing));

            case Expr.FunctionCall or Expr.Binary { Op: "-" or "*" or "/" or "%" } or Expr.Unary { Op: "-" } or Expr.MethodCall { Method: "count" or "countif" or "length" }:
                return [(state, Known.Number)];

            default:
                return [(state, TypeOf(expression)?.VarType == VarKind.Integer ? Known.Number : Known.Nothing)];
        }
    }

    // Any of the texts the key can give, or the one a literal key does. Which one it is isn't followed along the path.
    private Known TextMap(Expr.TextMapRead read, PathState state, Piece? piece)
    {
        if (!declared.TextMaps.TryGetValue(read.Name, out var textMap) || !_readingTextMaps.Add(read.Name))
        {
            return Known.Nothing;
        }

        var texts = Constant(read.Key) is { } value && ExpressionEvaluator.TextMapKey(value) is { } key
            ? [textMap.Texts.GetValueOrDefault(key) ?? textMap.Default ?? ""]
            : textMap.Texts.Values.Concat(textMap.Default is { } fallback ? [fallback] : []).Distinct(StringComparer.Ordinal).ToList();
        var known = Known.Of(texts.SelectMany(text => Evaluate(new Expr.StringLiteral(text), state, piece)).ToList().SelectMany(v => v.Value.Alternatives));
        _readingTextMaps.Remove(read.Name);
        return known;
    }

    // Two strings, or a string and a value, put together; two numbers give a number.
    private static Known Sum(Known left, Known right) =>
        !left.IsList && !right.IsList && left.Alternatives.Concat(right.Alternatives).Any(a => a.HasPieces || a.Constant is StoryValue.StringVal)
            ? Known.Of(Combine([left.Alternatives.Select(a => a.Parts).ToList(), right.Alternatives.Select(a => a.Parts).ToList()])
                .Select(parts => new Alternative(null, parts)))
            : ReferenceEquals(left, Known.Nothing) || ReferenceEquals(right, Known.Nothing) ? Known.Nothing : Known.Number;

    // ── Text ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Text with its <c>restext://</c> references and placeholders filled in, as slots shown one after another,
    /// each with the parts it can show.
    /// </summary>
    /// <param name="piece">The piece the text is.</param>
    /// <param name="isOwn">Whether the text before it is another piece.</param>
    public IEnumerable<(PathState State, IReadOnlyList<IReadOnlyList<IReadOnlyList<Part>>> Slots)> Fill(string text, Piece piece, bool isOwn, PathState state)
    {
        var paths = new List<(PathState State, List<IReadOnlyList<IReadOnlyList<Part>>> Slots, bool Starts)> { (state, [], isOwn) };
        var last = 0;
        foreach (var placeholder in TemplatePlaceholders.Find(text))
        {
            Written(text[last..placeholder.Start]);
            last = placeholder.End;
            if (placeholder.IsIcon)
            {
                Written(PieceText.Word);
                continue;
            }

            paths = [.. paths.SelectMany(path => (Parse(placeholder.Content) is { } expr ? Evaluate(expr, path.State, piece) : [(path.State, Known.Nothing)])
                .Select(value =>
                {
                    var known = value.Item2.IsList ? Known.Nothing : value.Item2;
                    return After(path, value.Item1, known.Alternatives.Select(a => a.Parts).ToList());
                }))];
        }

        Written(text[last..]);
        return paths.Select(p => (p.State, (IReadOnlyList<IReadOnlyList<IReadOnlyList<Part>>>)p.Slots));

        // The path with one more slot. A value put in the middle of the text carries on its piece, but
        // whatever follows a piece of its own starts the text's piece again.
        (PathState, List<IReadOnlyList<IReadOnlyList<Part>>>, bool) After(
            (PathState State, List<IReadOnlyList<IReadOnlyList<Part>>> Slots, bool Starts) path, PathState next, IReadOnlyList<IReadOnlyList<Part>> slot)
        {
            var pieces = slot.Any(parts => parts.Any(p => p.Starts is not null));
            if (path.Starts && !slot.All(parts => parts is [{ Starts: not null }, ..]))
            {
                slot = [.. slot.Select(parts => parts is [{ Starts: not null }, ..] ? parts : [new Part("", piece), .. parts])];
            }

            return (next, [.. path.Slots, slot], pieces);
        }

        void Written(string plain)
        {
            var from = 0;
            foreach (var reference in ModuleScanner.RestextReference().Matches(plain).Cast<System.Text.RegularExpressions.Match>())
            {
                Plain(plain[from..reference.Index]);
                from = reference.Index + reference.Length;
                var key = reference.Groups[1].Value;
                if (restext(key) is not { } value || !_reading.Add(key))
                {
                    paths = [.. paths.Select(p => After(p, p.State, [[new Part(PieceText.Missing, new Piece(key))]]))];
                    continue;
                }

                paths = [.. paths.SelectMany(p => Fill(value, new Piece(key), isOwn: true, p.State).Select(f => (f.State, p.Slots.Concat(f.Slots).ToList(), true)))];
                _reading.Remove(key);
            }

            Plain(plain[from..]);
        }

        void Plain(string characters)
        {
            if (characters.Length > 0)
            {
                paths = [.. paths.Select(p => After(p, p.State, [[new Part(characters, null)]]))];
            }
        }
    }

    // Every way to show some slots one after another. Past the limit, a slot is taken as a value that isn't known.
    private static List<IReadOnlyList<Part>> Combine(IReadOnlyList<IReadOnlyList<IReadOnlyList<Part>>> slots)
    {
        List<IReadOnlyList<Part>> combined = [[]];
        foreach (var slot in slots)
        {
            var choices = combined.Count * slot.Count > Known.Limit ? [[new Part(PieceText.Word, null)]] : slot;
            combined = [.. combined.SelectMany(before => choices.Select(after => (IReadOnlyList<Part>)[.. before, .. after]))];
        }

        return combined;
    }

    private static Expr? Parse(string expression)
    {
        try
        {
            return Expressions.GetOrParse(expression);
        }
        catch (ExprParseException)
        {
            // undeclared-variable reports it.
            return null;
        }
    }
}

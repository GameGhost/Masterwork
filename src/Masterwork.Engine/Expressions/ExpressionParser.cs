using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Masterwork.Engine.Expressions;

/// <inheritdoc cref="IExpressionParser"/>
public sealed class ExpressionParser : IExpressionParser
{
    private readonly ILogger<ExpressionParser> _logger;

    /// <summary>Creates a parser that discards log output.</summary>
    public ExpressionParser() : this(NullLogger<ExpressionParser>.Instance)
    {
    }

    /// <summary>Creates a parser that logs through <paramref name="logger"/>.</summary>
    public ExpressionParser(ILogger<ExpressionParser> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    public Expr Parse(string source)
    {
        _logger.LogDebug("Parsing expression: {Source}", source);
        return ParseWithTokens(source, out _);
    }

    /// <summary>
    /// Parses <paramref name="source"/> and returns the identifier tokens that read a variable, in
    /// source order: each one that parses as an <see cref="Expr.VarRef"/>, never a function, method,
    /// property, record field or keyword.
    /// </summary>
    /// <exception cref="ExprParseException">The expression text is syntactically invalid.</exception>
    public IReadOnlyList<ExpressionToken> FindVariableReferences(string source)
    {
        ParseWithTokens(source, out var tokens);
        return tokens.Variables;
    }

    /// <summary>Parses <paramref name="source"/> and says where its names and string literals are.</summary>
    /// <exception cref="ExprParseException">The expression text is syntactically invalid.</exception>
    public Expr ParseWithTokens(string source, out ExpressionTokens tokens)
    {
        tokens = new ExpressionTokens();
        var parser = new Parser(ExpressionTokenizer.Tokenize(source), tokens);
        var expr = parser.ParseTernary();
        parser.ExpectEof();
        return expr;
    }

    private sealed class Parser(IReadOnlyList<ExpressionToken> tokens, ExpressionTokens positions)
    {
        private int _pos;

        private ExpressionToken Current => tokens[_pos];
        private bool IsPunct(string text) => Current.Kind == ExpressionTokenKind.Punctuation && Current.Text == text;
        private bool IsDoubleBracket => IsPunct("[") && tokens[_pos + 1] is { Kind: ExpressionTokenKind.Punctuation, Text: "[" };
        private bool IsIdent(string text) => Current.Kind == ExpressionTokenKind.Identifier && Current.Text == text;

        private ExpressionToken Advance() => tokens[_pos++];

        private void Expect(string punct)
        {
            if (!IsPunct(punct))
            {
                throw new ExprParseException($"Expected '{punct}' but found '{Current.Text}'");
            }

            Advance();
        }

        public void ExpectEof()
        {
            if (Current.Kind != ExpressionTokenKind.End)
            {
                throw new ExprParseException($"Unexpected trailing input: '{Current.Text}'");
            }
        }

        // Loosest-binding operator — sits above ParseOr in the precedence chain. Right-associative:
        // WhenFalse itself recurses through ParseTernary, so "a ? b : c ? d : e" reads as
        // "a ? b : (c ? d : e)" — an if/else-if chain, matching C# ternary semantics and letting the
        // extractor emit Cradle's own ternary chains near-verbatim (see e.g. PassageBodyVisitor's
        // IsSetupPassagenameAssignment fallback).
        public Expr ParseTernary()
        {
            var cond = ParseOr();
            if (!IsPunct("?"))
            {
                return cond;
            }

            Advance();
            var whenTrue = ParseTernary();
            Expect(":");
            var whenFalse = ParseTernary();
            return new Expr.Ternary(cond, whenTrue, whenFalse);
        }

        private Expr ParseOr()
        {
            var left = ParseAnd();
            while (IsPunct("||"))
            {
                Advance();
                left = new Expr.Binary("||", left, ParseAnd());
            }
            return left;
        }

        private Expr ParseAnd()
        {
            var left = ParseEquality();
            while (IsPunct("&&"))
            {
                Advance();
                left = new Expr.Binary("&&", left, ParseEquality());
            }
            return left;
        }

        private Expr ParseEquality()
        {
            var left = ParseComparison();
            while (IsPunct("==") || IsPunct("!="))
            {
                var op = Advance().Text;
                left = new Expr.Binary(op, left, ParseComparison());
            }
            return left;
        }

        private Expr ParseComparison()
        {
            var left = ParseAdditive();
            while (IsPunct("<") || IsPunct("<=") || IsPunct(">") || IsPunct(">="))
            {
                var op = Advance().Text;
                left = new Expr.Binary(op, left, ParseAdditive());
            }
            return left;
        }

        private Expr ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (IsPunct("+") || IsPunct("-"))
            {
                var op = Advance().Text;
                left = new Expr.Binary(op, left, ParseMultiplicative());
            }
            return left;
        }

        private Expr ParseMultiplicative()
        {
            var left = ParseUnary();
            while (IsPunct("*") || IsPunct("/") || IsPunct("%"))
            {
                var op = Advance().Text;
                left = new Expr.Binary(op, left, ParseUnary());
            }
            return left;
        }

        private Expr ParseUnary()
        {
            if (IsPunct("!") || IsPunct("-"))
            {
                var op = Advance().Text;
                return new Expr.Unary(op, ParseUnary());
            }
            return ParsePostfix();
        }

        private Expr ParsePostfix()
        {
            var expr = ParsePrimary();
            while (true)
            {
                if (IsPunct("."))
                {
                    Advance();
                    var nameToken = ExpectIdent();
                    var name = nameToken.Text;
                    if (IsPunct("("))
                    {
                        var args = ParseArgList();
                        expr = new Expr.MethodCall(expr, name, args);
                    }
                    else
                    {
                        if (ReadsField(expr))
                        {
                            throw new ExprParseException($"'.{name}' reads a field of a field, but there's only one level of fields: a record can't hold another record");
                        }

                        expr = positions.Add(new Expr.PropertyAccess(expr, name), nameToken);
                    }
                }
                else if (IsDoubleBracket)
                {
                    throw new ExprParseException("'[[ ]]' reads a text map, so it must come right after the text map's name");
                }
                else if (IsPunct("["))
                {
                    Advance();
                    var arg = ParseIndexArg();
                    Expect("]");
                    expr = new Expr.IndexAccess(expr, arg);
                }
                else
                {
                    break;
                }
            }
            return expr;
        }

        // Whether an expression is a field access, whatever indexes follow it.
        private static bool ReadsField(Expr expr) => expr switch
        {
            Expr.PropertyAccess => true,
            Expr.IndexAccess index => ReadsField(index.Target),
            _ => false,
        };

        private IndexArg ParseIndexArg()
        {
            if (IsPunct(".."))
            {
                Advance();
                var (end, endFromEnd) = ParseOptionalBound(closer: "]");
                return new IndexArg.Range(null, false, end, endFromEnd);
            }

            var (first, firstFromEnd) = ParseBound();

            if (IsPunct(".."))
            {
                Advance();
                var (end, endFromEnd) = ParseOptionalBound(closer: "]");
                return new IndexArg.Range(first, firstFromEnd, end, endFromEnd);
            }

            return new IndexArg.Single(first, firstFromEnd);
        }

        private (Expr? expr, bool fromEnd) ParseOptionalBound(string closer)
        {
            if (IsPunct(closer))
            {
                return (null, false);
            }

            return ParseBound();
        }

        private (Expr expr, bool fromEnd) ParseBound()
        {
            if (IsPunct("^"))
            {
                Advance();
                return (ParseAdditive(), true);
            }
            return (ParseAdditive(), false);
        }

        private List<Expr> ParseArgList()
        {
            Expect("(");
            var args = new List<Expr>();
            if (!IsPunct(")"))
            {
                args.Add(ParseTernary());
                while (IsPunct(","))
                {
                    Advance();
                    args.Add(ParseTernary());
                }
            }
            Expect(")");
            return args;
        }

        private ExpressionToken ExpectIdent()
        {
            if (Current.Kind != ExpressionTokenKind.Identifier)
            {
                throw new ExprParseException($"Expected identifier but found '{Current.Text}'");
            }

            return Advance();
        }

        private Expr ParsePrimary()
        {
            var tok = Current;
            switch (tok.Kind)
            {
                case ExpressionTokenKind.Integer:
                    Advance();
                    return new Expr.IntLiteral(long.Parse(tok.Text));
                case ExpressionTokenKind.String:
                    Advance();
                    return positions.Add(new Expr.StringLiteral(tok.Value), tok);
                case ExpressionTokenKind.Identifier:
                    if (tok.Text == "true") { Advance(); return new Expr.BoolLiteral(true); }
                    if (tok.Text == "false") { Advance(); return new Expr.BoolLiteral(false); }
                    Advance();
                    if (IsPunct("("))
                    {
                        return new Expr.FunctionCall(tok.Text, ParseArgList());
                    }

                    if (IsDoubleBracket)
                    {
                        return ParseTextMapRead(tok);
                    }

                    return positions.Add(new Expr.VarRef(tok.Text), tok);
                case ExpressionTokenKind.Punctuation when tok.Text == "(":
                    Advance();
                    var inner = ParseTernary();
                    Expect(")");
                    return inner;
                case ExpressionTokenKind.Punctuation when tok.Text == "[":
                    return ParseArrayLiteral();
                case ExpressionTokenKind.Punctuation when tok.Text == "{":
                    return ParseRecordLiteral();
                default:
                    throw new ExprParseException($"Unexpected token '{tok.Text}'");
            }
        }

        // The key may end in a bracket of its own, as in X[[players[0]]], which its own expression takes first.
        private Expr.TextMapRead ParseTextMapRead(ExpressionToken name)
        {
            Expect("[");
            Expect("[");
            var key = ParseTernary();
            Expect("]");
            Expect("]");
            return positions.Add(new Expr.TextMapRead(name.Text, key), name);
        }

        private Expr ParseArrayLiteral()
        {
            Expect("[");
            var elements = new List<ArrayElement>();
            if (!IsPunct("]"))
            {
                elements.Add(ParseArrayElement());
                while (IsPunct(","))
                {
                    Advance();
                    elements.Add(ParseArrayElement());
                }
            }
            Expect("]");
            return new Expr.ArrayLiteral(elements);
        }

        private ArrayElement ParseArrayElement()
        {
            if (IsPunct(".."))
            {
                Advance();
                return new ArrayElement.Spread(ParseTernary());
            }
            var item = ParseTernary();
            return item is Expr.ArrayLiteral
                ? throw new ExprParseException("An array can't hold another array")
                : new ArrayElement.Item(item);
        }

        private Expr ParseRecordLiteral()
        {
            Expect("{");
            var props = new Dictionary<string, Expr>(StringComparer.Ordinal);
            var names = new List<ExpressionToken>();
            if (!IsPunct("}"))
            {
                ParseRecordProperty(props, names);
                while (IsPunct(","))
                {
                    Advance();
                    ParseRecordProperty(props, names);
                }
            }
            Expect("}");
            return positions.Add(new Expr.RecordLiteral(props), names);
        }

        private void ParseRecordProperty(Dictionary<string, Expr> props, List<ExpressionToken> names)
        {
            var nameToken = ExpectIdent();
            var name = nameToken.Text;
            names.Add(nameToken);
            Expect(":");
            var value = ParseTernary();
            if (value is Expr.RecordLiteral || value is Expr.ArrayLiteral array && array.Elements.Any(e => e is ArrayElement.Item { Value: Expr.RecordLiteral }))
            {
                throw new ExprParseException($"Field '{name}' holds a record, but a record can't hold another record");
            }

            props[name] = value;
        }
    }
}

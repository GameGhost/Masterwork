using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Names;

/// <summary>A variable reference at an offset into the text it was found in.</summary>
internal readonly record struct NameAt(int Start, string Name);

/// <summary>
/// The variable references and the words in expression text and in display text, found with the engine's own
/// parser. A variable reference is an identifier that reads a variable, including one in a placeholder of a
/// double-quoted string literal, which the evaluator interpolates.
/// </summary>
internal static class ValueNames
{
    private static readonly ExpressionParser Parser = new();

    /// <summary>The variables an expression reads.</summary>
    /// <exception cref="ExprParseException">The expression, or a placeholder inside one of its string literals, doesn't parse.</exception>
    public static List<NameAt> InExpression(string expression) => InExpression(expression, t => t.Variables);

    /// <summary>The variables the placeholders of display text read.</summary>
    /// <exception cref="ExprParseException">A placeholder doesn't parse.</exception>
    public static List<NameAt> InTemplate(string template) => InTemplate(template, t => t.Variables);

    /// <summary>The text maps an expression reads.</summary>
    /// <exception cref="ExprParseException">The expression, or a placeholder inside one of its string literals, doesn't parse.</exception>
    public static List<NameAt> TextMapsInExpression(string expression) => InExpression(expression, t => t.TextMaps);

    /// <summary>The text maps the placeholders of display text read.</summary>
    /// <exception cref="ExprParseException">A placeholder doesn't parse.</exception>
    public static List<NameAt> TextMapsInTemplate(string template) => InTemplate(template, t => t.TextMaps);

    private static List<NameAt> InExpression(string expression, Func<ExpressionTokens, IReadOnlyList<ExpressionToken>> names)
    {
        Parser.ParseWithTokens(expression, out var tokens);
        var found = names(tokens).Select(t => new NameAt(t.Start, t.Text)).ToList();
        foreach (var literal in ExpressionTokenizer.Tokenize(expression).Where(t => t.Kind == ExpressionTokenKind.String))
        {
            var offsets = LiteralOffsets(literal);
            found.AddRange(InTemplate(literal.Value, names).Select(n => n with { Start = offsets[n.Start] }));
        }

        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        return found;
    }

    private static List<NameAt> InTemplate(string template, Func<ExpressionTokens, IReadOnlyList<ExpressionToken>> names)
    {
        var found = new List<NameAt>();
        foreach (var placeholder in TemplatePlaceholders.Find(template).Where(p => !p.IsIcon))
        {
            found.AddRange(InExpression(placeholder.Content, names).Select(n => n with { Start = n.Start + placeholder.ContentStart }));
        }

        return found;
    }

    /// <summary>
    /// The string literals in an expression that are words it stores, compares or goes to, those in the
    /// placeholders of other literals included. A seed key isn't one, nor is the field <c>toSorted()</c> sorts by.
    /// </summary>
    /// <exception cref="ExprParseException">The expression, or a placeholder inside one of its string literals, doesn't parse.</exception>
    public static List<NameAt> WordsInExpression(string expression)
    {
        var words = new List<NameAt>();
        Collect(Parser.ParseWithTokens(expression, out var tokens));
        return words;

        void Collect(Expr expr)
        {
            if (expr is not Expr.StringLiteral)
            {
                foreach (var part in WordParts(expr))
                {
                    Collect(part);
                }

                return;
            }

            var literal = tokens.Of(expr);
            words.Add(new NameAt(literal.Start + 1, literal.Value));
            if (literal.Value.Contains('{'))
            {
                var offsets = LiteralOffsets(literal);
                words.AddRange(WordsInTemplate(literal.Value).Select(w => w with { Start = offsets[w.Start] }));
            }
        }
    }

    /// <summary>The words (<see cref="WordsInExpression"/>) in the placeholders of display text.</summary>
    /// <exception cref="ExprParseException">A placeholder doesn't parse.</exception>
    public static List<NameAt> WordsInTemplate(string template)
    {
        var words = new List<NameAt>();
        foreach (var placeholder in TemplatePlaceholders.Find(template).Where(p => !p.IsIcon && p.Content.Contains('"')))
        {
            words.AddRange(WordsInExpression(placeholder.Content).Select(w => w with { Start = w.Start + placeholder.ContentStart }));
        }

        return words;
    }

    /// <summary>The seed key of each random call in an expression, those in the placeholders of its string literals included.</summary>
    /// <exception cref="ExprParseException">The expression, or a placeholder inside one of its string literals, doesn't parse.</exception>
    public static List<string> SeedKeysInExpression(string expression)
    {
        var keys = new List<string>();
        Collect(Parser.Parse(expression));
        return keys;

        void Collect(Expr expr)
        {
            switch (expr)
            {
                case Expr.StringLiteral literal:
                    keys.AddRange(SeedKeysInTemplate(literal.Value));
                    break;
                case Expr.FunctionCall { Name: "rand_between", Args: [_, _, Expr.StringLiteral seed] }:
                    keys.Add(seed.Value);
                    break;
                case Expr.MethodCall { Method: "shuffled", Args: [Expr.StringLiteral seed] }:
                    keys.Add(seed.Value);
                    break;
            }

            foreach (var part in WordParts(expr))
            {
                Collect(part);
            }
        }
    }

    /// <summary>The seed keys (<see cref="SeedKeysInExpression"/>) in the placeholders of display text.</summary>
    /// <exception cref="ExprParseException">A placeholder doesn't parse.</exception>
    public static List<string> SeedKeysInTemplate(string template) =>
        [.. TemplatePlaceholders.Find(template).Where(p => !p.IsIcon).SelectMany(p => SeedKeysInExpression(p.Content))];

    /// <summary>
    /// The arguments of a call that hold words, leaving out the seed key of a random draw and the field
    /// <c>toSorted()</c> sorts by.
    /// </summary>
    public static IEnumerable<Expr> WordArguments(string call, IReadOnlyList<Expr> args) => call switch
    {
        "rand_between" => args.Take(2),
        "shuffled" => [],
        "toSorted" => args.Take(1),
        _ => args,
    };

    private static IEnumerable<Expr> WordParts(Expr expr) => expr switch
    {
        Expr.PropertyAccess p => [p.Target],
        Expr.TextMapRead t => [t.Key],
        Expr.IndexAccess { Arg: IndexArg.Single s } ix => [ix.Target, s.Value],
        Expr.IndexAccess { Arg: IndexArg.Range r } ix => [ix.Target, .. new[] { r.Start, r.End }.OfType<Expr>()],
        Expr.Unary u => [u.Operand],
        Expr.Binary b => [b.Left, b.Right],
        Expr.Ternary t => [t.Condition, t.WhenTrue, t.WhenFalse],
        Expr.MethodCall m => [m.Target, .. WordArguments(m.Method, m.Args)],
        Expr.FunctionCall f => WordArguments(f.Name, f.Args),
        Expr.ArrayLiteral a => a.Elements.Select(e => e is ArrayElement.Spread spread ? spread.Value : ((ArrayElement.Item)e).Value),
        Expr.RecordLiteral r => r.Properties.Values,
        _ => [],
    };

    // For each offset into a string literal's decoded value, the offset in the expression of the
    // character that produced it: an escape's second character.
    public static int[] LiteralOffsets(ExpressionToken literal)
    {
        var offsets = new int[literal.Value.Length + 1];
        var r = literal.Start + 1;
        for (var d = 0; d < literal.Value.Length; d++)
        {
            if (literal.Text[r - literal.Start] == '\\')
            {
                r++;
            }

            offsets[d] = r++;
        }

        offsets[literal.Value.Length] = r;
        return offsets;
    }
}

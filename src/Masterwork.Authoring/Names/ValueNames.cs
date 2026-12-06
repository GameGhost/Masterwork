using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Names;

/// <summary>A variable reference at an offset into the text it was found in.</summary>
internal readonly record struct NameAt(int Start, string Name);

/// <summary>
/// The variable references in expression text and in display text, found with the engine's own
/// parser: only identifiers that read a variable, including those in the placeholders of a
/// double-quoted string literal, which the evaluator interpolates.
/// </summary>
internal static class ValueNames
{
    private static readonly ExpressionParser Parser = new();

    /// <exception cref="ExprParseException">The expression, or a placeholder inside one of its string literals, doesn't parse.</exception>
    public static List<NameAt> InExpression(string expression)
    {
        var names = Parser.FindVariableReferences(expression).Select(t => new NameAt(t.Start, t.Text)).ToList();
        foreach (var literal in ExpressionTokenizer.Tokenize(expression).Where(t => t.Kind == ExpressionTokenKind.String))
        {
            var offsets = LiteralOffsets(literal);
            names.AddRange(InTemplate(literal.Value).Select(n => n with { Start = offsets[n.Start] }));
        }

        names.Sort((a, b) => a.Start.CompareTo(b.Start));
        return names;
    }

    /// <exception cref="ExprParseException">A placeholder doesn't parse.</exception>
    public static List<NameAt> InTemplate(string template)
    {
        var names = new List<NameAt>();
        foreach (var placeholder in TemplatePlaceholders.Find(template).Where(p => !p.IsIcon))
        {
            names.AddRange(InExpression(placeholder.Content).Select(n => n with { Start = n.Start + placeholder.ContentStart }));
        }

        return names;
    }

    // For each offset into a string literal's decoded value, the offset in the expression of the
    // character that produced it: an escape's second character.
    private static int[] LiteralOffsets(ExpressionToken literal)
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

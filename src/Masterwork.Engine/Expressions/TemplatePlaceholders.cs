namespace Masterwork.Engine.Expressions;

/// <summary>One <c>{…}</c> placeholder in a template, found by <see cref="TemplatePlaceholders.Find"/>.</summary>
/// <param name="Start">The offset of the opening brace.</param>
/// <param name="Content">The text between the braces.</param>
public readonly record struct TemplatePlaceholder(int Start, string Content)
{
    /// <summary>The offset of <see cref="Content"/>, just past the opening brace.</summary>
    public int ContentStart => Start + 1;

    /// <summary>The offset just past the closing brace.</summary>
    public int End => Start + Content.Length + 2;

    /// <summary>An <c>{icon:slug}</c> reference, which is never evaluated.</summary>
    public bool IsIcon => Content.StartsWith("icon:", StringComparison.Ordinal);
}

/// <summary>
/// Finds the placeholders of display text and string literals the way the evaluator expands them:
/// each outermost balanced brace pair, so a placeholder can hold braces of its own (a ternary whose
/// arms are string literals with placeholders of their own). A <c>{</c> with no matching close is
/// literal text.
/// </summary>
public static class TemplatePlaceholders
{
    /// <summary>The placeholders of <paramref name="template"/>, in order.</summary>
    public static IEnumerable<TemplatePlaceholder> Find(string template)
    {
        var i = 0;
        while (i < template.Length)
        {
            if (template[i] != '{')
            {
                i++;
                continue;
            }

            var depth = 1;
            var j = i + 1;
            while (j < template.Length && depth > 0)
            {
                if (template[j] == '{')
                {
                    depth++;
                }
                else if (template[j] == '}')
                {
                    depth--;
                }

                if (depth > 0)
                {
                    j++;
                }
            }

            if (depth != 0)
            {
                i++;
                continue;
            }

            yield return new TemplatePlaceholder(i, template[(i + 1)..j]);
            i = j + 1;
        }
    }
}

using System.Text;

namespace Masterwork.Engine.Expressions;

/// <summary>What an <see cref="ExpressionToken"/> is.</summary>
public enum ExpressionTokenKind
{
    /// <summary>An integer literal.</summary>
    Integer,

    /// <summary>A double-quoted string literal.</summary>
    String,

    /// <summary>A name: a variable, function, method, property, record field or keyword.</summary>
    Identifier,

    /// <summary>An operator or bracket.</summary>
    Punctuation,

    /// <summary>The end of the source, always the last token.</summary>
    End,
}

/// <summary>One token of an MWS expression, with where it sits in the source.</summary>
/// <param name="Kind">What the token is.</param>
/// <param name="Text">The token's source text; for a string literal, its quotes and escapes included.</param>
/// <param name="Value">For a string literal, its decoded content; otherwise <paramref name="Text"/>.</param>
/// <param name="Start">The offset of the token's first character in the source.</param>
/// <param name="End">The offset just past the token's last character.</param>
public readonly record struct ExpressionToken(ExpressionTokenKind Kind, string Text, string Value, int Start, int End);

/// <summary>Splits MWS expression text into tokens, the first step of <see cref="ExpressionParser"/>.</summary>
public static class ExpressionTokenizer
{
    /// <summary>Tokenizes <paramref name="source"/>, ending with an <see cref="ExpressionTokenKind.End"/> token.</summary>
    /// <exception cref="ExprParseException">The source has an unterminated string or an unknown character.</exception>
    public static IReadOnlyList<ExpressionToken> Tokenize(string source)
    {
        var tokens = new List<ExpressionToken>();
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            var start = i;
            if (char.IsDigit(c))
            {
                while (i < source.Length && char.IsDigit(source[i]))
                {
                    i++;
                }

                tokens.Add(Token(ExpressionTokenKind.Integer, source, start, i));
                continue;
            }

            if (c == '"')
            {
                i++;
                var value = new StringBuilder();
                while (i < source.Length && source[i] != '"')
                {
                    if (source[i] == '\\' && i + 1 < source.Length)
                    {
                        value.Append(source[i + 1]);
                        i += 2;
                    }
                    else
                    {
                        value.Append(source[i]);
                        i++;
                    }
                }

                if (i >= source.Length)
                {
                    throw new ExprParseException("Unterminated string literal");
                }

                i++; // closing quote
                tokens.Add(new ExpressionToken(ExpressionTokenKind.String, source[start..i], value.ToString(), start, i));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                {
                    i++;
                }

                tokens.Add(Token(ExpressionTokenKind.Identifier, source, start, i));
                continue;
            }

            if (i + 1 < source.Length && source.Substring(i, 2) is "==" or "!=" or "<=" or ">=" or "&&" or "||" or "..")
            {
                i += 2;
                tokens.Add(Token(ExpressionTokenKind.Punctuation, source, start, i));
                continue;
            }

            if ("(){}[].,:?!<>+-*/%^".Contains(c))
            {
                i++;
                tokens.Add(Token(ExpressionTokenKind.Punctuation, source, start, i));
                continue;
            }

            throw new ExprParseException($"Unexpected character '{c}' at position {i}");
        }

        tokens.Add(new ExpressionToken(ExpressionTokenKind.End, "", "", source.Length, source.Length));
        return tokens;
    }

    private static ExpressionToken Token(ExpressionTokenKind kind, string source, int start, int end)
    {
        var text = source[start..end];
        return new ExpressionToken(kind, text, text, start, end);
    }
}

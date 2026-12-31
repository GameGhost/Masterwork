using System.Text;
using System.Text.RegularExpressions;

namespace Masterwork.Translation;

/// <summary>The result of normalizing one string's French typography.</summary>
/// <param name="Value">The normalized string; equal to the input when nothing needed fixing.</param>
/// <param name="Rules">A description of each rule that changed something, in a stable order.</param>
public sealed record TypographyResult(string Value, IReadOnlyList<string> Rules)
{
    public bool Changed => Rules.Count > 0;
}

/// <summary>
/// Normalizes French punctuation spacing: a narrow non-breaking space before <c>?</c> <c>!</c>
/// <c>;</c>, a non-breaking space before <c>:</c> and inside « », and a non-breaking space where an
/// amount is already spaced from its <c>$</c> or <c>PV</c>. Only spacing changes, so a fixed string
/// keeps its origin. A run such as <c>?!</c> takes one space, before its first mark.
/// Placeholders and (in resx) HTML tags are left alone, and so are URLs, HTML entities
/// (<c>&amp;amp;</c>), <c>&lt;!</c> and a colon between digits or placeholders, such as a time. A
/// space just inside « » stays a non-breaking space even before <c>?</c> or <c>!</c>, so a normalized
/// string normalizes to itself.
/// </summary>
public static partial class FrenchTypography
{
    public const string NarrowNonBreakingSpaceBeforeHighPunctuation = "narrow non-breaking space before ? ! ;";
    public const string NonBreakingSpaceBeforeColon = "non-breaking space before :";
    public const string NonBreakingSpaceInsideGuillemets = "non-breaking space inside « »";
    public const string NonBreakingSpaceBeforeUnit = "non-breaking space between an amount and $ or PV";

    private const char Nbsp = '\u00A0';
    private const char NarrowNbsp = '\u202F';

    public static TypographyResult Normalize(string value, TranslationFileKind kind)
    {
        var text = new TranslationText(value, kind);
        var code = CodeSpans(value);
        var rules = new HashSet<string>();
        var sb = new StringBuilder(value.Length + 4);

        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (text.IsProtected(i))
            {
                sb.Append(c);
                continue;
            }

            if (IsSpace(c))
            {
                var end = i;
                while (end < value.Length && !text.IsProtected(end) && IsSpace(value[end]))
                {
                    end++;
                }

                var run = value[i..end];
                var next = end < value.Length && !text.IsProtected(end) ? value[end] : '\0';
                var afterGuillemet = i > 0 && !text.IsProtected(i - 1) && value[i - 1] == '«';
                if (next == '»' || afterGuillemet)
                {
                    AppendNbsp(sb, run, rules, NonBreakingSpaceInsideGuillemets);
                }
                else if (IsHighPunctuation(next))
                {
                    AppendSpace(sb, run, rules, NarrowNonBreakingSpaceBeforeHighPunctuation, NarrowNbsp);
                }
                else if (next == ':' && IsSpacedColon(text, end))
                {
                    AppendNbsp(sb, run, rules, NonBreakingSpaceBeforeColon);
                }
                else if (JoinsAmountToUnit(text, code, i, end))
                {
                    AppendNbsp(sb, run, rules, NonBreakingSpaceBeforeUnit);
                }
                else
                {
                    sb.Append(run);
                }

                i = end - 1;
                continue;
            }

            // A space run before these was already handled above.
            var glued = i > 0 && !IsSpace(value[i - 1]);
            if (c == ':' && glued && IsSpacedColon(text, i))
            {
                rules.Add(NonBreakingSpaceBeforeColon);
                sb.Append(Nbsp);
            }
            else if (IsHighPunctuation(c) && glued && !code[i] && !IsHighPunctuation(value[i - 1]) && value[i - 1] != '«')
            {
                rules.Add(NarrowNonBreakingSpaceBeforeHighPunctuation);
                sb.Append(NarrowNbsp);
            }
            else if (c == '»' && glued && value[i - 1] != '«')
            {
                rules.Add(NonBreakingSpaceInsideGuillemets);
                sb.Append(Nbsp);
            }

            sb.Append(c);
            if (c == '«' && i + 1 < value.Length && !IsSpace(value[i + 1]))
            {
                rules.Add(NonBreakingSpaceInsideGuillemets);
                sb.Append(Nbsp);
            }
        }

        string[] order = [NarrowNonBreakingSpaceBeforeHighPunctuation, NonBreakingSpaceBeforeColon, NonBreakingSpaceInsideGuillemets, NonBreakingSpaceBeforeUnit];
        return new TypographyResult(sb.ToString(), order.Where(rules.Contains).ToList());
    }

    private static bool IsSpace(char c) => c is ' ' or Nbsp or NarrowNbsp or '\t';

    private static bool IsHighPunctuation(char c) => c is '?' or '!' or ';';

    // A URL, an HTML entity or "<!", whose punctuation is syntax rather than prose.
    [GeneratedRegex(@"\S*://\S*|&(?:#[0-9]+|#[xX][0-9A-Fa-f]+|[A-Za-z][A-Za-z0-9]*);|<!")]
    private static partial Regex CodePattern();

    private static bool[] CodeSpans(string value)
    {
        var code = new bool[value.Length];
        foreach (Match m in CodePattern().Matches(value))
        {
            Array.Fill(code, true, m.Index, m.Length);
        }

        return code;
    }

    // A colon that French spaces: not a URL's "://", not one after another colon, and not a time
    // or ratio, where a digit or placeholder sits on both sides ("12:30", "{0}:{1}").
    private static bool IsSpacedColon(TranslationText text, int index)
    {
        var value = text.Value;
        if (index == 0 || value[index - 1] == ':' || string.CompareOrdinal(value, index + 1, "//", 0, 2) == 0)
        {
            return false;
        }

        var numberBefore = IsDigitOrPlaceholder(text, index - 1, '}');
        var numberAfter = index + 1 < value.Length && IsDigitOrPlaceholder(text, index + 1, '{');
        return !(numberBefore && numberAfter);
    }

    // Whether the spaces from start to end sit between an amount (a digit or placeholder) and "$" or
    // "PV", looking past emphasis markers on both sides. A "$" with a number after it is that number's.
    private static bool JoinsAmountToUnit(TranslationText text, bool[] code, int start, int end)
    {
        var value = text.Value;
        var amountEnd = start;
        foreach (var marker in text.Markers.Reverse())
        {
            if (marker.Index + marker.Token.Length == amountEnd)
            {
                amountEnd = marker.Index;
            }
        }

        var unit = end;
        foreach (var marker in text.Markers)
        {
            if (marker.Index == unit)
            {
                unit += marker.Token.Length;
            }
        }

        if (amountEnd == 0 || unit >= value.Length || code[amountEnd - 1] || code[unit] || text.IsProtected(unit)
            || !IsDigitOrPlaceholder(text, amountEnd - 1, '}'))
        {
            return false;
        }

        if (value[unit] == '$')
        {
            return unit + 1 == value.Length || !IsDigitOrPlaceholder(text, unit + 1, '{');
        }

        return string.CompareOrdinal(value, unit, "PV", 0, 2) == 0
            && (unit + 2 == value.Length || !char.IsLetterOrDigit(value[unit + 2]));
    }

    // Whether a digit, or the given brace of a placeholder, is at index.
    private static bool IsDigitOrPlaceholder(TranslationText text, int index, char brace) =>
        text.IsProtected(index) ? text.Value[index] == brace : char.IsDigit(text.Value[index]);

    private static void AppendNbsp(StringBuilder sb, string run, HashSet<string> rules, string rule) =>
        AppendSpace(sb, run, rules, rule, Nbsp);

    // Replaces a run of spaces with one space character, reporting the rule unless the run already was it.
    private static void AppendSpace(StringBuilder sb, string run, HashSet<string> rules, string rule, char space)
    {
        if (run != space.ToString())
        {
            rules.Add(rule);
        }

        sb.Append(space);
    }
}

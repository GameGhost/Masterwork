using System.Globalization;
using System.Text.RegularExpressions;

namespace Masterwork.Translation;

/// <summary>A term match whose letter case differs from the term base's spelling, and what it becomes.</summary>
internal sealed record TermCaseChange(string From, string To);

/// <summary>The translation with each term's letter case restored, and the changes that made it.</summary>
internal sealed record TermRecasing(string Value, IReadOnlyList<TermCaseChange> Changes);

/// <summary>
/// Restores a term's letter case from its term-base <see cref="TermRule.Translation"/>, so the
/// <c>term-case</c> check and the fixer agree on every string. Only terms the source uses are
/// considered, so an ordinary word that spells a term (« faire connaissance ») keeps its case; a term
/// spelled with a capital counts as used only where the source capitalizes it other than to start a
/// sentence. A match is recased only when it is a whole word that spells the translation in the
/// locale's casing rules but differs in case; any other variant the target pattern allows is left
/// alone, and so is a match in all caps unless the term is spelled that way. Its first letter is
/// never lowercased at a possible sentence start, and matches of two terms that overlap and disagree
/// on a letter's case are both left alone.
/// </summary>
internal static class TermCasing
{
    private static readonly char[] SentenceOpeners = ['.', '!', '?', '…', '¡', '¿', '«', '"', '“'];

    /// <summary>One term match and the letters it should have.</summary>
    /// <param name="AnyCaseAt">The offset of a letter whose case this term leaves open (a lowercase term at a possible sentence start), or -1.</param>
    private sealed class Proposal(int termIndex, int start, string matched, char[] desired, int anyCaseAt)
    {
        public int TermIndex { get; } = termIndex;

        public int Start { get; } = start;

        public int End => Start + Desired.Length;

        public string Matched { get; } = matched;

        public char[] Desired { get; } = desired;

        public int AnyCaseAt { get; } = anyCaseAt;

        public bool Conflicted { get; set; }

        public bool Wants(int at, out char letter)
        {
            letter = Desired[at - Start];
            return at - Start != AnyCaseAt;
        }
    }

    public static TermRecasing Recase(TranslationText source, TranslationText target, TermBase termBase, TranslationLocale locale)
    {
        var textInfo = locale.Culture.TextInfo;
        var markers = MarkerOffsets(target);
        var proposals = new List<Proposal>();
        for (var t = 0; t < termBase.Terms.Count; t++)
        {
            var term = termBase.Terms[t];
            if (term.Translation is not { } translation || !UsesTerm(source, term, translation))
            {
                continue;
            }

            foreach (Match m in term.Target.Matches(target.Plain))
            {
                if (m.Length == translation.Length && IsWholeWord(target.Plain, m) && SameIgnoringCase(m.Value, translation, textInfo)
                    && !(IsAllCaps(m.Value, textInfo) && !IsAllCaps(translation, textInfo)))
                {
                    var desired = translation.ToCharArray();
                    var anyCaseAt = LowercaseLetterAtSentenceStart(target, markers, textInfo, m.Index, desired);
                    if (anyCaseAt >= 0)
                    {
                        desired[anyCaseAt] = m.Value[anyCaseAt];
                    }

                    proposals.Add(new Proposal(t, m.Index, m.Value, desired, anyCaseAt));
                }
            }
        }

        MarkConflicts(proposals);

        var value = target.Value.ToCharArray();
        var changes = new List<TermCaseChange>();
        foreach (var p in proposals.Where(p => !p.Conflicted).OrderBy(p => p.Start))
        {
            var to = new string(p.Desired);
            if (to == p.Matched)
            {
                continue;
            }

            for (var at = p.Start; at < p.End; at++)
            {
                if (p.Wants(at, out var letter))
                {
                    value[target.ValueIndex(at)] = letter;
                }
            }

            changes.Add(new TermCaseChange(p.Matched, to));
        }

        return new TermRecasing(new string(value), changes);
    }

    // Whether the source uses the term. A term spelled with a capital counts only where the source
    // capitalizes it too, since its lowercase use is the ordinary word ("a failed experiment"); a
    // capital that only starts a sentence doesn't count.
    private static bool UsesTerm(TranslationText source, TermRule term, string translation)
    {
        var matches = term.Source.Matches(source.Plain);
        if (!translation.Any(char.IsUpper))
        {
            return matches.Count > 0;
        }

        var markers = MarkerOffsets(source);
        return matches.Any(m => m.Value.Skip(1).Any(char.IsUpper)
            || (m.Value.Length > 0 && char.IsUpper(m.Value[0]) && !AtPossibleSentenceStart(source, markers, m.Index)));
    }

    private static HashSet<int> MarkerOffsets(TranslationText text) =>
        text.Markers.SelectMany(m => Enumerable.Range(m.Index, m.Token.Length)).ToHashSet();

    private static bool IsWholeWord(string text, Match m) =>
        (m.Index == 0 || !char.IsLetter(text[m.Index - 1])) && (m.Index + m.Length == text.Length || !char.IsLetter(text[m.Index + m.Length]));

    private static bool SameIgnoringCase(string a, string b, TextInfo textInfo)
    {
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i] && textInfo.ToLower(a[i]) != textInfo.ToLower(b[i]) && textInfo.ToUpper(a[i]) != textInfo.ToUpper(b[i]))
            {
                return false;
            }
        }

        return true;
    }

    // At least two cased letters, all uppercase: text set in capitals for emphasis.
    private static bool IsAllCaps(string s, TextInfo textInfo)
    {
        var cased = s.Where(c => textInfo.ToUpper(c) != textInfo.ToLower(c)).ToList();
        return cased.Count >= 2 && cased.All(c => textInfo.ToUpper(c) == c);
    }

    // The offset of the term's first letter when the term spells it lowercase and it sits at a
    // possible sentence start, else -1. Strings are spliced mid-sentence, so the start of one counts.
    // Placeholders, tags and emphasis markers are skipped like spaces when looking back.
    private static int LowercaseLetterAtSentenceStart(TranslationText text, HashSet<int> markers, TextInfo textInfo, int start, char[] desired)
    {
        var first = Array.FindIndex(desired, char.IsLetter);
        if (first < 0 || textInfo.ToLower(desired[first]) != desired[first] || textInfo.ToUpper(desired[first]) == desired[first])
        {
            return -1;
        }

        return AtPossibleSentenceStart(text, markers, start + first) ? first : -1;
    }

    // Whether the plain-text offset starts the string or follows a sentence opener, looking back past
    // spaces, placeholders, tags and emphasis markers.
    private static bool AtPossibleSentenceStart(TranslationText text, HashSet<int> markers, int plainIndex)
    {
        var i = text.ValueIndex(plainIndex) - 1;
        while (i >= 0 && (char.IsWhiteSpace(text.Value[i]) || text.IsProtected(i) || markers.Contains(i)))
        {
            i--;
        }

        return i < 0 || SentenceOpeners.Contains(text.Value[i]);
    }

    private static void MarkConflicts(List<Proposal> proposals)
    {
        foreach (var a in proposals)
        {
            foreach (var b in proposals.Where(b => b.TermIndex > a.TermIndex && b.Start < a.End && a.Start < b.End))
            {
                for (var at = Math.Max(a.Start, b.Start); at < Math.Min(a.End, b.End); at++)
                {
                    if (a.Wants(at, out var aLetter) && b.Wants(at, out var bLetter) && aLetter != bLetter)
                    {
                        a.Conflicted = b.Conflicted = true;
                        break;
                    }
                }
            }
        }
    }
}

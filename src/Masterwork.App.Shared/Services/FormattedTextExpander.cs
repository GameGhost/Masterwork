using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;

namespace Masterwork.App.Shared.Services;

/// <inheritdoc cref="IFormattedTextExpander"/>
public sealed partial class FormattedTextExpander(IAssetResolver assetResolver) : IFormattedTextExpander
{
    [GeneratedRegex(@"\{icon:([A-Za-z0-9_]+)\}")]
    private static partial Regex IconRefPattern();

    // Matches the icon-ref placeholders ExpandAsync masks real refs to before emphasis-matching
    // (see below) — \0 can never appear in restext content, so this can't collide with anything.
    [GeneratedRegex("\0(\\d+)\0")]
    private static partial Regex IconPlaceholderPattern();

    // Matches **bold** or _italic_ spans. Content is non-greedy so "**a** and **b**" produces two
    // spans rather than one spanning "a** and **b". Only one of the two alternatives' groups will
    // have participated in any given match.
    [GeneratedRegex(@"\*\*(?<bold>[\s\S]*?)\*\*|_(?<italic>[\s\S]*?)_")]
    private static partial Regex EmphasisPattern();

    // Punctuation that must stay on an icon's line, with any French non-breaking spaces before it.
    [GeneratedRegex(@"\G(?:[\u00A0\u202F]*[.,;:!?)\]»…”’])+")]
    private static partial Regex PunctuationPattern();

    // An open <strong>/<em>. Compared by reference: two adjacent bold spans are two elements.
    private sealed class Emphasis(string tag, Emphasis? parent)
    {
        public string Tag => tag;
        public Emphasis? Parent => parent;
        public int Depth { get; } = (parent?.Depth ?? 0) + 1;
    }

    // A stretch of output inside one emphasis: text still to be HTML-encoded, or a resolved icon's
    // finished <img>.
    private readonly record struct Piece(string Content, bool IsIcon, Emphasis? Emphasis);

    /// <inheritdoc/>
    public async Task<MarkupString> ExpandAsync(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return new MarkupString(string.Empty);
        }

        // Emphasis spans must be matched across the *whole* string, not per icon-split segment —
        // otherwise a **/_ pair that wraps an {icon:...} ref (opening delimiter before the icon,
        // closing delimiter after, e.g. "_(...{icon:creepy_icon}...)_") never sees its own closing
        // half, since each half would land in a different icon-split segment and neither matches
        // alone. But icon slugs commonly contain underscores themselves (creepy_icon,
        // s1_hearttoken), which the italic regex would misread as a delimiter mid-slug if run
        // directly on the raw string. So: mask real icon refs out to a delimiter-free placeholder
        // first, run emphasis-matching on the masked string, then expand placeholders back to
        // <img> tags per resulting segment (plain or inside a <strong>/<em>).
        var icons = new List<string>();
        var masked = IconRefPattern().Replace(value, m =>
        {
            icons.Add(m.Groups[1].Value);
            return $"\0{icons.Count - 1}\0";
        });

        var pieces = new List<Piece>();
        await AddEmphasisAsync(pieces, masked, icons, emphasis: null);
        return new MarkupString(Write(pieces));
    }

    // Matches EmphasisPattern's top-level (non-overlapping) spans within `segment` and adds
    // each inside a <strong>/<em>, recursing into a matched span's own inner content afterward to catch
    // the OTHER emphasis type nested inside it. Regex.Matches finds every non-overlapping
    // top-level span in `segment` in one pass, so the plain text BETWEEN matches never has
    // further emphasis of its own left to find — but a matched span's own captured inner text can
    // still contain more, since it was consumed whole by the outer match's non-greedy `[\s\S]*?`
    // and never independently revisited. Real occurrence: A Time of War's Reign3_005,
    // "_...Choose one **animal token** and return it...player._" — the only other underscore in
    // the whole string is the italic span's own closing one, so the non-greedy italic match spans
    // the entire sentence, and "**animal token**" sits entirely inside that one match's own
    // group — never revisited as its own top-level match without this recursive pass. Always
    // terminates: each recursive call's `segment` is the trimmed interior of a match strictly
    // shorter than its own enclosing `segment`.
    private async Task AddEmphasisAsync(List<Piece> pieces, string segment, List<string> icons, Emphasis? emphasis)
    {
        var lastIndex = 0;
        foreach (Match match in EmphasisPattern().Matches(segment))
        {
            await AddSegmentAsync(pieces, segment[lastIndex..match.Index], icons, emphasis);

            var isBold = match.Groups["bold"].Success;
            var inner = isBold ? match.Groups["bold"].Value : match.Groups["italic"].Value;
            var trimmed = inner.Trim();
            if (trimmed.Length == 0)
            {
                // A span with nothing but whitespace between its delimiters is left as plain
                // (encoded) text — there's nothing to emphasize.
                await AddSegmentAsync(pieces, match.Value, icons, emphasis);
            }
            else
            {
                // Tolerant of malformed input: whitespace sitting just inside the delimiters
                // (e.g. "**Test markdown **", which the extractor and hand-authored restext are
                // also being cleaned up to avoid — see MwsExprHelper.WrapEmphasis) is trimmed from
                // the tagged content and re-emitted outside the tag, rather than left inside
                // <strong>/<em> or rejected outright.
                var lead = inner[..(inner.Length - inner.TrimStart().Length)];
                var trail = inner[inner.TrimEnd().Length..];
                var tag = isBold ? "strong" : "em";
                await AddSegmentAsync(pieces, lead, icons, emphasis);
                await AddEmphasisAsync(pieces, trimmed, icons, new Emphasis(tag, emphasis));
                await AddSegmentAsync(pieces, trail, icons, emphasis);
            }

            lastIndex = match.Index + match.Length;
        }

        await AddSegmentAsync(pieces, segment[lastIndex..], icons, emphasis);
    }

    // Adds `segment` as plain text, with its icon placeholders expanded back to <img> tags. An icon
    // that can't be resolved stays text.
    private async Task AddSegmentAsync(List<Piece> pieces, string segment, List<string> icons, Emphasis? emphasis)
    {
        var lastIndex = 0;
        foreach (Match match in IconPlaceholderPattern().Matches(segment))
        {
            AddText(segment[lastIndex..match.Index]);

            var slug = icons[int.Parse(match.Groups[1].Value)];
            var url = await assetResolver.ResolveAsync($"icon://{slug}");
            if (url is not null)
            {
                pieces.Add(new Piece(
                    $"<img src=\"{WebUtility.HtmlEncode(url)}\" alt=\"{WebUtility.HtmlEncode(slug)}\" class=\"mws-inline-icon\" />",
                    IsIcon: true,
                    emphasis));
            }
            else
            {
                AddText($"{{icon:{slug}}}");
            }

            lastIndex = match.Index + match.Length;
        }

        AddText(segment[lastIndex..]);

        void AddText(string text)
        {
            if (text.Length > 0)
            {
                pieces.Add(new Piece(text, IsIcon: false, emphasis));
            }
        }
    }

    // Writes the pieces as HTML. A browser can break a line on either side of an image, whatever
    // character is next to it, so an icon and the punctuation after it go in one element that
    // app.css keeps from wrapping. When they're in different emphasis ("**2 {icon:x}**."), the
    // emphasis is closed before that element and opened again inside it.
    private static string Write(List<Piece> pieces)
    {
        var sb = new StringBuilder();
        Emphasis? open = null;
        for (var i = 0; i < pieces.Count; i++)
        {
            var kept = pieces[i].IsIcon ? PunctuationAfter(pieces, i) : [];
            if (kept.Count == 0)
            {
                WritePiece(pieces[i]);
                continue;
            }

            var shared = kept.Aggregate(pieces[i].Emphasis, (emphasis, piece) => CommonAncestor(emphasis, piece.Emphasis));
            MoveTo(shared);
            sb.Append("<span class=\"mws-icon-with-punctuation\">");
            WritePiece(pieces[i]);
            kept.ForEach(WritePiece);
            MoveTo(shared);
            sb.Append("</span>");

            // The last kept piece may be only the start of its text; the rest is written as usual.
            var last = i + kept.Count;
            var rest = pieces[last].Content[kept[^1].Content.Length..];
            if (rest.Length > 0)
            {
                WritePiece(pieces[last] with { Content = rest });
            }

            i = last;
        }

        MoveTo(null);
        return sb.ToString();

        void WritePiece(Piece piece)
        {
            MoveTo(piece.Emphasis);
            sb.Append(piece.IsIcon ? piece.Content : WebUtility.HtmlEncode(piece.Content));
        }

        // Closes and opens tags until `target` is the innermost open emphasis.
        void MoveTo(Emphasis? target)
        {
            var shared = CommonAncestor(open, target);
            for (; open != shared; open = open!.Parent)
            {
                sb.Append("</").Append(open!.Tag).Append('>');
            }

            var opening = new Stack<Emphasis>();
            for (var emphasis = target; emphasis != shared; emphasis = emphasis!.Parent)
            {
                opening.Push(emphasis!);
            }

            foreach (var emphasis in opening)
            {
                sb.Append('<').Append(emphasis.Tag).Append('>');
            }

            open = target;
        }
    }

    // The punctuation straight after the icon at `iconIndex`, one piece for each piece it covers.
    private static List<Piece> PunctuationAfter(List<Piece> pieces, int iconIndex)
    {
        var following = pieces.Skip(iconIndex + 1).TakeWhile(p => !p.IsIcon).ToList();
        var remaining = PunctuationPattern().Match(string.Concat(following.Select(p => p.Content))).Length;
        var kept = new List<Piece>();
        foreach (var piece in following)
        {
            if (remaining == 0)
            {
                break;
            }

            var length = Math.Min(remaining, piece.Content.Length);
            kept.Add(piece with { Content = piece.Content[..length] });
            remaining -= length;
        }

        return kept;
    }

    private static Emphasis? CommonAncestor(Emphasis? a, Emphasis? b)
    {
        while (a != b)
        {
            if ((a?.Depth ?? 0) >= (b?.Depth ?? 0))
            {
                a = a!.Parent;
            }
            else
            {
                b = b!.Parent;
            }
        }

        return a;
    }
}

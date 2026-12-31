namespace Masterwork.Authoring.Joins;

/// <summary>A place where two pieces of text join badly.</summary>
/// <param name="MissingSpace">Whether they run together; otherwise there's a space before a full stop or comma.</param>
/// <param name="Line">The line of the node that shows the second piece.</param>
/// <param name="Before">The piece before the join.</param>
/// <param name="After">The piece after it.</param>
/// <param name="Left">The end of what shows before the join.</param>
/// <param name="Right">The start of what shows after it.</param>
internal sealed record BrokenJoin(bool MissingSpace, int Line, Piece Before, Piece After, string Left, string Right);

/// <summary>The end of a line of text, as pieces are added to it, for reading what the next one meets.</summary>
internal sealed record Line
{
    // How much of the text to keep, for the message.
    private const int Kept = 40;

    private static readonly Piece Written = new((string?)null);

    /// <summary>A line with nothing on it.</summary>
    public static readonly Line Empty = new();

    private enum LinkPart
    {
        /// <summary>Not in or just after a link.</summary>
        None,

        /// <summary>In a link, before its label's first character.</summary>
        Start,

        /// <summary>In a link's label.</summary>
        Label,

        /// <summary>Right after a link.</summary>
        After,

        /// <summary>In a link that directly follows another, before its first character.</summary>
        StartAfterLink,
    }

    private string Shown { get; init; } = "";

    // The piece the end of the text is from, and the piece the next text is from.
    private Piece Last { get; init; } = Written;

    private Piece Next { get; init; } = Written;

    // Whether the next text is a different piece.
    private bool Meets { get; init; }

    private LinkPart Link { get; init; }

    /// <summary>This line with a part added, from the node on line <paramref name="source"/>, reporting a join it breaks.</summary>
    public Line Add(Part part, int source, Action<BrokenJoin> report)
    {
        var line = part.Starts is { } piece ? this with { Next = piece, Meets = true } : this;
        var text = PieceText.Shown(part.Text);
        if (Link is LinkPart.Start or LinkPart.StartAfterLink)
        {
            // A button drops the spaces at its label's edges, so they separate nothing.
            text = text.TrimStart();
        }

        if (text.Length == 0)
        {
            return line;
        }

        if (line.Meets && !string.IsNullOrWhiteSpace(line.Shown) && Link != LinkPart.StartAfterLink)
        {
            var spaceBeforeStop = PieceText.SpaceBeforeStop(line.Shown, text);
            if (spaceBeforeStop || PieceText.MissingSpace(line.Shown, text))
            {
                report(new BrokenJoin(!spaceBeforeStop, source, line.Last, line.Next, line.Shown, text.Length > Kept ? text[..Kept] : text));
            }
        }

        var shown = line.Shown + text;
        return line with
        {
            Shown = shown.Length > Kept ? shown[^Kept..] : shown,
            Last = string.IsNullOrWhiteSpace(text) ? line.Last : line.Next,
            Meets = false,
            Link = Link is LinkPart.None or LinkPart.After ? LinkPart.None : LinkPart.Label,
        };
    }

    /// <summary>This line where a link starts.</summary>
    public Line OpenLink() => this with { Link = Link == LinkPart.After ? LinkPart.StartAfterLink : LinkPart.Start };

    /// <summary>This line where a link ends.</summary>
    public Line CloseLink() => this with { Shown = Link == LinkPart.Label ? Shown.TrimEnd() : Shown, Link = LinkPart.After };
}

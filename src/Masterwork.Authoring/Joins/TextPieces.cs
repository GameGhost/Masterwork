using Masterwork.Engine;

namespace Masterwork.Authoring.Joins;

/// <summary>A piece of text that a module's author wrote in one place: a restext string, or text written in the YAML.</summary>
/// <param name="Key">The restext key, or null for text written in the YAML.</param>
internal sealed record Piece(string? Key);

/// <summary>Some of the text a value shows.</summary>
/// <param name="Text">The characters, which can be none.</param>
/// <param name="Starts">
/// The piece it's from, when that isn't the piece the text before it is from. Null for text that carries
/// on the same piece, such as a player's name put into it.
/// </param>
internal sealed record Part(string Text, Piece? Starts);

/// <summary>One value an expression can give.</summary>
/// <param name="Constant">The value itself, when it's a literal with nothing to fill in. A <c>restext://</c> reference stays one.</param>
/// <param name="Parts">What it shows.</param>
internal sealed record Alternative(StoryValue? Constant, IReadOnlyList<Part> Parts)
{
    /// <summary>A value nothing is known about, such as a player's name. It's taken to show a word.</summary>
    public static readonly Alternative Unknown = new(null, [new Part(PieceText.Word, null)]);

    /// <summary>A number that isn't known.</summary>
    public static readonly Alternative UnknownNumber = new(null, [new Part(PieceText.Number, null)]);

    /// <summary>The value written out, to tell whether two are the same.</summary>
    public string Key { get; } = string.Join('\u0003', Parts.Select(p => $"{p.Starts?.Key}{(p.Starts is null ? "" : "|")}{p.Text}"));

    /// <summary>Whether any of it is a piece of its own.</summary>
    public bool HasPieces => Parts.Any(p => p.Starts is not null);
}

/// <summary>What's known about a value: everything it can be.</summary>
/// <param name="Alternatives">The values it can be; for an array, the items it can hold.</param>
/// <param name="IsList">Whether it's an array.</param>
internal sealed record Known(IReadOnlyList<Alternative> Alternatives, bool IsList = false)
{
    /// <summary>More alternatives than this are taken as one unknown value, so that combining them stays quick.</summary>
    public const int Limit = 200;

    public static readonly Known Nothing = new([Alternative.Unknown]);

    /// <summary>Some number.</summary>
    public static readonly Known Number = new([Alternative.UnknownNumber]);

    public string Key { get; } = $"{(IsList ? "list" : "")}{string.Join('\u0004', Alternatives.Select(a => a.Key))}";

    public static Known Of(IEnumerable<Alternative> alternatives, bool isList = false)
    {
        var distinct = alternatives.DistinctBy(a => a.Key).Take(Limit + 1).ToList();
        return distinct.Count > Limit ? Nothing : new Known(distinct, isList);
    }
}

/// <summary>How the characters of a piece of text count where it meets another.</summary>
internal static class PieceText
{
    /// <summary>Stands for a word that isn't known, or for an icon.</summary>
    public const string Word = "\uFFFC";

    /// <summary>Stands for a number that isn't known.</summary>
    public const string Number = "\uFFFB";

    /// <summary>Stands for text a locale doesn't have. Nothing is said about what meets it.</summary>
    public const string Missing = "\uFFFE";

    private const string Opening = Missing + "([{«“‘¿¡-–—/'’";
    private const string Closing = Missing + ".,;:!?…)]}»”’'%-–—/。，、！？；：）」』";
    private const string Stops = ".,。，、";

    /// <summary>The text as it shows, without its formatting marks.</summary>
    public static string Shown(string text) => text.Replace("**", "").Replace("_", "");

    /// <summary>Whether a join leaves a space before a full stop or comma. An ellipsis or a decimal can follow one.</summary>
    public static bool SpaceBeforeStop(string left, string right)
    {
        var next = right.TrimStart();
        return next.Length > 0 && Stops.Contains(next[0]) && (char.IsWhiteSpace(left[^1]) || char.IsWhiteSpace(right[0])) &&
               !(next.Length > 1 && (next[1] == '.' || char.IsAsciiDigit(next[1])));
    }

    /// <summary>Whether two words run together at a join.</summary>
    public static bool MissingSpace(string left, string right)
    {
        var (before, after) = (left[^1], right[0]);
        return !char.IsWhiteSpace(before) && !char.IsWhiteSpace(after) &&
               !Opening.Contains(before) && !Closing.Contains(after) &&
               !(before == '"' && Opens(left)) && !(after == '"' && Closes(right)) &&
               !IsNumber(before, after) && !IsNumber(after, before);
    }

    // The digits of one number can be in two pieces, such as "1" and the "863" after it.
    private static bool IsNumber(char number, char digit) => number == Number[0] && (digit == Number[0] || char.IsAsciiDigit(digit));

    // A straight quote opens a quotation when it follows a space, or nothing.
    private static bool Opens(string left) => left.Length == 1 || char.IsWhiteSpace(left[^2]) || "([—–".Contains(left[^2]);

    // It closes one when no word follows it.
    private static bool Closes(string right) => right.Length == 1 || !(char.IsLetterOrDigit(right[1]) || right[1] == Word[0] || right[1] == Number[0] || "¿¡(".Contains(right[1]));
}

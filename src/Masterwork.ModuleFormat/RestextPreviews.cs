using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Masterwork.ModuleFormat;

/// <summary>A restext value to preview, and where it is.</summary>
/// <param name="Link">The entry as a preview points at it, from the file the preview is in: <c>../en-US.restext:108</c>.</param>
/// <param name="Value">The entry's value.</param>
public readonly record struct RestextPreviewEntry(string Link, string Value);

/// <summary>A preview that isn't one of those that belong where it is.</summary>
/// <param name="Line">Its 1-based line.</param>
/// <param name="Expected">The previews that belong above the value it's on, or none when that has no reference to a known key.</param>
public sealed record StaleRestextPreview(int Line, IReadOnlyList<string> Expected);

/// <summary>
/// The generated comments above a passage's restext references, which show each value and where it is:
/// <c># ../en-US.restext:108 | "The hall"</c>. A line with several references gets one comment for each, with
/// its key: <c># ../en-US.restext:108 | Hall_Title | "The hall"</c>. The extractor writes them and the
/// authoring tools keep them current. The engine ignores them.
/// </summary>
public static partial class RestextPreviews
{
    private const int LongestPreview = 30;
    private const int ShortenedPreview = 25;

    /// <summary>
    /// <paramref name="yaml"/> with a current preview above every restext reference and no others. Only
    /// comments change.
    /// </summary>
    /// <param name="yaml">A passage's or layout's text.</param>
    /// <param name="find">The entry of a key, or null for a key to leave without a preview.</param>
    /// <exception cref="YamlException"><paramref name="yaml"/> isn't valid YAML.</exception>
    public static string Regenerate(string yaml, Func<string, RestextPreviewEntry?> find)
    {
        var (lines, inValue, references) = Read(yaml);
        var result = new List<string>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            if (!inValue[i] && IsPreview(lines[i]))
            {
                continue;
            }

            if (references.TryGetValue(i, out var keys))
            {
                var indent = lines[i][..^lines[i].TrimStart().Length];
                var end = lines[i].EndsWith('\r') ? "\r" : "";
                result.AddRange(Previews(keys, find).Select(p => indent + p + end));
            }

            result.Add(lines[i]);
        }

        return string.Join('\n', result);
    }

    /// <summary>
    /// The previews in <paramref name="yaml"/> with the wrong line or text for the reference they're above, or
    /// above none. A reference without a preview isn't reported.
    /// </summary>
    /// <inheritdoc cref="Regenerate"/>
    public static IReadOnlyList<StaleRestextPreview> FindStale(string yaml, Func<string, RestextPreviewEntry?> find)
    {
        var (lines, inValue, references) = Read(yaml);
        var stale = new List<StaleRestextPreview>();
        var previews = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim();
            if (!inValue[i] && IsPreview(text))
            {
                previews.Add(i);
            }
            else if (previews.Count > 0 && (inValue[i] || (text.Length > 0 && text[0] != '#')))
            {
                Compare(references.TryGetValue(i, out var keys) ? Previews(keys, find) : []);
            }
        }

        Compare([]);
        return stale;

        void Compare(List<string> expected)
        {
            stale.AddRange(previews.Where(p => !expected.Contains(lines[p].Trim())).Select(p => new StaleRestextPreview(p + 1, expected)));
            previews.Clear();
        }
    }

    /// <summary>
    /// A value as one line of a restext file: a line break in it, with the spaces around it, becomes a space. A
    /// value without one is unchanged.
    /// </summary>
    public static string ToSingleLine(string value) =>
        value.Contains('\n') ? LineBreaks().Replace(value, " ").Trim() : value;

    /// <summary>Whether a line is a preview comment, current or not.</summary>
    public static bool IsPreview(string line) => PreviewComment().IsMatch(line);

    private static List<string> Previews(List<string> keys, Func<string, RestextPreviewEntry?> find) =>
        [.. from key in keys
            let entry = find(key)
            where entry is not null
            select $"# {entry.Value.Link} | {(keys.Count > 1 ? key + " | " : "")}{Shorten(entry.Value.Value)}"];

    private static string Shorten(string value)
    {
        var escaped = ToSingleLine(value).Replace("\"", "\\\"");
        return escaped.Length <= LongestPreview ? $"\"{escaped}\"" : $"\"{escaped[..ShortenedPreview]}...\"";
    }

    // The file's lines, which of them carry on a value begun on an earlier line, so nothing in them is a comment
    // and none can go above them, and the keys each other line's values reference, in order.
    private static (string[] Lines, bool[] InValue, Dictionary<int, List<string>> References) Read(string yaml)
    {
        var lines = yaml.Split('\n');
        var inValue = new bool[lines.Length];
        var references = new Dictionary<int, List<string>>();
        var starts = new int[lines.Length];
        for (var i = 1; i < lines.Length; i++)
        {
            starts[i] = starts[i - 1] + lines[i - 1].Length + 1;
        }

        var parser = new Parser(new StringReader(yaml));
        while (parser.MoveNext())
        {
            if (parser.Current is not Scalar scalar)
            {
                continue;
            }

            // By offset, since YAML also counts a few Unicode characters as line breaks. A block value ends after its
            // last line break, where the next line starts.
            var first = LineAt((int)scalar.Start.Index);
            var isBlock = scalar.Style is ScalarStyle.Literal or ScalarStyle.Folded;
            var last = LineAt((int)scalar.End.Index - (isBlock ? 1 : 0));
            for (var i = first + 1; i <= last; i++)
            {
                inValue[i] = true;
            }

            while (first > 0 && inValue[first])
            {
                first--;
            }

            foreach (Match reference in Reference().Matches(scalar.Value))
            {
                if (!references.TryGetValue(first, out var keys))
                {
                    references[first] = keys = [];
                }

                keys.Add(reference.Groups[1].Value);
            }
        }

        return (lines, inValue, references);

        int LineAt(int offset)
        {
            var line = Array.BinarySearch(starts, offset);
            return line >= 0 ? line : ~line - 1;
        }
    }

    [GeneratedRegex(@"restext://([A-Za-z0-9_]+)")]
    private static partial Regex Reference();

    // The line number is optional: some written by hand have none.
    [GeneratedRegex(@"^\s*#\s*(\.\./)*[^\s/|]+\.restext(:\d+)?\s*\|\s*([A-Za-z0-9_]+\s*\|\s*)?""")]
    private static partial Regex PreviewComment();

    [GeneratedRegex(@"\s*\r?\n\s*")]
    private static partial Regex LineBreaks();
}

using System.Globalization;
using System.Text;

namespace Masterwork.Authoring.Names;

/// <summary>A string in a JSON document.</summary>
/// <param name="Value">The decoded string.</param>
/// <param name="Offsets">For each offset into <paramref name="Value"/>, where its source character sits in the document.</param>
/// <param name="IsName">Whether it's a property name rather than a value.</param>
/// <param name="Path">The property names leading to it, its own included when it's a value.</param>
internal sealed record JsonString(string Value, int[] Offsets, bool IsName, IReadOnlyList<string> Path);

/// <summary>Finds every string of a JSON document with where its characters sit.</summary>
internal static class JsonStrings
{
    /// <exception cref="FormatException">The text has an unterminated string.</exception>
    public static List<JsonString> Find(string text)
    {
        var result = new List<JsonString>();
        var frames = new Stack<Frame>();
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '{':
                    frames.Push(new Frame(IsObject: true));
                    break;
                case '[':
                    frames.Push(new Frame(IsObject: false));
                    break;
                case '}' or ']' when frames.Count > 0:
                    frames.Pop();
                    break;
                case ',' when frames.TryPeek(out var top) && top.IsObject:
                    top.ExpectingName = true;
                    break;
                case ':' when frames.TryPeek(out var top):
                    top.ExpectingName = false;
                    break;
                case '"':
                    var (value, offsets, end) = Read(text, i);
                    var isName = frames.TryPeek(out var frame) && frame.IsObject && frame.ExpectingName;
                    if (isName)
                    {
                        frame!.Name = value;
                    }

                    result.Add(new JsonString(value, offsets, isName, isName ? Path(frames).SkipLast(1).ToList() : Path(frames)));
                    i = end;
                    break;
            }
        }

        return result;
    }

    // Names of the enclosing properties, outermost first.
    private static List<string> Path(Stack<Frame> frames) =>
        frames.Reverse().Where(f => f.IsObject && f.Name is not null).Select(f => f.Name!).ToList();

    private static (string Value, int[] Offsets, int End) Read(string text, int quote)
    {
        var value = new StringBuilder();
        var offsets = new List<int>();
        var i = quote + 1;
        while (i < text.Length && text[i] != '"')
        {
            offsets.Add(i);
            if (text[i] != '\\' || i + 1 >= text.Length)
            {
                value.Append(text[i++]);
                continue;
            }

            var escaped = text[i + 1];
            if (escaped == 'u' && i + 6 <= text.Length)
            {
                value.Append((char)int.Parse(text.AsSpan(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 6;
                continue;
            }

            value.Append(escaped switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => escaped });
            i += 2;
        }

        if (i >= text.Length)
        {
            throw new FormatException($"Unterminated JSON string at offset {quote}.");
        }

        offsets.Add(i);
        return (value.ToString(), [.. offsets], i);
    }

    private sealed class Frame(bool IsObject)
    {
        public bool IsObject { get; } = IsObject;

        public bool ExpectingName { get; set; } = IsObject;

        public string? Name { get; set; }
    }
}

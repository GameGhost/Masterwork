using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Names;

/// <summary>Maps each character of a YAML scalar's value to where it sits in the file.</summary>
internal static class ScalarOffsets
{
    /// <summary>
    /// For each offset into <paramref name="node"/>'s value, the offset in <paramref name="text"/> of the
    /// source character that produced it (the value's length maps to the end of the scalar), or
    /// <see langword="null"/> if the two can't be lined up.
    /// </summary>
    public static int[]? Map(string text, YamlScalarNode node)
    {
        var value = node.Value ?? "";
        var r = (int)node.Start.Index;
        var end = Math.Min((int)node.End.Index, text.Length);
        switch (node.Style)
        {
            case ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted:
                r++;
                break;
            case ScalarStyle.Literal or ScalarStyle.Folded:
                r = text.IndexOf('\n', r) + 1;
                if (r == 0)
                {
                    return null;
                }

                break;
        }

        var map = new int[value.Length + 1];
        for (var d = 0; d < value.Length;)
        {
            if (r >= end)
            {
                return null;
            }

            var c = text[r];
            if (node.Style == ScalarStyle.DoubleQuoted && c == '\\' && r + 1 < end)
            {
                var escaped = text[r + 1];
                if (escaped is '\n' or '\r')
                {
                    r += 2;
                    continue;
                }

                map[d++] = r;
                r += escaped switch { 'x' => 4, 'u' => 6, 'U' => 10, _ => 2 };
            }
            else if (node.Style == ScalarStyle.SingleQuoted && c == '\'' && value[d] == '\'' && r + 1 < end && text[r + 1] == '\'')
            {
                map[d++] = r;
                r += 2;
            }
            else if (c == value[d])
            {
                map[d++] = r++;
            }
            else if (char.IsWhiteSpace(c))
            {
                r++;
            }
            else
            {
                return null;
            }
        }

        map[value.Length] = r;
        return map;
    }
}

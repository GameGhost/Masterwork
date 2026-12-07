using System.Text.RegularExpressions;

namespace Masterwork.ModuleFormat;

/// <summary>How a restext key is built from a passage ID.</summary>
public static partial class RestextKeys
{
    /// <summary>
    /// A passage ID's key form, the start of the restext keys built for that passage. A key must match
    /// <c>[A-Za-z_][A-Za-z0-9_]*</c> (<see cref="RestextResolver"/>'s <c>restext://Key</c> pattern), so each
    /// character outside <c>[A-Za-z0-9_]</c> becomes <c>_</c> and an ID that doesn't then start with an
    /// ASCII letter or <c>_</c> gets a <c>_</c> in front: <c>9Note</c> is <c>_9Note</c> and
    /// <c>ATOW-Preparations</c> is <c>ATOW_Preparations</c>. An ID that's already a valid key is its own
    /// key form. Only keys use it: navigation targets, file names and variables keep the ID as written.
    /// </summary>
    public static string FromPassageId(string passageId)
    {
        var sanitized = InvalidKeyChar().Replace(passageId, "_");
        return sanitized.Length > 0 && (char.IsAsciiLetter(sanitized[0]) || sanitized[0] == '_')
            ? sanitized
            : "_" + sanitized;
    }

    [GeneratedRegex(@"[^A-Za-z0-9_]")]
    private static partial Regex InvalidKeyChar();
}

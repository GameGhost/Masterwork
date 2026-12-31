using System.Globalization;

namespace Masterwork.ModuleFormat;

/// <summary>
/// A text map, from <c>textMaps:</c> in a variable file: the text shown for each value of a choice, a number
/// or a boolean. It isn't a variable. Its texts may hold placeholders, which are filled when one is read.
/// </summary>
public sealed record TextMapDef
{
    /// <summary>The text map's name.</summary>
    public required string Name { get; init; }

    /// <summary>What it's read with: <c>int</c>, <c>bool</c>, or a declared choice type.</summary>
    public required VarDef KeyType { get; init; }

    /// <summary>The text for each key, by the key as <see cref="TryParseKey"/> writes it.</summary>
    public required IReadOnlyDictionary<string, string> Texts { get; init; }

    /// <summary>The text for a key <see cref="Texts"/> doesn't have, an unset choice included, or <see langword="null"/> when none is declared.</summary>
    public string? Default { get; init; }

    /// <summary>
    /// Writes a declared key the one way a value of the key type is written (<c>02</c> is <c>2</c>), or
    /// returns <see langword="false"/> when it isn't one.
    /// </summary>
    public static bool TryParseKey(VarDef keyType, string text, out string key)
    {
        key = text;
        switch (keyType.VarType)
        {
            case VarKind.Integer when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number):
                key = number.ToString(CultureInfo.InvariantCulture);
                return true;
            case VarKind.Boolean when bool.TryParse(text, out var flag):
                key = flag ? "true" : "false";
                return true;
            default:
                return keyType.Values?.Contains(text) == true;
        }
    }
}

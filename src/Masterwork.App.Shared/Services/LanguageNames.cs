using System.Globalization;

namespace Masterwork.App.Shared.Services;

/// <summary>Names for language codes as shown in language pickers.</summary>
public static class LanguageNames
{
    /// <summary>
    /// <paramref name="code"/>'s name in its own language, capitalized, e.g. <c>"Français (Canada)"</c>
    /// for <c>fr-CA</c>. Returns the code itself when the platform doesn't know the culture.
    /// </summary>
    public static string Native(string code)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            var name = culture.NativeName;

            // A culture the platform has no data for comes back named after its own code, e.g. "xx (YY)".
            var language = Language(code);
            if (string.IsNullOrWhiteSpace(name) || culture.Equals(CultureInfo.InvariantCulture)
                || string.Equals(name, language, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(language + " (", StringComparison.OrdinalIgnoreCase))
            {
                return code;
            }

            return culture.TextInfo.ToUpper(name[0]) + name[1..];
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }

    /// <summary>
    /// <paramref name="code"/>'s name as a picker listing <paramref name="list"/> shows it: its own
    /// name without the region (<c>"Français"</c> for <c>fr-CA</c>), or with it
    /// (<see cref="Native"/>) when the list holds another variant of the same language.
    /// </summary>
    public static string InList(string code, IEnumerable<string> list)
    {
        var language = Language(code);
        var hasOtherVariant = list.Any(other =>
            string.Equals(Language(other), language, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(other, code, StringComparison.OrdinalIgnoreCase));
        if (hasOtherVariant)
        {
            return Native(code);
        }

        // A language the platform has no name for keeps its whole code.
        var name = Native(language);
        return name == language ? Native(code) : name;
    }

    private static string Language(string code) => code.Split('-')[0];
}

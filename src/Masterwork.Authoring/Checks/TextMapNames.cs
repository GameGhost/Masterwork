using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Checks;

/// <summary>The text maps a value reads, for checks that leave one that doesn't parse to <c>undeclared-variable</c>.</summary>
internal static class TextMapNames
{
    public static IEnumerable<string> In(ScalarRole role, string value)
    {
        try
        {
            return ModuleScanner.TextMapsIn(role, value).Select(n => n.Name);
        }
        catch (ExprParseException)
        {
            return [];
        }
    }
}

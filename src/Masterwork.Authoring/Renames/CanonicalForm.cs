using System.Text;
using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Renames;

/// <summary>
/// Prints values in a form that ignores how they're written but not what they mean: each expression
/// and placeholder as the engine parses it. Built with a map, it prints old names as their new ones,
/// so a value before a rename and the same value after print alike exactly when only names changed.
/// </summary>
internal sealed class CanonicalForm(IReadOnlyDictionary<string, string> variables, IReadOnlyDictionary<string, string> keys)
{
    private static readonly ExpressionParser Parser = new();

    /// <summary>A form that prints names as they are.</summary>
    public static CanonicalForm Identity { get; } = new(new Dictionary<string, string>(), new Dictionary<string, string>());

    public string Scalar(ScalarRole role, string value) => role switch
    {
        ScalarRole.VariableName or ScalarRole.Declaration => Variable(value),
        ScalarRole.Expression => Expression(value),
        ScalarRole.WrappedExpression => "${" + Expression(value[2..^1]) + "}",
        ScalarRole.Template => Template(value),
        _ => Text(value),
    };

    /// <summary>Display text: its plain parts with keys renamed, each placeholder parsed.</summary>
    public string Template(string template)
    {
        var result = new StringBuilder();
        var last = 0;
        foreach (var placeholder in TemplatePlaceholders.Find(template))
        {
            result.Append(Text(template[last..placeholder.Start]));
            result.Append(placeholder.IsIcon ? "{" + placeholder.Content + "}" : "{" + Expression(placeholder.Content) + "}");
            last = placeholder.End;
        }

        return result.Append(Text(template[last..])).ToString();
    }

    /// <summary>
    /// An expression as its parse tree. One that doesn't parse is never edited apart from its keys,
    /// so it prints as text.
    /// </summary>
    public string Expression(string source)
    {
        try
        {
            return "⟦" + Print(Parser.Parse(source)) + "⟧";
        }
        catch (ExprParseException)
        {
            return "unparsed:" + Text(source);
        }
    }

    /// <summary>Text in which only restext keys, replaced as whole tokens, can change.</summary>
    public string Text(string text) =>
        keys.Count == 0 ? text : Renamer.KeyToken().Replace(text, m => keys.TryGetValue(m.Value, out var name) ? name : m.Value);

    public string Variable(string name) => variables.TryGetValue(name, out var renamed) ? renamed : name;

    private string Print(Expr expr) => expr switch
    {
        Expr.IntLiteral n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Expr.StringLiteral s => "Str(" + Template(s.Value) + ")",
        Expr.BoolLiteral b => b.Value ? "true" : "false",
        Expr.VarRef v => "Var(" + Variable(v.Name) + ")",
        Expr.PropertyAccess p => Print(p.Target) + "." + p.Property,
        Expr.IndexAccess ix => Print(ix.Target) + "[" + Print(ix.Arg) + "]",
        Expr.Unary u => "(" + u.Op + Print(u.Operand) + ")",
        Expr.Binary b => "(" + Print(b.Left) + " " + b.Op + " " + Print(b.Right) + ")",
        Expr.Ternary t => "(" + Print(t.Condition) + " ? " + Print(t.WhenTrue) + " : " + Print(t.WhenFalse) + ")",
        Expr.MethodCall m => Print(m.Target) + "." + m.Method + "(" + string.Join(", ", m.Args.Select(Print)) + ")",
        Expr.FunctionCall f => f.Name + "(" + string.Join(", ", f.Args.Select(Print)) + ")",
        Expr.ArrayLiteral a => "[" + string.Join(", ", a.Elements.Select(e => e switch
        {
            ArrayElement.Spread spread => ".." + Print(spread.Value),
            ArrayElement.Item item => Print(item.Value),
            _ => throw new NotSupportedException(e.GetType().Name),
        })) + "]",
        Expr.RecordLiteral r => "{" + string.Join(", ", r.Properties.Select(p => p.Key + ": " + Print(p.Value))) + "}",
        _ => throw new NotSupportedException($"No canonical form for {expr.GetType().Name}."),
    };

    private string Print(IndexArg arg) => arg switch
    {
        IndexArg.Single s => (s.FromEnd ? "^" : "") + Print(s.Value),
        IndexArg.Range r => Bound(r.Start, r.StartFromEnd) + ".." + Bound(r.End, r.EndFromEnd),
        _ => throw new NotSupportedException(arg.GetType().Name),
    };

    private string Bound(Expr? bound, bool fromEnd) => bound is null ? "" : (fromEnd ? "^" : "") + Print(bound);
}

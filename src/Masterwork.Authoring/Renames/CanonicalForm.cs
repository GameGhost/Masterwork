using System.Text;
using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Renames;

/// <summary>
/// Prints values in a form that ignores how they're written but not what they mean: each expression
/// and placeholder as the engine parses it. Built with a map, it prints old names as their new ones,
/// so a value before a rename and the same value after print alike exactly when only names changed.
/// </summary>
internal sealed class CanonicalForm
{
    private static readonly ExpressionParser Parser = new();

    private readonly IReadOnlyDictionary<string, string> _variables;
    private readonly IReadOnlyDictionary<string, string> _keys;
    private readonly RenameMap? _map;

    // A field's name to one that stands for all it may be renamed to or from. Which type a field read in an
    // expression belongs to isn't known here, so any of the map's renames of its name counts as the same.
    private readonly IReadOnlyDictionary<string, string> _anyField;

    private CanonicalForm(IReadOnlyDictionary<string, string> variables, IReadOnlyDictionary<string, string> keys, RenameMap? map, IReadOnlyDictionary<string, string> anyField)
    {
        _variables = variables;
        _keys = keys;
        _map = map;
        _anyField = anyField;
    }

    /// <summary>The form for the module <paramref name="moduleId"/> before <paramref name="map"/>: old names print as their new ones.</summary>
    public static CanonicalForm Before(RenameMap map, string moduleId) => new(map.VariablesFor(moduleId), map.Keys, map, AnyField(map));

    /// <summary>The form for a module after <paramref name="map"/>: names print as they are.</summary>
    public static CanonicalForm After(RenameMap map) => new(new Dictionary<string, string>(), new Dictionary<string, string>(), null, AnyField(map));

    private static Dictionary<string, string> AnyField(RenameMap map)
    {
        var same = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (old, name) in map.Fields.Values.SelectMany(f => f))
        {
            var (first, second) = (same.GetValueOrDefault(old, old), same.GetValueOrDefault(name, name));
            foreach (var member in same.Where(s => s.Value == second).Select(s => s.Key).ToList())
            {
                same[member] = first;
            }

            (same[old], same[name]) = (first, first);
        }

        return same;
    }

    /// <param name="role">What the value holds.</param>
    /// <param name="value">The value.</param>
    /// <param name="owner">For a field's declaration, its type.</param>
    public string Scalar(ScalarRole role, string value, string? owner = null) => role switch
    {
        ScalarRole.VariableName when ModuleScanner.IsPath(value) => Expression(value),
        ScalarRole.TypeName => _map?.Type(value) ?? value,
        ScalarRole.FieldDeclaration => _map?.Field(owner!, value) ?? value,
        ScalarRole.Pattern => Text(FieldPattern(value)),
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
        _keys.Count == 0 ? text : Renamer.KeyToken().Replace(text, m => _keys.TryGetValue(m.Value, out var name) ? name : m.Value);

    public string Variable(string name) => _variables.TryGetValue(name, out var renamed) ? renamed : name;

    private string Field(string name) => _anyField.GetValueOrDefault(name, name);

    // A pattern on a field starts with its name and a colon.
    private string FieldPattern(string pattern)
    {
        var colon = pattern.IndexOf(':');
        var name = colon < 0 ? "" : pattern[..colon].Trim();
        return _anyField.ContainsKey(name) ? Field(name) + pattern[colon..] : pattern;
    }

    // An argument whose text names a field: the same shapes the field uses are read from.
    private string Naming(Expr arg, Func<string, string> field) => arg switch
    {
        Expr.StringLiteral s => "Str(" + Template(field(s.Value)) + ")",
        Expr.Ternary t => "(" + Print(t.Condition) + " ? " + Naming(t.WhenTrue, field) + " : " + Naming(t.WhenFalse, field) + ")",
        Expr.Binary { Op: "+" } b => "(" + Naming(b.Left, field) + " + " + Print(b.Right) + ")",
        _ => Print(arg),
    };

    private string Print(Expr expr) => expr switch
    {
        Expr.IntLiteral n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Expr.StringLiteral s => "Str(" + Template(s.Value) + ")",
        Expr.BoolLiteral b => b.Value ? "true" : "false",
        Expr.VarRef v => "Var(" + Variable(v.Name) + ")",
        Expr.PropertyAccess p => Print(p.Target) + "." + Field(p.Property),
        Expr.IndexAccess ix => Print(ix.Target) + "[" + Print(ix.Arg) + "]",
        Expr.Unary u => "(" + u.Op + Print(u.Operand) + ")",
        Expr.Binary b => "(" + Print(b.Left) + " " + b.Op + " " + Print(b.Right) + ")",
        Expr.Ternary t => "(" + Print(t.Condition) + " ? " + Print(t.WhenTrue) + " : " + Print(t.WhenFalse) + ")",
        // Two methods take a string that names a field.
        Expr.MethodCall { Method: "countif", Args: [var pattern] } m => Print(m.Target) + ".countif(" + Naming(pattern, FieldPattern) + ")",
        Expr.MethodCall { Method: "toSorted", Args: [var order, var field] } m => Print(m.Target) + ".toSorted(" + Print(order) + ", " + Naming(field, Field) + ")",
        Expr.MethodCall m => Print(m.Target) + "." + m.Method + "(" + string.Join(", ", m.Args.Select(Print)) + ")",
        Expr.FunctionCall f => f.Name + "(" + string.Join(", ", f.Args.Select(Print)) + ")",
        Expr.ArrayLiteral a => "[" + string.Join(", ", a.Elements.Select(e => e switch
        {
            ArrayElement.Spread spread => ".." + Print(spread.Value),
            ArrayElement.Item item => Print(item.Value),
            _ => throw new NotSupportedException(e.GetType().Name),
        })) + "]",
        Expr.RecordLiteral r => "{" + string.Join(", ", r.Properties.Select(p => Field(p.Key) + ": " + Print(p.Value))) + "}",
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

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
    private static readonly IReadOnlyDictionary<string, string> NoNames = new Dictionary<string, string>();

    private readonly IReadOnlyDictionary<string, string> _variables;
    private readonly IReadOnlyDictionary<string, string> _keys;
    private readonly IReadOnlyDictionary<string, string> _passages;
    private readonly IReadOnlyDictionary<string, string> _fileNames;
    private readonly RenameMap? _map;

    // A field's name to one that stands for all it may be renamed to or from. Which type a field read in an
    // expression belongs to isn't known here, so any of the map's renames of its name counts as the same.
    private readonly IReadOnlyDictionary<string, string> _anyField;

    // The same for the values of choices.
    private readonly IReadOnlyDictionary<string, string> _anyValue;

    private CanonicalForm(
        IReadOnlyDictionary<string, string> variables, IReadOnlyDictionary<string, string> keys, IReadOnlyDictionary<string, string> passages,
        IReadOnlyDictionary<string, string> fileNames, RenameMap? map, IReadOnlyDictionary<string, string> anyField, IReadOnlyDictionary<string, string> anyValue)
    {
        _variables = variables;
        _keys = keys;
        _passages = passages;
        _fileNames = fileNames;
        _map = map;
        _anyField = anyField;
        _anyValue = anyValue;
    }

    /// <summary>The form for a module before <paramref name="map"/>: old names print as their new ones.</summary>
    /// <param name="map">The map.</param>
    /// <param name="moduleId">The module.</param>
    /// <param name="fileNames">The new name of each file the map moves, by its old one.</param>
    public static CanonicalForm Before(RenameMap map, string moduleId, IReadOnlyDictionary<string, string> fileNames) =>
        new(map.VariablesFor(moduleId), map.Keys, map.PassagesFor(moduleId), fileNames, map, Any(map.Fields), Any(map.Values));

    /// <summary>The form for a module after <paramref name="map"/>: names print as they are.</summary>
    public static CanonicalForm After(RenameMap map) => new(NoNames, NoNames, NoNames, NoNames, null, Any(map.Fields), Any(map.Values));

    private static Dictionary<string, string> Any(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> renames)
    {
        var same = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (old, name) in renames.Values.SelectMany(r => r))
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

    /// <summary>A value of a YAML file.</summary>
    /// <param name="scalar">The value and its owner.</param>
    /// <param name="role">What the value holds.</param>
    public string Scalar(ClassifiedScalar scalar, ScalarRole role)
    {
        var value = scalar.Node.Value ?? "";
        return role == ScalarRole.PassageId || scalar.IsWord && _passages.ContainsKey(value) ? Passage(value)
            : role == ScalarRole.ChoiceValue || (scalar.IsWord && role != ScalarRole.Pattern && _anyValue.ContainsKey(value)) ? Text(Value(value))
            : Scalar(role, value, scalar.Owner);
    }

    private string Scalar(ScalarRole role, string value, string? owner) => role switch
    {
        ScalarRole.VariableName when ModuleScanner.IsPath(value) => Expression(value),
        ScalarRole.TypeName => _map?.Type(value) ?? value,
        ScalarRole.FieldDeclaration => _map?.Field(owner!, value) ?? value,
        ScalarRole.TextMapDeclaration => TextMap(value),
        ScalarRole.Pattern => Text(Pattern(value)),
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

    /// <summary>Text in which only restext keys, replaced as whole tokens, and the names of moved files can change.</summary>
    public string Text(string text)
    {
        if (_fileNames.Count > 0)
        {
            text = PassageFiles.FileName().Replace(text, m => _fileNames.GetValueOrDefault(m.Value, m.Value));
        }

        return _keys.Count == 0 ? text : Renamer.KeyToken().Replace(text, m => _keys.TryGetValue(m.Value, out var name) ? name : m.Value);
    }

    public string Variable(string name) => _variables.TryGetValue(name, out var renamed) ? renamed : name;

    private string Passage(string id) => _passages.GetValueOrDefault(id, id);

    private string Field(string name) => _anyField.GetValueOrDefault(name, name);

    private string Value(string word) => _anyValue.GetValueOrDefault(word, word);

    private string TextMap(string name) => _map?.TextMaps.GetValueOrDefault(name, name) ?? name;

    // A pattern on a field starts with its name and a colon. What it's compared with may be a choice's value.
    private string Pattern(string pattern)
    {
        var colon = pattern.IndexOf(':');
        var name = colon < 0 ? "" : pattern[..colon].Trim();
        if (_anyField.ContainsKey(name))
        {
            pattern = Field(name) + pattern[colon..];
        }

        var start = Math.Max(pattern.LastIndexOfAny([':', '=']) + 1, 0);
        var word = pattern[start..].Trim();
        var bare = word is ['"', .. var inner, '"'] ? inner : word;
        return _anyValue.ContainsKey(bare) ? pattern[..start] + pattern[start..].Replace(bare, Value(bare)) : pattern;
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
        Expr.StringLiteral s => "Str(" + (_passages.TryGetValue(s.Value, out var passage) ? passage : Template(Value(s.Value))) + ")",
        Expr.BoolLiteral b => b.Value ? "true" : "false",
        Expr.VarRef v => "Var(" + Variable(v.Name) + ")",
        Expr.TextMapRead t => "TextMap(" + TextMap(t.Name) + ", " + Print(t.Key) + ")",
        Expr.PropertyAccess p => Print(p.Target) + "." + Field(p.Property),
        Expr.IndexAccess ix => Print(ix.Target) + "[" + Print(ix.Arg) + "]",
        Expr.Unary u => "(" + u.Op + Print(u.Operand) + ")",
        Expr.Binary b => "(" + Print(b.Left) + " " + b.Op + " " + Print(b.Right) + ")",
        Expr.Ternary t => "(" + Print(t.Condition) + " ? " + Print(t.WhenTrue) + " : " + Print(t.WhenFalse) + ")",
        // A random draw's seed key is only a name for the draw, whatever passage it's spelled like.
        Expr.MethodCall { Method: "shuffled" } m => Print(m.Target) + ".shuffled(" + string.Join(", ", m.Args.Select(SeedKey)) + ")",
        Expr.FunctionCall { Name: "rand_between", Args: [var min, var max, var seed] } => "rand_between(" + Print(min) + ", " + Print(max) + ", " + SeedKey(seed) + ")",
        // Two methods take a string that names a field.
        Expr.MethodCall { Method: "countif", Args: [var pattern] } m => Print(m.Target) + ".countif(" + Naming(pattern, p => _passages.GetValueOrDefault(p) ?? Pattern(p)) + ")",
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

    private string SeedKey(Expr seed) =>
        _passages.Count == 0 ? Print(seed) : new CanonicalForm(_variables, _keys, NoNames, _fileNames, _map, _anyField, _anyValue).Print(seed);

    private string Print(IndexArg arg) => arg switch
    {
        IndexArg.Single s => (s.FromEnd ? "^" : "") + Print(s.Value),
        IndexArg.Range r => Bound(r.Start, r.StartFromEnd) + ".." + Bound(r.End, r.EndFromEnd),
        _ => throw new NotSupportedException(arg.GetType().Name),
    };

    private string Bound(Expr? bound, bool fromEnd) => bound is null ? "" : (fromEnd ? "^" : "") + Print(bound);
}

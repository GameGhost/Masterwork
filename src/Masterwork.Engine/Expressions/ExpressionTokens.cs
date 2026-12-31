namespace Masterwork.Engine.Expressions;

/// <summary>
/// Where the names and string literals of a parsed expression sit in its source, for tools that
/// rename or report them. Nodes are looked up by identity, since two equal parts of an expression are
/// different places in it.
/// </summary>
public sealed class ExpressionTokens
{
    private readonly Dictionary<Expr, ExpressionToken> _names = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expr, List<ExpressionToken>> _fields = new(ReferenceEqualityComparer.Instance);
    private readonly List<ExpressionToken> _variables = [];
    private readonly List<ExpressionToken> _textMaps = [];

    /// <summary>The identifiers that read a variable, in source order.</summary>
    public IReadOnlyList<ExpressionToken> Variables => _variables;

    /// <summary>The identifiers that name a text map being read, in source order.</summary>
    public IReadOnlyList<ExpressionToken> TextMaps => _textMaps;

    /// <summary>
    /// The token of an <see cref="Expr.VarRef"/> or <see cref="Expr.StringLiteral"/>, the field name of an
    /// <see cref="Expr.PropertyAccess"/>, or the text map's name in an <see cref="Expr.TextMapRead"/>.
    /// </summary>
    public ExpressionToken Of(Expr expr) => _names[expr];

    /// <summary>The field names of a record literal, in source order.</summary>
    public IReadOnlyList<ExpressionToken> FieldsOf(Expr.RecordLiteral literal) => _fields[literal];

    internal T Add<T>(T expr, ExpressionToken token) where T : Expr
    {
        _names.Add(expr, token);
        if (expr is Expr.VarRef)
        {
            _variables.Add(token);
        }
        else if (expr is Expr.TextMapRead)
        {
            _textMaps.Add(token);
        }

        return expr;
    }

    internal Expr.RecordLiteral Add(Expr.RecordLiteral literal, List<ExpressionToken> fields)
    {
        _fields.Add(literal, fields);
        return literal;
    }
}

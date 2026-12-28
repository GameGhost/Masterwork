using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Types;

/// <summary>
/// Walks a passage or layout knowing what each let in scope can hold, and reads every value in it
/// through an <see cref="ExpressionTyper"/>: what's stored against its declared type, what's compared,
/// and what's shown.
/// </summary>
internal sealed class TypedWalker : ScopeWalker<IReadOnlyList<Shape>>
{
    // Fields whose placeholders are filled in and shown to players.
    private static readonly HashSet<string> ShownFields = ["value", "label", "okay", "cancel", "title", "subtitle", "snapshot"];

    private readonly ExpressionTyper _typer;
    private readonly Func<YamlScalarNode, ValueSite> _site;
    private readonly Action<string, IReadOnlyList<Shape>>? _stored;

    /// <param name="root">The document.</param>
    /// <param name="declared">The declared session variables.</param>
    /// <param name="read">What reading a session variable can give, or null when it isn't declared.</param>
    /// <param name="site">Where a value of the document is.</param>
    /// <param name="restext">Each value a restext key has, with where it is.</param>
    /// <param name="uses">Collects the record fields named, when they're wanted.</param>
    /// <param name="stored">Collects what each session variable is given, when it's wanted.</param>
    public TypedWalker(
        YamlMappingNode root,
        IReadOnlyDictionary<string, VarDef> declared,
        Func<string, IReadOnlyList<Shape>?> read,
        Func<YamlScalarNode, ValueSite> site,
        Func<string, ValueSite, IEnumerable<(string Text, ValueSite Site)>> restext,
        FieldUses? uses = null,
        Action<string, IReadOnlyList<Shape>>? stored = null)
        : base(root)
    {
        _site = site;
        _stored = stored;
        _typer = new ExpressionTyper(declared, read, name => Lets.GetValueOrDefault(name), restext, uses);
    }

    protected override IReadOnlyList<Shape> Merge(IReadOnlyList<Shape> first, IReadOnlyList<Shape> second) => ExpressionTyper.Union(first, second);

    protected override IReadOnlyList<Shape> LetValue(YamlScalarNode? expr) => Read(expr);

    protected override IReadOnlyList<Shape> LoopValue(YamlScalarNode? source)
    {
        IReadOnlyList<Shape> items = [];
        foreach (var value in Read(source))
        {
            items = ExpressionTyper.Union(items, value is Shape.List list ? list.Items : [new Shape.Unknown(value is Shape.Unknown { Reported: true })]);
        }

        return items;
    }

    protected override void VisitAssign(YamlScalarNode? variable, YamlScalarNode? expr)
    {
        var values = Read(expr);
        if (variable?.Value is not { } path || expr is null)
        {
            return;
        }

        _stored?.Invoke(path, values);
        if (values.Any(v => v.HoldsRestext))
        {
            _site(expr).Report(ValueRule.StoredText,
                $"This stores text from restext in '{path}', so the variable holds a different value in each language. " +
                "Store a choice value, and choose the text for it where it's shown.");
        }

        if (_typer.Target(path, _site(variable)) is { } type)
        {
            _typer.Store(values, type, $"'{path}'", _site(expr));
        }
    }

    protected override void VisitInput(YamlScalarNode? variable, IReadOnlyList<YamlScalarNode> optionValues)
    {
        if (variable?.Value is not { } path)
        {
            return;
        }

        var type = _typer.Target(path, _site(variable));
        if (optionValues.Count == 0)
        {
            _stored?.Invoke(path, [type?.VarType switch
            {
                VarKind.Integer => new Shape.Number(),
                VarKind.Boolean => new Shape.Flag(),
                _ => new Shape.Text(),
            }]);
        }

        foreach (var option in optionValues)
        {
            var value = _typer.Template(option.Value ?? "", _site(option), shown: false);
            if (value.FromRestext)
            {
                _site(option).Report(ValueRule.StoredText, $"This option stores text from restext in '{path}'. Store a choice value, and give the text in the option's label.");
            }

            if (type is not null)
            {
                var stored = OptionValue(option.Value ?? "", value, type);
                _stored?.Invoke(path, [stored]);
                _typer.Store([stored], type, $"'{path}'", _site(option));
            }
        }

        // Without options, a number variable gets a number field and a bool a checkbox. Anything else gets
        // text the players type.
        if (optionValues.Count == 0 && type is { VarType: not (VarKind.Integer or VarKind.Boolean) })
        {
            _typer.Store([new Shape.Text()], type, $"'{path}'", _site(variable));
        }
    }

    // An option's value is converted to the variable's type when it's stored.
    private static Shape OptionValue(string text, Shape.Text value, VarDef type) => type.VarType switch
    {
        VarKind.Integer when long.TryParse(text, out _) => new Shape.Number(),
        VarKind.Boolean when bool.TryParse(text, out _) => new Shape.Flag(),
        _ when text.Contains('{') || value.FromRestext => value,
        _ => new Shape.Text([text]),
    };

    protected override void VisitSwitch(YamlScalarNode? on, YamlMappingNode node)
    {
        var values = Read(on);
        if (on is null)
        {
            return;
        }

        var cases = (Child(node, "cases") as YamlSequenceNode)?.Children.OfType<YamlMappingNode>() ?? [];
        var patterns = new List<string>();
        foreach (var match in cases.Select(c => Child(c, "match")).SelectMany(Scalars))
        {
            var pattern = Pattern(match);
            patterns.Add(pattern);
            _typer.Match(values, pattern, _site(match));
        }

        if (Child(node, "default") is null && ExpressionTyper.Unmatched(values, patterns) is { Count: > 0 } missed)
        {
            _site(on).Report(ValueRule.VariableType,
                $"This switch has no default: and no case for {Shape.WordList(missed)}. Add the cases, or a default: (it can be empty) to say the rest do nothing.");
        }
    }

    protected override void VisitValue(string? field, YamlScalarNode scalar)
    {
        var text = scalar.Value ?? "";
        switch (YamlValues.PassageRole(field, text))
        {
            case ScalarRole.Expression or ScalarRole.WrappedExpression:
                Read(scalar);
                break;

            // An option's value is read with its input.
            case ScalarRole.Template when field != OptionValueField:
                _typer.Template(text, _site(scalar), shown: ShownFields.Contains(field!));
                break;
        }
    }

    private IReadOnlyList<Shape> Read(YamlScalarNode? expr) => expr?.Value switch
    {
        null => [new Shape.Unknown(true)],
        ['$', '{', .. var wrapped, '}'] => _typer.Expression(wrapped, _site(expr).Part(i => i + 2)),
        var text => _typer.Expression(text, _site(expr)),
    };

    private static IEnumerable<YamlScalarNode> Scalars(YamlNode? match) => match switch
    {
        YamlScalarNode scalar => [scalar],
        YamlSequenceNode list => list.Children.SelectMany(Scalars),
        _ => [],
    };

    // The pattern the engine tests: an unquoted true or false is a bool there, which matches as 1 or 0.
    private static string Pattern(YamlScalarNode match)
    {
        var text = match.Value ?? "";
        return match.Style == YamlDotNet.Core.ScalarStyle.Plain && bool.TryParse(text, out var flag) ? (flag ? "1" : "0") : text;
    }
}

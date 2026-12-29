using System.Globalization;
using Masterwork.Authoring.Checks;
using Masterwork.Engine.Expressions;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Names;

/// <summary>
/// Where the <c>target:</c> fields of a module can lead. A computed target is followed into the values its
/// expression can give, and into what every <c>assign</c> and <c>input</c> in the module gives a session variable it reads.
/// </summary>
internal sealed class PassageTargets
{
    private const string Entrypoint = "module::entrypoint";

    private static readonly ExpressionEvaluator Expressions = new();
    private readonly IReadOnlyDictionary<string, ModuleDocument> _passages;
    private readonly IReadOnlyDictionary<string, ModuleFormat.VarDef>? _variables;
    private readonly ILookup<string, string> _texts;

    // The expressions a session variable is given, or null for a value players type in.
    private readonly ILookup<string, string?> _assigned;

    /// <param name="module">The module.</param>
    /// <param name="assigns">Whether what the passage with an id writes counts; by default every passage's does. A layout's always does.</param>
    public PassageTargets(ModuleCheckContext module, Func<string, bool>? assigns = null)
    {
        _passages = module.PassagesById;
        _variables = module.Variables;
        _texts = module.Restext.Values.SelectMany(r => r).ToLookup(e => e.Key, e => e.Value, StringComparer.Ordinal);
        _assigned = module.Documents
            .Where(d => d.Kind == DocumentKind.Layout || (d.Kind == DocumentKind.Passage && (assigns is null || (d.Id is not null && assigns(d.Id)))))
            .SelectMany(d => Values(d, "assign").Concat(Inputs(d)))
            .Concat((module.Variables ?? new Dictionary<string, ModuleFormat.VarDef>())
                .SelectMany(v => Texts(v.Value.Default).Select(text => (Name: v.Key, Expr: (string?)Quote(text)))))
            .ToLookup(v => v.Name, v => v.Expr, StringComparer.Ordinal);

        var entry = module.Documents.Where(d => d.Kind == DocumentKind.Manifest).Select(d => Scalar(d.Root, "entry")?.Value).FirstOrDefault();
        First = entry is not null && _passages.ContainsKey(entry) ? entry : _passages.Values.FirstOrDefault(BeginsHere)?.Id;
    }

    /// <summary>The id of the passage the module starts on: the manifest's <c>entry</c>, else the first tagged <c>Begins-Here</c>, or null with neither.</summary>
    public string? First { get; }

    /// <summary>The passage with an id a <see cref="Of"/> or <see cref="Landings"/> gave.</summary>
    public ModuleDocument Passage(string id) => _passages[id];

    /// <summary>The ids of the module's passages a target written in <paramref name="document"/> can name.</summary>
    public IReadOnlySet<string> Of(ModuleDocument document, string target) => Of(document, target, out _);

    /// <summary>The ids of the module's passages a target written in <paramref name="document"/> can name.</summary>
    /// <param name="document">The passage or layout.</param>
    /// <param name="target">The target.</param>
    /// <param name="followed">
    /// Whether those are all it can name. It isn't when the target is built from pieces of text, or players type it in.
    /// </param>
    public IReadOnlySet<string> Of(ModuleDocument document, string target, out bool followed)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        followed = true;
        if (target is not ['$', '{', .. var expression, '}'])
        {
            ids.Add(target);
        }
        else if (expression == Entrypoint)
        {
            ids.UnionWith(First is null ? [] : [First]);
        }
        else
        {
            var lets = Values(document, "let").Concat(Values(document, "foreach", "in")).ToLookup(v => v.Name, v => v.Expr, StringComparer.Ordinal);
            followed = Collect(expression, lets, new HashSet<string>(StringComparer.Ordinal), ids);
        }

        ids.IntersectWith(_passages.Keys);
        return ids;
    }

    /// <summary>
    /// The passages players can end up on after going to <paramref name="id"/>: itself, unless its own
    /// <c>goto</c>s always lead on, and wherever those lead.
    /// </summary>
    public IReadOnlySet<string> Landings(string id)
    {
        var landings = new HashSet<string>(StringComparer.Ordinal);
        Land(id, landings, new HashSet<string>(StringComparer.Ordinal));
        return landings;
    }

    private void Land(string id, HashSet<string> landings, HashSet<string> seen)
    {
        if (!seen.Add(id))
        {
            return;
        }

        var passage = _passages[id];
        var nodes = List(passage.Root, "nodes");
        if (!AlwaysLeaves(nodes))
        {
            landings.Add(id);
        }

        foreach (var next in Gotos(nodes).SelectMany(go => Of(passage, Scalar(go, "target")?.Value ?? "")))
        {
            Land(next, landings, seen);
        }
    }

    /// <summary>The <c>goto</c>s that running a node list can reach, leaving out those a link or popup in it runs.</summary>
    public static IEnumerable<YamlMappingNode> Gotos(IReadOnlyList<YamlMappingNode> nodes) => nodes.SelectMany(node => Type(node) switch
    {
        "goto" => [node],
        "link" or "popup" => [],
        _ => Inside(node).SelectMany(Gotos),
    });

    // Adds the text an expression can give, and says whether that's all of it.
    private bool Collect(string expression, ILookup<string, string?> lets, HashSet<string> reading, HashSet<string> ids)
    {
        try
        {
            return Collect(Expressions.GetOrParse(expression), lets, reading, ids);
        }
        catch (ExprParseException)
        {
            return false; // undeclared-variable reports it.
        }
    }

    // Only what the expression can give: a word it compares isn't one.
    private bool Collect(Expr expression, ILookup<string, string?> lets, HashSet<string> reading, HashSet<string> ids)
    {
        switch (expression)
        {
            case Expr.StringLiteral literal when literal.Value.StartsWith("restext://", StringComparison.Ordinal):
                ids.UnionWith(_texts[literal.Value["restext://".Length..]]);
                return true;
            case Expr.StringLiteral literal:
                ids.Add(literal.Value);
                return !literal.Value.Contains('{');
            case Expr.BoolLiteral:
                return true;
            case Expr.IntLiteral number:
                ids.Add(number.Value.ToString(CultureInfo.InvariantCulture));
                return true;
            case Expr.Ternary ternary:
                return All([ternary.WhenTrue, ternary.WhenFalse]);
            case Expr.ArrayLiteral array:
                return All(array.Elements.Select(e => e is ArrayElement.Spread spread ? spread.Value : ((ArrayElement.Item)e).Value));
            case Expr.RecordLiteral record:
                return All(record.Properties.Values);
            case Expr.IndexAccess access:
                return All([access.Target]);
            case Expr.PropertyAccess access:
                return All([access.Target]);
            case Expr.MethodCall call:
                return All([call.Target]) && call.Method is ("shuffled" or "toSorted" or "except");
            case Expr.VarRef variable when !reading.Add(variable.Name):
                return true;
            case Expr.VarRef variable:
                var isLet = lets.Contains(variable.Name);
                var followed = isLet || _variables?.ContainsKey(variable.Name) != false;
                foreach (var value in isLet ? lets[variable.Name] : _assigned[variable.Name])
                {
                    followed &= value is not null && Collect(value, lets, reading, ids);
                }

                return followed;
            default:
                return false;
        }

        bool All(IEnumerable<Expr> parts) => parts.Aggregate(true, (all, part) => Collect(part, lets, reading, ids) && all);
    }

    // What each node of a type gives the variable it names. A path gives it to part of the variable, which counts
    // as the whole.
    private static IEnumerable<(string Name, string? Expr)> Values(ModuleDocument document, string type, string field = "expr") =>
        from node in All(document.Root)
        where Type(node) == type
        let name = Scalar(node, "var")?.Value
        let expr = Scalar(node, field)?.Value
        where name is not null && expr is not null
        select (ModuleScanner.RootOf(name), (string?)expr);

    private static IEnumerable<(string Name, string? Expr)> Inputs(ModuleDocument document) =>
        from node in All(document.Root)
        where Type(node) == "input"
        let name = Scalar(node, "var")?.Value
        where name is not null
        let options = List(node, "options").Select(o => Scalar(o, "value")?.Value).OfType<string>().Select(Quote).ToList()
        from expr in options.Count > 0 ? options : [null]
        select (ModuleScanner.RootOf(name), expr);

    private static IEnumerable<string> Texts(object? value) => value switch
    {
        string text => [text],
        IEnumerable<object> items => items.SelectMany(Texts),
        _ => [],
    };

    private static bool BeginsHere(ModuleDocument passage) =>
        Child(passage.Root, "tags") is YamlSequenceNode tags &&
        tags.Children.OfType<YamlScalarNode>().Any(t => string.Equals(t.Value, "Begins-Here", StringComparison.OrdinalIgnoreCase));

    private static string Quote(string text) => $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}

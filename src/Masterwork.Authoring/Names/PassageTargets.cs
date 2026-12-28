using Masterwork.Authoring.Checks;
using Masterwork.Engine.Expressions;
using YamlDotNet.RepresentationModel;
using static Masterwork.Authoring.Names.PassageNodes;

namespace Masterwork.Authoring.Names;

/// <summary>
/// Where the <c>target:</c> fields of a module can lead. A computed target is followed into the values its
/// expression can give, and into what every <c>assign</c> in the module gives a session variable it reads.
/// </summary>
internal sealed class PassageTargets
{
    private const string Entrypoint = "module::entrypoint";

    private static readonly ExpressionEvaluator Expressions = new();
    private readonly IReadOnlyDictionary<string, ModuleDocument> _passages;
    private readonly ILookup<string, string> _assigned;
    private readonly string? _first;

    public PassageTargets(ModuleCheckContext module)
    {
        _passages = module.PassagesById;
        _assigned = module.Documents
            .Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout)
            .SelectMany(d => Values(d, "assign"))
            .Concat((module.Variables ?? new Dictionary<string, ModuleFormat.VarDef>())
                .Where(v => v.Value.Default is string).Select(v => (Name: v.Key, Expr: Quote((string)v.Value.Default!))))
            .ToLookup(v => v.Name, v => v.Expr, StringComparer.Ordinal);

        var entry = module.Documents.Where(d => d.Kind == DocumentKind.Manifest).Select(d => Scalar(d.Root, "entry")?.Value).FirstOrDefault();
        _first = entry is not null && _passages.ContainsKey(entry) ? entry : _passages.Values.FirstOrDefault(BeginsHere)?.Id;
    }

    /// <summary>The passage with an id a <see cref="Of"/> or <see cref="Landings"/> gave.</summary>
    public ModuleDocument Passage(string id) => _passages[id];

    /// <summary>The ids of the module's passages a target written in <paramref name="document"/> can name.</summary>
    public IReadOnlySet<string> Of(ModuleDocument document, string target)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (target is not ['$', '{', .. var expression, '}'])
        {
            ids.Add(target);
        }
        else if (expression == Entrypoint)
        {
            ids.UnionWith(_first is null ? [] : [_first]);
        }
        else
        {
            var lets = Values(document, "let").ToLookup(v => v.Name, v => v.Expr, StringComparer.Ordinal);
            Collect(expression, lets, new HashSet<string>(StringComparer.Ordinal), ids);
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

    private void Collect(string expression, ILookup<string, string> lets, HashSet<string> reading, HashSet<string> ids)
    {
        try
        {
            Collect(Expressions.GetOrParse(expression), lets, reading, ids);
        }
        catch (ExprParseException)
        {
            // undeclared-variable reports it.
        }
    }

    // Only what the expression can give: a word it compares isn't one.
    private void Collect(Expr expression, ILookup<string, string> lets, HashSet<string> reading, HashSet<string> ids)
    {
        switch (expression)
        {
            case Expr.StringLiteral literal:
                ids.Add(literal.Value);
                break;
            case Expr.Ternary ternary:
                Collect(ternary.WhenTrue, lets, reading, ids);
                Collect(ternary.WhenFalse, lets, reading, ids);
                break;
            case Expr.ArrayLiteral array:
                foreach (var element in array.Elements)
                {
                    Collect(element is ArrayElement.Spread spread ? spread.Value : ((ArrayElement.Item)element).Value, lets, reading, ids);
                }

                break;
            case Expr.IndexAccess access:
                Collect(access.Target, lets, reading, ids);
                break;
            case Expr.MethodCall call:
                Collect(call.Target, lets, reading, ids);
                break;
            case Expr.VarRef variable when reading.Add(variable.Name):
                foreach (var value in lets.Contains(variable.Name) ? lets[variable.Name] : _assigned[variable.Name])
                {
                    Collect(value, lets, reading, ids);
                }

                break;
        }
    }

    private static IEnumerable<(string Name, string Expr)> Values(ModuleDocument document, string type) =>
        from node in All(document.Root)
        where Type(node) == type
        let name = Scalar(node, "var")?.Value
        let expr = Scalar(node, "expr")?.Value
        where name is not null && expr is not null
        select (name, expr);

    private static bool BeginsHere(ModuleDocument passage) =>
        Child(passage.Root, "tags") is YamlSequenceNode tags &&
        tags.Children.OfType<YamlScalarNode>().Any(t => string.Equals(t.Value, "Begins-Here", StringComparison.OrdinalIgnoreCase));

    private static string Quote(string text) => $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}

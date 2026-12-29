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

    // What each session variable is given.
    private readonly ILookup<string, Given> _assigned;

    // What each document's lets and loop variables are given.
    private readonly Dictionary<ModuleDocument, ILookup<string, Given>> _lets = new(ReferenceEqualityComparer.Instance);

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
                .SelectMany(v => Defaults(v.Value).Select(text => new Given(v.Key, Quote(text), null))))
            .ToLookup(v => v.Name, StringComparer.Ordinal);

        var entry = module.Documents.Where(d => d.Kind == DocumentKind.Manifest).Select(d => Scalar(d.Root, "entry")?.Value).FirstOrDefault();
        First = entry is not null && _passages.ContainsKey(entry) ? entry : _passages.Values.FirstOrDefault(BeginsHere)?.Id;

        var documents = module.Documents.Where(d => d.Kind is DocumentKind.Passage or DocumentKind.Layout).ToList();
        foreach (var document in documents)
        {
            _lets[document] = Lets([document]);
        }

        ShareLets(documents);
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
            followed = Collect(expression, document, [], ids);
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

    // An included passage runs as part of the one that includes it, so each sees the other's lets. Sharing some can
    // give a computed include more passages to name.
    private void ShareLets(List<ModuleDocument> documents)
    {
        var including = documents.Where(d => All(d.Root).Any(n => Type(n) == "include_passage")).ToList();
        var groups = documents.ToDictionary(d => d, d => new List<ModuleDocument> { d }, (IEqualityComparer<ModuleDocument>)ReferenceEqualityComparer.Instance);
        for (var shared = true; shared;)
        {
            shared = false;
            foreach (var (document, include) in including.SelectMany(d => All(d.Root).Where(n => Type(n) == "include_passage").Select(n => (d, n))))
            {
                foreach (var other in Of(document, Scalar(include, "target")?.Value ?? "").Select(Passage))
                {
                    if (groups[document] == groups[other])
                    {
                        continue;
                    }

                    shared = true;
                    var group = groups[document].Concat(groups[other]).ToList();
                    var lets = Lets(group);
                    foreach (var member in group)
                    {
                        (groups[member], _lets[member]) = (group, lets);
                    }
                }
            }
        }
    }

    private static ILookup<string, Given> Lets(IEnumerable<ModuleDocument> documents) =>
        documents.SelectMany(d => Values(d, "let").Concat(Values(d, "foreach", "in"))).ToLookup(v => v.Name, StringComparer.Ordinal);

    // Adds the text an expression written in a document can give, and says whether that's all of it. `reading` holds
    // the variables already followed, each with the lets it was read among.
    private bool Collect(string expression, ModuleDocument? document, HashSet<(object? Lets, string Name)> reading, HashSet<string> ids)
    {
        try
        {
            return Collect(Expressions.GetOrParse(expression), document, reading, ids);
        }
        catch (ExprParseException)
        {
            return false; // undeclared-variable reports it.
        }
    }

    // Only what the expression can give: a word it compares isn't one.
    private bool Collect(Expr expression, ModuleDocument? document, HashSet<(object? Lets, string Name)> reading, HashSet<string> ids)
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
                return AllOf([ternary.WhenTrue, ternary.WhenFalse]);
            case Expr.ArrayLiteral array:
                return AllOf(array.Elements.Select(e => e is ArrayElement.Spread spread ? spread.Value : ((ArrayElement.Item)e).Value));
            case Expr.RecordLiteral record:
                return AllOf(record.Properties.Values);
            case Expr.IndexAccess access:
                return AllOf([access.Target]);
            case Expr.PropertyAccess access:
                return AllOf([access.Target]);
            case Expr.MethodCall call:
                return AllOf([call.Target]) && call.Method is ("shuffled" or "toSorted" or "except");
            case Expr.VarRef variable:
                var lets = document is null ? null : _lets[document];
                if (!reading.Add((lets, variable.Name)))
                {
                    return true;
                }

                // A let that only some branches set may be unset, which leaves a session variable of the same name.
                var given = lets?[variable.Name].ToList() ?? [];
                var followed = given.Count > 0 || _variables?.ContainsKey(variable.Name) != false;
                foreach (var value in given.Concat(_assigned[variable.Name]))
                {
                    followed &= value.Expr is not null && Collect(value.Expr, value.Document, reading, ids);
                }

                return followed;
            default:
                return false;
        }

        bool AllOf(IEnumerable<Expr> parts) => parts.Aggregate(true, (all, part) => Collect(part, document, reading, ids) && all);
    }

    // What each node of a type gives the variable it names. A path gives it to part of the variable, which counts
    // as the whole.
    private static IEnumerable<Given> Values(ModuleDocument document, string type, string field = "expr") =>
        from node in All(document.Root)
        where Type(node) == type
        let name = Scalar(node, "var")?.Value
        let expr = Scalar(node, field)?.Value
        where name is not null && expr is not null
        select new Given(ModuleScanner.RootOf(name), expr, document);

    private static IEnumerable<Given> Inputs(ModuleDocument document) =>
        from node in All(document.Root)
        where Type(node) == "input"
        let name = Scalar(node, "var")?.Value
        where name is not null
        let options = List(node, "options").Select(o => Scalar(o, "value")?.Value).OfType<string>().Select(Quote).ToList()
        from expr in options.Count > 0 ? options : [null]
        select new Given(ModuleScanner.RootOf(name), expr, document);

    // The text a variable starts with, in its own default or its fields', items' or entries'.
    private static IEnumerable<string> Defaults(ModuleFormat.VarDef variable) =>
        Texts(variable.Default).Concat(variable.Fields?.Values.SelectMany(Defaults) ?? []).Concat(variable.ItemType is { } item ? Defaults(item) : []);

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

    /// <summary>A value a variable is given.</summary>
    /// <param name="Name">The variable.</param>
    /// <param name="Expr">The value's expression, or null when players type it in.</param>
    /// <param name="Document">Where it's written, whose lets it reads, or null for a default.</param>
    private sealed record Given(string Name, string? Expr, ModuleDocument? Document);
}

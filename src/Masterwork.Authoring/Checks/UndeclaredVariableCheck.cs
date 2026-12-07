using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>undeclared-variable</c> check: every variable reference is a declared session variable or a
/// let or loop variable in scope. An <c>assign</c> or <c>input</c> <c>var:</c> must name a declared
/// session variable, a <c>lets:</c> entry a let in scope, and an expression, a <c>{…}</c> placeholder
/// (in the module's text, in the restext of every locale it references, and in a double-quoted string
/// literal) and a manifest <c>save_metadata</c> value only names either. An expression that doesn't
/// parse is a finding too.
/// </summary>
/// <remarks>
/// A let is in scope from its <c>let</c> node to the end of the passage, out of the branch that sets it
/// too, as the spec hoists it; a loop variable only inside its <c>foreach</c>'s <c>do:</c>. A link's or
/// popup's own fields are read in the passage's scope, then its <c>header</c>, <c>content</c>,
/// <c>onclick</c> and <c>onclose</c>, and its <c>target</c> last; a let they set stays inside it. A
/// passage's <c>title</c>, <c>subtitle</c> and <c>audio</c> are evaluated after its nodes, so they see
/// every let. Specified in <c>docs/module-project.md</c>.
/// </remarks>
public sealed class UndeclaredVariableCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "undeclared-variable";

    /// <summary>The reserved <c>_</c> variables the modules and the shared asset pack's layouts read, which count as declared.</summary>
    public static IReadOnlySet<string> ReservedNames { get; } = new HashSet<string>(StringComparer.Ordinal) { "_ProgressRound" };

    // A document's node lists render before the fields beside them, and a layout's regions in this order.
    private static readonly string[] NodeLists = ["nodes", "header", "footer", "before_content", "after_content"];

    // The fields of a link or popup the engine evaluates apart from the passage, in the order it does.
    private static readonly string[] DeferredFields = ["header", "content", "onclick", "onclose", "target"];

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var declared = Declared(module);
        var restext = module.Restext.ToDictionary(
            l => l.Key,
            l => l.Value.ToDictionary(e => e.Key, StringComparer.Ordinal),
            StringComparer.Ordinal);

        // A key the module doesn't have resolves from its asset packs, a later pack winning.
        var packRestext = new Dictionary<string, Dictionary<string, PackText>>(StringComparer.Ordinal);
        foreach (var (pack, packEntries) in module.AssetPacks.Zip(module.AssetPackRestext))
        {
            foreach (var (locale, entries) in packEntries)
            {
                var texts = packRestext.TryGetValue(locale, out var existing) ? existing : packRestext[locale] = new(StringComparer.Ordinal);
                foreach (var entry in entries)
                {
                    texts[entry.Key] = new PackText(pack.Id, entry.Value);
                }
            }
        }

        var issues = new Issues();
        foreach (var document in module.Documents)
        {
            switch (document.Kind)
            {
                case DocumentKind.Passage or DocumentKind.Layout:
                    new DocumentWalker(document, declared, restext, packRestext, issues).Walk();
                    break;
                case DocumentKind.Manifest:
                    CheckManifest(document, declared, issues);
                    break;
            }
        }

        return issues.All;
    }

    // save_metadata is evaluated against the live session when a save is written, so only session
    // variables are in scope there.
    private static void CheckManifest(ModuleDocument manifest, HashSet<string> declared, Issues issues)
    {
        foreach (var (node, role) in YamlValues.Walk(manifest.Root, FileRole.Manifest).Where(s => YamlValues.HoldsNames(s.Role)))
        {
            var line = (int)node.Start.Line;
            try
            {
                foreach (var name in ModuleScanner.NamesIn(role, node.Value ?? "").Select(n => n.Name).Where(n => !declared.Contains(n)))
                {
                    issues.Add(new CheckIssue(manifest.File, line, $"'{name}' in save_metadata isn't a declared session variable."));
                }
            }
            catch (ExprParseException ex)
            {
                issues.Add(new CheckIssue(manifest.File, line, $"'{node.Value}' in save_metadata doesn't parse: {ex.Message}"));
            }
        }
    }

    // The declared session variables of the module and its asset packs, plus the reserved names.
    private static HashSet<string> Declared(ModuleCheckContext module)
    {
        var declared = new HashSet<string>(ReservedNames, StringComparer.Ordinal);
        var roots = module.Documents.Where(d => d.Kind == DocumentKind.Variables).Select(d => d.Root)
            .Concat(module.AssetPacks.SelectMany(PackVariables));
        foreach (var root in roots)
        {
            if (Child(root, "variables") is YamlMappingNode variables)
            {
                declared.UnionWith(variables.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value).OfType<string>());
            }

            // The legacy form: bare names, still loaded by the app.
            if (Child(root, "standard_variables") is YamlSequenceNode standard)
            {
                declared.UnionWith(standard.Children.OfType<YamlScalarNode>().Select(k => k.Value).OfType<string>());
            }
        }

        return declared;
    }

    private static IEnumerable<YamlMappingNode> PackVariables(ModuleSource pack)
    {
        if (!pack.Files.TryGetValue("_variables.yaml", out var file))
        {
            return [];
        }

        try
        {
            return ModuleScanner.Documents(file.Text).OfType<YamlMappingNode>().ToList();
        }
        catch (YamlException)
        {
            return [];
        }
    }

    private static YamlNode? Child(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    // The issues found so far, each once: a restext entry used from several places in one scope is reported once.
    // An asset pack's restext value, with the pack it comes from.
    private sealed record PackText(string PackId, string Value);

    private sealed class Issues
    {
        private readonly HashSet<CheckIssue> _seen = [];

        public List<CheckIssue> All { get; } = [];

        public void Add(CheckIssue issue)
        {
            if (_seen.Add(issue))
            {
                All.Add(issue);
            }
        }
    }

    // Walks one passage or layout in the order it renders, keeping the lets and loop variables in scope.
    private sealed class DocumentWalker(
        ModuleDocument document,
        HashSet<string> declared,
        Dictionary<string, Dictionary<string, RestextEntry>> restext,
        Dictionary<string, Dictionary<string, PackText>> packRestext,
        Issues issues)
    {
        private readonly HashSet<string> _lets = new(StringComparer.Ordinal);

        private string? Passage => document.Kind == DocumentKind.Passage ? document.Id : null;

        private string Where => document.Id ?? document.File;

        public void Walk()
        {
            foreach (var field in NodeLists)
            {
                if (Child(document.Root, field) is { } nodes)
                {
                    Walk(field, nodes);
                }
            }

            WalkFields(document.Root, [.. NodeLists, "suppress"]);
        }

        private void Walk(string? field, YamlNode node)
        {
            switch (node)
            {
                case YamlMappingNode map:
                    WalkMapping(map);
                    break;
                case YamlSequenceNode list when field == "lets":
                    foreach (var entry in list.Children.OfType<YamlScalarNode>().Where(e => e.Value is { } name && !_lets.Contains(name)))
                    {
                        Report(entry, $"lets: names '{entry.Value}', which isn't a let or loop variable in scope here.");
                    }

                    break;
                case YamlSequenceNode list:
                    foreach (var child in list.Children)
                    {
                        Walk(field, child);
                    }

                    break;
                case YamlScalarNode scalar:
                    CheckValue(field, scalar);
                    break;
            }
        }

        private void WalkMapping(YamlMappingNode map)
        {
            var type = (Child(map, "type") as YamlScalarNode)?.Value;
            var variable = Child(map, "var") as YamlScalarNode;
            switch (type)
            {
                case "let":
                    WalkFields(map, ["var"]);
                    if (variable?.Value is { } let)
                    {
                        _lets.Add(let);
                    }

                    break;

                case "assign" or "input":
                    if (variable?.Value is { } name && !declared.Contains(name))
                    {
                        Report(variable, $"The {type} sets '{name}', which isn't a declared session variable.");
                    }

                    WalkFields(map, ["var"]);
                    break;

                case "foreach":
                    WalkFields(map, ["var", "do"]);
                    var added = variable?.Value is { } item && _lets.Add(item);
                    if (Child(map, "do") is { } body)
                    {
                        Walk("do", body);
                    }

                    if (added)
                    {
                        _lets.Remove(variable!.Value!);
                    }

                    break;

                // A link's or popup's own fields (label, okay, cancel) are expanded in the passage's
                // scope. Its content, onclick and onclose run in order apart from the passage, and its
                // target is resolved last, so their lets reach the target only.
                case "link" or "popup":
                    WalkFields(map, DeferredFields);
                    var outer = _lets.ToList();
                    foreach (var field in DeferredFields)
                    {
                        if (Child(map, field) is { } value)
                        {
                            Walk(field, value);
                        }
                    }

                    _lets.Clear();
                    _lets.UnionWith(outer);
                    break;

                // Cradle source the extractor couldn't convert, which the engine skips.
                case "unknown":
                    break;

                default:
                    WalkFields(map, []);
                    break;
            }
        }

        private void WalkFields(YamlMappingNode map, string[] skipped)
        {
            foreach (var (key, value) in map.Children)
            {
                var field = (key as YamlScalarNode)?.Value;
                if (field is null || !skipped.Contains(field))
                {
                    Walk(field, value);
                }
            }
        }

        private void CheckValue(string? field, YamlScalarNode scalar)
        {
            var value = scalar.Value ?? "";
            var role = YamlValues.PassageRole(field, value);
            if (role is not (ScalarRole.Expression or ScalarRole.WrappedExpression or ScalarRole.Template))
            {
                return;
            }

            try
            {
                foreach (var name in ModuleScanner.NamesIn(role, value).Select(n => n.Name).Where(n => !InScope(n)))
                {
                    Report(scalar, $"'{name}' in {field} isn't a declared session variable, or a let or loop variable in scope here.");
                }
            }
            catch (ExprParseException ex)
            {
                Report(scalar, $"'{value}' in {field} doesn't parse, so it can't be evaluated: {ex.Message}");
            }

            foreach (var key in ModuleScanner.RestextReference().Matches(value).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal))
            {
                CheckRestext(key, scalar);
            }
        }

        // A referenced restext value is substituted where it's referenced, so its placeholders are read
        // in that place's scope, in every locale. A module's own entry is reported where it's written;
        // an asset pack's, which isn't the module's file, where the module references it.
        private void CheckRestext(string key, YamlScalarNode reference)
        {
            foreach (var locale in restext.Keys.Union(packRestext.Keys).Order(StringComparer.Ordinal))
            {
                string text, source;
                Action<string> report;
                if (restext.GetValueOrDefault(locale)?.GetValueOrDefault(key) is { } entry)
                {
                    (text, source) = (entry.Value, "");
                    report = message => issues.Add(new CheckIssue(entry.File, entry.Line, message, Passage));
                }
                else if (packRestext.GetValueOrDefault(locale)?.GetValueOrDefault(key) is { } packText)
                {
                    (text, source) = (packText.Value, $" (from {packText.PackId})");
                    report = message => Report(reference, message);
                }
                else
                {
                    continue;
                }

                try
                {
                    foreach (var name in ValueNames.InTemplate(text).Select(n => n.Name).Where(n => !InScope(n)))
                    {
                        report($"'{name}' in {key}'s {locale} text{source} isn't a declared session variable, or a let or loop variable in scope where {Where} uses it.");
                    }
                }
                catch (ExprParseException ex)
                {
                    report($"A placeholder in {key}'s {locale} text{source} doesn't parse: {ex.Message}");
                }
            }
        }

        private bool InScope(string name) => declared.Contains(name) || _lets.Contains(name);

        private void Report(YamlNode at, string message) =>
            issues.Add(new CheckIssue(document.File, (int)at.Start.Line, $"{Where}: {message}", Passage));
    }
}

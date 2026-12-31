using Masterwork.Authoring.Names;
using Masterwork.Engine.Expressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>undeclared-variable</c> check: every variable reference is a declared session variable or a
/// let or loop variable in scope. An <c>assign</c> or <c>input</c> <c>var:</c>, or the variable its path
/// starts with, must be a declared session variable, a <c>lets:</c> entry a let in scope, and an
/// expression, a path's brackets, a <c>{…}</c> placeholder (in the module's text, in the restext of every
/// locale it references, and in a double-quoted string literal) and a manifest <c>save_metadata</c> value
/// only names either. An expression that doesn't parse is a finding too. The scope rules are
/// <see cref="ScopeWalker{T}"/>'s. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed class UndeclaredVariableCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "undeclared-variable";

    /// <summary>The reserved <c>_</c> variables the modules and the shared asset pack's layouts read, which count as declared.</summary>
    public static IReadOnlySet<string> ReservedNames { get; } = new HashSet<string>(StringComparer.Ordinal) { "_ProgressRound" };

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Error;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var declared = Declared(module);
        var texts = new ReferencedTexts(module);
        var issues = new Issues();
        foreach (var document in module.Documents)
        {
            switch (document.Kind)
            {
                case DocumentKind.Passage or DocumentKind.Layout:
                    new DocumentWalker(document, declared, texts, issues).Walk();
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

    private sealed class DocumentWalker(ModuleDocument document, HashSet<string> declared, ReferencedTexts texts, Issues issues)
        : ScopeWalker<bool>(document.Root)
    {
        private string? Passage => document.Kind == DocumentKind.Passage ? document.Id : null;

        private string Where => document.Id ?? document.File;

        // Only whether a name is in scope matters here, not what it holds.
        protected override bool Merge(bool first, bool second) => true;

        protected override bool LetValue(YamlScalarNode? expr) => Check("expr", expr);

        protected override bool LoopValue(YamlScalarNode? source) => CheckVariableName("in", source);

        protected override void VisitSwitch(YamlScalarNode? on, YamlMappingNode node) => CheckVariableName("on", on);

        protected override void VisitAssign(YamlScalarNode? variable, YamlScalarNode? expr)
        {
            CheckTarget("assign", variable);
            Check("expr", expr);
        }

        protected override void VisitInput(YamlScalarNode? variable, IReadOnlyList<YamlScalarNode> optionValues) => CheckTarget("input", variable);

        protected override void VisitLetsEntry(YamlScalarNode entry)
        {
            if (entry.Value is { } name && !Lets.ContainsKey(name))
            {
                Report(entry, $"lets: names '{name}', which isn't a let or loop variable in scope here.");
            }
        }

        protected override void VisitValue(string? field, YamlScalarNode scalar) => Check(field, scalar);

        // The engine writes the session, so a let of the same name doesn't count. A path's brackets are
        // read in the passage's scope.
        private void CheckTarget(string type, YamlScalarNode? variable)
        {
            if (variable?.Value is not { } target)
            {
                return;
            }

            try
            {
                var names = ModuleScanner.NamesIn(ScalarRole.VariableName, target);
                if (names is [var written, ..] && !declared.Contains(written.Name))
                {
                    Report(variable, $"The {type} sets '{written.Name}', which isn't a declared session variable.");
                }

                ReportOutOfScope("var", variable, names.Skip(1));
            }
            catch (ExprParseException ex)
            {
                Report(variable, $"'{target}' in var isn't a variable or a path into one: {ex.Message}");
            }
        }

        // on: and in: are looked up as a variable's name, so a path or any other expression there names nothing.
        private bool CheckVariableName(string field, YamlScalarNode? scalar)
        {
            if (scalar?.Value is { } value && !value.All(c => char.IsLetterOrDigit(c) || c == '_'))
            {
                Report(scalar, $"'{value}' in {field} isn't a variable's name. Set a let to it first, and name the let.");
                return true;
            }

            return Check(field, scalar);
        }

        private bool Check(string? field, YamlScalarNode? scalar)
        {
            var value = scalar?.Value ?? "";
            var role = YamlValues.PassageRole(field, value);
            if (scalar is null || role is not (ScalarRole.Expression or ScalarRole.WrappedExpression or ScalarRole.Template))
            {
                return true;
            }

            try
            {
                ReportOutOfScope(field!, scalar, ModuleScanner.NamesIn(role, value));
            }
            catch (ExprParseException ex)
            {
                Report(scalar, $"'{value}' in {field} doesn't parse, so it can't be evaluated: {ex.Message}");
            }

            foreach (var key in ModuleScanner.RestextReference().Matches(value).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal))
            {
                CheckRestext(key, scalar);
            }

            return true;
        }

        private void ReportOutOfScope(string field, YamlScalarNode scalar, IEnumerable<NameAt> names)
        {
            foreach (var name in names.Select(n => n.Name).Where(n => !InScope(n)))
            {
                Report(scalar, $"'{name}' in {field} isn't a declared session variable, or a let or loop variable in scope here.");
            }
        }

        // A referenced restext value is substituted where it's referenced, so its placeholders are read
        // in that place's scope, in every locale. A module's own entry is reported where it's written;
        // an asset pack's, which isn't the module's file, where the module references it.
        private void CheckRestext(string key, YamlScalarNode reference)
        {
            foreach (var text in texts.Of(key))
            {
                var source = text.PackId is null ? "" : $" (from {text.PackId})";
                Action<string> report = text.Entry is { } entry
                    ? message => issues.Add(new CheckIssue(entry.File, entry.Line, message, Passage))
                    : message => Report(reference, message);
                try
                {
                    foreach (var name in ValueNames.InTemplate(text.Text).Select(n => n.Name).Where(n => !InScope(n)))
                    {
                        report($"'{name}' in {key}'s {text.Locale} text{source} isn't a declared session variable, or a let or loop variable in scope where {Where} uses it.");
                    }
                }
                catch (ExprParseException ex)
                {
                    report($"A placeholder in {key}'s {text.Locale} text{source} doesn't parse: {ex.Message}");
                }
            }
        }

        private bool InScope(string name) => declared.Contains(name) || Lets.ContainsKey(name);

        private void Report(YamlNode at, string message) =>
            issues.Add(new CheckIssue(document.File, (int)at.Start.Line, $"{Where}: {message}", Passage));
    }
}

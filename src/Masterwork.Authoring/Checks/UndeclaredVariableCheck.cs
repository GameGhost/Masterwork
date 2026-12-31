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
/// only names either. A text map is declared and read with double brackets, and its own texts read nothing but
/// session variables and text maps. An expression that doesn't parse is a finding too. The scope rules are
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
        var textMaps = module.Declarations?.TextMaps.Keys.ToHashSet(StringComparer.Ordinal);
        var texts = new ReferencedTexts(module);
        var issues = new Issues();
        foreach (var document in module.Documents)
        {
            switch (document.Kind)
            {
                case DocumentKind.Passage or DocumentKind.Layout:
                    new DocumentWalker(document, declared, textMaps, texts, issues).Walk();
                    break;
                case DocumentKind.Manifest:
                    CheckManifest(document, declared, textMaps, issues);
                    break;
                case DocumentKind.Variables:
                    CheckTextMaps(document, declared, textMaps, texts, issues);
                    break;
            }
        }

        return issues.All;
    }

    // save_metadata is evaluated against the live session when a save is written, so only session
    // variables are in scope there.
    private static void CheckManifest(ModuleDocument manifest, HashSet<string> declared, HashSet<string>? textMaps, Issues issues)
    {
        foreach (var (node, role) in YamlValues.Walk(manifest.Root, FileRole.Manifest).Where(s => YamlValues.HoldsNames(s.Role)))
        {
            var line = (int)node.Start.Line;
            try
            {
                foreach (var problem in Problems("save_metadata", ModuleScanner.NamesIn(role, node.Value ?? ""), ModuleScanner.TextMapsIn(role, node.Value ?? ""),
                    textMaps, declared.Contains, "isn't a declared session variable."))
                {
                    issues.Add(new CheckIssue(manifest.File, line, problem));
                }
            }
            catch (ExprParseException ex)
            {
                issues.Add(new CheckIssue(manifest.File, line, $"'{node.Value}' in save_metadata doesn't parse: {ex.Message}"));
            }
        }
    }

    // A text map's texts are filled in where it's read, but never with the lets there.
    private static void CheckTextMaps(ModuleDocument document, HashSet<string> declared, HashSet<string>? textMaps, ReferencedTexts texts, Issues issues)
    {
        foreach (var scalar in YamlValues.Walk(document.Root, FileRole.Variables).Where(s => s.Role == ScalarRole.Template))
        {
            var where = $"text map '{scalar.Owner}'";
            var value = scalar.Node.Value ?? "";
            Check(value, $"'{value}'", message => issues.Add(new CheckIssue(document.File, (int)scalar.Node.Start.Line, $"{where}: {message}")));
            foreach (var key in ModuleScanner.RestextReference().Matches(value).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal))
            {
                foreach (var text in texts.Of(key))
                {
                    var (file, line) = text.Entry is { } entry ? (entry.File, entry.Line) : (document.File, (int)scalar.Node.Start.Line);
                    Check(text.Text, $"{key}'s {text.Locale} text{(text.PackId is null ? "" : $" (from {text.PackId})")}",
                        message => issues.Add(new CheckIssue(file, line, $"{where}: {message}")));
                }
            }
        }

        void Check(string text, string what, Action<string> report)
        {
            try
            {
                foreach (var problem in Problems(what, ValueNames.InTemplate(text), ValueNames.TextMapsInTemplate(text), textMaps, declared.Contains,
                    "isn't a declared session variable. A text map's text reads only session variables and other text maps, never a let or loop variable."))
                {
                    report(problem);
                }
            }
            catch (ExprParseException ex)
            {
                report($"A placeholder in {what} doesn't parse: {ex.Message}");
            }
        }
    }

    // What's wrong with the names a value reads as variables, and with those it reads as text maps. When a
    // declaration is invalid the text maps aren't known, so nothing is said about them.
    private static IEnumerable<string> Problems(
        string where, IEnumerable<NameAt> variables, IEnumerable<NameAt> read, HashSet<string>? textMaps, Func<string, bool> inScope, string outOfScope)
    {
        foreach (var name in variables.Select(n => n.Name).Where(n => !inScope(n)))
        {
            yield return textMaps?.Contains(name) == true
                ? $"'{name}' in {where} is a text map, which is read with a key in double brackets: {name}[[key]]."
                : $"'{name}' in {where} {outOfScope}";
        }

        foreach (var name in read.Select(n => n.Name).Where(n => textMaps?.Contains(n) == false))
        {
            yield return inScope(name)
                ? $"'{name}' in {where} isn't a text map. An array or a map is read with single brackets: {name}[key]."
                : $"'{name}' in {where} isn't a declared text map.";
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

    private sealed class DocumentWalker(ModuleDocument document, HashSet<string> declared, HashSet<string>? textMaps, ReferencedTexts texts, Issues issues)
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
                    Report(variable, $"The {type} sets '{written.Name}', which " +
                        (textMaps?.Contains(written.Name) == true ? "is a text map, so nothing can be assigned to it." : "isn't a declared session variable."));
                }

                ReportOutOfScope("var", variable, names.Skip(1), ModuleScanner.TextMapsIn(ScalarRole.VariableName, target));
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
                ReportOutOfScope(field!, scalar, ModuleScanner.NamesIn(role, value), ModuleScanner.TextMapsIn(role, value));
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

        private void ReportOutOfScope(string field, YamlScalarNode scalar, IEnumerable<NameAt> names, IEnumerable<NameAt> read)
        {
            foreach (var problem in Problems(field, names, read, textMaps, InScope, "isn't a declared session variable, or a let or loop variable in scope here."))
            {
                Report(scalar, problem);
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
                    var where = $"{key}'s {text.Locale} text{source}";
                    foreach (var problem in Problems(where, ValueNames.InTemplate(text.Text), ValueNames.TextMapsInTemplate(text.Text), textMaps, InScope,
                        $"isn't a declared session variable, or a let or loop variable in scope where {Where} uses it."))
                    {
                        report(problem);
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

using Masterwork.Authoring.Names;
using Masterwork.Authoring.Types;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// What the <c>variable-type</c> and <c>stored-text</c> checks find in the values of a module's passages,
/// layouts, save metadata and text maps. One reading serves both, since both follow what each expression can give.
/// </summary>
internal static class ValueProblems
{
    /// <summary>Every problem, with the rule it breaks. None when the declarations are invalid: the module can't load, which is reported already.</summary>
    public static IReadOnlyList<(ValueRule Rule, CheckIssue Issue)> Of(ModuleCheckContext module)
    {
        if (module.Declarations is not { } declared)
        {
            return [];
        }

        var texts = new ReferencedTexts(module);
        var stored = new StoredValues(declared.Variables);
        return stored.Settle(() => Read(module, declared, stored, texts));
    }

    private static List<(ValueRule, CheckIssue)> Read(
        ModuleCheckContext module, ModuleDeclarations declared, StoredValues stored, ReferencedTexts texts)
    {
        // Each problem once: a restext entry can be used from several places in one passage.
        var problems = new List<(ValueRule, CheckIssue)>();
        var seen = new HashSet<(ValueRule, CheckIssue)>();
        foreach (var document in module.Documents)
        {
            if (document.Kind is DocumentKind.Passage or DocumentKind.Layout)
            {
                var passage = document.Kind == DocumentKind.Passage ? document.Id : null;
                var where = document.Id ?? document.File;
                new TypedWalker(document.Root, declared, stored.Read, At, (key, reference) => Texts(key, reference, where, passage), stored: stored.Add).Walk();

                ValueSite At(YamlScalarNode node) =>
                    Site(message => new CheckIssue(document.File, (int)node.Start.Line, $"{where}: {message}", passage));
            }
            else if (document.Kind == DocumentKind.Manifest)
            {
                // Save metadata is read when a save is written, with only session variables in scope, and
                // shown in the list of saves.
                var typer = new ExpressionTyper(declared, stored.Read, _ => null, (_, _) => []);
                foreach (var (node, _) in YamlValues.Walk(document.Root, FileRole.Manifest).Where(s => s.Role == ScalarRole.Template))
                {
                    typer.Template(node.Value ?? "", Site(message => new CheckIssue(document.File, (int)node.Start.Line, $"save_metadata: {message}")), shown: true);
                }
            }
            else if (document.Kind == DocumentKind.Variables)
            {
                // A text map's texts are shown wherever it's read, and read only session variables.
                foreach (var scalar in YamlValues.Walk(document.Root, FileRole.Variables).Where(s => s.Role == ScalarRole.Template))
                {
                    var where = $"text map '{scalar.Owner}'";
                    var typer = new ExpressionTyper(declared, stored.Read, _ => null, (key, reference) => Texts(key, reference, where, null));
                    typer.Template(scalar.Node.Value ?? "", Site(message => new CheckIssue(document.File, (int)scalar.Node.Start.Line, $"{where}: {message}")), shown: true);
                }
            }
        }

        return problems;

        ValueSite Site(Func<string, CheckIssue> issue) => new(
            (rule, message) =>
            {
                if (seen.Add((rule, issue(message))))
                {
                    problems.Add((rule, issue(message)));
                }
            },
            _ => null);

        // A module's own text is reported where it's written, an asset pack's where the module references it.
        IEnumerable<(string, ValueSite)> Texts(string key, ValueSite reference, string where, string? passage) =>
            texts.Of(key).Select(text => (text.Text, text.Entry is { } entry
                ? Site(message => new CheckIssue(entry.File, entry.Line, $"{key}, where {where} uses it: {message}", passage))
                : reference with { Report = (rule, message) => reference.Report(rule, $"{key}'s {text.Locale} text (from {text.PackId}): {message}") }));
    }
}

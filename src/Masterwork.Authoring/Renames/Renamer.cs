using System.Text;
using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;

namespace Masterwork.Authoring.Renames;

/// <summary>Works out what applying a <see cref="RenameMap"/> changes, without writing anything.</summary>
public static partial class Renamer
{
    /// <summary>
    /// Plans <paramref name="map"/> over <paramref name="modules"/>. The plan is rejected, with no
    /// changes, if the map has problems of its own (<see cref="RenameMap.Validate"/>), if a new name is
    /// already a name a module uses and isn't renamed away there, or if a module uses a per-module
    /// variable without an entry of its own.
    /// </summary>
    public static RenamePlan Plan(RenameMap map, IReadOnlyList<ModuleSource> modules)
    {
        var scans = modules.Select(ModuleScanner.Scan).ToList();
        var problems = map.Validate().Concat(scans.SelectMany(scan => ModuleProblems(map, scan))).ToList();
        var unparsed = scans.SelectMany(s => s.Unparsed).ToList();
        if (problems.Count > 0)
        {
            return new RenamePlan(problems, [], modules, unparsed, [], 0, 0);
        }

        var changes = new List<FileChange>();
        var mentions = new List<CommentMention>();
        var result = new List<ModuleSource>();
        int variableReferences = 0, keyReferences = 0;
        foreach (var (module, scan) in modules.Zip(scans))
        {
            var variables = map.VariablesFor(module.Id);
            var sitesByFile = scan.Variables.Where(v => variables.ContainsKey(v.Name)).ToLookup(v => v.Path);
            var changed = new List<SourceFile>();
            foreach (var file in module.Files.Values)
            {
                var edits = sitesByFile[file.Path].Select(v => new TextEdit(v.Start, v.Name.Length, variables[v.Name])).ToList();
                variableReferences += edits.Count;
                if (FileRoles.Of(file.Path) != FileRole.History)
                {
                    var keyEdits = KeyEdits(file.Text, map.Keys);
                    keyReferences += keyEdits.Count;
                    edits.AddRange(keyEdits);
                }

                if (edits.Count == 0)
                {
                    continue;
                }

                var newText = Apply(file.Text, edits, $"{module.Id}: {file.Path}");
                changes.Add(new FileChange(module.Id, file.Path, edits.OrderBy(e => e.Start).ToList(), newText));
                changed.Add(file with { Text = newText });
            }

            mentions.AddRange(CommentMentions(module, scan, variables));
            result.Add(module.WithFiles(changed));
        }

        return new RenamePlan([], changes, result, unparsed, mentions, variableReferences, keyReferences);
    }

    /// <summary>The whole-token occurrences of <paramref name="keys"/>' old names in <paramref name="text"/>.</summary>
    internal static List<TextEdit> KeyEdits(string text, IReadOnlyDictionary<string, string> keys) =>
        keys.Count == 0
            ? []
            : KeyToken().Matches(text)
                .Where(m => keys.ContainsKey(m.Value))
                .Select(m => new TextEdit(m.Index, m.Length, keys[m.Value]))
                .ToList();

    /// <summary>Whole tokens of letters, digits, <c>_</c> and <c>-</c>: the shape of a restext key.</summary>
    [GeneratedRegex("[A-Za-z0-9_-]+")]
    internal static partial Regex KeyToken();

    private static IEnumerable<string> ModuleProblems(RenameMap map, ModuleScan scan)
    {
        var used = scan.VariableNames();
        var variables = map.VariablesFor(scan.ModuleId);
        foreach (var (old, byModule) in map.ModuleVariables.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (used.Contains(old) && !byModule.ContainsKey(scan.ModuleId))
            {
                yield return $"Variable '{old}' has per-module names but none for {scan.ModuleId}, which uses it.";
            }
        }

        foreach (var (old, name) in variables.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (used.Contains(old) && used.Contains(name) && !variables.ContainsKey(name))
            {
                yield return $"Variable '{old}' becomes '{name}', which {scan.ModuleId} already uses as a variable or let.";
            }
        }

        var keys = scan.DefinedKeys.Union(scan.ReferencedKeys).ToHashSet(StringComparer.Ordinal);
        foreach (var (old, name) in map.Keys.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (keys.Contains(old) && keys.Contains(name) && !map.Keys.ContainsKey(name))
            {
                yield return $"Key '{old}' becomes '{name}', which {scan.ModuleId} already has.";
            }

            if (used.Contains(old))
            {
                yield return $"Key '{old}' is also a variable name in {scan.ModuleId}, and a key is replaced as a whole token everywhere.";
            }
        }
    }

    private static IEnumerable<CommentMention> CommentMentions(ModuleSource module, ModuleScan scan, IReadOnlyDictionary<string, string> variables)
    {
        foreach (var comment in scan.Comments)
        {
            var names = VariableToken().Matches(comment.Text).Select(m => m.Value).Where(variables.ContainsKey).Distinct(StringComparer.Ordinal);
            foreach (var name in names)
            {
                var text = module.Files[comment.Path].Text;
                yield return new CommentMention(
                    new SourceLocation(module.Id, comment.Path, ModuleScanner.LineOf(text, comment.Start)), name, comment.Text.Trim());
            }
        }
    }

    private static string Apply(string text, List<TextEdit> edits, string where)
    {
        var ordered = edits.OrderBy(e => e.Start).ToList();
        var result = new StringBuilder(text.Length);
        var last = 0;
        foreach (var edit in ordered)
        {
            if (edit.Start < last)
            {
                throw new InvalidOperationException($"{where}: two renames overlap at line {ModuleScanner.LineOf(text, edit.Start)}.");
            }

            result.Append(text, last, edit.Start - last).Append(edit.Replacement);
            last = edit.Start + edit.Length;
        }

        return result.Append(text, last, text.Length - last).ToString();
    }

    [GeneratedRegex("[A-Za-z0-9_]+")]
    private static partial Regex VariableToken();
}

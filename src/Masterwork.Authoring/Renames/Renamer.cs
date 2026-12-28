using System.Text;
using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using Masterwork.Authoring.Types;

namespace Masterwork.Authoring.Renames;

/// <summary>Works out what applying a <see cref="RenameMap"/> changes, without writing anything.</summary>
public static partial class Renamer
{
    /// <summary>
    /// Plans <paramref name="map"/> over <paramref name="modules"/>. The plan is rejected, with no
    /// changes, if the map has problems of its own (<see cref="RenameMap.Validate"/>), if a new name is
    /// already a name a module uses and isn't renamed away there, or if a module uses a per-module
    /// variable without an entry of its own. A map that renames types or fields is rejected too if a module's
    /// declarations are invalid, or if one place reads a field of two types the map gives different names.
    /// </summary>
    public static RenamePlan Plan(RenameMap map, IReadOnlyList<ModuleSource> modules)
    {
        var scans = modules.Select(ModuleScanner.Scan).ToList();
        var renamesTypes = map.Types.Count > 0 || map.Fields.Count > 0;
        var typeNames = modules.Select(m => renamesTypes ? TypeNames.Find(m, modules) : null).ToList();
        var problems = map.Validate()
            .Concat(scans.SelectMany(scan => ModuleProblems(map, scan)))
            .Concat(renamesTypes ? modules.Zip(typeNames).SelectMany(m => TypeProblems(map, m.First, m.Second)) : [])
            .ToList();
        var unparsed = scans.SelectMany(s => s.Unparsed).ToList();
        if (problems.Count > 0)
        {
            return new RenamePlan(problems, [], modules, unparsed, [], 0, 0, 0, 0);
        }

        var changes = new List<FileChange>();
        var mentions = new List<CommentMention>();
        var result = new List<ModuleSource>();
        int variableReferences = 0, keyReferences = 0, typeReferences = 0, fieldReferences = 0;
        foreach (var (module, scan, names) in modules.Zip(scans, typeNames))
        {
            var variables = map.VariablesFor(module.Id);
            var sitesByFile = scan.Variables.Where(v => variables.ContainsKey(v.Name)).ToLookup(v => v.Path);
            var changed = new List<SourceFile>();
            var typeEdits = names is null ? default : TypeEdits(map, module, names);
            typeReferences += typeEdits.Types;
            fieldReferences += typeEdits.Fields;
            unparsed.AddRange(typeEdits.Unknown ?? []);
            foreach (var file in module.Files.Values)
            {
                var edits = sitesByFile[file.Path].Select(v => new TextEdit(v.Start, v.Name.Length, variables[v.Name])).ToList();
                variableReferences += edits.Count;
                edits.AddRange(typeEdits.Edits?[file.Path] ?? []);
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

        return new RenamePlan([], changes, result, unparsed, mentions, variableReferences, keyReferences, typeReferences, fieldReferences);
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

    // The edits that rename a module's types and fields, and the uses of an old field name on a value of
    // unknown type, which are left as they are.
    private static (ILookup<string, TextEdit> Edits, int Types, int Fields, List<UnparsedValue> Unknown) TypeEdits(RenameMap map, ModuleSource module, TypeNames names)
    {
        var types = names.Types.Where(t => map.Types.ContainsKey(t.Name))
            .Select(t => (t.Place, Edit: new TextEdit(t.Place.Start, t.Name.Length, map.Type(t.Name)))).ToList();
        var fields = Renamed(names.Fields).ToList();
        var edits = types.Concat(fields).Concat(Renamed(names.Previews)).ToLookup(e => e.Place.Path, e => e.Edit, StringComparer.Ordinal);

        var old = map.Fields.Values.SelectMany(f => f.Keys).ToHashSet(StringComparer.Ordinal);
        var unknown = names.UnknownFields.Where(f => old.Contains(f.Field)).DistinctBy(f => f.Place)
            .Select(f => new UnparsedValue(Location(module, f.Place), f.Field, "reads a field of a value whose type isn't known")).ToList();
        return (edits, types.Count, fields.Count, unknown);

        IEnumerable<(SourcePlace Place, TextEdit Edit)> Renamed(IEnumerable<FieldUse> uses) => uses
            .Select(f => (f.Place, Edit: new TextEdit(f.Place.Start, f.Field.Length, map.Field(f.Type!, f.Field)), f.Field))
            .Where(f => f.Edit.Replacement != f.Field)
            .Select(f => (f.Place, f.Edit))
            .Distinct();
    }

    private static IEnumerable<string> TypeProblems(RenameMap map, ModuleSource module, TypeNames? names)
    {
        if (names is null)
        {
            yield return $"{module.Id}'s variable files have an invalid declaration, so its types and fields can't be told apart; the check command says which.";
            yield break;
        }

        var types = names.Types.Where(t => t.IsDeclaration).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (old, name) in map.Types.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (types.Contains(old) && types.Contains(name) && !map.Types.ContainsKey(name))
            {
                yield return $"Type '{old}' becomes '{name}', which {module.Id} already has.";
            }
        }

        var fields = names.Fields.ToLookup(f => f.Type!, f => f.Field, StringComparer.Ordinal);
        foreach (var (type, renames) in map.Fields.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var used = fields[type].ToHashSet(StringComparer.Ordinal);
            foreach (var (old, name) in renames.Where(r => used.Contains(r.Key) && used.Contains(r.Value) && !renames.ContainsKey(r.Value)))
            {
                yield return $"Field '{type}.{old}' becomes '{name}', which '{type}' already has in {module.Id}.";
            }
        }

        foreach (var place in names.Fields.GroupBy(f => f.Place))
        {
            var renamed = place.Select(f => map.Field(f.Type!, f.Field)).Distinct(StringComparer.Ordinal).ToList();
            if (renamed.Count > 1)
            {
                yield return $"{Location(module, place.Key)}: '{place.First().Field}' is a field of {string.Join(" and ", place.Select(f => $"'{f.Type}'"))}, " +
                    "which the map gives different names.";
            }
            else if (renamed[0] != place.First().Field && !IsAt(module, place.Key, place.First().Field))
            {
                yield return $"{Location(module, place.Key)}: the field '{place.First().Field}' couldn't be located in the file, so it can't be renamed in place.";
            }
        }

        foreach (var type in names.Types.Where(t => map.Types.ContainsKey(t.Name) && !IsAt(module, t.Place, t.Name)))
        {
            yield return $"{Location(module, type.Place)}: the type '{type.Name}' couldn't be located in the file, so it can't be renamed in place.";
        }

        var typeNames = types.Concat(names.Fields.Select(f => f.Field)).ToHashSet(StringComparer.Ordinal);
        foreach (var key in map.Keys.Keys.Where(typeNames.Contains).Order(StringComparer.Ordinal))
        {
            yield return $"Key '{key}' is also a type or field name in {module.Id}, and a key is replaced as a whole token everywhere.";
        }
    }

    private static bool IsAt(ModuleSource module, SourcePlace place, string name) =>
        place.IsExact && string.CompareOrdinal(module.Files[place.Path].Text, place.Start, name, 0, name.Length) == 0;

    private static SourceLocation Location(ModuleSource module, SourcePlace place) =>
        new(module.Id, place.Path, ModuleScanner.LineOf(module.Files[place.Path].Text, place.Start));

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

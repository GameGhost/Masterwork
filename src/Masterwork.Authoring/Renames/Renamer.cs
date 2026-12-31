using System.Text;
using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using Masterwork.Authoring.Types;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Renames;

/// <summary>Works out what applying a <see cref="RenameMap"/> changes, without writing anything.</summary>
public static partial class Renamer
{
    /// <summary>
    /// Plans <paramref name="map"/> over <paramref name="modules"/>. The plan is rejected, with no
    /// changes, if the map has problems of its own (<see cref="RenameMap.Validate"/>), if a new name is
    /// already a name a module uses and isn't renamed away there, if a module uses a per-module
    /// variable or passage without an entry of its own, or if a name to delete is still used. A map that renames
    /// types, fields or values is rejected too if a module's declarations are invalid, or if one place names a field or a
    /// value of two types that the map gives different names.
    /// </summary>
    public static RenamePlan Plan(RenameMap map, IReadOnlyList<ModuleSource> modules)
    {
        var scans = modules.Select(ModuleScanner.Scan).ToList();
        var renamesTypes = map.NeedsTypes;
        var typeNames = modules.Select(m => renamesTypes ? TypeNames.Find(m, modules) : null).ToList();
        var passageFiles = modules.Zip(scans, (module, scan) => PassageFiles.Of(map, module, scan)).ToList();
        var removals = modules.Zip(passageFiles, (module, files) => Removals.Find(map, module, files)).ToList();
        var problems = map.Validate()
            .Concat(scans.SelectMany(scan => ModuleProblems(map, scan)))
            .Concat(renamesTypes ? modules.Zip(typeNames).SelectMany(m => TypeProblems(map, m.First, m.Second)) : [])
            .Concat(modules.Zip(typeNames, scans).SelectMany(m => m.Second is null ? [] : ValueProblems(map, m.First, m.Second, m.Third)))
            .Concat(modules.SelectMany((module, i) => PassageProblems(map, module, scans[i], passageFiles[i], removals[i])))
            .Concat(modules.SelectMany((module, i) => NameUses.Find(module, scans[i], kind => map.DeletedFrom(module.Id, kind), removals[i])
                .Select(use => $"{use.Where} {use.What}, which the map deletes.")))
            .ToList();
        if (problems.Count > 0)
        {
            return new RenamePlan(problems, modules, scans.SelectMany(s => s.Unparsed).ToList());
        }

        var unparsed = new List<UnparsedValue>();

        var changes = new List<FileChange>();
        var mentions = new List<CommentMention>();
        var words = new List<PassageWord>();
        var result = new List<ModuleSource>();
        int variableReferences = 0, keyReferences = 0, typeReferences = 0, fieldReferences = 0, valueReferences = 0, textMapReferences = 0, passageReferences = 0;
        for (var i = 0; i < modules.Count; i++)
        {
            var (module, scan, names, removed) = (modules[i], scans[i], typeNames[i], removals[i]);
            var variables = map.VariablesFor(module.Id);
            var sitesByFile = scan.Variables.Where(v => variables.ContainsKey(v.Name) && !removed.Cover(v.Path, v.Start)).ToLookup(v => v.Path);
            var textMapSites = scan.TextMaps.Where(t => map.TextMaps.ContainsKey(t.Name) && !removed.Cover(t.Path, t.Start)).ToLookup(t => t.Path);
            var passages = map.PassagesFor(module.Id);
            var passageSites = scan.Passages.Where(p => passages.TryGetValue(p.Name, out var name) && name != p.Name && !removed.Cover(p.Path, p.Start)).ToLookup(p => p.Path);
            var newPaths = passageFiles[i].Where(f => f.NewPath is not null).ToDictionary(f => f.Path, f => f.NewPath!, StringComparer.Ordinal);
            var newFileNames = PassageFiles.NewNames(passageFiles[i]);
            var typeEdits = names is null ? default : TypeEdits(map, module, names);
            typeReferences += typeEdits.Types;
            fieldReferences += typeEdits.Fields;
            valueReferences += typeEdits.Values;
            unparsed.AddRange(scan.Unparsed.Where(u => !removed.Files.Contains(u.Where.Path)).Concat(typeEdits.Unknown ?? []).Select(u => u with { Where = After(u.Where) }));
            var files = new List<SourceFile>();
            foreach (var file in module.Files.Values.Where(f => !removed.Files.Contains(f.Path)))
            {
                var edits = sitesByFile[file.Path].Select(v => new TextEdit(v.Start, v.Name.Length, variables[v.Name])).ToList();
                variableReferences += edits.Count;
                var textMapEdits = textMapSites[file.Path].Select(t => new TextEdit(t.Start, t.Name.Length, map.TextMaps[t.Name])).ToList();
                textMapReferences += textMapEdits.Count;
                edits.AddRange(textMapEdits);
                edits.AddRange(typeEdits.Edits?[file.Path] ?? []);
                if (FileRoles.Of(file.Path) != FileRole.History)
                {
                    var keyEdits = KeyEdits(file.Text, map.Keys);
                    keyReferences += keyEdits.Count;
                    edits.AddRange(keyEdits);
                    edits.AddRange(PassageFiles.Edits(file.Text, newFileNames));
                }

                edits.AddRange(passageSites[file.Path].Select(p => new TextEdit(p.Start, p.Name.Length, passages[p.Name])));
                passageReferences += passageSites[file.Path].Count(p => !p.InPreview);
                words.AddRange(passageSites[file.Path].Where(p => p is { Kind: PassageSiteKind.Word, InPreview: false })
                    .Select(p => new PassageWord(After(Location(module, p.Path, p.Start)), p.Name, passages[p.Name])));

                edits = [.. edits.Where(e => !removed.Cover(file.Path, e.Start)), .. removed.Edits(file.Path)];
                var newPath = newPaths.GetValueOrDefault(file.Path, file.Path);
                if (edits.Count == 0 && newPath == file.Path)
                {
                    files.Add(file);
                    continue;
                }

                var newText = Apply(file.Text, edits, $"{module.Id}: {file.Path}");
                changes.Add(new FileChange(module.Id, file.Path, edits.OrderBy(e => e.Start).ToList(), newText) { NewPath = newPath });
                files.Add(file with { Path = newPath, Text = newText });
            }

            mentions.AddRange(CommentMentions(module, scan, variables.Keys.Union(map.DeletedFrom(module.Id, DeletedKind.Variable)).ToHashSet(StringComparer.Ordinal), removed)
                .Concat(NameUses.Mentions(module, map, removed)).Concat(removed.CommentsAbove).DistinctBy(m => (m.Where, m.Name)).Select(m => m with { Where = After(m.Where) }));
            result.Add(new ModuleSource(module.Id, files, module.Directory));

            // Where a place is once the map is applied, for a person to find it.
            SourceLocation After(SourceLocation place) =>
                place with { Path = newPaths.GetValueOrDefault(place.Path, place.Path), Line = place.Line - removed.LinesBefore(module.Files[place.Path], place.Line) };
        }

        return new RenamePlan([], result, unparsed)
        {
            Changes = changes,
            DeletedFiles = modules.Zip(removals).SelectMany(m => m.Second.Files.Order(StringComparer.Ordinal).Select(path => new DeletedFile(m.First.Id, path))).ToList(),
            CommentMentions = mentions,
            PassageWords = words,
            VariableReferences = variableReferences,
            KeyReferences = keyReferences,
            TypeReferences = typeReferences,
            FieldReferences = fieldReferences,
            ValueReferences = valueReferences,
            TextMapReferences = textMapReferences,
            PassageReferences = passageReferences,
            DeletedKeyLines = removals.Sum(r => r.KeyLines),
            NotFound = map.Deletions.Where(d => !modules.Zip(scans).Any(m => (d.ModuleId is null || d.ModuleId == m.First.Id) && Has(m.Second, d))).ToList(),
            DeletedDeclarations = removals.Sum(r => r.Declarations),
            DeletedTextMaps = removals.Sum(r => r.TextMaps),
        };
    }

    private static bool Has(ModuleScan scan, DeletedName name) => name.Kind switch
    {
        DeletedKind.Passage => scan.PassageIds().Contains(name.Name),
        DeletedKind.Key => scan.DefinedKeys.Contains(name.Name),
        DeletedKind.TextMap => scan.TextMaps.Any(t => t.Name == name.Name),
        _ => scan.Variables.Any(v => v.Name == name.Name),
    };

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
        var deletedVariables = map.DeletedFrom(scan.ModuleId, DeletedKind.Variable);
        var deletedKeys = map.DeletedFrom(scan.ModuleId, DeletedKind.Key);
        var variables = map.VariablesFor(scan.ModuleId);
        foreach (var (old, byModule) in map.ModuleVariables.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (used.Contains(old) && !byModule.ContainsKey(scan.ModuleId) && !deletedVariables.Contains(old))
            {
                yield return $"Variable '{old}' has per-module names but none for {scan.ModuleId}, which uses it.";
            }
        }

        foreach (var (old, name) in variables.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (used.Contains(old) && used.Contains(name) && !variables.ContainsKey(name) && !deletedVariables.Contains(name))
            {
                yield return $"Variable '{old}' becomes '{name}', which {scan.ModuleId} already uses as a variable or let.";
            }
        }

        foreach (var problem in TextMapProblems(map, scan, used, variables, deletedVariables))
        {
            yield return problem;
        }

        var keys = scan.DefinedKeys.Union(scan.ReferencedKeys).ToHashSet(StringComparer.Ordinal);
        foreach (var (old, name) in map.Keys.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (keys.Contains(old) && keys.Contains(name) && !map.Keys.ContainsKey(name) && !deletedKeys.Contains(name))
            {
                yield return $"Key '{old}' becomes '{name}', which {scan.ModuleId} already has.";
            }

            if (used.Contains(old))
            {
                yield return $"Key '{old}' is also a variable name in {scan.ModuleId}, and a key is replaced as a whole token everywhere.";
            }

            if (scan.TextMaps.Any(t => t.Name == old))
            {
                yield return $"Key '{old}' is also a text map's name in {scan.ModuleId}, and a key is replaced as a whole token everywhere.";
            }

            if (scan.TypeAndFieldNames.Contains(old))
            {
                yield return $"Key '{old}' is also a type or field name in {scan.ModuleId}, and a key is replaced as a whole token everywhere.";
            }
        }

        foreach (var key in map.Keys.Keys.Concat(deletedKeys).Where(scan.PassageIds().Contains).Order(StringComparer.Ordinal))
        {
            yield return $"Key '{key}' is also a passage ID in {scan.ModuleId}, and a key is looked for as a whole token everywhere.";
        }
    }

    // A text map's new name is one no other has, nor a variable or let, ignoring case.
    private static IEnumerable<string> TextMapProblems(
        RenameMap map, ModuleScan scan, HashSet<string> used, IReadOnlyDictionary<string, string> variables, IReadOnlySet<string> deletedVariables)
    {
        var textMaps = scan.TextMaps.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var deleted = map.DeletedFrom(scan.ModuleId, DeletedKind.TextMap);
        foreach (var (old, name) in map.TextMaps.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (textMaps.Contains(old) && textMaps.Contains(name) && !map.TextMaps.ContainsKey(name) && !deleted.Contains(name))
            {
                yield return $"Text map '{old}' becomes '{name}', which {scan.ModuleId} already has.";
            }
        }

        var variablesAfter = used.Except(deletedVariables).ToLookup(v => variables.GetValueOrDefault(v, v), StringComparer.OrdinalIgnoreCase);
        foreach (var textMap in textMaps.Except(deleted).Order(StringComparer.Ordinal))
        {
            var name = map.TextMaps.GetValueOrDefault(textMap, textMap);
            foreach (var variable in variablesAfter[name].Where(v => name != textMap || variables.GetValueOrDefault(v, v) != v))
            {
                yield return $"The text map '{name}' and the variable or let '{variables.GetValueOrDefault(variable, variable)}' would have the same name in {scan.ModuleId}, ignoring case.";
            }
        }
    }

    private static IEnumerable<string> PassageProblems(RenameMap map, ModuleSource module, ModuleScan scan, List<PassageFile> files, Removals removals)
    {
        var ids = scan.PassageIds();
        var renames = map.PassagesFor(module.Id);
        var deleted = map.DeletedFrom(module.Id, DeletedKind.Passage);
        foreach (var (old, byModule) in map.ModulePassages.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (ids.Contains(old) && !byModule.ContainsKey(module.Id) && !deleted.Contains(old))
            {
                yield return $"Passage '{old}' has per-module IDs but none for {module.Id}, which has it.";
            }
        }

        // After the rename nothing would tell text that already was the new ID from text that became it.
        var texts = scan.Passages.Where(p => !p.InPreview && p.Kind != PassageSiteKind.Definition && !removals.Cover(p.Path, p.Start))
            .ToLookup(p => p.Name, StringComparer.Ordinal);
        var values = ChoiceValues(module);
        foreach (var (old, name) in renames.Where(r => r.Key != r.Value && (ids.Contains(r.Key) || texts.Contains(r.Key))).OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var nameIsFree = renames.ContainsKey(name) || deleted.Contains(name);
            if (!nameIsFree && ids.Contains(name))
            {
                yield return $"Passage '{old}' becomes '{name}', which {module.Id} already has.";
            }
            else if (values.Contains(name))
            {
                yield return $"Passage '{old}' becomes '{name}', which {module.Id} already declares as a choice value.";
            }
            else if (!nameIsFree && texts.Contains(name))
            {
                var text = texts[name].First();
                yield return $"Passage '{old}' becomes '{name}', which is already used as text at {Location(module, text.Path, text.Start)}.";
            }

            if (values.Contains(old) && texts[old].Any(t => t.Kind == PassageSiteKind.Word))
            {
                yield return $"Passage '{old}' is also a choice value {module.Id} declares, so text that equals it may mean either; change the value first.";
            }
        }

        foreach (var note in files.Where(f => f is { IsNote: true, NewPath: null }))
        {
            yield return $"Passage '{note.PassageId}' can't be deleted from {module.Id} while it has a note, {note.Path}; move or delete the note first.";
        }

        // Compared without case, as some file systems do.
        var moves = files.Where(f => f.NewPath is not null).ToDictionary(f => f.Path, f => f.NewPath!, StringComparer.Ordinal);
        foreach (var clash in module.Files.Keys.Where(p => !removals.Files.Contains(p)).GroupBy(p => moves.GetValueOrDefault(p, p), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1 && g.Any(moves.ContainsKey)))
        {
            yield return $"In {module.Id}, {string.Join(" and ", clash)} would all be the file {clash.Key}.";
        }
    }

    // The words in every values: list a variable or type declares.
    private static HashSet<string> ChoiceValues(ModuleSource module)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in module.Files.Values.Where(f => FileRoles.Of(f.Path) == FileRole.Variables))
        {
            try
            {
                found.UnionWith(ModuleScanner.Documents(file.Text).SelectMany(Values));
            }
            catch (YamlException)
            {
                // Reported when variables are looked for.
            }
        }

        return found;

        static IEnumerable<string> Values(YamlNode node) => node is not YamlMappingNode map ? [] : map.Children.SelectMany(field =>
            field is { Key: YamlScalarNode { Value: "values" }, Value: YamlSequenceNode list }
                ? list.Children.OfType<YamlScalarNode>().Select(v => v.Value ?? "")
                : Values(field.Value));
    }

    // The edits that rename a module's types, fields and values, and the old names of fields and values that
    // aren't known to belong to a type, which are left as they are.
    private static (ILookup<string, TextEdit> Edits, int Types, int Fields, int Values, List<UnparsedValue> Unknown) TypeEdits(RenameMap map, ModuleSource module, TypeNames names)
    {
        var types = names.Types.Where(t => map.Types.ContainsKey(t.Name))
            .Select(t => (t.Place, Edit: new TextEdit(t.Place.Start, t.Name.Length, map.Type(t.Name)))).ToList();
        var fields = Renamed(names.Fields).ToList();
        var values = RenamedValues(names.Values).ToList();
        var edits = types.Concat(fields).Concat(Renamed(names.Previews)).Concat(values).Concat(RenamedValues(names.ValuePreviews)).ToLookup(e => e.Place.Path, e => e.Edit, StringComparer.Ordinal);

        var old = map.Fields.Values.SelectMany(f => f.Keys).ToHashSet(StringComparer.Ordinal);
        var unknown = names.UnknownFields.Where(f => old.Contains(f.Field)).DistinctBy(f => f.Place)
            .Select(f => new UnparsedValue(Location(module, f.Place), f.Field, "reads a field of a value whose type isn't known")).ToList();
        var oldValues = map.Values.Values.SelectMany(v => v.Keys).ToHashSet(StringComparer.Ordinal);
        unknown.AddRange(names.UnknownValues.Where(v => oldValues.Contains(v.Word))
            .Select(v => new UnparsedValue(Location(module, v.Place), v.Word, "equals a choice's old value, but isn't known to be one")));
        return (edits, types.Count, fields.Count, values.Count, unknown);

        IEnumerable<(SourcePlace Place, TextEdit Edit)> RenamedValues(IEnumerable<ValueUse> uses) => uses
            .Select(v => (v.Place, Edit: new TextEdit(v.Place.Start, v.Word.Length, map.Value(v.Type!, v.Word)), v.Word))
            .Where(v => v.Edit.Replacement != v.Word)
            .Select(v => (v.Place, v.Edit))
            .Distinct();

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
    }

    // A value's new name is one its type doesn't have, and every place that names it agrees on it.
    private static IEnumerable<string> ValueProblems(RenameMap map, ModuleSource module, TypeNames names, ModuleScan scan)
    {
        var passages = scan.PassageIds();
        var words = names.Values.ToLookup(v => v.Type!, v => v.Word, StringComparer.Ordinal);
        foreach (var (type, renames) in map.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var used = words[type].ToHashSet(StringComparer.Ordinal);
            foreach (var (old, name) in renames.Where(r => used.Contains(r.Key)))
            {
                if (used.Contains(name) && !renames.ContainsKey(name))
                {
                    yield return $"Value '{type}.{old}' becomes '{name}', which '{type}' already has in {module.Id}.";
                }
                else if (passages.Contains(name))
                {
                    yield return $"Value '{type}.{old}' becomes '{name}', which is a passage's ID in {module.Id}.";
                }
            }
        }

        foreach (var place in names.Values.GroupBy(v => v.Place))
        {
            var word = place.First().Word;
            var renamed = place.Select(v => map.Value(v.Type!, v.Word)).Distinct(StringComparer.Ordinal).ToList();
            if (renamed.Count > 1)
            {
                yield return $"{Location(module, place.Key)}: '{word}' is a value of {string.Join(" and ", place.Select(v => Named(v.Type!)))}, " +
                    "which the map gives different names.";
            }
            else if (renamed[0] != word && !IsAt(module, place.Key, word))
            {
                yield return $"{Location(module, place.Key)}: the value '{word}' couldn't be located in the file, so it can't be renamed in place.";
            }
        }

        // Where one choice's values go into another's, a word both have has to stay the same word.
        foreach (var meeting in names.Meetings)
        {
            if (meeting.Words.FirstOrDefault(w => map.Value(meeting.From, w) != map.Value(meeting.To, w)) is { } word)
            {
                yield return $"{Location(module, new SourcePlace(meeting.Path, meeting.Start))}: values of {Named(meeting.From)} are used as {Named(meeting.To)} here, " +
                    $"and '{word}' is a value of both, which the map gives different names.";
            }
        }

        static string Named(string type) => type == "string" ? "a choice declared on a variable" : $"'{type}'";
    }

    private static bool IsAt(ModuleSource module, SourcePlace place, string name) =>
        place.IsExact && string.CompareOrdinal(module.Files[place.Path].Text, place.Start, name, 0, name.Length) == 0;

    private static SourceLocation Location(ModuleSource module, SourcePlace place) =>
        new(module.Id, place.Path, ModuleScanner.LineOf(module.Files[place.Path].Text, place.Start));

    private static SourceLocation Location(ModuleSource module, string path, int offset) => Location(module, new SourcePlace(path, offset));

    private static IEnumerable<CommentMention> CommentMentions(ModuleSource module, ModuleScan scan, HashSet<string> variables, Removals removed)
    {
        foreach (var comment in scan.Comments.Where(c => !removed.Cover(c.Path, c.Start)))
        {
            var names = VariableToken().Matches(comment.Text).Select(m => m.Value).Where(variables.Contains).Distinct(StringComparer.Ordinal);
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
    internal static partial Regex VariableToken();
}

using System.Text.Json;
using Masterwork.Authoring.Names;
using Masterwork.Authoring.Types;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Renames;

/// <summary>One way a rename's result differs from what the map allows.</summary>
/// <param name="Check">Which check failed: one of the <see cref="RenameVerifier"/> check ids.</param>
public sealed record VerificationFailure(string Check, string Message)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Check}: {Message}";
}

/// <summary>The outcome of <see cref="RenameVerifier.Verify"/>.</summary>
public sealed record RenameVerification(IReadOnlyList<VerificationFailure> Failures, int ValuesCompared)
{
    public bool Passed => Failures.Count == 0;
}

/// <summary>
/// Checks a rename's result against the modules before it, independently of how the edits were
/// made: the engine parses every value on both sides.
/// </summary>
public static class RenameVerifier
{
    /// <summary>A value doesn't parse to the same tree as the old one does once the map is applied to it.</summary>
    public const string SameTree = "same-tree";

    /// <summary>An old name is still used.</summary>
    public const string OldName = "old-name";

    /// <summary>A record field is named that isn't the one named there before, by its new name.</summary>
    public const string FieldUse = "field-use";

    /// <summary>A choice's value is written that isn't the one written there before, by its new name.</summary>
    public const string ValueUse = "value-use";

    /// <summary>A <c>restext://</c> reference that resolved before doesn't now.</summary>
    public const string RestextReference = "restext-reference";

    /// <summary>A locale lacks a key another locale has, which wasn't so before.</summary>
    public const string LocaleKeys = "locale-keys";

    /// <summary>Verifies that <paramref name="after"/> is <paramref name="before"/> with only <paramref name="map"/>'s names changed.</summary>
    public static RenameVerification Verify(RenameMap map, IReadOnlyList<ModuleSource> before, IReadOnlyList<ModuleSource> after)
    {
        var failures = new List<VerificationFailure>();
        var compared = 0;
        foreach (var old in before)
        {
            var renamed = after.FirstOrDefault(m => m.Id == old.Id);
            if (renamed is null)
            {
                failures.Add(new(SameTree, $"{old.Id} is missing after the rename."));
                continue;
            }

            var files = PassageFiles.Of(map, old, ModuleScanner.Scan(old));
            var oldForm = CanonicalForm.Before(map, old.Id, PassageFiles.NewNames(files));
            var newForm = CanonicalForm.After(map);
            compared += CompareFiles(map, files, old, renamed, oldForm, newForm, failures);
            failures.AddRange(OldNames(renamed, map));
            failures.AddRange(RestextChecks(map, old, renamed, oldForm));
            failures.AddRange(TypeChecks(map, files, old, before, renamed, after));
        }

        return new RenameVerification(failures, compared);
    }

    private static int CompareFiles(RenameMap map, List<PassageFile> passageFiles, ModuleSource old, ModuleSource renamed, CanonicalForm oldForm, CanonicalForm newForm, List<VerificationFailure> failures)
    {
        var compared = 0;
        var deletedKeys = map.DeletedFrom(old.Id, DeletedKind.Key);
        (string, IReadOnlySet<string>)[] deleted =
            [("variables", map.DeletedFrom(old.Id, DeletedKind.Variable)), ("textMaps", map.DeletedFrom(old.Id, DeletedKind.TextMap))];
        var moved = passageFiles.ToDictionary(f => f.Path, f => f.NewPath, StringComparer.Ordinal);
        var oldPaths = old.Files.Keys.Where(p => moved.GetValueOrDefault(p, p) is not null).ToDictionary(p => moved.GetValueOrDefault(p, p)!, p => p, StringComparer.Ordinal);
        foreach (var path in oldPaths.Keys.Union(renamed.Files.Keys).Order(StringComparer.Ordinal))
        {
            var where = $"{old.Id}: {path}";
            if (!oldPaths.TryGetValue(path, out var oldPath) || !renamed.Files.TryGetValue(path, out var newFile))
            {
                failures.Add(new(SameTree, $"{where} is only on one side of the rename."));
                continue;
            }

            var oldFile = old.Files[oldPath];
            var role = FileRoles.Of(path);
            var pairs = role switch
            {
                FileRole.Passage or FileRole.Variables or FileRole.Manifest or FileRole.PassageTest or FileRole.OtherYaml =>
                    YamlPairs(oldFile.Text, newFile.Text, role, oldForm, newForm, deleted),
                FileRole.Restext => RestextPairs(oldFile.Text, newFile.Text, oldForm, newForm, deletedKeys),
                FileRole.Drafts => JsonPairs(oldFile.Text, newFile.Text, oldForm, newForm, deletedKeys),
                FileRole.History => [new ValuePair("the file", oldFile.Text, newFile.Text)],
                _ => [new ValuePair("the file", oldForm.Text(oldFile.Text), newFile.Text)],
            };

            foreach (var pair in pairs)
            {
                compared++;
                if (!string.Equals(pair.Expected, pair.Actual, StringComparison.Ordinal))
                {
                    failures.Add(new(SameTree, $"{where}: {pair.What} changed by more than its names: expected {Clip(pair.Expected)}, found {Clip(pair.Actual)}."));
                }
            }
        }

        return compared;
    }

    // What one value should be after the rename, and what it is; both in canonical form.
    private readonly record struct ValuePair(string What, string Expected, string Actual);

    private static List<ValuePair> YamlPairs(string oldText, string newText, FileRole role, CanonicalForm oldForm, CanonicalForm newForm, (string Field, IReadOnlySet<string> Names)[] deleted)
    {
        List<ClassifiedScalar> olds, news;
        try
        {
            olds = ModuleScanner.Documents(oldText).Select(d => role == FileRole.Variables ? deleted.Aggregate(d, (left, names) => Without(left, names.Field, names.Names)) : d).SelectMany(d => YamlValues.Walk(d, role)).ToList();
        }
        catch (YamlException)
        {
            return [new ValuePair("the file", oldForm.Text(oldText), newText)];
        }

        try
        {
            news = ModuleScanner.Documents(newText).SelectMany(d => YamlValues.Walk(d, role)).ToList();
        }
        catch (YamlException ex)
        {
            return [new ValuePair("the file", "valid YAML", $"invalid YAML ({ex.Message})")];
        }

        if (olds.Count != news.Count)
        {
            return [new ValuePair("its structure", $"{olds.Count} values", $"{news.Count} values")];
        }

        return olds.Zip(news, (o, n) => new ValuePair(
            $"line {n.Node.Start.Line}",
            oldForm.Scalar(o, o.Role),
            newForm.Scalar(n, o.Role))).ToList();
    }

    // A variables file as it is without some declarations. With none left, their field has no value.
    private static YamlNode Without(YamlNode document, string field, IReadOnlySet<string> names)
    {
        if (document is not YamlMappingNode root || PassageNodes.Child(root, field) is not YamlMappingNode declarations)
        {
            return document;
        }

        foreach (var key in declarations.Children.Keys.OfType<YamlScalarNode>().Where(k => names.Contains(k.Value ?? "")).ToList())
        {
            declarations.Children.Remove(key);
            if (declarations.Children.Count == 0 && declarations.Style != MappingStyle.Flow)
            {
                root.Children[new YamlScalarNode(field)] = new YamlScalarNode("");
            }
        }

        return document;
    }

    private static List<ValuePair> RestextPairs(string oldText, string newText, CanonicalForm oldForm, CanonicalForm newForm, IReadOnlySet<string> deletedKeys)
    {
        var parser = new RestextFile();
        var olds = parser.Parse(oldText).Where(kv => !deletedKeys.Contains(kv.Key)).ToList();
        var news = parser.Parse(newText);
        var pairs = olds.Select(kv =>
        {
            var key = oldForm.Text(kv.Key);
            return news.TryGetValue(key, out var value)
                ? new ValuePair(key, oldForm.Template(kv.Value), newForm.Template(value))
                : new ValuePair(key, "a value", "no such key");
        }).ToList();
        if (olds.Count != news.Count)
        {
            pairs.Add(new ValuePair("its key count", $"{olds.Count}", $"{news.Count}"));
        }

        return pairs;
    }

    private static List<ValuePair> JsonPairs(string oldText, string newText, CanonicalForm oldForm, CanonicalForm newForm, IReadOnlySet<string> deletedKeys)
    {
        try
        {
            using var oldDoc = JsonDocument.Parse(oldText);
            using var newDoc = JsonDocument.Parse(newText);
            var pairs = new List<ValuePair>();
            CompareJson(oldDoc.RootElement, newDoc.RootElement, [], oldForm, newForm, deletedKeys, pairs);
            return pairs;
        }
        catch (JsonException ex)
        {
            return [new ValuePair("the file", oldForm.Text(oldText), $"{newText} ({ex.Message})")];
        }
    }

    private static void CompareJson(JsonElement old, JsonElement renamed, List<string> path, CanonicalForm oldForm, CanonicalForm newForm, IReadOnlySet<string> deletedKeys, List<ValuePair> pairs)
    {
        var what = path.Count == 0 ? "the document" : string.Join(".", path);
        if (old.ValueKind != renamed.ValueKind)
        {
            pairs.Add(new ValuePair(what, old.ValueKind.ToString(), renamed.ValueKind.ToString()));
            return;
        }

        switch (old.ValueKind)
        {
            case JsonValueKind.Object:
                var news = renamed.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var olds = old.EnumerateObject().Where(p => path is not ["strings"] || !deletedKeys.Contains(p.Name)).ToList();
                foreach (var property in olds)
                {
                    var name = oldForm.Text(property.Name);
                    if (news.TryGetValue(name, out var value))
                    {
                        CompareJson(property.Value, value, [.. path, name], oldForm, newForm, deletedKeys, pairs);
                    }
                    else
                    {
                        pairs.Add(new ValuePair($"{what}.{name}", "a property", "none"));
                    }
                }

                if (olds.Count != news.Count)
                {
                    pairs.Add(new ValuePair($"{what}'s property count", $"{olds.Count}", $"{news.Count}"));
                }

                break;
            case JsonValueKind.Array:
                var oldItems = old.EnumerateArray().ToList();
                var newItems = renamed.EnumerateArray().ToList();
                if (oldItems.Count != newItems.Count)
                {
                    pairs.Add(new ValuePair($"{what}'s length", $"{oldItems.Count}", $"{newItems.Count}"));
                    break;
                }

                for (var i = 0; i < oldItems.Count; i++)
                {
                    CompareJson(oldItems[i], newItems[i], [.. path, $"{i}"], oldForm, newForm, deletedKeys, pairs);
                }

                break;
            case JsonValueKind.String:
                var template = path is ["strings", _];
                var oldValue = old.GetString()!;
                var newValue = renamed.GetString()!;
                pairs.Add(template
                    ? new ValuePair(what, oldForm.Template(oldValue), newForm.Template(newValue))
                    : new ValuePair(what, oldForm.Text(oldValue), newValue));
                break;
            default:
                pairs.Add(new ValuePair(what, old.GetRawText(), renamed.GetRawText()));
                break;
        }
    }

    // A name the map renames away or deletes (and doesn't reuse as a new name) still in use after the rename.
    private static IEnumerable<VerificationFailure> OldNames(ModuleSource renamed, RenameMap map)
    {
        var scan = ModuleScanner.Scan(renamed);
        var variables = map.VariablesFor(renamed.Id);
        var oldVariables = variables.Keys.Except(variables.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var site in scan.Variables.Where(v => oldVariables.Contains(v.Name)))
        {
            yield return new(OldName, $"{Location(site.Path, site.Start)} still names variable '{site.Name}'.");
        }

        var oldTextMaps = map.TextMaps.Keys.Except(map.TextMaps.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var site in scan.TextMaps.Where(t => oldTextMaps.Contains(t.Name)))
        {
            yield return new(OldName, $"{Location(site.Path, site.Start)} still names text map '{site.Name}'.");
        }

        var passages = map.PassagesFor(renamed.Id);
        var oldPassages = passages.Keys.Except(passages.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var site in scan.Passages.Where(p => oldPassages.Contains(p.Name)))
        {
            yield return new(OldName, $"{Location(site.Path, site.Start)} still names passage '{site.Name}'.");
        }

        var oldKeys = map.Keys.Keys.Except(map.Keys.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var file in renamed.Files.Values.Where(f => FileRoles.Of(f.Path) != FileRole.History))
        {
            foreach (var match in Renamer.KeyToken().Matches(file.Text).Where(m => oldKeys.Contains(m.Value)))
            {
                yield return new(OldName, $"{Location(file.Path, match.Index)} still has key '{match.Value}'.");
            }
        }

        foreach (var use in NameUses.Find(renamed, scan, Deleted))
        {
            yield return new(OldName, $"{use.Where} {use.What}, which the map deletes.");
        }

        SourceLocation Location(string path, int offset) => new(renamed.Id, path, ModuleScanner.LineOf(renamed.Files[path].Text, offset));

        IReadOnlySet<string> Deleted(DeletedKind kind) => map.DeletedFrom(renamed.Id, kind).Except(kind switch
        {
            DeletedKind.Passage => passages.Values,
            DeletedKind.Key => map.Keys.Values,
            DeletedKind.TextMap => map.TextMaps.Values,
            _ => variables.Values,
        }).ToHashSet(StringComparer.Ordinal);
    }

    // That every field and value belongs to the type it did before, by the name the map gives it. The tree
    // comparison can't tell: an expression alone doesn't say whose field or value it names.
    private static IEnumerable<VerificationFailure> TypeChecks(RenameMap map, List<PassageFile> passageFiles, ModuleSource old, IReadOnlyList<ModuleSource> before, ModuleSource renamed, IReadOnlyList<ModuleSource> after)
    {
        if (!map.NeedsTypes)
        {
            yield break;
        }

        if (TypeNames.Find(renamed, after) is not { } now)
        {
            yield return new(FieldUse, $"{renamed.Id}: its variable files have an invalid declaration.");
            yield break;
        }

        var removals = Removals.Find(map, old, passageFiles);
        var moved = passageFiles.Where(f => f.NewPath is not null).ToDictionary(f => f.Path, f => f.NewPath!, StringComparer.Ordinal);
        var was = TypeNames.Find(old, before);
        var fields = Compare(FieldUse, "field",
            was?.Fields.Select(f => (f.Place, $"{map.Type(f.Type!)}.{map.Field(f.Type!, f.Field)}")) ?? [],
            now.Fields.Select(f => (f.Place, $"{f.Type}.{f.Field}")));
        var values = Compare(ValueUse, "value",
            was?.Values.Select(v => (v.Place, $"{map.Type(v.Type!)}.{map.Value(v.Type!, v.Word)}")) ?? [],
            now.Values.Select(v => (v.Place, $"{v.Type}.{v.Word}")));
        foreach (var failure in fields.Concat(values))
        {
            yield return failure;
        }

        IEnumerable<VerificationFailure> Compare(string check, string what, IEnumerable<(SourcePlace Place, string Name)> expected, IEnumerable<(SourcePlace Place, string Name)> found)
        {
            var expectedIn = expected.Where(u => !removals.Cover(u.Place.Path, u.Place.Start)).ToLookup(u => moved.GetValueOrDefault(u.Place.Path, u.Place.Path));
            var foundIn = found.ToLookup(u => u.Place.Path);
            foreach (var path in renamed.Files.Keys)
            {
                // Names at one place, of several types, may sort differently by their new names.
                var olds = InOrder(expectedIn[path]);
                var news = InOrder(foundIn[path]);
                var differs = Enumerable.Range(0, Math.Max(olds.Count, news.Count)).FirstOrDefault(i => olds.ElementAtOrDefault(i).Name != news.ElementAtOrDefault(i).Name, -1);
                if (differs >= 0)
                {
                    var (text, place) = differs < news.Count ? (renamed.Files[path].Text, news[differs].Place) : (old.Files[olds[differs].Place.Path].Text, olds[differs].Place);
                    yield return new(check,
                        $"{renamed.Id}: {path}:{ModuleScanner.LineOf(text, place.Start)}: expected the {what} {olds.ElementAtOrDefault(differs).Name ?? "(none)"}, " +
                        $"found {news.ElementAtOrDefault(differs).Name ?? "(none)"}.");
                }
            }
        }

        static List<(SourcePlace Place, string Name)> InOrder(IEnumerable<(SourcePlace Place, string Name)> uses) =>
            [.. uses.OrderBy(u => u.Place.Start).ThenBy(u => u.Name, StringComparer.Ordinal)];
    }

    // That every restext:// reference resolves and every locale has the same keys, counting only
    // what the rename broke: a problem the module had before isn't its doing.
    private static IEnumerable<VerificationFailure> RestextChecks(RenameMap map, ModuleSource old, ModuleSource renamed, CanonicalForm oldForm)
    {
        var (oldUnresolved, oldMissing) = RestextProblems(old);
        var (unresolved, missing) = RestextProblems(renamed);
        var had = oldUnresolved.Select(oldForm.Text).Concat(map.DeletedFrom(old.Id, DeletedKind.Key)).ToHashSet(StringComparer.Ordinal); // A deleted key still used is an old-name failure.
        foreach (var key in unresolved.Where(k => !had.Contains(k)).Order(StringComparer.Ordinal))
        {
            yield return new(RestextReference, $"{renamed.Id}: restext://{key} doesn't resolve in every locale.");
        }

        var hadMissing = oldMissing.Select(m => (m.Locale, Key: oldForm.Text(m.Key))).ToHashSet();
        foreach (var (locale, key) in missing.Where(m => !hadMissing.Contains(m)).OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            yield return new(LocaleKeys, $"{renamed.Id}: {locale} has no '{key}', which another locale has.");
        }
    }

    private static (HashSet<string> Unresolved, List<(string Locale, string Key)> Missing) RestextProblems(ModuleSource module)
    {
        var parser = new RestextFile();
        var keysByLocale = module.Files.Values
            .Where(f => !f.Path.Contains('/') && f.Path.EndsWith(".restext", StringComparison.Ordinal))
            .GroupBy(f => f.Path.Split('.')[0])
            .ToDictionary(g => g.Key, g => g.SelectMany(f => parser.Parse(f.Text).Keys).ToHashSet(StringComparer.Ordinal));
        if (keysByLocale.Count == 0)
        {
            return ([], []);
        }

        var unresolved = ModuleScanner.Scan(module).ReferencedKeys
            .Where(k => keysByLocale.Values.Any(keys => !keys.Contains(k)))
            .ToHashSet(StringComparer.Ordinal);
        var all = keysByLocale.Values.SelectMany(k => k).ToHashSet(StringComparer.Ordinal);
        var missing = keysByLocale.SelectMany(l => all.Where(k => !l.Value.Contains(k)).Select(k => (l.Key, k))).ToList();
        return (unresolved, missing);
    }

    private static string Clip(string value) => value.Length <= 160 ? $"'{value}'" : $"'{value[..157]}...'";
}

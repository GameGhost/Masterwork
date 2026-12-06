using System.Text.Json;
using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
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

            var variables = map.VariablesFor(old.Id);
            var oldForm = new CanonicalForm(variables, map.Keys);
            compared += CompareFiles(old, renamed, oldForm, failures);
            failures.AddRange(OldNames(renamed, variables, map.Keys));
            failures.AddRange(RestextChecks(old, renamed, oldForm));
        }

        return new RenameVerification(failures, compared);
    }

    private static int CompareFiles(ModuleSource old, ModuleSource renamed, CanonicalForm oldForm, List<VerificationFailure> failures)
    {
        var compared = 0;
        foreach (var path in old.Files.Keys.Union(renamed.Files.Keys).Order(StringComparer.Ordinal))
        {
            var where = $"{old.Id}: {path}";
            if (!old.Files.TryGetValue(path, out var oldFile) || !renamed.Files.TryGetValue(path, out var newFile))
            {
                failures.Add(new(SameTree, $"{where} is only on one side of the rename."));
                continue;
            }

            var role = FileRoles.Of(path);
            var pairs = role switch
            {
                FileRole.Passage or FileRole.Variables or FileRole.Manifest or FileRole.OtherYaml => YamlPairs(oldFile.Text, newFile.Text, role, oldForm),
                FileRole.Restext => RestextPairs(oldFile.Text, newFile.Text, oldForm),
                FileRole.Drafts => JsonPairs(oldFile.Text, newFile.Text, oldForm),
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

    private static List<ValuePair> YamlPairs(string oldText, string newText, FileRole role, CanonicalForm oldForm)
    {
        List<ClassifiedScalar> olds, news;
        try
        {
            olds = ModuleScanner.Documents(oldText).SelectMany(d => YamlValues.Walk(d, role)).ToList();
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
            oldForm.Scalar(o.Role, o.Node.Value ?? ""),
            CanonicalForm.Identity.Scalar(o.Role, n.Node.Value ?? ""))).ToList();
    }

    private static List<ValuePair> RestextPairs(string oldText, string newText, CanonicalForm oldForm)
    {
        var parser = new RestextFile();
        var olds = parser.Parse(oldText);
        var news = parser.Parse(newText);
        var pairs = olds.Select(kv =>
        {
            var key = oldForm.Text(kv.Key);
            return news.TryGetValue(key, out var value)
                ? new ValuePair(key, oldForm.Template(kv.Value), CanonicalForm.Identity.Template(value))
                : new ValuePair(key, "a value", "no such key");
        }).ToList();
        if (olds.Count != news.Count)
        {
            pairs.Add(new ValuePair("its key count", $"{olds.Count}", $"{news.Count}"));
        }

        return pairs;
    }

    private static List<ValuePair> JsonPairs(string oldText, string newText, CanonicalForm oldForm)
    {
        try
        {
            using var oldDoc = JsonDocument.Parse(oldText);
            using var newDoc = JsonDocument.Parse(newText);
            var pairs = new List<ValuePair>();
            CompareJson(oldDoc.RootElement, newDoc.RootElement, [], oldForm, pairs);
            return pairs;
        }
        catch (JsonException ex)
        {
            return [new ValuePair("the file", oldForm.Text(oldText), $"{newText} ({ex.Message})")];
        }
    }

    private static void CompareJson(JsonElement old, JsonElement renamed, List<string> path, CanonicalForm oldForm, List<ValuePair> pairs)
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
                var olds = old.EnumerateObject().ToList();
                foreach (var property in olds)
                {
                    var name = oldForm.Text(property.Name);
                    if (news.TryGetValue(name, out var value))
                    {
                        CompareJson(property.Value, value, [.. path, name], oldForm, pairs);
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
                    CompareJson(oldItems[i], newItems[i], [.. path, $"{i}"], oldForm, pairs);
                }

                break;
            case JsonValueKind.String:
                var template = path is ["strings", _];
                var oldValue = old.GetString()!;
                var newValue = renamed.GetString()!;
                pairs.Add(template
                    ? new ValuePair(what, oldForm.Template(oldValue), CanonicalForm.Identity.Template(newValue))
                    : new ValuePair(what, oldForm.Text(oldValue), newValue));
                break;
            default:
                pairs.Add(new ValuePair(what, old.GetRawText(), renamed.GetRawText()));
                break;
        }
    }

    // A name the map renames away (and doesn't reuse as a new name) still in use after the rename.
    private static IEnumerable<VerificationFailure> OldNames(ModuleSource renamed, IReadOnlyDictionary<string, string> variables, IReadOnlyDictionary<string, string> keys)
    {
        var oldVariables = variables.Keys.Except(variables.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var site in ModuleScanner.Scan(renamed).Variables.Where(v => oldVariables.Contains(v.Name)))
        {
            var line = ModuleScanner.LineOf(renamed.Files[site.Path].Text, site.Start);
            yield return new(OldName, $"{renamed.Id}: {site.Path}:{line} still names variable '{site.Name}'.");
        }

        var oldKeys = keys.Keys.Except(keys.Values).ToHashSet(StringComparer.Ordinal);
        foreach (var file in renamed.Files.Values.Where(f => FileRoles.Of(f.Path) != FileRole.History))
        {
            foreach (var match in Renamer.KeyToken().Matches(file.Text).Where(m => oldKeys.Contains(m.Value)))
            {
                yield return new(OldName, $"{renamed.Id}: {file.Path}:{ModuleScanner.LineOf(file.Text, match.Index)} still has key '{match.Value}'.");
            }
        }
    }

    // That every restext:// reference resolves and every locale has the same keys, counting only
    // what the rename broke: a problem the module had before isn't its doing.
    private static IEnumerable<VerificationFailure> RestextChecks(ModuleSource old, ModuleSource renamed, CanonicalForm oldForm)
    {
        var (oldUnresolved, oldMissing) = RestextProblems(old);
        var (unresolved, missing) = RestextProblems(renamed);
        var had = oldUnresolved.Select(oldForm.Text).ToHashSet(StringComparer.Ordinal);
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

using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.Core.Tokens;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Renames;

/// <summary>A place that uses a name, and how.</summary>
/// <param name="What">What it does there: <c>uses the variable 'round'</c>.</param>
internal sealed record NameUse(SourceLocation Where, string What);

/// <summary>Where a module still uses names a map deletes.</summary>
internal static partial class NameUses
{
    /// <summary>
    /// The uses of the names in <paramref name="names"/>, apart from those in text that's deleted itself. A comment or
    /// a text file for people to read isn't a use: see <see cref="Mentions"/>.
    /// </summary>
    public static IEnumerable<NameUse> Find(ModuleSource module, ModuleScan scan, Func<DeletedKind, IReadOnlySet<string>> names, Removals? removals = null)
    {
        var (passages, keys, variables) = (names(DeletedKind.Passage), names(DeletedKind.Key), names(DeletedKind.Variable));
        var textMaps = names(DeletedKind.TextMap);
        return PassageUses().Concat(KeyUses()).Concat(VariableUses()).Concat(TextMapUses()).Concat(UnreadUses());

        IEnumerable<NameUse> PassageUses() => scan.Passages
            .Where(p => !p.InPreview && passages.Contains(p.Name) && !IsRemoved(p.Path, p.Start))
            .Select(p => new NameUse(Location(module, p.Path, p.Start), p.Kind switch
            {
                PassageSiteKind.Definition => $"is passage '{p.Name}'",
                PassageSiteKind.Word => $"has the text \"{p.Name}\", which may name the passage",
                _ => $"goes to or names passage '{p.Name}'",
            }));

        IEnumerable<NameUse> KeyUses() => keys.Count == 0 ? [] :
            from file in module.Files.Values
            let role = FileRoles.Of(file.Path)
            where role is not (FileRole.History or FileRole.OtherText)
            let comments = Comments(file)
            from use in role is FileRole.Restext or FileRole.Drafts ? RestextUses(file, role) : Renamer.KeyToken().Matches(file.Text).Select(m => (m.Index, m.Value))
            where keys.Contains(use.Value) && !IsRemoved(file.Path, use.Index) && !comments.Any(c => use.Index >= c.Start && use.Index < c.End)
            select new NameUse(Location(module, file.Path, use.Index), $"uses the key '{use.Value}'");

        IEnumerable<NameUse> VariableUses() => variables.Count == 0 ? [] : scan.Variables
            .Where(v => !v.InPreview && variables.Contains(v.Name) && !IsRemoved(v.Path, v.Start))
            .Select(v => (v.Path, v.Start, v.Name))
            .Concat(module.Files.Values.Where(f => FileRoles.Of(f.Path) == FileRole.PassageTest)
                .SelectMany(f => TestVariables(f).Where(v => variables.Contains(v.Value!)).Select(v => (f.Path, Start: (int)v.Start.Index, Name: v.Value!))))
            .Select(v => new NameUse(Location(module, v.Path, v.Start), $"uses the variable '{v.Name}'"));

        IEnumerable<NameUse> TextMapUses() => scan.TextMaps
            .Where(t => !t.InPreview && textMaps.Contains(t.Name) && !IsRemoved(t.Path, t.Start))
            .Select(t => new NameUse(Location(module, t.Path, t.Start), $"uses the text map '{t.Name}'"));

        // What can't be parsed can't be searched for uses, so a name written in it counts as one.
        IEnumerable<NameUse> UnreadUses() =>
            from value in scan.Unparsed
            where !IsRemoved(value.Where.Path, ModuleScanner.OffsetOf(module.Files[value.Where.Path].Text, value.Where.Line))
            from word in Renamer.VariableToken().Matches(value.Text).Select(m => m.Value).Where(w => variables.Contains(w) || textMaps.Contains(w))
                .Concat(passages.Where(p => value.Text.Contains($"\"{p}\"", StringComparison.Ordinal))).Distinct(StringComparer.Ordinal)
            select new NameUse(value.Where, $"has '{word}' in a value that can't be read");

        bool IsRemoved(string path, int offset) => removals?.Cover(path, offset) == true;
    }

    /// <summary>The comments, and the lines of text files, that mention a deleted key or a renamed or deleted passage or its file.</summary>
    public static IEnumerable<CommentMention> Mentions(ModuleSource module, RenameMap map, Removals removals)
    {
        var keys = map.DeletedFrom(module.Id, DeletedKind.Key);
        var passages = map.PassagesFor(module.Id).Where(p => p.Key != p.Value).Select(p => p.Key).Concat(map.DeletedFrom(module.Id, DeletedKind.Passage)).ToHashSet(StringComparer.Ordinal);
        var files = removals.Files.Select(PassageFiles.NameOf).ToHashSet(StringComparer.Ordinal);
        if (keys.Count + passages.Count == 0)
        {
            yield break;
        }

        // The longest first, so an ID that starts another is found only on its own.
        var passage = passages.Count == 0 ? null : new Regex(
            $@"(?<![A-Za-z0-9_-])(?:{string.Join('|', passages.OrderByDescending(p => p.Length).Select(Regex.Escape))})(?![A-Za-z0-9_-]|\.mws\.yaml|\.md)");
        foreach (var file in module.Files.Values.Where(f => FileRoles.Of(f.Path) != FileRole.History && !removals.Files.Contains(f.Path)))
        {
            foreach (var (start, end) in FileRoles.Of(file.Path) == FileRole.OtherText ? Lines(file.Text) : Comments(file))
            {
                var text = file.Text[start..end];
                // A preview copies a restext value, so a name in it is only text.
                if (RestextPreviews.IsPreview(text) || removals.Cover(file.Path, start))
                {
                    continue;
                }

                var names = Renamer.KeyToken().Matches(text).Select(m => m.Value).Where(keys.Contains)
                    .Concat(PassageFiles.FileName().Matches(text).Select(m => m.Value).Where(files.Contains))
                    .Concat(passage?.Matches(text).Select(m => m.Value) ?? []);
                foreach (var name in names.Distinct(StringComparer.Ordinal))
                {
                    yield return new CommentMention(Location(module, file.Path, start), name, text.Trim());
                }
            }
        }
    }

    // In a value, a word that happens to be a key is only text. A key is used by a reference, or by still having a value.
    private static IEnumerable<(int Index, string Value)> RestextUses(SourceFile file, FileRole role) =>
        ModuleScanner.RestextReference().Matches(file.Text).Select(m => (m.Groups[1].Index, m.Groups[1].Value))
            .Concat(role == FileRole.Restext
                ? RestextKey().Matches(file.Text).Select(m => (m.Index, m.Value))
                : DraftKeys(file));

    private static IEnumerable<(int, string)> DraftKeys(SourceFile file)
    {
        try
        {
            return JsonStrings.Find(file.Text).Where(s => s.IsName && s.Path is ["strings"]).Select(s => (s.Offsets[0], s.Value));
        }
        catch (FormatException)
        {
            return [];
        }
    }

    // The variables a passage test sets, fills in or expects.
    private static IEnumerable<YamlScalarNode> TestVariables(SourceFile file)
    {
        try
        {
            return [.. ModuleScanner.Documents(file.Text).SelectMany(Under)];
        }
        catch (YamlException)
        {
            return [];
        }

        static IEnumerable<YamlScalarNode> Under(YamlNode node) => node switch
        {
            YamlMappingNode map => map.Children.SelectMany(kv => kv is { Key: YamlScalarNode { Value: "vars" or "input" }, Value: YamlMappingNode named }
                ? named.Children.Keys.OfType<YamlScalarNode>().Where(k => k.Value is not null)
                : Under(kv.Value)),
            YamlSequenceNode list => list.Children.SelectMany(Under),
            _ => [],
        };
    }

    private static List<(int Start, int End)> Comments(SourceFile file)
    {
        var role = FileRoles.Of(file.Path);
        if (role == FileRole.Drafts)
        {
            return [];
        }

        if (role == FileRole.Restext)
        {
            return [.. Lines(file.Text).Where(l => file.Text[l.Start] == '#')];
        }

        var comments = new List<(int, int)>();
        var scanner = new Scanner(new StringReader(file.Text), skipComments: false);
        try
        {
            while (scanner.MoveNext())
            {
                if (scanner.Current is Comment comment)
                {
                    var start = file.Text.IndexOf('#', (int)comment.Start.Index);
                    var end = file.Text.IndexOf('\n', start);
                    comments.Add((start, end < 0 ? file.Text.Length : end));
                }
            }
        }
        catch (YamlException)
        {
            // Reported when variables are looked for.
        }

        return comments;
    }

    private static IEnumerable<(int Start, int End)> Lines(string text)
    {
        for (var start = 0; start < text.Length;)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end;
            if (end > start)
            {
                yield return (start, end);
            }

            start = end + 1;
        }
    }

    private static SourceLocation Location(ModuleSource module, string path, int offset) =>
        new(module.Id, path, ModuleScanner.LineOf(module.Files[path].Text, offset));

    [GeneratedRegex(@"^[^#=\r\n][^=\r\n]*(?==)", RegexOptions.Multiline)]
    private static partial Regex RestextKey();
}

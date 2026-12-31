using Masterwork.Authoring.Names;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Renames;

/// <summary>
/// The text a rename map deletes from a module, by file: a passage's whole file, a key's line in each locale and
/// a variable's or text map's declaration. A name used only inside it goes with it.
/// </summary>
internal sealed class Removals
{
    private readonly Dictionary<string, List<(int Start, int End)>> _ranges = new(StringComparer.Ordinal);

    /// <summary>The files deleted whole.</summary>
    public HashSet<string> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>How many restext lines go, in every locale.</summary>
    public int KeyLines { get; private set; }

    /// <summary>How many variable declarations go.</summary>
    public int Declarations { get; private set; }

    /// <summary>How many text map declarations go.</summary>
    public int TextMaps { get; private set; }

    /// <summary>Comments directly above a deleted declaration, which stay: they may be about what follows it too.</summary>
    public List<CommentMention> CommentsAbove { get; } = [];

    public static Removals Find(RenameMap map, ModuleSource module, IEnumerable<PassageFile> passageFiles)
    {
        var removals = new Removals();
        removals.Files.UnionWith(passageFiles.Where(f => f.NewPath is null && !f.IsNote).Select(f => f.Path));
        var keys = map.DeletedFrom(module.Id, DeletedKind.Key);
        var variables = map.DeletedFrom(module.Id, DeletedKind.Variable);
        var textMaps = map.DeletedFrom(module.Id, DeletedKind.TextMap);
        foreach (var file in module.Files.Values.Where(f => !removals.Files.Contains(f.Path)))
        {
            switch (FileRoles.Of(file.Path))
            {
                case FileRole.Restext when keys.Count > 0:
                    removals.AddLines(file, keys);
                    break;
                case FileRole.Drafts when keys.Count > 0:
                    removals.AddDrafts(file, keys);
                    break;
                case FileRole.Variables:
                    removals.Declarations += removals.AddDeclarations(module, file, "variables", variables);
                    removals.TextMaps += removals.AddDeclarations(module, file, "textMaps", textMaps);
                    break;
            }
        }

        return removals;
    }

    /// <summary>Whether an offset in a file is in text that's deleted.</summary>
    public bool Cover(string path, int offset) =>
        Files.Contains(path) || (_ranges.TryGetValue(path, out var ranges) && ranges.Any(r => offset >= r.Start && offset < r.End));

    /// <summary>How many lines are deleted from a file before the 1-based <paramref name="line"/>.</summary>
    public int LinesBefore(SourceFile file, int line) =>
        _ranges.TryGetValue(file.Path, out var ranges)
            ? ranges.Where(r => ModuleScanner.LineOf(file.Text, r.Start) < line).Sum(r => file.Text.AsSpan(r.Start, r.End - r.Start).Count('\n'))
            : 0;

    /// <summary>The edits that delete the text of a file that isn't deleted whole.</summary>
    public IEnumerable<TextEdit> Edits(string path) =>
        _ranges.TryGetValue(path, out var ranges) ? ranges.Select(r => new TextEdit(r.Start, r.End - r.Start, "")) : [];

    // A key's line, with the "# origin:" line above it, which is about that key alone.
    private void AddLines(SourceFile file, IReadOnlySet<string> keys)
    {
        var start = 0;
        int? origin = null;
        while (start < file.Text.Length)
        {
            var end = LineEnd(file.Text, start);
            var line = file.Text[start..end];
            var eq = line.IndexOf('=');
            if (eq > 0 && line[0] != '#' && keys.Contains(line[..eq]))
            {
                Add(file, origin ?? start, end);
                KeyLines++;
            }

            origin = line.StartsWith("# origin:", StringComparison.Ordinal) ? start : null;
            start = end;
        }
    }

    private void AddDrafts(SourceFile file, IReadOnlySet<string> keys)
    {
        List<JsonString> strings;
        try
        {
            strings = JsonStrings.Find(file.Text);
        }
        catch (FormatException)
        {
            return; // Reported when variables are looked for.
        }

        var names = strings.Where(s => s.IsName && s.Path is ["strings"]).ToList();
        var values = strings.Where(s => !s.IsName && s.Path is ["strings", _]).ToLookup(s => s.Path[1], StringComparer.Ordinal);
        if (names.All(n => values[n.Value].Any()))
        {
            KeyLines += AddRuns(file, [.. names.Select(n => (n.Value, n.Offsets[0] - 1, values[n.Value].First().Offsets[^1] + 1))], keys);
        }
    }

    // Deletes the entries with these names under one field of a variable file, and says how many there were.
    private int AddDeclarations(ModuleSource module, SourceFile file, string field, IReadOnlySet<string> names)
    {
        var count = 0;
        if (names.Count == 0)
        {
            return count;
        }

        List<YamlMappingNode> lists;
        try
        {
            lists = [.. ModuleScanner.Documents(file.Text).OfType<YamlMappingNode>().Select(d => PassageNodes.Child(d, field)).OfType<YamlMappingNode>()];
        }
        catch (YamlException)
        {
            return count; // Reported when variables are looked for.
        }

        foreach (var list in lists)
        {
            var entries = list.Children.Select(e => (Name: (e.Key as YamlScalarNode)?.Value ?? "", Start: (int)e.Key.Start.Index, Value: e.Value)).ToList();
            if (list.Style == MappingStyle.Flow)
            {
                count += AddRuns(file, [.. entries.Select(e => (e.Name, e.Start, (int)e.Value.End.Index))], names);
                continue;
            }

            foreach (var (name, start, value) in entries.Where(e => names.Contains(e.Name)))
            {
                var line = LineStart(file.Text, start);
                Add(file, line, DeclarationEnd(file.Text, line, start - line, value));
                count++;
                if (line > 0 && LineStart(file.Text, line - 1) is var above && file.Text[above..line].Trim() is ['#', ..] comment)
                {
                    CommentsAbove.Add(new CommentMention(new SourceLocation(module.Id, file.Path, ModuleScanner.LineOf(file.Text, above)), name, comment));
                }
            }
        }

        return count;
    }

    // A declaration ends with its value and the last line indented under it. Blank lines and comments after
    // that belong to what comes next.
    private static int DeclarationEnd(string text, int line, int indent, YamlNode value)
    {
        var last = value is YamlMappingNode { Style: not MappingStyle.Flow } or YamlSequenceNode { Style: not SequenceStyle.Flow } ? line : Math.Max(line, (int)value.End.Index - 1);
        var end = LineEnd(text, last);
        for (var next = end; next < text.Length;)
        {
            var after = LineEnd(text, next);
            var content = text[next..after].TrimStart(' ');
            if (content.Trim().Length > 0 && content[0] != '#')
            {
                if (after - next - content.Length <= indent)
                {
                    break;
                }

                end = after;
            }

            next = after;
        }

        return end;
    }

    // Entries separated by commas: each run of deleted ones goes up to the next entry, or back to the one before
    // when none follows.
    private int AddRuns(SourceFile file, IReadOnlyList<(string Name, int Start, int End)> entries, IReadOnlySet<string> deleted)
    {
        var count = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            if (!deleted.Contains(entries[i].Name))
            {
                continue;
            }

            var first = i;
            while (i + 1 < entries.Count && deleted.Contains(entries[i + 1].Name))
            {
                i++;
            }

            count += i - first + 1;
            Add(file, i + 1 == entries.Count && first > 0 ? entries[first - 1].End : entries[first].Start, i + 1 < entries.Count ? entries[i + 1].Start : entries[i].End);
        }

        return count;
    }

    private void Add(SourceFile file, int start, int end)
    {
        if (!_ranges.TryGetValue(file.Path, out var ranges))
        {
            _ranges[file.Path] = ranges = [];
        }

        ranges.Add((start, end));
    }

    private static int LineStart(string text, int offset) => offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;

    // The offset after the line's end, its line break included.
    private static int LineEnd(string text, int offset) => text.IndexOf('\n', offset) is >= 0 and var end ? end + 1 : text.Length;
}

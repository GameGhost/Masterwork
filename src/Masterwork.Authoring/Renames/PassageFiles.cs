using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;

namespace Masterwork.Authoring.Renames;

/// <summary>One file of a passage that a map renames or deletes: the passage itself, or the note beside it.</summary>
/// <param name="Path">The file.</param>
/// <param name="PassageId">The passage's ID before the map.</param>
/// <param name="NewPath">Where the file goes, or null when the passage is deleted.</param>
/// <param name="IsNote">Whether it's the module note beside the passage rather than the passage itself.</param>
internal sealed record PassageFile(string Path, string PassageId, string? NewPath, bool IsNote);

/// <summary>Which of a module's files a rename map moves or deletes, a passage's file being named after its ID.</summary>
internal static partial class PassageFiles
{
    internal const string PassageExtension = ".mws.yaml";
    internal const string NoteExtension = ".md";

    /// <summary>The files of the passages that <paramref name="map"/> renames in or deletes from a module.</summary>
    public static List<PassageFile> Of(RenameMap map, ModuleSource module, ModuleScan scan)
    {
        var renames = map.PassagesFor(module.Id);
        var deleted = map.DeletedFrom(module.Id, DeletedKind.Passage);
        var files = new List<PassageFile>();
        foreach (var (path, _, id, _, _) in scan.Passages.Where(p => p.Kind == PassageSiteKind.Definition))
        {
            var newId = renames.GetValueOrDefault(id);
            if (newId is null && !deleted.Contains(id))
            {
                continue;
            }

            var folder = path[..(path.LastIndexOf('/') + 1)];
            files.Add(new PassageFile(path, id, newId is null ? null : folder + newId + PassageExtension, IsNote: false));

            // A note is named after the passage, or after its file while that still has another name.
            string[] notes = [folder + id + NoteExtension, path[..^PassageExtension.Length] + NoteExtension];
            files.AddRange(notes.Distinct(StringComparer.Ordinal).Where(module.Files.ContainsKey)
                .Select(note => new PassageFile(note, id, newId is null ? null : folder + newId + NoteExtension, IsNote: true)));
        }

        return files;
    }

    /// <summary>The new name of each file a map moves, without folders: how the comments and notes that point at one name it.</summary>
    public static Dictionary<string, string> NewNames(IEnumerable<PassageFile> files)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files.Where(f => f.NewPath is not null))
        {
            names.TryAdd(NameOf(file.Path), NameOf(file.NewPath!));
        }

        return names;
    }

    /// <summary>The places in <paramref name="text"/> that name one of the files in <paramref name="names"/>.</summary>
    public static List<TextEdit> Edits(string text, IReadOnlyDictionary<string, string> names) =>
        names.Count == 0
            ? []
            : FileName().Matches(text)
                .Where(m => names.TryGetValue(m.Value, out var name) && name != m.Value)
                .Select(m => new TextEdit(m.Index, m.Length, names[m.Value]))
                .ToList();

    /// <summary>A path's last part.</summary>
    public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    [GeneratedRegex(@"[A-Za-z0-9_.-]+\.(mws\.yaml|md)(?![A-Za-z0-9_])")]
    internal static partial Regex FileName();
}

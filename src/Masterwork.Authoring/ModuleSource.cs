using System.Text;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring;

/// <summary>One text file of a module's source.</summary>
/// <param name="Path">The path relative to the module directory, with <c>/</c> separators.</param>
/// <param name="Text">The file's text, without its byte order mark.</param>
/// <param name="HasBom">Whether the file starts with a UTF-8 byte order mark, kept when it's written back.</param>
public sealed record SourceFile(string Path, string Text, bool HasBom = false);

/// <summary>
/// A module's source text files, held in memory so a change can be planned, checked and previewed
/// before anything is written. Assets and other binary files aren't included.
/// </summary>
public sealed class ModuleSource
{
    private static readonly string[] TextExtensions = [".yaml", ".yml", ".restext", ".json", ".md", ".txt", ".mwproj"];

    /// <summary>Creates a module from its files.</summary>
    /// <param name="id">The module's id, as its manifest gives it.</param>
    /// <param name="files">The module's text files.</param>
    /// <param name="directory">Where the module lives on disk, or empty for one that exists only in memory.</param>
    public ModuleSource(string id, IEnumerable<SourceFile> files, string directory = "")
    {
        Id = id;
        Directory = directory;
        Files = new SortedDictionary<string, SourceFile>(files.ToDictionary(f => f.Path, StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>The module's id, as its manifest gives it.</summary>
    public string Id { get; }

    /// <summary>Where the module lives on disk, or empty for one that exists only in memory.</summary>
    public string Directory { get; }

    /// <summary>The module's text files by path, in ordinal order.</summary>
    public IReadOnlyDictionary<string, SourceFile> Files { get; }

    /// <summary>
    /// Reads the text files of the module at <paramref name="directory"/>, everything except
    /// <c>assets/</c>, taking its id from <c>manifest.yaml</c>.
    /// </summary>
    /// <exception cref="InvalidDataException">The directory has no manifest, or the manifest has no id.</exception>
    public static ModuleSource Load(string directory)
    {
        var files = new List<SourceFile>();
        foreach (var path in System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
            if (relative.StartsWith("assets/", StringComparison.Ordinal) ||
                !TextExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            var hasBom = bytes is [0xEF, 0xBB, 0xBF, ..];
            files.Add(new SourceFile(relative, Encoding.UTF8.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0)), hasBom));
        }

        var manifest = files.FirstOrDefault(f => f.Path == "manifest.yaml")
            ?? throw new InvalidDataException($"{directory} has no manifest.yaml.");
        return new ModuleSource(ReadId(manifest.Text) ?? throw new InvalidDataException($"{directory}/manifest.yaml has no id."), files, directory);
    }

    /// <summary>This module with <paramref name="changed"/> in place of the files of the same paths.</summary>
    public ModuleSource WithFiles(IEnumerable<SourceFile> changed)
    {
        var files = Files.Values.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var file in changed)
        {
            files[file.Path] = file;
        }

        return new ModuleSource(Id, files.Values, Directory);
    }

    /// <summary>Writes the files of this module that differ from <paramref name="original"/> to <see cref="Directory"/>, and
    /// deletes those of <paramref name="original"/> that this module doesn't have.</summary>
    /// <returns>The paths written.</returns>
    public IReadOnlyList<string> WriteChanges(ModuleSource original)
    {
        if (Directory.Length == 0)
        {
            throw new InvalidOperationException($"Module {Id} has no directory to write to.");
        }

        // Deleted first: on a file system that ignores case, a new name may differ from the old one only in case.
        foreach (var path in original.Files.Keys.Where(p => !Files.ContainsKey(p)))
        {
            File.Delete(Path.Combine(Directory, path));
        }

        var written = new List<string>();
        foreach (var file in Files.Values)
        {
            if (original.Files.TryGetValue(file.Path, out var before) && before == file)
            {
                continue;
            }

            var bytes = Encoding.UTF8.GetBytes(file.Text);
            File.WriteAllBytes(Path.Combine(Directory, file.Path), file.HasBom ? [0xEF, 0xBB, 0xBF, .. bytes] : bytes);
            written.Add(file.Path);
        }

        return written;
    }

    private static string? ReadId(string manifest)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(manifest));
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            throw new InvalidDataException($"manifest.yaml isn't valid YAML: {ex.Message}", ex);
        }

        return stream.Documents.Count > 0 && stream.Documents[0].RootNode is YamlMappingNode root &&
            root.Children.TryGetValue(new YamlScalarNode("id"), out var id) && id is YamlScalarNode { Value: { } value }
            ? value
            : null;
    }
}

using Masterwork.Authoring.Checks;
using Masterwork.ModuleFormat;
using YamlDotNet.Core;

namespace Masterwork.Authoring.Names;

/// <summary>A module's restext previews (<see cref="RestextPreviews"/>), which show its default locale's text.</summary>
public static class ModulePreviews
{
    /// <summary>
    /// The module with the previews in every passage, layout and text map regenerated from its restext as it loads. A base
    /// passage that an override replaces is included.
    /// </summary>
    /// <exception cref="InvalidDataException">A passage, layout or variable file isn't valid YAML.</exception>
    public static ModuleSource Regenerate(ModuleSource module)
    {
        var entries = Entries(new ModuleCheckContext(module, []));
        return module.WithFiles(module.Files.Values.Where(f => FileRoles.Of(f.Path) is FileRole.Passage or FileRole.Variables).Select(file =>
        {
            try
            {
                return file with { Text = RestextPreviews.Regenerate(file.Text, Find(entries, file.Path)) };
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException($"{file.Path}:{ex.Start.Line}: isn't valid YAML: {ex.Message}", ex);
            }
        }).ToList());
    }

    /// <summary>The entries previews show, by key.</summary>
    internal static IReadOnlyDictionary<string, RestextEntry> Entries(ModuleCheckContext module) =>
        module.Restext.GetValueOrDefault(module.DefaultLocale, []).ToDictionary(e => e.Key, StringComparer.Ordinal);

    /// <summary>Looks up a key for a preview in the file at <paramref name="path"/>.</summary>
    internal static Func<string, RestextPreviewEntry?> Find(IReadOnlyDictionary<string, RestextEntry> entries, string path)
    {
        var toRoot = string.Concat(Enumerable.Repeat("../", path.Count(c => c == '/')));
        return key => entries.TryGetValue(key, out var entry) ? new RestextPreviewEntry($"{toRoot}{entry.File}:{entry.Line}", entry.Value) : null;
    }
}

using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Renames;

/// <summary>A rename map file that isn't shaped like one.</summary>
public sealed class RenameMapFormatException(string message) : Exception(message);

/// <summary>
/// One batch of renames from old restext keys and variable names to new ones (see <c>docs/renames.md</c>).
/// Keys are renamed the same way in every module. A variable is either renamed the same way
/// everywhere or given a new name per module id, never both.
/// </summary>
public sealed partial class RenameMap
{
    private RenameMap(
        string source,
        IReadOnlyDictionary<string, string> keys,
        IReadOnlyDictionary<string, string> variables,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> moduleVariables)
    {
        Source = source;
        Keys = keys;
        Variables = variables;
        ModuleVariables = moduleVariables;
    }

    /// <summary>Where the map came from, for messages.</summary>
    public string Source { get; }

    /// <summary>Old restext key to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> Keys { get; }

    /// <summary>Old variable name to new, in every module.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; }

    /// <summary>Old variable name to its new name in each module, by module id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ModuleVariables { get; }

    /// <summary>Reads the map file at <paramref name="path"/>.</summary>
    /// <exception cref="RenameMapFormatException">The file isn't shaped like a rename map.</exception>
    public static RenameMap Load(string path) => Parse(File.ReadAllText(path), Path.GetFileName(path));

    /// <summary>The map file at <paramref name="path"/>, or every <c>*.yaml</c> map in the directory there, in name order.</summary>
    /// <exception cref="FileNotFoundException">There's no file or directory at <paramref name="path"/>.</exception>
    /// <exception cref="RenameMapFormatException">A file isn't shaped like a rename map.</exception>
    public static IReadOnlyList<RenameMap> LoadAll(string path)
    {
        if (Directory.Exists(path))
        {
            return Directory.EnumerateFiles(path, "*.yaml").Order(StringComparer.Ordinal).Select(Load).ToList();
        }

        return File.Exists(path) ? [Load(path)] : throw new FileNotFoundException($"No rename map at {path}.");
    }

    /// <summary>Reads a rename map from YAML text.</summary>
    /// <exception cref="RenameMapFormatException">The text isn't shaped like a rename map.</exception>
    public static RenameMap Parse(string yaml, string source)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(yaml));
        }
        catch (YamlException ex)
        {
            throw new RenameMapFormatException($"{source}: {ex.Message}");
        }

        if (stream.Documents.Count == 0)
        {
            return new RenameMap(source, Empty(), Empty(), new Dictionary<string, IReadOnlyDictionary<string, string>>());
        }

        if (stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            throw new RenameMapFormatException($"{source}: expected a mapping with 'keys:' and 'variables:'.");
        }

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        var moduleVariables = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (fieldNode, value) in root.Children)
        {
            var field = Scalar(fieldNode, source);
            if (field is not ("keys" or "variables"))
            {
                throw new RenameMapFormatException($"{source}:{fieldNode.Start.Line}: unknown field '{field}'; a rename map has 'keys:' and 'variables:'.");
            }

            if (value is YamlScalarNode { Value: null or "" })
            {
                continue;
            }

            if (value is not YamlMappingNode entries)
            {
                throw new RenameMapFormatException($"{source}:{value.Start.Line}: '{field}:' must be a mapping of old name to new.");
            }

            foreach (var (oldNode, newNode) in entries.Children)
            {
                var old = Name(oldNode, source);
                switch (field, newNode)
                {
                    case ("keys", YamlScalarNode):
                        keys[old] = Name(newNode, source);
                        break;
                    case ("variables", YamlScalarNode):
                        variables[old] = Name(newNode, source);
                        break;
                    case ("variables", YamlMappingNode perModule):
                        moduleVariables[old] = perModule.Children.ToDictionary(
                            kv => Scalar(kv.Key, source), kv => Name(kv.Value, source), StringComparer.Ordinal);
                        break;
                    default:
                        throw new RenameMapFormatException(
                            $"{source}:{newNode.Start.Line}: '{old}' must map to a new name" +
                            (field == "variables" ? ", or to a mapping of module id to new name." : "."));
                }
            }
        }

        return new RenameMap(source, keys, variables, moduleVariables);
    }

    /// <summary>
    /// The renames for one module: every flat variable entry, and each per-module entry's name for
    /// <paramref name="moduleId"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> VariablesFor(string moduleId)
    {
        var result = new Dictionary<string, string>(Variables, StringComparer.Ordinal);
        foreach (var (old, byModule) in ModuleVariables)
        {
            if (byModule.TryGetValue(moduleId, out var name))
            {
                result[old] = name;
            }
        }

        return result;
    }

    /// <summary>The map read backwards, from each new name to its old one.</summary>
    /// <exception cref="InvalidOperationException">The map has problems (<see cref="Validate"/>), so it can't be read backwards.</exception>
    public RenameMap Inverse()
    {
        if (Validate().Count > 0)
        {
            throw new InvalidOperationException($"{Source} can't be inverted until its problems are fixed.");
        }

        var moduleVariables = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (old, byModule) in ModuleVariables)
        {
            foreach (var (moduleId, name) in byModule)
            {
                if (!moduleVariables.TryGetValue(name, out var inverse))
                {
                    moduleVariables[name] = inverse = new Dictionary<string, string>(StringComparer.Ordinal);
                }

                inverse[moduleId] = old;
            }
        }

        return new RenameMap(
            $"{Source} (inverted)",
            Keys.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal),
            Variables.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal),
            moduleVariables.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, string>)kv.Value, StringComparer.Ordinal));
    }

    /// <summary>
    /// The problems that reject the map whatever modules it's applied to: two old names sharing a new
    /// one, and a renamed variable that starts with <c>_</c>. (Collisions with names a module already
    /// uses, and per-module entries missing a module, are found by <see cref="Renamer.Plan"/>.)
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        problems.AddRange(SharedNewNames(Keys, "keys"));
        problems.AddRange(SharedNewNames(Variables, "variables"));

        var flatNewNames = Variables.Values.ToHashSet(StringComparer.Ordinal);
        foreach (var moduleId in ModuleVariables.Values.SelectMany(m => m.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var entries = ModuleVariables
                .Where(kv => kv.Value.ContainsKey(moduleId))
                .ToDictionary(kv => kv.Key, kv => kv.Value[moduleId], StringComparer.Ordinal);
            problems.AddRange(SharedNewNames(entries, $"variables for {moduleId}"));
            foreach (var (old, name) in entries.Where(e => flatNewNames.Contains(e.Value)))
            {
                var flatOld = Variables.First(v => v.Value == name).Key;
                problems.Add($"Variables '{flatOld}' and '{old}' (in {moduleId}) both become '{name}'.");
            }
        }

        foreach (var (old, name) in Variables.Concat(ModuleVariables.SelectMany(m => m.Value.Values.Select(n => KeyValuePair.Create(m.Key, n)))))
        {
            if (GeneratedLetPrefix().Match(old) is { Success: true } generated)
            {
                if (!name.StartsWith(generated.Value, StringComparison.Ordinal))
                {
                    problems.Add($"Variable '{old}' is a generated let and must keep its '{generated.Value}' prefix, but becomes '{name}'.");
                }
            }
            else if (old.StartsWith('_'))
            {
                problems.Add($"Variable '{old}' starts with '_', which marks a name the tools rely on; it can't be renamed.");
            }
        }

        return problems;
    }

    private static IEnumerable<string> SharedNewNames(IReadOnlyDictionary<string, string> entries, string what) =>
        entries.GroupBy(kv => kv.Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"In {what}, {string.Join(", ", g.Select(kv => $"'{kv.Key}'").Order(StringComparer.Ordinal))} all become '{g.Key}'.");

    private static string Scalar(YamlNode node, string source) =>
        node is YamlScalarNode { Value: { Length: > 0 } value }
            ? value
            : throw new RenameMapFormatException($"{source}:{node.Start.Line}: expected a name.");

    private static string Name(YamlNode node, string source)
    {
        var name = Scalar(node, source);
        return NamePattern().IsMatch(name)
            ? name
            : throw new RenameMapFormatException($"{source}:{node.Start.Line}: '{name}' isn't a name (letters, digits and '_', not starting with a digit).");
    }

    private static Dictionary<string, string> Empty() => new(StringComparer.Ordinal);

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex NamePattern();

    [GeneratedRegex("^_(rnd|rpl)_")]
    private static partial Regex GeneratedLetPrefix();
}

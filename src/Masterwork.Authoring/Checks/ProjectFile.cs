using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>How a project file configures one module check.</summary>
/// <param name="Severity">The severity it sets, or null to keep the check's default.</param>
/// <param name="Options">The check's <c>options:</c>, or an empty mapping.</param>
/// <param name="Line">The 1-based line of the check's id in the project file.</param>
public sealed record CheckSetting(CheckSeverity? Severity, YamlMappingNode Options, int Line);

/// <summary>
/// A module's project file (<c>&lt;module-dir&gt;.mwproj</c> at its root): its design-time
/// configuration, kept with its source and never packed. Specified in <c>docs/module-project.md</c>.
/// </summary>
public sealed partial class ProjectFile
{
    /// <summary>The value of the file's <c>format:</c> field.</summary>
    public const string Format = "mwproj/0.1";

    /// <summary>The extension that marks a file as a project file.</summary>
    public const string Extension = ".mwproj";

    private ProjectFile(string path, IReadOnlyDictionary<string, CheckSetting> checks, IReadOnlyList<string> packIncludes, IReadOnlyList<CheckFinding> problems)
    {
        Path = path;
        Checks = checks;
        PackIncludes = packIncludes;
        Problems = problems;
    }

    /// <summary>The file relative to the module.</summary>
    public string Path { get; }

    /// <summary>The checks it configures, by id.</summary>
    public IReadOnlyDictionary<string, CheckSetting> Checks { get; }

    /// <summary>The paths and patterns under <c>pack: include:</c>: the markdown it packs beyond the convention.</summary>
    public IReadOnlyList<string> PackIncludes { get; }

    /// <summary>
    /// What's wrong with the file itself, as <see cref="ModuleChecker.ProjectFileCheck"/> findings. An
    /// entry that can't be read is left out of <see cref="Checks"/>, so its check keeps its defaults.
    /// </summary>
    public IReadOnlyList<CheckFinding> Problems { get; }

    /// <summary>The module's project file, or null when it has none, or more than one.</summary>
    public static ProjectFile? Of(ModuleSource module) =>
        FilesOf(module) is [var file] ? Parse(file.Path, file.Text) : null;

    /// <summary>
    /// Whether <see cref="PackIncludes"/> names the file at <paramref name="path"/>, relative to the module,
    /// ignoring case. <c>*</c> and <c>?</c> match within one folder or file name, and <c>**</c> across folders.
    /// </summary>
    public bool Packs(string path) => PackIncludes.Any(p => Regex.IsMatch(path, ToRegex(p), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    /// <summary>The files of <paramref name="module"/> that are project files. It may have one.</summary>
    internal static List<SourceFile> FilesOf(ModuleSource module) => module.Files.Values.Where(f => IsProjectFile(f.Path)).ToList();

    /// <summary>Whether <paramref name="path"/>, relative to a module, is a project file: a <c>*.mwproj</c> at its root.</summary>
    public static bool IsProjectFile(string path) =>
        !path.Contains('/') && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a project file, reporting what's wrong with it in <see cref="Problems"/> rather than throwing.</summary>
    /// <param name="path">The file relative to the module, for findings.</param>
    /// <param name="text">The file's text.</param>
    public static ProjectFile Parse(string path, string text)
    {
        var problems = new List<CheckFinding>();
        var checks = new Dictionary<string, CheckSetting>(StringComparer.Ordinal);
        var packIncludes = new List<string>();
        void Problem(CheckSeverity severity, YamlNode? at, string message) =>
            problems.Add(new CheckFinding(ModuleChecker.ProjectFileCheck, severity, path, at is null ? 0 : (int)at.Start.Line, message));

        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            problems.Add(new CheckFinding(ModuleChecker.ProjectFileCheck, CheckSeverity.Error, path, (int)ex.Start.Line, $"Isn't valid YAML: {ex.Message}"));
            return new ProjectFile(path, checks, packIncludes, problems);
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            Problem(CheckSeverity.Error, null, $"Must be a YAML mapping starting with format: '{Format}'.");
            return new ProjectFile(path, checks, packIncludes, problems);
        }

        var format = Child(root, "format");
        if (format is not YamlScalarNode { Value: Format })
        {
            Problem(CheckSeverity.Error, format ?? root,
                format is YamlScalarNode { Value: { } other }
                    ? $"Has format '{other}'; this version of the tools reads '{Format}'."
                    : $"Has no format: '{Format}'.");
            return new ProjectFile(path, checks, packIncludes, problems);
        }

        foreach (var (keyNode, _) in root.Children)
        {
            if (keyNode is YamlScalarNode { Value: not ("format" or "checks" or "pack") } unknown)
            {
                Problem(CheckSeverity.Warning, unknown, $"Has an unknown field '{unknown.Value}', which is ignored.");
            }
        }

        switch (Child(root, "checks"))
        {
            case null:
                break;
            case YamlMappingNode entries:
                foreach (var (idNode, value) in entries.Children)
                {
                    if (idNode is YamlScalarNode { Value: { Length: > 0 } id } &&
                        ReadSetting(idNode, id, value, Problem) is { } setting)
                    {
                        checks[id] = setting;
                    }
                }

                break;
            case var other:
                Problem(CheckSeverity.Error, other, "checks: must map each check id to a severity, or to a map with severity: and options:.");
                break;
        }

        if (Child(root, "pack") is { } pack)
        {
            ReadPack(pack, packIncludes, Problem);
        }

        return new ProjectFile(path, checks, packIncludes, problems);
    }

    private static void ReadPack(YamlNode pack, List<string> includes, Action<CheckSeverity, YamlNode?, string> problem)
    {
        if (pack is not YamlMappingNode map)
        {
            problem(CheckSeverity.Error, pack, "pack: must be a mapping with include:.");
            return;
        }

        foreach (var (keyNode, _) in map.Children)
        {
            if (keyNode is YamlScalarNode { Value: not "include" } unknown)
            {
                problem(CheckSeverity.Warning, unknown, $"pack: has an unknown field '{unknown.Value}', which is ignored.");
            }
        }

        if (Child(map, "include") is not { } include)
        {
            return;
        }

        if (include is not YamlSequenceNode list || list.Children.Any(c => c is not YamlScalarNode { Value.Length: > 0 }))
        {
            problem(CheckSeverity.Error, include, "pack: include: must be a list of paths or patterns, relative to the module.");
            return;
        }

        includes.AddRange(list.Children.Cast<YamlScalarNode>().Select(c => c.Value!));
    }

    private static string ToRegex(string pattern) =>
        @"\A" + Wildcard().Replace(Regex.Escape(pattern), m => m.Value switch
        {
            @"\*\*/" => "(?:[^/]+/)*",
            @"\*\*" => ".*",
            @"\*" => "[^/]*",
            _ => "[^/]",
        }) + @"\z";

    [GeneratedRegex(@"\\\*\\\*/|\\\*\\\*|\\\*|\\\?")]
    private static partial Regex Wildcard();

    private static CheckSetting? ReadSetting(YamlNode idNode, string id, YamlNode value, Action<CheckSeverity, YamlNode?, string> problem)
    {
        var line = (int)idNode.Start.Line;
        switch (value)
        {
            case YamlScalarNode scalar:
                return ReadSeverity(id, scalar, problem) is { } severity ? new CheckSetting(severity, new YamlMappingNode(), line) : null;

            case YamlMappingNode map:
                foreach (var (keyNode, _) in map.Children)
                {
                    if (keyNode is YamlScalarNode { Value: not ("severity" or "options") } unknown)
                    {
                        problem(CheckSeverity.Warning, unknown, $"The check {id} has an unknown field '{unknown.Value}', which is ignored.");
                    }
                }

                CheckSeverity? chosen = null;
                if (Child(map, "severity") is { } severityNode)
                {
                    if (severityNode is not YamlScalarNode severityScalar)
                    {
                        problem(CheckSeverity.Error, severityNode, $"The check {id}'s severity must be off, warning or error.");
                        return null;
                    }

                    chosen = ReadSeverity(id, severityScalar, problem);
                    if (chosen is null)
                    {
                        return null;
                    }
                }

                var options = Child(map, "options");
                if (options is not (null or YamlMappingNode))
                {
                    problem(CheckSeverity.Error, options, $"The check {id}'s options: must be a mapping.");
                    return null;
                }

                return new CheckSetting(chosen, options as YamlMappingNode ?? new YamlMappingNode(), line);

            default:
                problem(CheckSeverity.Error, value, $"The check {id} must be given a severity, or a map with severity: and options:.");
                return null;
        }
    }

    private static CheckSeverity? ReadSeverity(string id, YamlScalarNode scalar, Action<CheckSeverity, YamlNode?, string> problem)
    {
        switch (scalar.Value)
        {
            case "off":
                return CheckSeverity.Off;
            case "warning":
                return CheckSeverity.Warning;
            case "error":
                return CheckSeverity.Error;
            default:
                problem(CheckSeverity.Error, scalar, $"The check {id} has severity '{scalar.Value}'; it must be off, warning or error.");
                return null;
        }
    }

    private static YamlNode? Child(YamlMappingNode map, string key) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;
}

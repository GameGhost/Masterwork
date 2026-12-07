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
public sealed class ProjectFile
{
    /// <summary>The value of the file's <c>format:</c> field.</summary>
    public const string Format = "mwproj/0.1";

    /// <summary>The extension that marks a file as a project file.</summary>
    public const string Extension = ".mwproj";

    private ProjectFile(string path, IReadOnlyDictionary<string, CheckSetting> checks, IReadOnlyList<CheckFinding> problems)
    {
        Path = path;
        Checks = checks;
        Problems = problems;
    }

    /// <summary>The file relative to the module.</summary>
    public string Path { get; }

    /// <summary>The checks it configures, by id.</summary>
    public IReadOnlyDictionary<string, CheckSetting> Checks { get; }

    /// <summary>
    /// What's wrong with the file itself, as <see cref="ModuleChecker.ProjectFileCheck"/> findings. An
    /// entry that can't be read is left out of <see cref="Checks"/>, so its check keeps its defaults.
    /// </summary>
    public IReadOnlyList<CheckFinding> Problems { get; }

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
            return new ProjectFile(path, checks, problems);
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            Problem(CheckSeverity.Error, null, $"Must be a YAML mapping starting with format: '{Format}'.");
            return new ProjectFile(path, checks, problems);
        }

        var format = Child(root, "format");
        if (format is not YamlScalarNode { Value: Format })
        {
            Problem(CheckSeverity.Error, format ?? root,
                format is YamlScalarNode { Value: { } other }
                    ? $"Has format '{other}'; this version of the tools reads '{Format}'."
                    : $"Has no format: '{Format}'.");
            return new ProjectFile(path, checks, problems);
        }

        foreach (var (keyNode, _) in root.Children)
        {
            if (keyNode is YamlScalarNode { Value: not ("format" or "checks") } unknown)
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

        return new ProjectFile(path, checks, problems);
    }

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

using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>Every finding of the module checks run over one module.</summary>
/// <param name="ModuleId">The module's id.</param>
/// <param name="Findings">The findings, ordered by file, line and check.</param>
public sealed record ModuleCheckReport(string ModuleId, IReadOnlyList<CheckFinding> Findings)
{
    /// <summary>The number of findings at <see cref="CheckSeverity.Error"/>.</summary>
    public int Errors => Findings.Count(f => f.Severity == CheckSeverity.Error);

    /// <summary>The number of findings at <see cref="CheckSeverity.Warning"/>.</summary>
    public int Warnings => Findings.Count(f => f.Severity == CheckSeverity.Warning);

    /// <summary>Whether any finding is an error, which stops packing.</summary>
    public bool HasErrors => Errors > 0;
}

/// <summary>
/// Runs a module's checks at the severities its project file gives them, over the module as it
/// loads, and hides what its passages suppress. Reads and writes nothing on disk, so an editor can
/// show the findings as well as the packer.
/// </summary>
public static class ModuleChecker
{
    /// <summary>The id of findings about the project file itself. A project file can't configure it.</summary>
    public const string ProjectFileCheck = "project-file";

    /// <summary>The id of findings about a passage's <c>suppress:</c> field. A project file can't configure it.</summary>
    public const string SuppressCheck = "suppress";

    /// <summary>The id of findings about a passage or other file that can't be read. A project file can't configure it.</summary>
    public const string SourceCheck = "source";

    /// <summary>Runs <paramref name="checks"/> (by default <see cref="ModuleChecks.All"/>) over <paramref name="module"/>.</summary>
    /// <param name="module">The module's source.</param>
    /// <param name="assetPacks">The asset packs it may depend on, for checks that read their restext or variables.</param>
    /// <param name="checks">The checks a project file can name.</param>
    public static ModuleCheckReport Run(ModuleSource module, IReadOnlyList<ModuleSource> assetPacks, IReadOnlyList<IModuleCheck>? checks = null)
    {
        checks ??= ModuleChecks.All;
        var known = checks.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var findings = new List<CheckFinding>();
        var settings = ReadProjectFile(module, known, findings);

        var context = new ModuleCheckContext(module, assetPacks);
        findings.AddRange(context.Problems);
        var suppressions = ReadSuppressions(context, known, findings);
        foreach (var check in checks)
        {
            var setting = settings.GetValueOrDefault(check.Id);
            var severity = setting?.Severity ?? check.DefaultSeverity;
            if (severity == CheckSeverity.Off)
            {
                continue;
            }

            foreach (var issue in check.Run(context, setting?.Options ?? new YamlMappingNode()))
            {
                if (issue.Passage is not null && suppressions.TryGetValue(issue.Passage, out var suppressed) && suppressed.Contains(check.Id))
                {
                    continue;
                }

                findings.Add(new CheckFinding(check.Id, severity, issue.File, issue.Line, issue.Message));
            }
        }

        return new ModuleCheckReport(module.Id, Order(findings));
    }

    // The known check ids each loaded passage's suppress: names, by passage id. An id that names no
    // check is a warning; one with nothing to suppress isn't reported.
    private static Dictionary<string, HashSet<string>> ReadSuppressions(ModuleCheckContext context, HashSet<string> known, List<CheckFinding> findings)
    {
        var suppressions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var passage in context.Passages.Where(p => p.Id is not null))
        {
            if (!passage.Root.Children.TryGetValue(new YamlScalarNode("suppress"), out var value))
            {
                continue;
            }

            if (value is not YamlSequenceNode list || list.Children.Any(c => c is not YamlScalarNode))
            {
                findings.Add(new CheckFinding(SuppressCheck, CheckSeverity.Warning, passage.File, (int)value.Start.Line,
                    $"{passage.Id}'s suppress: must be a list of check ids, so it suppresses nothing."));
                continue;
            }

            var ids = suppressions.TryGetValue(passage.Id!, out var existing) ? existing : suppressions[passage.Id!] = new(StringComparer.Ordinal);
            foreach (var item in list.Children.Cast<YamlScalarNode>())
            {
                if (item.Value is { } id && known.Contains(id))
                {
                    ids.Add(id);
                }
                else
                {
                    findings.Add(new CheckFinding(SuppressCheck, CheckSeverity.Warning, passage.File, (int)item.Start.Line,
                        $"{passage.Id} suppresses '{item.Value}', but there's no such check. Known checks: {KnownList(known)}."));
                }
            }
        }

        return suppressions;
    }

    // The settings of the module's one project file, or none (the defaults) when it has none or more than one.
    private static IReadOnlyDictionary<string, CheckSetting> ReadProjectFile(ModuleSource module, HashSet<string> known, List<CheckFinding> findings)
    {
        var projectFiles = module.Files.Values.Where(f => ProjectFile.IsProjectFile(f.Path)).ToList();
        switch (projectFiles.Count)
        {
            case 0:
                return new Dictionary<string, CheckSetting>();
            case > 1:
                findings.Add(new CheckFinding(ProjectFileCheck, CheckSeverity.Error, "", 0,
                    $"The module has {projectFiles.Count} project files ({string.Join(", ", projectFiles.Select(f => f.Path))}); " +
                    "it may have one, or none for the defaults. Every check runs at its default until there's one."));
                return new Dictionary<string, CheckSetting>();
        }

        var project = ProjectFile.Parse(projectFiles[0].Path, projectFiles[0].Text);
        findings.AddRange(project.Problems);
        foreach (var (id, setting) in project.Checks.Where(c => !known.Contains(c.Key)))
        {
            findings.Add(new CheckFinding(ProjectFileCheck, CheckSeverity.Warning, project.Path, setting.Line,
                $"There's no check '{id}', so its setting is ignored. Known checks: {KnownList(known)}."));
        }

        return project.Checks;
    }

    private static string KnownList(IEnumerable<string> known) =>
        known.Any() ? string.Join(", ", known.Order(StringComparer.Ordinal)) : "none";

    private static List<CheckFinding> Order(IEnumerable<CheckFinding> findings) =>
        findings
            .OrderBy(f => f.File, StringComparer.Ordinal)
            .ThenBy(f => f.Line)
            .ThenBy(f => f.Check, StringComparer.Ordinal)
            .ToList();
}

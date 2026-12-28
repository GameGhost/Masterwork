using Masterwork.Authoring;
using Masterwork.Authoring.Checks;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Tests;

public sealed class ModuleCheckerTests
{
    [Fact]
    public void WithoutAProjectFile_EachCheckRunsAtItsDefaultSeverity()
    {
        var checks = new[]
        {
            new FakeCheck("names", CheckSeverity.Warning, _ => [new CheckIssue("passages/start.mws.yaml", 3, "Bad name.")]),
            new FakeCheck("logic", CheckSeverity.Error, _ => [new CheckIssue("_variables.yaml", 2, "Bad logic.")]),
        };

        var findings = ModuleChecker.Run(Module(), [], checks).Findings;

        Assert.Equal(
            [
                new CheckFinding("logic", CheckSeverity.Error, "_variables.yaml", 2, "Bad logic."),
                new CheckFinding("names", CheckSeverity.Warning, "passages/start.mws.yaml", 3, "Bad name."),
            ],
            findings);
    }

    [Fact]
    public void TheProjectFile_SetsSeverities_AndOffSkipsTheCheck()
    {
        var raised = OneIssueCheck("raised", CheckSeverity.Warning);
        var lowered = OneIssueCheck("lowered", CheckSeverity.Error);
        var silenced = OneIssueCheck("silenced", CheckSeverity.Error);
        var untouched = OneIssueCheck("untouched", CheckSeverity.Warning);
        var module = Module(("test.mwproj", """
            format: 'mwproj/0.1'
            checks:
              raised: error
              lowered: 'warning'
              silenced: off
            """));

        var findings = ModuleChecker.Run(module, [], [raised, lowered, silenced, untouched]).Findings;

        Assert.Equal(
            [("lowered", CheckSeverity.Warning), ("raised", CheckSeverity.Error), ("untouched", CheckSeverity.Warning)],
            findings.Select(f => (f.Check, f.Severity)));
        Assert.False(silenced.Ran);
    }

    [Fact]
    public void TheProjectFile_MapForm_GivesASeverityAndOptions()
    {
        var withOptions = OneIssueCheck("with-options", CheckSeverity.Error);
        var optionsOnly = OneIssueCheck("options-only", CheckSeverity.Error);
        var module = Module(("test.mwproj", """
            format: 'mwproj/0.1'
            checks:
              with-options:
                severity: warning
                options:
                  literals:
                  - 'Yes'
              options-only:
                options:
                  limit: 3
            """));

        var findings = ModuleChecker.Run(module, [], [withOptions, optionsOnly]).Findings;

        Assert.Equal(
            [("options-only", CheckSeverity.Error), ("with-options", CheckSeverity.Warning)],
            findings.Select(f => (f.Check, f.Severity)));
        var literals = Assert.IsType<YamlSequenceNode>(withOptions.LastOptions!.Children[new YamlScalarNode("literals")]);
        Assert.Equal("Yes", ((YamlScalarNode)literals.Children[0]).Value);
        Assert.Equal("3", ((YamlScalarNode)optionsOnly.LastOptions!.Children[new YamlScalarNode("limit")]).Value);
    }

    [Fact]
    public void MoreThanOneProjectFile_IsAnError_AndEveryCheckKeepsItsDefault()
    {
        var check = OneIssueCheck("names", CheckSeverity.Warning);
        var module = Module(
            ("a.mwproj", "format: 'mwproj/0.1'\nchecks:\n  names: error\n"),
            ("b.mwproj", "format: 'mwproj/0.1'\n"));

        var findings = ModuleChecker.Run(module, [], [check]).Findings;

        var problem = Assert.Single(findings, f => f.Check == ModuleChecker.ProjectFileCheck);
        Assert.Equal(CheckSeverity.Error, problem.Severity);
        Assert.Contains("a.mwproj, b.mwproj", problem.Message);
        Assert.Equal(CheckSeverity.Warning, Assert.Single(findings, f => f.Check == "names").Severity);
    }

    [Fact]
    public void AProjectFileInASubfolder_IsNotTheModulesProjectFile()
    {
        var check = OneIssueCheck("names", CheckSeverity.Warning);
        var module = Module(("test.mwproj", "format: 'mwproj/0.1'\n"), (".source/old.mwproj", "not: 'read'\n"));

        var findings = ModuleChecker.Run(module, [], [check]).Findings;

        Assert.Equal(["names"], findings.Select(f => f.Check));
    }

    [Fact]
    public void AnUnknownCheckId_InTheProjectFile_IsAWarningAtItsLine()
    {
        var module = Module(("test.mwproj", """
            format: 'mwproj/0.1'
            checks:
              names: error
              nmaes: error
            """));

        var finding = Assert.Single(ModuleChecker.Run(module, [], [new FakeCheck("names", CheckSeverity.Warning, _ => [])]).Findings);

        Assert.Equal(new CheckFinding(ModuleChecker.ProjectFileCheck, CheckSeverity.Warning, "test.mwproj", 4,
            "There's no check 'nmaes', so its setting is ignored. Known checks: names."), finding);
    }

    [Theory]
    [InlineData("checks:\n  names: error\n", 1, "Has no format: 'mwproj/0.1'.")]
    [InlineData("format: 'mwproj/0.2'\n", 1, "Has format 'mwproj/0.2'; this version of the tools reads 'mwproj/0.1'.")]
    [InlineData("format: 'mwproj/0.1'\nchecks:\n  names: loud\n", 3, "The check names has severity 'loud'; it must be off, warning or error.")]
    [InlineData("format: 'mwproj/0.1'\nchecks:\n  names:\n    options: [1]\n", 4, "The check names's options: must be a mapping.")]
    [InlineData("format: 'mwproj/0.1'\nchecks: [names]\n", 2, "checks: must map each check id to a severity, or to a map with severity: and options:.")]
    [InlineData("format: 'mwproj/0.1'\nchecks:\n  names: [error\n", 4, null)]
    public void AProjectFileThatCantBeRead_IsAnError_AndTheCheckKeepsItsDefault(string text, int line, string? message)
    {
        var findings = ModuleChecker.Run(Module(("test.mwproj", text)), [], [OneIssueCheck("names", CheckSeverity.Warning)]).Findings;

        var problem = Assert.Single(findings, f => f.Check == ModuleChecker.ProjectFileCheck);
        Assert.Equal((CheckSeverity.Error, "test.mwproj", line), (problem.Severity, problem.File, problem.Line));
        if (message is not null)
        {
            Assert.Equal(message, problem.Message);
        }

        Assert.Equal(CheckSeverity.Warning, Assert.Single(findings, f => f.Check == "names").Severity);
    }

    [Fact]
    public void AnUnknownProjectFileField_IsAWarning()
    {
        var findings = ModuleChecker.Run(Module(("test.mwproj", "format: 'mwproj/0.1'\nchekcs:\n  names: off\n")), [], []).Findings;

        var problem = Assert.Single(findings);
        Assert.Equal((ModuleChecker.ProjectFileCheck, CheckSeverity.Warning, 2), (problem.Check, problem.Severity, problem.Line));
    }

    [Fact]
    public void ChecksSeeTheModuleAsItLoads_ABasePassageAnOverrideReplacesIsLeftOut()
    {
        ModuleCheckContext? seen = null;
        var check = new FakeCheck("look", CheckSeverity.Warning, m => { seen = m; return []; });
        var module = Module(
            ("passages/hall.mws.yaml", Passage("Hall")),
            ("passages-override/start.mws.yaml", "# Override\n---\n" + Passage("Start")),
            ("passages/nested/ignored.mws.yaml", Passage("Nested")),
            ("layouts/narration.mws.yaml", "format: 'mws/0.6'\nlayout_id: 'narration'\nchrome: []\n"),
            ("variables/extra.yaml", "variables:\n  luck: 'int'\n"));

        ModuleChecker.Run(module, [], [check]);

        Assert.Equal(
            [
                ("_variables.yaml", DocumentKind.Variables, null),
                ("layouts/narration.mws.yaml", DocumentKind.Layout, "narration"),
                ("manifest.yaml", DocumentKind.Manifest, null),
                ("passages-override/start.mws.yaml", DocumentKind.Passage, "Start"),
                ("passages/hall.mws.yaml", DocumentKind.Passage, "Hall"),
                ("variables/extra.yaml", DocumentKind.Variables, null),
            ],
            seen!.Documents.Select(d => (d.File, d.Kind, d.Id)).ToList());
        Assert.Equal(3, seen.Documents.Single(d => d.Id == "Start").Root.Start.Line);
    }

    [Fact]
    public void ThePassageFolders_ComeFromTheManifest()
    {
        ModuleCheckContext? seen = null;
        var check = new FakeCheck("look", CheckSeverity.Warning, m => { seen = m; return []; });
        var module = Module(
            ("manifest.yaml", "id: 'test.checks'\npassages: 'base'\npassages_override: 'fixes'\n"),
            ("base/hall.mws.yaml", Passage("Hall")),
            ("fixes/hall.mws.yaml", Passage("Hall", "title: 'Fixed'\n")));

        ModuleChecker.Run(module, [], [check]);

        Assert.Equal(["fixes/hall.mws.yaml"], seen!.Documents.Where(d => d.Kind == DocumentKind.Passage).Select(d => d.File));
    }

    [Fact]
    public void WithoutAPassagesFolder_PassagesAtTheModuleRootLoad_AsInTheApp()
    {
        ModuleCheckContext? seen = null;
        var check = new FakeCheck("look", CheckSeverity.Warning, m => { seen = m; return []; });
        var module = new ModuleSource("test.checks",
        [
            new SourceFile("manifest.yaml", "id: 'test.checks'\n"),
            new SourceFile("start.mws.yaml", Passage("Start")),
            new SourceFile("passages-override/start.mws.yaml", Passage("Start")),
            new SourceFile("hall.mws.yaml", Passage("Hall")),
        ]);

        ModuleChecker.Run(module, [], [check]);

        Assert.Equal(["hall.mws.yaml", "passages-override/start.mws.yaml"], seen!.Passages.Select(d => d.File));
    }

    [Fact]
    public void ChecksSeeEachLocalesRestext_WithItsOverridesApplied()
    {
        ModuleCheckContext? seen = null;
        var check = new FakeCheck("look", CheckSeverity.Warning, m => { seen = m; return []; });
        var module = Module(
            ("en-US.restext", "# Keys\nStart_Title=Start\nStart_Narrative=Once\n"),
            ("en-US.overrides.restext", "Start_Narrative=Twice\nExtra_Title=Extra\n"),
            ("fr.restext", "Start_Title=Début\n"),
            (".source/en-US.restext", "Old=Old\n"));

        ModuleChecker.Run(module, [], [check]);

        Assert.Equal(["en-US", "fr"], seen!.Restext.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                new RestextEntry("Start_Title", "Start", "en-US.restext", 2),
                new RestextEntry("Start_Narrative", "Twice", "en-US.overrides.restext", 1),
                new RestextEntry("Extra_Title", "Extra", "en-US.overrides.restext", 2),
            ],
            seen.Restext["en-US"]);
        Assert.Equal([new RestextEntry("Start_Title", "Début", "fr.restext", 1)], seen.Restext["fr"]);
    }

    [Theory]
    [InlineData("types: { a: { fields: { x: 'int' } }, b: { fields: { y: 'a' } } }", "'b.y'")]
    [InlineData("variables: { mood: 'moood' }", "'mood'")]
    public void AnInvalidDeclaration_IsASourceError(string variables, string named)
    {
        var module = Module(("variables/extra.yaml", variables));

        var finding = Assert.Single(ModuleChecker.Run(module, [], []).Findings);

        Assert.Equal((ModuleChecker.SourceCheck, CheckSeverity.Error), (finding.Check, finding.Severity));
        Assert.Contains(named, finding.Message);
    }

    [Fact]
    public void AFileThatIsntValidYaml_IsASourceError_AndTheChecksStillRun()
    {
        ModuleCheckContext? seen = null;
        var check = new FakeCheck("look", CheckSeverity.Warning, m => { seen = m; return []; });
        var module = Module(("passages/broken.mws.yaml", "passage_id: 'Broken'\nnodes: [\n"));

        var finding = Assert.Single(ModuleChecker.Run(module, [], [check]).Findings);

        Assert.Equal((ModuleChecker.SourceCheck, CheckSeverity.Error, "passages/broken.mws.yaml"), (finding.Check, finding.Severity, finding.File));
        Assert.DoesNotContain(seen!.Documents, d => d.File == "passages/broken.mws.yaml");
    }

    [Fact]
    public void Suppress_HidesTheNamedChecksIssues_ForThatPassageOnly()
    {
        var names = new FakeCheck("names", CheckSeverity.Warning, _ =>
        [
            new CheckIssue("passages/hall.mws.yaml", 9, "In the suppressed passage.", Passage: "Hall"),
            new CheckIssue("en-US.restext", 4, "A key whose stem is the suppressed passage.", Passage: "Hall"),
            new CheckIssue("passages/start.mws.yaml", 6, "In another passage.", Passage: "Start"),
            new CheckIssue("_variables.yaml", 2, "At a declaration."),
        ]);
        var logic = new FakeCheck("logic", CheckSeverity.Error, _ => [new CheckIssue("passages/hall.mws.yaml", 9, "Another check.", Passage: "Hall")]);
        var module = Module(("passages/hall.mws.yaml", Passage("Hall", "suppress:\n- names\n")));

        var findings = ModuleChecker.Run(module, [], [names, logic]).Findings;

        Assert.Equal(
            ["At a declaration.", "Another check.", "In another passage."],
            findings.Select(f => f.Message));
    }

    [Fact]
    public void Suppress_InABasePassageAnOverrideReplaces_DoesNothing()
    {
        var names = new FakeCheck("names", CheckSeverity.Warning, _ => [new CheckIssue("passages-override/hall.mws.yaml", 5, "Bad.", Passage: "Hall")]);
        var module = Module(
            ("passages/hall.mws.yaml", Passage("Hall", "suppress: ['names']\n")),
            ("passages-override/hall.mws.yaml", Passage("Hall")));

        Assert.Single(ModuleChecker.Run(module, [], [names]).Findings);
    }

    [Fact]
    public void AnUnknownIdInSuppress_IsAlwaysAWarning_AndAnUnusedOneIsNot()
    {
        var module = Module(
            ("passages/hall.mws.yaml", Passage("Hall", "suppress:\n- names\n- nmaes\n- silenced\n")),
            ("test.mwproj", "format: 'mwproj/0.1'\nchecks:\n  silenced: off\n"));
        var checks = new[] { new FakeCheck("names", CheckSeverity.Warning, _ => []), new FakeCheck("silenced", CheckSeverity.Error, _ => []) };

        var finding = Assert.Single(ModuleChecker.Run(module, [], checks).Findings);

        Assert.Equal(new CheckFinding(ModuleChecker.SuppressCheck, CheckSeverity.Warning, "passages/hall.mws.yaml", 5,
            "Hall suppresses 'nmaes', but there's no such check. Known checks: names, silenced."), finding);
    }

    [Fact]
    public void ASuppressThatIsntAListOfIds_IsAWarning()
    {
        var module = Module(("passages/hall.mws.yaml", Passage("Hall", "suppress: names\n")));

        var finding = Assert.Single(ModuleChecker.Run(module, [], [new FakeCheck("names", CheckSeverity.Warning, _ => [])]).Findings);

        Assert.Equal((ModuleChecker.SuppressCheck, CheckSeverity.Warning, 3), (finding.Check, finding.Severity, finding.Line));
    }

    internal static FakeCheck OneIssueCheck(string id, CheckSeverity defaultSeverity) =>
        new(id, defaultSeverity, _ => [new CheckIssue("passages/start.mws.yaml", 1, $"{id} found something.")]);

    internal static ModuleSource Module(params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = """
                id: 'test.checks'
                title: 'Checks'
                version: '1.0.0'
                """,
            ["_variables.yaml"] = """
                variables:
                  round: 'int'
                """,
            ["en-US.restext"] = "Start_Title=Start\n",
            ["passages/start.mws.yaml"] = Passage("Start"),
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new ModuleSource("test.checks", all.Select(f => new SourceFile(f.Key, f.Value)));
    }

    internal static string Passage(string id, string header = "") => $"""
        format: 'mws/0.6'
        passage_id: '{id}'
        {header}layout: 'narration'
        nodes:
        - type: 'text'
          value: 'restext://Start_Title'
        """;

    /// <summary>A check that reports whatever <paramref name="run"/> returns, and remembers the options it was given.</summary>
    internal sealed class FakeCheck(string id, CheckSeverity defaultSeverity, Func<ModuleCheckContext, IEnumerable<CheckIssue>> run) : IModuleCheck
    {
        public string Id => id;

        public CheckSeverity DefaultSeverity => defaultSeverity;

        public YamlMappingNode? LastOptions { get; private set; }

        public bool Ran { get; private set; }

        public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
        {
            Ran = true;
            LastOptions = options;
            return run(module);
        }
    }
}

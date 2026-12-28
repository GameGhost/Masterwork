using Masterwork.Authoring;
using Masterwork.Authoring.Checks;

namespace Masterwork.Tests;

public sealed class UndeclaredVariableCheckTests
{
    private static readonly IModuleCheck Check = new UndeclaredVariableCheck();

    [Fact]
    public void AnAssignToAnUndeclaredVariable_IsAnError_EvenThoughALetOfThatNameIsInScope()
    {
        var findings = Run(Passage("Start", """
            - type: 'let'
              var: 'count'
              expr: 'round + 1'
            - type: 'assign'
              var: 'count'
              expr: 'count'
            """));

        var finding = Assert.Single(findings);
        Assert.Equal(("undeclared-variable", CheckSeverity.Error, "passages/Start.mws.yaml", 9), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("'count'", finding.Message);
    }

    [Fact]
    public void ALetsEntry_MustNameALetAlreadyInScope()
    {
        var findings = Run(Passage("Start", """
            - type: 'text'
              value: '{chosen} leads.'
              lets:
              - 'chosen'
            - type: 'let'
              var: 'chosen'
              expr: 'townName'
            - type: 'text'
              value: '{chosen} still leads.'
              lets:
              - 'chosen'
            """));

        Assert.Equal(
            [(6, "chosen' in value"), (8, "lets: names 'chosen'")],
            findings.Select(f => (f.Line, Fragment(f.Message, "chosen' in value", "lets: names 'chosen'"))));
    }

    [Fact]
    public void ALetSetInABranch_IsInScopeAfterIt_AndALoopVariableOnlyInsideItsLoop()
    {
        var findings = Run(Passage("Start", """
            - type: 'conditional'
              if: 'round > 1'
              then:
              - type: 'let'
                var: 'leader'
                expr: 'townName'
            - type: 'foreach'
              var: 'player'
              in: 'players'
              do:
              - type: 'text'
                value: '{player} follows {leader}.'
            - type: 'text'
              value: '{player} is done.'
            """, header: "title: '{leader}'\n"));

        var finding = Assert.Single(findings);
        Assert.Equal(19, finding.Line);
        Assert.Contains("'player'", finding.Message);
    }

    [Fact]
    public void ALinksTarget_SeesTheLetsOfItsOnclick_WhichTheRestOfThePassageDoesNot()
    {
        var findings = Run(Passage("Start", """
            - type: 'link'
              label: 'Go'
              target: '${next}'
              onclick:
              - type: 'let'
                var: 'next'
                expr: 'round > 1 ? "End" : "Start"'
            - type: 'text'
              value: '{next}'
            """));

        Assert.Equal(13, Assert.Single(findings).Line);
    }

    [Fact]
    public void ALinksTimelineLabel_SeesTheLetsOfItsOnclick()
    {
        var findings = Run(Passage("Start", """
            - type: 'link'
              label: 'Go'
              target: 'End'
              snapshot: 'To {next}, not {nowhere}'
              onclick:
              - type: 'let'
                var: 'next'
                expr: '"End"'
            """));

        Assert.Contains("'nowhere'", Assert.Single(findings).Message);
    }

    [Fact]
    public void AnUnknownNode_IsNotChecked()
    {
        var findings = Run(Passage("Start", """
            - type: 'unknown'
              original_code: 'List<float> points = new List<float>();'
            """));

        Assert.Empty(findings);
    }

    [Fact]
    public void APlaceholderInFrenchRestext_IsReadInTheScopeOfThePassageUsingIt()
    {
        var findings = Run(
            ("en-US.restext", "Start_001=Welcome to {townName}.\n"),
            ("fr.restext", "Start_001=Bienvenue à {nomVille}.\n"),
            Passage("Start", """
                - type: 'text'
                  value: 'restext://Start_001'
                """));

        var finding = Assert.Single(findings);
        Assert.Equal(("fr.restext", 1), (finding.File, finding.Line));
        Assert.Contains("'nomVille'", finding.Message);
        Assert.Contains("Start_001's fr text", finding.Message);
    }

    [Fact]
    public void APlaceholderInAStringLiteral_IsAReference()
    {
        var findings = Run(Passage("Start", """
            - type: 'assign'
              var: 'townName'
              expr: '"The town of {twonName}"'
            """));

        Assert.Contains("'twonName'", Assert.Single(findings).Message);
    }

    [Fact]
    public void ASaveMetadataValue_MayOnlyNameSessionVariables()
    {
        var findings = Run(("manifest.yaml", """
            id: 'test.checks'
            version: '1.0.0'
            save_metadata:
            - key: 'town'
              value: '{townName}'
            - key: 'generation'
              value:
              - en-US: '{_ProgressRound < 3 ? "Early" : "Late"}'
              - fr: '{generation}'
            """));

        var finding = Assert.Single(findings);
        Assert.Equal(("manifest.yaml", 9), (finding.File, finding.Line));
        Assert.Contains("'generation'", finding.Message);
    }

    [Fact]
    public void ASecondLevelOfFields_IsAFinding()
    {
        var findings = Run(Passage("Start", """
            - type: 'text'
              value: '{townName.first.letter}'
            """));

        Assert.Contains("one level of fields", Assert.Single(findings).Message);
    }

    [Fact]
    public void AnExpressionThatDoesNotParse_IsAFinding()
    {
        var findings = Run(Passage("Start", """
            - type: 'assign'
              var: 'townName'
              expr: 'global:nameA'
            """));

        Assert.Contains("doesn't parse", Assert.Single(findings).Message);
    }

    [Fact]
    public void ASuppressedPassage_ReportsNothing_IncludingInTheRestextItUses()
    {
        var findings = Run(
            ("en-US.restext", "Start_001=Hello {nobody}.\n"),
            Passage("Start", """
                - type: 'text'
                  value: 'restext://Start_001'
                - type: 'assign'
                  var: 'nameA'
                  expr: 'global:nameA'
                """, header: "suppress:\n- undeclared-variable  # unreachable Cradle leftover\n"));

        Assert.Empty(findings);
    }

    [Fact]
    public void ABasePassageAnOverrideReplaces_IsNotChecked()
    {
        var (_, broken) = Passage("Start", "- type: 'text'\n  value: '{nobody}'\n");
        var findings = Run(
            ("passages/Start.mws.yaml", broken),
            ("passages-override/Start.mws.yaml", Passage("Start", "- type: 'text'\n  value: '{round}'\n").Item2));

        Assert.Empty(findings);
    }

    [Fact]
    public void TheCheckIsRegistered_AndOnByDefault()
    {
        var findings = ModuleChecker.Run(Module(Passage("Start", "- type: 'text'\n  value: '{nobody}'\n")), []).Findings;

        Assert.Contains(findings, f => f.Check == UndeclaredVariableCheck.CheckId && f.Severity == CheckSeverity.Error);
    }

    [Fact]
    public void AnAssetPacksRestext_IsFollowed_AndReportedWhereTheModuleReferencesIt()
    {
        var pack = new ModuleSource("test.pack", [
            new SourceFile("manifest.yaml", "id: 'test.pack'\n"),
            new SourceFile("_variables.yaml", "variables:\n  packScore: 'int'\n"),
            new SourceFile("fr.restext", "Pack_Score=Score : {packScore} sur {packMax}\n"),
        ]);
        var module = Module(Passage("Start", "- type: 'text'\n  value: 'restext://Pack_Score'\n"));

        var finding = Assert.Single(ModuleChecker.Run(module, [pack], [Check]).Findings);

        Assert.Equal(("passages/Start.mws.yaml", 6), (finding.File, finding.Line));
        Assert.Contains("'packMax' in Pack_Score's fr text (from test.pack)", finding.Message);
    }

    [Fact]
    public void APopupsContentLets_ReachItsOnclose_ButNotItsLabel_WhateverTheFieldOrder()
    {
        var findings = Run(Passage("Start", """
            - type: 'popup'
              onclose:
              - type: 'assign'
                var: 'townName'
                expr: 'picked'
              content:
              - type: 'let'
                var: 'picked'
                expr: '"Brasov"'
              label: 'Pick {picked}'
            """));

        Assert.Equal(14, Assert.Single(findings).Line);
    }

    [Theory]
    [InlineData("scores[townName]", null)]
    [InlineData("scores[\"north\"].best", null)]
    [InlineData("totals[townName]", "'totals'")]
    [InlineData("scores[place]", "'place'")]
    public void APathInVar_NamesADeclaredVariable_AndUsesOnlyNamesInScopeInItsBrackets(string path, string? undeclared)
    {
        var findings = Run(
            ("_variables.yaml", "variables:\n  townName: 'string'\n  scores: 'record'\n"),
            Passage("Start", $"- type: 'assign'\n  var: '{path}'\n  expr: '1'\n- type: 'input'\n  var: '{path}'\n"));

        Assert.Equal(undeclared is null ? 0 : 2, findings.Count);
        Assert.All(findings, f => Assert.Contains(undeclared!, f.Message));
    }

    [Fact]
    public void ASwitchOrForeachSource_MustBeAName()
    {
        var findings = Run(Passage("Start", """
            - type: 'switch'
              on: 'players[0]'
              default: []
            - type: 'switch'
              on: 'round + 1'
              default: []
            - type: 'foreach'
              var: 'player'
              in: 'players.shuffled()'
              do: []
            """));

        Assert.Equal([6, 9, 13], findings.Select(f => f.Line));
    }

    private static string Fragment(string message, params string[] fragments) => fragments.First(message.Contains);

    private static IReadOnlyList<CheckFinding> Run(params (string Path, string Text)[] files) =>
        ModuleChecker.Run(Module(files), [], [Check]).Findings;

    private static (string, string) Passage(string id, string nodes, string header = "") =>
        ($"passages/{id}.mws.yaml", $"format: 'mws/0.6'\npassage_id: '{id}'\n{header}layout: 'narration'\nnodes:\n{nodes}");

    private static ModuleSource Module(params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = "id: 'test.checks'\ntitle: 'Checks'\nversion: '1.0.0'\n",
            ["_variables.yaml"] = "variables:\n  round: 'int'\n  townName: 'string'\n  players: 'string_array'\n",
            ["en-US.restext"] = "Start_Title=Start\n",
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new ModuleSource("test.checks", all.Select(f => new SourceFile(f.Key, f.Value)));
    }
}

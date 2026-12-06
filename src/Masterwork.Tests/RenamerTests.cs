using Masterwork.Authoring;
using Masterwork.Authoring.Renames;

namespace Masterwork.Tests;

public class RenamerTests
{
    private const string AtowId = "renegade.a_time_of_war";

    [Fact]
    public void Plan_RenamesAVariableInVarAndExpressionFields_KeepingQuotingAndComments()
    {
        var module = Module(AtowId, ("passages/00001-Start.mws.yaml", """
            # ../.source/Atow.cs:12
            ---
            format: 'mws/0.6'
            passage_id: 'round'
            nodes:
            # A hand-written note about the next node.
            - type: 'assign'
              var: 'round'
              expr: "round + 1"
            - type: 'conditional'
              if: 'round >= 3 && rounds.length > 0'
              then:
              - type: 'link'
                label: 'Go'
                target: 'round'
            """));

        var plan = Renamer.Plan(Map("variables:\n  round: roundNumber\n"), [module]);

        Assert.False(plan.Rejected, string.Join("; ", plan.Problems));
        Assert.Equal("""
            # ../.source/Atow.cs:12
            ---
            format: 'mws/0.6'
            passage_id: 'round'
            nodes:
            # A hand-written note about the next node.
            - type: 'assign'
              var: 'roundNumber'
              expr: "roundNumber + 1"
            - type: 'conditional'
              if: 'roundNumber >= 3 && rounds.length > 0'
              then:
              - type: 'link'
                label: 'Go'
                target: 'round'
            """, NewText(plan, "passages/00001-Start.mws.yaml"));
        Assert.Equal(3, plan.VariableReferences);
    }

    [Fact]
    public void Plan_RenamesLetsEntriesLoopsSwitchesAndComputedTargets()
    {
        var module = Module(AtowId, ("passages/a.mws.yaml", """
            passage_id: 'A'
            nodes:
            - type: 'let'
              var: 'chosen'
              expr: '[nameA, nameB].shuffled("A_0")[0]'
            - type: 'text'
              value: 'restext://A_001'
              lets:
              - 'chosen'
            - type: 'foreach'
              var: 'winner'
              in: 'winners'
              do: []
            - type: 'switch'
              on: 'winners.length'
              cases: []
            - type: 'goto'
              target: '${chosen == "" ? "B" : "C"}'
            """));

        var plan = Renamer.Plan(Map("""
            variables:
              chosen: chosenPlayer
              winners: winnerList
              winner: currentWinner
            """), [module]);

        Assert.Equal("""
            passage_id: 'A'
            nodes:
            - type: 'let'
              var: 'chosenPlayer'
              expr: '[nameA, nameB].shuffled("A_0")[0]'
            - type: 'text'
              value: 'restext://A_001'
              lets:
              - 'chosenPlayer'
            - type: 'foreach'
              var: 'currentWinner'
              in: 'winnerList'
              do: []
            - type: 'switch'
              on: 'winnerList.length'
              cases: []
            - type: 'goto'
              target: '${chosenPlayer == "" ? "B" : "C"}'
            """, NewText(plan, "passages/a.mws.yaml"));
    }

    [Fact]
    public void Plan_RenamesPlaceholdersInDisplayTextAndInsideStringLiterals_ButNotIconsFieldsOrFunctions()
    {
        var module = Module(AtowId, ("passages/a.mws.yaml", """
            passage_id: 'A'
            title: '{round == 1 ? "First {round}" : "Later"}'
            nodes:
            - type: 'text'
              value: 'Round {round}: {icon:round} {max(round, 2)} {entry.round} {{ round: round }.round}'
            - type: 'assign'
              var: 'headline'
              expr: '"The {round} \"{round}\""'
            """));

        var plan = Renamer.Plan(Map("variables:\n  round: roundNumber\n"), [module]);

        Assert.Equal("""
            passage_id: 'A'
            title: '{roundNumber == 1 ? "First {roundNumber}" : "Later"}'
            nodes:
            - type: 'text'
              value: 'Round {roundNumber}: {icon:round} {max(roundNumber, 2)} {entry.round} {{ round: roundNumber }.round}'
            - type: 'assign'
              var: 'headline'
              expr: '"The {roundNumber} \"{roundNumber}\""'
            """, NewText(plan, "passages/a.mws.yaml"));
    }

    [Fact]
    public void Plan_RenamesDeclarationsInEveryVariablesFile()
    {
        var module = Module(AtowId,
            ("_variables.yaml", "---\nvariables:\n  round: 'int'   # the round\n  other: 'int'\n"),
            ("variables/template-players.yaml", "# Player onboarding\nvariables:\n  round: { type: 'int', default: 0 }\n"));

        var plan = Renamer.Plan(Map("variables:\n  round: roundNumber\n"), [module]);

        Assert.Equal("---\nvariables:\n  roundNumber: 'int'   # the round\n  other: 'int'\n", NewText(plan, "_variables.yaml"));
        Assert.Equal("# Player onboarding\nvariables:\n  roundNumber: { type: 'int', default: 0 }\n", NewText(plan, "variables/template-players.yaml"));
    }

    [Fact]
    public void Plan_RenamesSaveMetadataValuesAndLabels_ButNoOtherManifestField()
    {
        var manifest = """
            type: 'module'
            id: 'renegade.a_time_of_war'
            title: '{townname}'
            save_metadata:
            - key: 'townname'
              value: '{townname}'
            - key: 'generation'
              label: [{ en-US: 'Gen {generation}' }, { fr: 'Gén. {generation}' }]
              value: '{generation}'
            """;
        var module = new ModuleSource(AtowId, [new SourceFile("manifest.yaml", manifest)]);

        var plan = Renamer.Plan(Map("variables:\n  townname: townName\n  generation: generationNumber\n"), [module]);

        Assert.Equal("""
            type: 'module'
            id: 'renegade.a_time_of_war'
            title: '{townname}'
            save_metadata:
            - key: 'townname'
              value: '{townName}'
            - key: 'generation'
              label: [{ en-US: 'Gen {generationNumber}' }, { fr: 'Gén. {generationNumber}' }]
              value: '{generationNumber}'
            """, NewText(plan, "manifest.yaml"));
    }

    [Fact]
    public void Plan_RenamesPlaceholdersInEveryLocalesRestext_KeepingLineOrder()
    {
        var module = Module(AtowId,
            ("en-US.restext", "# en-US\nB_001=Round {round}.\nA_001=No names\n"),
            ("fr.restext", "# fr\nB_001=Tour {round}.\n# origin: official\nA_001=Pas de noms\n"),
            ("fr.overrides.restext", "C_001={round == 1 ? \"Premier\" : \"Suivant\"}\n"));

        var plan = Renamer.Plan(Map("variables:\n  round: roundNumber\n"), [module]);

        Assert.Equal("# en-US\nB_001=Round {roundNumber}.\nA_001=No names\n", NewText(plan, "en-US.restext"));
        Assert.Equal("# fr\nB_001=Tour {roundNumber}.\n# origin: official\nA_001=Pas de noms\n", NewText(plan, "fr.restext"));
        Assert.Equal("C_001={roundNumber == 1 ? \"Premier\" : \"Suivant\"}\n", NewText(plan, "fr.overrides.restext"));
    }

    [Fact]
    public void Plan_KeepsDoubleQuotedEscapesAndBlockScalars()
    {
        var module = Module(AtowId, ("passages/a.mws.yaml", """
            passage_id: 'A'
            nodes:
            - type: 'text'
              value: "Café \"{round}\" and {round}"
            - type: 'text'
              value: |
                First line {round}
                Second {round}
            - type: 'assign'
              var: 'note'
              expr: '"It''s {round}"'
            """));

        var plan = Renamer.Plan(Map("variables:\n  round: r\n"), [module]);

        Assert.Equal("""
            passage_id: 'A'
            nodes:
            - type: 'text'
              value: "Café \"{r}\" and {r}"
            - type: 'text'
              value: |
                First line {r}
                Second {r}
            - type: 'assign'
              var: 'note'
              expr: '"It''s {r}"'
            """, NewText(plan, "passages/a.mws.yaml"));
    }

    [Fact]
    public void Plan_RekeysEveryReferenceAndEveryLocale_AsWholeTokensOnly()
    {
        var module = Module(AtowId,
            ("passages/a.mws.yaml", """
                passage_id: 'A'
                # ../en-US.restext:2 | "Turn to…"
                title: 'restext://TakeSides_004'
                nodes:
                - type: 'assign'
                  var: 'side'
                  expr: '"restext://TakeSides_004"'
                - type: 'text'
                  value: 'restext://TakeSides_0040'
                """),
            ("en-US.restext", "# keys\nTakeSides_004=Turn to…\nTakeSides_0040=Other\n"),
            ("fr.restext", "TakeSides_004=Tournez…\nTakeSides_0040=Autre\n"),
            ("en-US.overrides.restext", "TakeSides_004=Turn now…\n"));

        var plan = Renamer.Plan(Map("keys:\n  TakeSides_004: TakeSides_Directive_01\n"), [module]);

        Assert.Contains("title: 'restext://TakeSides_Directive_01'", NewText(plan, "passages/a.mws.yaml"));
        Assert.Contains("expr: '\"restext://TakeSides_Directive_01\"'", NewText(plan, "passages/a.mws.yaml"));
        Assert.Contains("value: 'restext://TakeSides_0040'", NewText(plan, "passages/a.mws.yaml"));
        Assert.Equal("# keys\nTakeSides_Directive_01=Turn to…\nTakeSides_0040=Other\n", NewText(plan, "en-US.restext"));
        Assert.Equal("TakeSides_Directive_01=Tournez…\nTakeSides_0040=Autre\n", NewText(plan, "fr.restext"));
        Assert.Equal("TakeSides_Directive_01=Turn now…\n", NewText(plan, "en-US.overrides.restext"));
        Assert.Equal(5, plan.KeyReferences);
    }

    [Fact]
    public void Plan_RekeysAndRenamesTheSourceDraftsAndCommonRestext_ButLeavesHistoryAlone()
    {
        var report = "| TakeSides_004 | {round} |\n";
        var module = Module(AtowId,
            (".source/drafts.fr.json", """
                {
                  "origin": "unity",
                  "description": "TakeSides_004 {round}",
                  "strings": {
                    "TakeSides_004": "Tour \"{round}\" {round}"
                  }
                }
                """),
            (".source/en-US.common.restext", "TakeSides_004=Round {round}\n"),
            (".source/_translate-report.fr.md", report),
            (".source/Atow.cs", "int round; // TakeSides_004\n"));

        var plan = Renamer.Plan(Map("keys:\n  TakeSides_004: TakeSides_Directive_01\nvariables:\n  round: roundNumber\n"), [module]);

        Assert.Equal("""
            {
              "origin": "unity",
              "description": "TakeSides_Directive_01 {round}",
              "strings": {
                "TakeSides_Directive_01": "Tour \"{roundNumber}\" {roundNumber}"
              }
            }
            """, NewText(plan, ".source/drafts.fr.json"));
        Assert.Equal("TakeSides_Directive_01=Round {roundNumber}\n", NewText(plan, ".source/en-US.common.restext"));
        Assert.Equal(report, NewText(plan, ".source/_translate-report.fr.md"));
        Assert.Equal("int round; // TakeSides_004\n", NewText(plan, ".source/Atow.cs"));
    }

    [Fact]
    public void Plan_RewritesGeneratedPreviews_AndListsHandWrittenCommentsThatMentionAnOldName()
    {
        var module = Module(AtowId,
            ("passages/a.mws.yaml", """
                passage_id: 'A'
                nodes:
                # ../en-US.restext:2 | "**{round}** is the cur..."
                - type: 'text'
                  value: 'restext://A_001'
                # Advance the round counter here.
                - type: 'assign'
                  var: 'round'
                  expr: 'round + 1'  # roundabout, not a mention
                """),
            ("en-US.restext", "# The round starts here.\nA_001=**{round}** is the current round.\n"));

        var plan = Renamer.Plan(Map("variables:\n  round: roundNumber\n"), [module]);

        Assert.Contains("# ../en-US.restext:2 | \"**{roundNumber}** is the cur...\"", NewText(plan, "passages/a.mws.yaml"));
        Assert.Contains("# Advance the round counter here.", NewText(plan, "passages/a.mws.yaml"));
        Assert.Equal(
            [
                ("en-US.restext", 1, "# The round starts here."),
                ("passages/a.mws.yaml", 6, "# Advance the round counter here."),
            ],
            plan.CommentMentions.Select(m => (m.Where.Path, m.Where.Line, m.Comment)).OrderBy(m => m.Path, StringComparer.Ordinal));
    }

    [Fact]
    public void Plan_LeavesAnExpressionTheEngineCantParseAlone_AndReportsIt()
    {
        var text = """
            passage_id: 'A'
            nodes:
            - type: 'assign'
              var: 'nameA'
              expr: 'global:nameA'
            - type: 'text'
              value: 'Hello {nameA}'
            """;
        var module = Module(AtowId, ("passages/a.mws.yaml", text));

        var plan = Renamer.Plan(Map("variables:\n  nameA: playerNameA\n"), [module]);

        Assert.Equal(text.Replace("var: 'nameA'", "var: 'playerNameA'").Replace("{nameA}", "{playerNameA}"), NewText(plan, "passages/a.mws.yaml"));
        var unparsed = Assert.Single(plan.Unparsed);
        Assert.Equal(("passages/a.mws.yaml", 5, "global:nameA"), (unparsed.Where.Path, unparsed.Where.Line, unparsed.Text));
    }

    private const string TcodId = "renegade.cost_of_disease";

    private static ModuleSource UsingVariables(string id, params string[] names) =>
        Module(id, ("_variables.yaml", "variables:\n" + string.Concat(names.Select(n => $"  {n}: 'int'\n"))));

    [Fact]
    public void Plan_GivesAPerModuleVariableItsOwnNameInEachModule()
    {
        var map = Map($"""
            variables:
              counter:
                {AtowId}: blameVoteCount   # the blame-game vote
                {TcodId}: leftoverCount
            """);

        var plan = Renamer.Plan(map, [UsingVariables(AtowId, "counter"), UsingVariables(TcodId, "counter")]);

        Assert.False(plan.Rejected, string.Join("; ", plan.Problems));
        Assert.Equal("variables:\n  blameVoteCount: 'int'\n", NewText(plan, "_variables.yaml", AtowId));
        Assert.Equal("variables:\n  leftoverCount: 'int'\n", NewText(plan, "_variables.yaml", TcodId));
    }

    [Theory]
    [InlineData("keys:\n  A_001: New\n  B_001: New\n", "'A_001', 'B_001' all become 'New'")]
    [InlineData("variables:\n  a: x\n  b: x\n", "'a', 'b' all become 'x'")]
    [InlineData("variables:\n  a:\n    renegade.a_time_of_war: x\n  b:\n    renegade.a_time_of_war: x\n", "'a', 'b' all become 'x'")]
    [InlineData("variables:\n  a: x\n  b:\n    renegade.a_time_of_war: x\n", "'a' and 'b' (in renegade.a_time_of_war) both become 'x'")]
    [InlineData("variables:\n  a: b\n", "'a' becomes 'b', which renegade.a_time_of_war already uses")]
    [InlineData("variables:\n  _ProgressRound: progressRound\n", "'_ProgressRound' starts with '_'")]
    [InlineData("variables:\n  _rnd_A_0: chosen\n", "must keep its '_rnd_' prefix")]
    [InlineData("keys:\n  A_001: B_001\n", "'A_001' becomes 'B_001', which renegade.a_time_of_war already has")]
    [InlineData("variables:\n  a:\n    renegade.cost_of_disease: x\n", "'a' has per-module names but none for renegade.a_time_of_war")]
    [InlineData("keys:\n  b: B_Title\n", "Key 'b' is also a variable name in renegade.a_time_of_war")]
    public void Plan_RejectsAMapThatBreaksARule_AndChangesNothing(string mapYaml, string problem)
    {
        var module = Module(AtowId,
            ("_variables.yaml", "variables:\n  a: 'int'\n  b: 'int'\n  _ProgressRound: 'int'\n"),
            ("passages/a.mws.yaml", "passage_id: 'A'\nnodes:\n- type: 'let'\n  var: '_rnd_A_0'\n  expr: 'a + b'\n"),
            ("en-US.restext", "A_001=a\nB_001=b\n"));

        var plan = Renamer.Plan(Map(mapYaml), [module]);

        Assert.True(plan.Rejected);
        Assert.Contains(plan.Problems, p => p.Contains(problem, StringComparison.Ordinal));
        Assert.Empty(plan.Changes);
        Assert.Same(module, Assert.Single(plan.Result));
    }

    [Fact]
    public void Plan_AllowsSwapsAGeneratedLetKeepingItsPrefix_AndANameMatchingAPassageId()
    {
        var module = Module(AtowId,
            ("_variables.yaml", "variables:\n  a: 'int'\n  b: 'int'\n"),
            ("passages/a.mws.yaml", "passage_id: 'tracker'\nnodes:\n- type: 'let'\n  var: '_rnd_A_0'\n  expr: 'a + b'\n"));

        var plan = Renamer.Plan(Map("variables:\n  a: b\n  b: a\n  _rnd_A_0: _rnd_TakeSides_Start\n  a_unused: tracker\n"), [module]);

        Assert.False(plan.Rejected, string.Join("; ", plan.Problems));
        Assert.Equal("passage_id: 'tracker'\nnodes:\n- type: 'let'\n  var: '_rnd_TakeSides_Start'\n  expr: 'b + a'\n", NewText(plan, "passages/a.mws.yaml"));
    }

    [Fact]
    public void Inverse_ReadsTheMapBackwards_PerModuleEntriesIncluded()
    {
        var map = Map($"""
            keys:
              A_001: A_Title
            variables:
              round: roundNumber
              counter:
                {AtowId}: blameVoteCount
                {TcodId}: leftoverCount
            """);

        var inverse = map.Inverse();

        Assert.Equal("A_001", inverse.Keys["A_Title"]);
        Assert.Equal("round", inverse.VariablesFor(AtowId)["roundNumber"]);
        Assert.Equal("counter", inverse.VariablesFor(AtowId)["blameVoteCount"]);
        Assert.Equal("counter", inverse.VariablesFor(TcodId)["leftoverCount"]);
        Assert.False(inverse.VariablesFor(TcodId).ContainsKey("blameVoteCount"));
    }

    [Theory]
    [InlineData("- a\n- b\n")]
    [InlineData("renames:\n  a: b\n")]
    [InlineData("keys:\n  A_001: [B_001]\n")]
    [InlineData("variables:\n  a: 'not a name'\n")]
    [InlineData("variables:\n  a: b\n  a: c\n")]
    public void Parse_RefusesAFileThatIsntShapedLikeAMap(string yaml)
    {
        Assert.Throws<RenameMapFormatException>(() => RenameMap.Parse(yaml, "bad.yaml"));
    }

    internal static RenameMap Map(string yaml) => RenameMap.Parse(yaml, "test.yaml");

    internal static ModuleSource Module(string id, params (string Path, string Text)[] files) =>
        new(id, [new SourceFile("manifest.yaml", $"type: 'module'\nid: '{id}'\n"), .. files.Select(f => new SourceFile(f.Path, f.Text))]);

    internal static string NewText(RenamePlan plan, string path, string moduleId = AtowId) =>
        plan.Result.Single(m => m.Id == moduleId).Files[path].Text;
}

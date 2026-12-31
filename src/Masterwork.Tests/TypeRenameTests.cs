using Masterwork.Authoring;
using Masterwork.Authoring.Renames;
using Masterwork.Authoring.Traces;
using static Masterwork.Tests.RenamerTests;

namespace Masterwork.Tests;

/// <summary>Renaming declared types, their fields, and variables that hold them.</summary>
public class TypeRenameTests
{
    private const string Id = "test.village";

    private const string Variables = """
        types:
          season:
            values: ['spring', 'autumn']
          villager:
            fields:
              name: 'string'
              born: { type: 'season' }
              sheep: 'int'
          field:
            fields:
              name: 'string'
        variables:
          elder: 'villager'
          villagers: { type: 'array', itemType: 'villager' }
          meadow: 'field'
          harvest: { type: 'map', keyType: 'season', itemType: 'int' }
          best: { type: 'map', keyType: 'season', itemType: 'villager' }
          now: 'season'
          settings: 'record'
        """;

    private const string Passage = """
        format: 'mws/0.6'
        passage_id: 'Start'
        layout: 'narration'
        nodes:
        - type: 'assign'
          var: 'harvest[elder.born]'
          expr: 'harvest["spring"] + elder.sheep'
        - type: 'assign'
          var: 'best[now].name'
          expr: 'meadow.name + settings.name'
        - type: 'let'
          var: 'other'
          expr: '{ name: "Ana", born: "spring", sheep: 2 }'
        - type: 'assign'
          var: 'villagers'
          expr: '[..villagers, other, { name: "name", born: "", sheep: villagers.countif("sheep: >1") }].toSorted("asc", "name")'
        - type: 'foreach'
          var: 'villager'
          in: 'villagers'
          do:
          - type: 'text'
            value: 'restext://Start_Villager'
        - type: 'switch'
          on: 'elder'
          cases:
          - match: 'sheep: 0'
            do: []
        # ../en-US.restext:2 | "{villager.name} of {meadow.name}, bor…"
        - type: 'text'
          value: 'restext://Start_Villager'
        """;

    private const string English = "Start_Title=Start\nStart_Villager={villager.name} of {meadow.name}, born in {villager.born}\nStart_Unused={elder.name}\n";

    private static ModuleSource Village(params (string Path, string Text)[] replaced)
    {
        var files = new Dictionary<string, string>
        {
            ["_variables.yaml"] = Variables,
            ["passages/Start.mws.yaml"] = Passage,
            ["en-US.restext"] = English,
            ["fr.restext"] = "Start_Title=Début\nStart_Villager={meadow.name} : {villager.name}\nStart_Unused={elder.name}\n",
            [".source/drafts.fr.json"] = """{ "strings": { "Start_Villager": "{villager.name}" } }""",
        };
        foreach (var (path, text) in replaced)
        {
            files[path] = text;
        }

        return Module(Id, [.. files.Select(f => (f.Key, f.Value))]);
    }

    [Fact]
    public void AField_IsRenamedWhereverItsTypeIsRead_AndNowhereElse()
    {
        var plan = Apply("fields:\n  villager.name: fullName\n", Village());

        Assert.Equal(Variables.Replace("      name: 'string'\n      born", "      fullName: 'string'\n      born"), NewText(plan, "_variables.yaml", Id));
        Assert.Equal(
            Passage
                .Replace("best[now].name", "best[now].fullName")
                .Replace("{ name: \"Ana\"", "{ fullName: \"Ana\"")
                .Replace("{ name: \"name\"", "{ fullName: \"name\"")
                .Replace("\"asc\", \"name\"", "\"asc\", \"fullName\"")
                .Replace("| \"{villager.name}", "| \"{villager.fullName}"),
            NewText(plan, "passages/Start.mws.yaml", Id));
        Assert.Equal(English.Replace("villager.name", "villager.fullName").Replace("elder.name", "elder.fullName"), NewText(plan, "en-US.restext", Id));
        Assert.Contains("Start_Villager={meadow.name} : {villager.fullName}", NewText(plan, "fr.restext", Id));
        Assert.Contains("{villager.fullName}", NewText(plan, ".source/drafts.fr.json", Id));

        // Which type settings.name reads isn't known, so a person has to look at it.
        var unknown = Assert.Single(plan.Unparsed);
        Assert.Equal(("name", 10), (unknown.Text, unknown.Where.Line));
    }

    [Fact]
    public void AFieldInAPattern_IsRenamed()
    {
        var plan = Apply("fields:\n  villager.sheep: flockSize\n  villager.born: birthSeason\n", Village());
        var passage = NewText(plan, "passages/Start.mws.yaml", Id);

        Assert.Contains("countif(\"flockSize: >1\")", passage);
        Assert.Contains("match: 'flockSize: 0'", passage);
        Assert.Contains("var: 'harvest[elder.birthSeason]'", passage);
    }

    [Fact]
    public void AMapVariable_IsRenamedInPaths()
    {
        var plan = Apply("variables:\n  harvest: yieldBySeason\n  now: currentSeason\n", Village());
        var passage = NewText(plan, "passages/Start.mws.yaml", Id);

        Assert.Contains("var: 'yieldBySeason[elder.born]'", passage);
        Assert.Contains("expr: 'yieldBySeason[\"spring\"] + elder.sheep'", passage);
        Assert.Contains("var: 'best[currentSeason].name'", passage);
    }

    [Fact]
    public void AType_IsRenamedWhereItIsDeclaredAndUsed_ButNotAVariableOfItsName()
    {
        var plan = Apply("types:\n  villager: person\n  season: timeOfYear\nfields:\n  villager.name: fullName\n", Village());
        var variables = NewText(plan, "_variables.yaml", Id);

        Assert.Equal((2 + 4 + 3, 0), (plan.TypeReferences, plan.VariableReferences));
        Assert.Contains("  person:\n    fields:\n      fullName: 'string'\n      born: { type: 'timeOfYear' }", variables);
        Assert.Contains("keyType: 'timeOfYear', itemType: 'person'", variables);
        Assert.Contains("  elder: 'person'", variables);
        Assert.Contains("var: 'villager'", NewText(plan, "passages/Start.mws.yaml", Id));
    }

    [Theory]
    [InlineData("types:\n  villager: field\n", "'villager' becomes 'field', which test.village already has")]
    [InlineData("types:\n  villager: string\n", "'string' is a built-in type")]
    [InlineData("types:\n  villager: a\n  field: a\n", "all become 'a'")]
    [InlineData("fields:\n  villager.name: sheep\n", "'villager.name' becomes 'sheep', which 'villager' already has")]
    [InlineData("fields:\n  villager.name: a\n  villager.sheep: a\n", "all become 'a'")]
    public void AMapThatWouldMergeNames_IsRejected(string map, string problem)
    {
        var plan = Renamer.Plan(Map(map), [Village()]);

        Assert.Contains(problem, Assert.Single(plan.Problems));
    }

    [Fact]
    public void APlaceThatReadsFieldsOfTwoTypes_IsRejectedUnlessBothGetTheSameName()
    {
        var module = Village(("passages/Start.mws.yaml", """
            passage_id: 'Start'
            nodes:
            - type: 'text'
              value: '{(now == "spring" ? elder : meadow).name}'
            """));

        Assert.Contains("which the map gives different names", Assert.Single(Renamer.Plan(Map("fields:\n  villager.name: fullName\n"), [module]).Problems));
        Assert.Contains(").label}", NewText(Apply("fields:\n  villager.name: label\n  field.name: label\n", module), "passages/Start.mws.yaml", Id));
    }

    [Fact]
    public void ARecordLiteralComparedWithARecord_IsRenamed_AndSoIsAnAssetPacksTypeInTheModuleUsingIt()
    {
        var pack = Module("test.pack", ("_variables.yaml", "types:\n  villager:\n    fields:\n      name: 'string'\nvariables:\n  elder: 'villager'\n"));
        var module = new ModuleSource(Id, [
            new SourceFile("manifest.yaml", $"id: '{Id}'\ntitle: 'Village'\nversion: '1.0.0'\ndependencies:\n- id: 'test.pack'\n  version: '1.0.0'\n"),
            new SourceFile("passages/Start.mws.yaml", "passage_id: 'Start'\nnodes:\n- type: 'conditional'\n  if: 'elder == { name: \"Ana\" }'\n  then: []\n"),
        ]);
        var map = Map("fields:\n  villager.name: fullName\n");

        var plan = Renamer.Plan(map, [module, pack]);

        Assert.Empty(plan.Problems);
        Assert.Empty(RenameVerifier.Verify(map, [module, pack], plan.Result).Failures);
        Assert.Contains("elder == { fullName: \"Ana\" }", NewText(plan, "passages/Start.mws.yaml", Id));
        Assert.Contains("      fullName: 'string'", NewText(plan, "_variables.yaml", "test.pack"));
    }

    [Fact]
    public void ARecordLiteralReadAlongsideADeclaredRecord_IsRenamedWithIt()
    {
        var plan = Apply("fields:\n  villager.name: fullName\n", Village(("passages/Start.mws.yaml", """
            passage_id: 'Start'
            nodes:
            - type: 'let'
              var: 'guest'
              expr: '{ name: "Ana", born: "", sheep: 0 }'
            - type: 'let'
              var: 'mix'
              expr: 'now == "" ? guest : { name: "Bob", born: "", sheep: 0 }'
            - type: 'text'
              value: '{mix.name}'
            - type: 'foreach'
              var: 'each'
              in: 'villagers'
              do:
              - type: 'let'
                var: 'guest'
                expr: 'now == "" ? each : guest'
              - type: 'text'
                value: '{guest.name}'
            """)));
        var passage = NewText(plan, "passages/Start.mws.yaml", Id);

        Assert.DoesNotContain("name:", passage);
        Assert.DoesNotContain(".name}", passage);
    }

    [Fact]
    public void AFieldInAComputedPattern_IsRenamed_OrListedWhenItsTextIsElsewhere()
    {
        var plan = Apply("fields:\n  villager.sheep: flock\n", Village(("passages/Start.mws.yaml", """
            passage_id: 'Start'
            nodes:
            - type: 'let'
              var: 'pattern'
              expr: '"sheep: >1"'
            - type: 'text'
              value: '{villagers.countif("sheep: >" + elder.sheep + "")} {villagers.countif(now == "" ? "sheep: >2" : "sheep: >3")} {villagers.toSorted("asc", now == "" ? "sheep" : "name")[0].name}'
            - type: 'text'
              value: '{villagers.countif(pattern)}'
            """)));

        Assert.Contains(
            """{villagers.countif("flock: >" + elder.flock + "")} {villagers.countif(now == "" ? "flock: >2" : "flock: >3")} {villagers.toSorted("asc", now == "" ? "flock" : "name")[0].name}""",
            NewText(plan, "passages/Start.mws.yaml", Id));
        var listed = Assert.Single(plan.Unparsed);
        Assert.Equal(("sheep", 9), (listed.Text, listed.Where.Line));
    }

    [Fact]
    public void AKeyNamedLikeAField_IsRejected() =>
        Assert.Contains("also a type or field name", Assert.Single(Renamer.Plan(Map("keys:\n  sheep: Animal_Sheep\n"), [Village()]).Problems));

    [Fact]
    public void AMapWithTypes_NeedsValidDeclarations()
    {
        var plan = Renamer.Plan(Map("fields:\n  villager.name: fullName\n"), [Village(("_variables.yaml", "variables:\n  elder: 'nobody'\n"))]);

        Assert.Contains("invalid declaration", Assert.Single(plan.Problems));
    }

    [Theory]
    [InlineData("passages/Start.mws.yaml", "best[now].fullName", "best[now].name")]
    [InlineData("passages/Start.mws.yaml", "meadow.name", "meadow.fullName")]
    [InlineData("fr.restext", "{villager.fullName}", "{villager.name}")]
    [InlineData("_variables.yaml", "      fullName: 'string'\n      born", "      name: 'string'\n      born")]
    public void Verify_CatchesAFieldThatWasMissedOrWronglyRenamed(string path, string right, string wrong)
    {
        var map = Map("fields:\n  villager.name: fullName\n");
        var before = Village();
        var after = Renamer.Plan(map, [before]).Result[0];
        Assert.Contains(right, after.Files[path].Text);
        after = after.WithFiles([after.Files[path] with { Text = after.Files[path].Text.Replace(right, wrong) }]);

        Assert.Contains(RenameVerifier.Verify(map, [before], [after]).Failures, f => f.Check is RenameVerifier.FieldUse or RenameVerifier.SameTree);
    }

    [Fact]
    public void Inverse_ReadsTypesAndFieldsBackwards()
    {
        var map = Map("types:\n  villager: person\nfields:\n  villager.name: fullName\n  field.name: label\n");
        var before = Village();
        var after = Renamer.Plan(map, [before]).Result;

        var back = Renamer.Plan(map.Inverse(), after);

        Assert.Empty(back.Problems);
        Assert.Equal(before.Files.Values, back.Result[0].Files.Values);
    }

    [Theory]
    [InlineData("fields:\n  name: fullName\n")]
    [InlineData("fields:\n  villager.name.first: fullName\n")]
    [InlineData("types:\n  villager: [person]\n")]
    public void Parse_RefusesAMalformedTypeOrFieldEntry(string yaml) =>
        Assert.Throws<RenameMapFormatException>(() => RenameMap.Parse(yaml, "bad.yaml"));

    [Fact]
    public void ATrace_ReplaysThroughARenameOfTypesAndFields()
    {
        var before = TraceReplayTests.Fixture(
            ("_variables.yaml", Variables + "\n  round: 'int'\n  townname: 'string'\n  luck: 'int'\n"),
            ("passages/market.mws.yaml", """
                format: 'mws/0.6'
                passage_id: 'Market'
                layout: 'narration'
                nodes:
                - type: 'input'
                  label: 'Elder'
                  var: 'elder.name'
                - type: 'assign'
                  var: 'best["spring"]'
                  expr: '{ name: townname, born: "autumn", sheep: luck }'
                - type: 'text'
                  value: '{settings.name}'
                - type: 'link'
                  label: 'Back'
                  target: '${elder.name == "" ? "Start" : "Hall"}'
                """));
        var options = new TraceOptions { Walks = 6, MaxSteps = 12 };
        var trace = new StringWriter();
        TraceRecorder.Record(PlayableModule.FromSource(before, []), null, options, trace);
        var map = Map("types:\n  villager: person\nfields:\n  villager.name: fullName\n  villager.sheep: flockSize\n");
        var after = PlayableModule.FromSource(Apply("types:\n  villager: person\nfields:\n  villager.name: fullName\n  villager.sheep: flockSize\n", before).Result[0], []);

        var report = TraceReplayer.Replay(new StringReader(trace.ToString()), after, NameTranslation.BackThrough([map], before.Id));

        Assert.True(report.Passed, string.Join("\n", report.Differences.Select(d => d.ToString())));
        Assert.False(TraceReplayer.Replay(new StringReader(trace.ToString()), after, NameTranslation.None).Passed);
    }

    // A plan that applies and verifies.
    private static RenamePlan Apply(string yaml, ModuleSource module)
    {
        var map = Map(yaml);
        var plan = Renamer.Plan(map, [module]);
        Assert.Empty(plan.Problems);
        Assert.Empty(RenameVerifier.Verify(map, [module], plan.Result).Failures);
        return plan;
    }
}

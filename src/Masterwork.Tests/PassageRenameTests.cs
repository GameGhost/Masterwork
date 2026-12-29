using Masterwork.Authoring;
using Masterwork.Authoring.Renames;
using static Masterwork.Tests.RenamerTests;

namespace Masterwork.Tests;

/// <summary>Rename maps that rename passages, or delete passages, keys and variables.</summary>
public class PassageRenameTests
{
    private const string Id = "test.town";

    // Hospital2 is reached by name, through a variable and from a layout; "Extra Code" isn't reached at all.
    private static ModuleSource Town(params (string Path, string Text)[] replaced)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = $"type: 'module'\nid: '{Id}'\nentry: 'Hospital2'\n",
            ["_variables.yaml"] = """
                variables:
                  Fever_next: 'string'
                  # Which way the doctor went.
                  spare: { type: 'string',
                    default: 'x' }
                  round: 'int'
                """,
            ["passages/00001-Hospital2.mws.yaml"] = """
                passage_id: 'Hospital2'
                check_progress: 'Fever'
                nodes:
                - type: 'link'
                  label: 'restext://Hospital2_Title'
                  target: 'Fever' # ./00002-Fever.mws.yaml
                """,
            ["passages/00002-Fever.mws.yaml"] = """
                passage_id: 'Fever'
                nodes:
                - type: 'assign'
                  var: 'Fever_next'
                  expr: 'round > 1 ? "Hospital2" : "Fever"'
                - type: 'assign'
                  var: 'round'
                  expr: 'rand_between(1, 2, "Hospital2")'
                - type: 'switch'
                  on: 'Fever_next'
                  cases:
                  - match: ['Hospital2', 'other']
                    nodes:
                    # Hospital2 comes back every round.
                    - type: 'include_passage'
                      target: 'Hospital2'
                - type: 'text'
                  value: 'Hospital2'
                - type: 'goto'
                  target: '${round > 1 ? "Hospital2" : Fever_next}'
                """,
            ["passages/00003-Extra_Code.mws.yaml"] = """
                passage_id: 'Extra Code'
                suppress: ['fragment-join']
                nodes:
                - type: 'text'
                  value: 'restext://Extra_Text'
                - type: 'text'
                  value: '{spare}'
                - type: 'link'
                  label: 'Again'
                  target: 'Extra Code'
                """,
            ["en-US.restext"] = "# Strings\nHospital2_Title=Hospital {round}\n# origin: agent\nExtra_Text=See {spare}\nFever_Text={Fever_next == \"Hospital2\" ? \"in\" : \"out\"}\n",
            ["fr.restext"] = "# origin: official\nHospital2_Title=Hôpital {round}\n# origin: agent\nExtra_Text=Voir {spare}\nFever_Text={Fever_next == \"Hospital2\" ? \"dedans\" : \"dehors\"}\n",
        };
        foreach (var (path, text) in replaced)
        {
            files[path] = text;
        }

        return new ModuleSource(Id, files.Select(f => new SourceFile(f.Key, f.Value)));
    }

    private static ModuleSource Apply(string mapYaml, ModuleSource module, out RenamePlan plan)
    {
        var map = Map(mapYaml);
        plan = Renamer.Plan(map, [module]);
        Assert.False(plan.Rejected, string.Join("\n", plan.Problems));
        Assert.Empty(RenameVerifier.Verify(map, [module], plan.Result).Failures);
        return plan.Result.Single();
    }

    private static void AssertRejected(string mapYaml, ModuleSource module, params string[] problems)
    {
        var plan = Renamer.Plan(Map(mapYaml), [module]);
        Assert.Same(module, Assert.Single(plan.Result));
        Assert.Equal(problems, plan.Problems);
    }

    [Fact]
    public void Plan_RenamesAPassageWhereverItIsNamed_WithItsFileAndThePointersToIt()
    {
        var renamed = Apply("passages:\n  Hospital2: Gen2_Hospital_R2_Hub\n  Fever: Gen1_Fever_R1_Hub\n", Town(), out _);

        Assert.Contains("entry: 'Gen2_Hospital_R2_Hub'", renamed.Files["manifest.yaml"].Text);
        Assert.Equal("""
            passage_id: 'Gen2_Hospital_R2_Hub'
            check_progress: 'Gen1_Fever_R1_Hub'
            nodes:
            - type: 'link'
              label: 'restext://Hospital2_Title'
              target: 'Gen1_Fever_R1_Hub' # ./Gen1_Fever_R1_Hub.mws.yaml
            """, renamed.Files["passages/Gen2_Hospital_R2_Hub.mws.yaml"].Text);
        var fever = renamed.Files["passages/Gen1_Fever_R1_Hub.mws.yaml"].Text;
        Assert.Contains("expr: 'round > 1 ? \"Gen2_Hospital_R2_Hub\" : \"Gen1_Fever_R1_Hub\"'", fever);
        Assert.Contains("- match: ['Gen2_Hospital_R2_Hub', 'other']", fever);
        Assert.Contains("  target: 'Gen2_Hospital_R2_Hub'", fever);
        Assert.Contains("target: '${round > 1 ? \"Gen2_Hospital_R2_Hub\" : Fever_next}'", fever);
        Assert.Contains("{Fever_next == \"Gen2_Hospital_R2_Hub\" ? \"dedans\"", renamed.Files["fr.restext"].Text);
        Assert.DoesNotContain(renamed.Files.Keys, p => p.Contains("0000", StringComparison.Ordinal) && !p.Contains("Extra", StringComparison.Ordinal));
        // Display text and a random draw's seed key stay as they are, and so do variables and keys named after a passage.
        Assert.Contains("value: 'Hospital2'", fever);
        Assert.Contains("rand_between(1, 2, \"Hospital2\")", fever);
        Assert.Contains("var: 'Fever_next'", fever);
    }

    [Fact]
    public void Plan_ListsEveryTextRenamedOutsideATarget_AndCommentsThatMentionAnOldId()
    {
        Apply("passages:\n  Hospital2: Gen2_Hospital_R2_Hub\n", Town(), out var plan);

        Assert.Equal(["en-US.restext:5", "fr.restext:5", "passages/00002-Fever.mws.yaml:5", "passages/00002-Fever.mws.yaml:12"],
            plan.PassageWords.Select(w => $"{w.Where.Path}:{w.Where.Line}"));
        Assert.All(plan.PassageWords, w => Assert.Equal(("Hospital2", "Gen2_Hospital_R2_Hub"), (w.Name, w.NewName)));
        Assert.Equal(("Hospital2", "# Hospital2 comes back every round."), Assert.Single(plan.CommentMentions.Select(m => (m.Name, m.Comment))));
    }

    [Fact]
    public void Plan_RenamesInputOptionsDefaultsTestsAndAllowedLiterals()
    {
        var module = Town(
            ("variables/more.yaml", "variables:\n  goal: { type: 'string', default: 'Hospital2' }\n  goals: { type: 'array', itemType: 'string', default: ['Hospital2'] }\n"),
            ("passages/ask.mws.yaml", "passage_id: 'Ask'\nnodes:\n- type: 'input'\n  var: 'goal'\n  options:\n  - value: 'Hospital2'\n    label: 'Hospital2'\n"),
            ("town.mwproj", "format: 'mwproj/0.1'\nchecks:\n  compare-by-key:\n    options:\n      literals:\n      - 'Hospital2'\n"),
            ("tests/town.mwtest.yaml", "format: 'mwtest/0.1'\ntests:\n- name: 'Hospital2'\n  start: Hospital2\n  vars: { goal: 'Hospital2', target: 'x' }\n  steps:\n  - follow: { key: K, target: 'Hospital2' }\n  - expect: { passage: Hospital2 }\n"));

        var renamed = Apply("passages:\n  Hospital2: Hub\n", module, out _);

        Assert.Contains("default: 'Hub'", renamed.Files["variables/more.yaml"].Text);
        Assert.Contains("default: ['Hub']", renamed.Files["variables/more.yaml"].Text);
        Assert.Contains("- value: 'Hub'\n    label: 'Hospital2'", renamed.Files["passages/ask.mws.yaml"].Text);
        Assert.Contains("- 'Hub'", renamed.Files["town.mwproj"].Text);
        Assert.Equal(
            "format: 'mwtest/0.1'\ntests:\n- name: 'Hospital2'\n  start: Hub\n  vars: { goal: 'Hub', target: 'x' }\n  steps:\n  - follow: { key: K, target: 'Hub' }\n  - expect: { passage: Hub }\n",
            renamed.Files["tests/town.mwtest.yaml"].Text);
    }

    [Fact]
    public void Plan_RenamesACaptureListsPassages_AndCountsItsVariablesAsUses()
    {
        var module = Town(("town.mwcaptures.yaml", "format: 'mwcaptures/0.1'\ncaptures:\n- name: 'Hospital2'\n  start: Hospital2\n  vars: { spare: 'Hospital2' }\n"));

        var renamed = Apply("passages:\n  Hospital2: Hub\n", module, out _);

        Assert.Equal("format: 'mwcaptures/0.1'\ncaptures:\n- name: 'Hospital2'\n  start: Hub\n  vars: { spare: 'Hub' }\n",
            renamed.Files["town.mwcaptures.yaml"].Text);
        AssertRejected("passages:\n  Extra Code: ~\nkeys:\n  Extra_Text: ~\nvariables:\n  spare: ~\n", module,
            "test.town: town.mwcaptures.yaml:5 uses the variable 'spare', which the map deletes.");
    }

    [Fact]
    public void Plan_RenamesAModuleNoteWithItsPassage_AndLinksToIt()
    {
        var module = Town(
            ("passages/Hospital2.md", "Why Hospital2 is a hub.\n"),
            ("passages/00002-Fever.md", "Named after the file.\n"),
            ("notes/doctor.md", "See [the hub](../passages/00001-Hospital2.mws.yaml) and [its note](../passages/Hospital2.md).\n"));

        var renamed = Apply("passages:\n  Hospital2: Hub\n  Fever: Fever_Start\n", module, out var plan);

        Assert.Equal("Why Hospital2 is a hub.\n", renamed.Files["passages/Hub.md"].Text);
        Assert.Equal("Named after the file.\n", renamed.Files["passages/Fever_Start.md"].Text);
        Assert.Equal("See [the hub](../passages/Hub.mws.yaml) and [its note](../passages/Hub.md).\n", renamed.Files["notes/doctor.md"].Text);
        Assert.False(renamed.Files.ContainsKey("passages/Hospital2.md"));
        Assert.Contains(plan.CommentMentions, m => m.Where.Path == "passages/Hub.md" && m.Name == "Hospital2");
    }

    [Fact]
    public void Plan_AnEntryThatKeepsTheId_RenamesOnlyTheFile()
    {
        var renamed = Apply("passages:\n  Fever: Fever\n", Town(), out var plan);

        Assert.Contains("passage_id: 'Fever'", renamed.Files["passages/Fever.mws.yaml"].Text);
        Assert.Contains("# ./Fever.mws.yaml", renamed.Files["passages/00001-Hospital2.mws.yaml"].Text);
        Assert.Empty(plan.PassageWords);
    }

    [Fact]
    public void Plan_GivesAPerModulePassageItsOwnIdInEachModule()
    {
        var other = Module("test.other", ("passages/x.mws.yaml", "passage_id: 'Hospital2'\n"));
        var map = Map($"passages:\n  Hospital2:\n    {Id}: TownHub\n    test.other: OtherHub\n");

        var plan = Renamer.Plan(map, [Town(), other]);

        Assert.False(plan.Rejected, string.Join("\n", plan.Problems));
        Assert.True(plan.Result[0].Files.ContainsKey("passages/TownHub.mws.yaml"));
        Assert.True(plan.Result[1].Files.ContainsKey("passages/OtherHub.mws.yaml"));
        AssertRejected("passages:\n  Hospital2: { test.other: OtherHub }\n", Town(), $"Passage 'Hospital2' has per-module IDs but none for {Id}, which has it.");
    }

    [Theory]
    [InlineData("Hospital2: Hub\n  Fever: Hub", "In passages, 'Fever', 'Hospital2' all become 'Hub'.")]
    [InlineData("Hospital2: Fever", "Passage 'Hospital2' becomes 'Fever', which test.town already has.")]
    [InlineData("Hospital2: other", "Passage 'Hospital2' becomes 'other', which is already used as text at test.town: passages/00002-Fever.mws.yaml:12.")]
    [InlineData("Hospital2: north", "Passage 'Hospital2' becomes 'north', which test.town already declares as a choice value.")]
    [InlineData("Fever: hub\n  Hospital2: Hub", "would all be the file passages/")]
    public void Plan_RejectsAPassageRenameThatWouldRunTwoNamesTogether(string entries, string problem)
    {
        var module = Town(("variables/way.yaml", "types: { way: { values: ['north', 'south'] } }\n"));

        var plan = Renamer.Plan(Map($"passages:\n  {entries}\n"), [module]);

        Assert.Contains(plan.Problems, p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void Plan_RejectsRenamingAPassageWhoseIdIsAlsoAChoiceValueInUse()
    {
        var module = Town(("variables/way.yaml", "types: { way: { values: ['Hospital2', 'south'] } }\n"));

        AssertRejected("passages:\n  Hospital2: Hub\n", module,
            "Passage 'Hospital2' is also a choice value test.town declares, so text that equals it may mean either; change the value first.");
    }

    [Fact]
    public void Plan_DeletesAPassageWithItsKeysAndVariables()
    {
        var module = Town(
            (".source/drafts.fr.json", "{\n  \"strings\": {\n    \"Hospital2_Title\": \"H\",\n    \"Extra_Text\": \"Voir {spare}\"\n  }\n}\n"),
            (".source/en-US.common.restext", "Extra_Text=See\n"));

        var renamed = Apply("passages:\n  Extra Code: ~\nkeys:\n  Extra_Text: ~\nvariables:\n  spare: ~\n", module, out var plan);

        Assert.DoesNotContain(renamed.Files.Keys, p => p.Contains("Extra", StringComparison.Ordinal));
        Assert.Equal("# Strings\nHospital2_Title=Hospital {round}\nFever_Text={Fever_next == \"Hospital2\" ? \"in\" : \"out\"}\n", renamed.Files["en-US.restext"].Text);
        Assert.StartsWith("# origin: official\nHospital2_Title=Hôpital {round}\nFever_Text=", renamed.Files["fr.restext"].Text);
        Assert.Equal("variables:\n  Fever_next: 'string'\n  # Which way the doctor went.\n  round: 'int'", renamed.Files["_variables.yaml"].Text);
        Assert.Equal("{\n  \"strings\": {\n    \"Hospital2_Title\": \"H\"\n  }\n}\n", renamed.Files[".source/drafts.fr.json"].Text);
        Assert.Equal("", renamed.Files[".source/en-US.common.restext"].Text);
        Assert.Equal((1, 4, 1), (plan.DeletedFiles.Count, plan.DeletedKeyLines, plan.DeletedDeclarations));
        // The comment above a deleted declaration may be about more than it, so it stays and is listed.
        Assert.Equal(("spare", "# Which way the doctor went."), Assert.Single(plan.CommentMentions.Select(m => (m.Name, m.Comment))));
    }

    [Fact]
    public void Plan_DeletesEveryDeclaration_InEitherYamlStyle()
    {
        var module = Module(Id, ("_variables.yaml", "variables:\n  a: 'int'\n  b:\n    type: 'int'\n    default: 2\n"), ("variables/flow.yaml", "variables: { c: 'int', d: 'int', e: 'int' }\n"));

        var renamed = Apply("variables:\n  a: ~\n  b: ~\n  d: ~\n  e: ~\n", module, out _);

        Assert.Equal("variables:\n", renamed.Files["_variables.yaml"].Text);
        Assert.Equal("variables: { c: 'int' }\n", renamed.Files["variables/flow.yaml"].Text);
        Assert.Equal(["c"], new ModuleFormat.VariableManifest().Parse([.. renamed.Files.Values.Where(f => f.Path.Contains("variables", StringComparison.Ordinal)).Select(f => f.Text)]).Keys);
    }

    [Fact]
    public void Plan_RejectsADeletionStillInUse_NamingEachUse()
    {
        AssertRejected("passages:\n  Hospital2: ~\n", Town(),
            "test.town: en-US.restext:5 has the text \"Hospital2\", which may name the passage, which the map deletes.",
            "test.town: fr.restext:5 has the text \"Hospital2\", which may name the passage, which the map deletes.",
            "test.town: manifest.yaml:3 goes to or names passage 'Hospital2', which the map deletes.",
            "test.town: passages/00002-Fever.mws.yaml:5 has the text \"Hospital2\", which may name the passage, which the map deletes.",
            "test.town: passages/00002-Fever.mws.yaml:12 has the text \"Hospital2\", which may name the passage, which the map deletes.",
            "test.town: passages/00002-Fever.mws.yaml:16 goes to or names passage 'Hospital2', which the map deletes.",
            "test.town: passages/00002-Fever.mws.yaml:20 goes to or names passage 'Hospital2', which the map deletes.");
        AssertRejected("keys:\n  Extra_Text: ~\n", Town(),
            "test.town: passages/00003-Extra_Code.mws.yaml:5 uses the key 'Extra_Text', which the map deletes.");
        // Without the key that names it too, a translation still uses the variable.
        AssertRejected("passages:\n  Extra Code: ~\nvariables:\n  spare: ~\n", Town(),
            "test.town: en-US.restext:4 uses the variable 'spare', which the map deletes.",
            "test.town: fr.restext:4 uses the variable 'spare', which the map deletes.");
    }

    [Fact]
    public void Plan_CountsAPassageTestsNamesAsUses_ButNotAComments()
    {
        var module = Town(
            ("tests/a.mwtest.yaml", "tests:\n- start: Fever # not Extra Code, nor Extra_Text\n  vars: { spare: 'y' }\n  steps:\n  - expect: { shows: [Extra_Text] }\n"));

        AssertRejected("passages:\n  Extra Code: ~\nkeys:\n  Extra_Text: ~\nvariables:\n  spare: ~\n", module,
            "test.town: tests/a.mwtest.yaml:5 uses the key 'Extra_Text', which the map deletes.",
            "test.town: tests/a.mwtest.yaml:3 uses the variable 'spare', which the map deletes.");
    }

    [Theory]
    [InlineData("passages/Extra Code.md")]
    [InlineData("passages/00003-Extra_Code.md")]
    public void Plan_RefusesToDeleteAPassageWithANoteBesideIt(string note)
    {
        AssertRejected("passages:\n  Extra Code: ~\n", Town((note, "Unbuilt idea.\n")),
            $"Passage 'Extra Code' can't be deleted from test.town while it has a note, {note}; move or delete the note first.");
    }

    [Fact]
    public void Plan_ReportsPlacesAsTheyAreAfterTheMap()
    {
        Apply("passages:\n  Extra Code: ~\n  Hospital2: Hub\n  Fever: Fever_Start\nkeys:\n  Extra_Text: ~\n", Town(), out var plan);

        Assert.Equal(["en-US.restext:3", "fr.restext:3", "passages/Fever_Start.mws.yaml:5", "passages/Fever_Start.mws.yaml:5", "passages/Fever_Start.mws.yaml:12"],
            plan.PassageWords.Select(w => $"{w.Where.Path}:{w.Where.Line}"));
        Assert.Contains(plan.CommentMentions, m => m.Where is { Path: "passages/Fever_Start.mws.yaml", Line: 14 });
    }

    [Fact]
    public void Plan_RejectsADeletedVariableNamedInAnExpressionItCantRead()
    {
        var module = Module(Id, ("_variables.yaml", "variables:\n  gone: 'int'\n"), ("passages/a.mws.yaml", "passage_id: 'A'\nnodes:\n- type: 'conditional'\n  if: 'global:gone == 1'\n"));

        AssertRejected("variables:\n  gone: ~\n", module, "test.town: passages/a.mws.yaml:4 has 'gone' in a value that can't be read, which the map deletes.");
    }

    [Fact]
    public void Plan_ListsNamesToDeleteThatNoModuleHas()
    {
        Apply("passages:\n  Extra Code: ~\n  Extra Cod: ~\nkeys:\n  Extra_Text: ~\n  Extra_Txt: ~\nvariables:\n  spare: ~\n  spair: ~\n", Town(), out var plan);

        Assert.Equal(["Extra Cod", "Extra_Txt", "spair"], plan.NotFound.Select(d => d.Name));
    }

    [Fact]
    public void Plan_CanGiveADeletedName_ToAnother()
    {
        var renamed = Apply("passages:\n  Extra Code: ~\n  Hospital2: Hub\nkeys:\n  Extra_Text: ~\n  Fever_Text: Extra_Text\nvariables:\n  spare: ~\n  round: spare\n", Town(), out _);

        Assert.Contains("Extra_Text={Fever_next == \"Hub\"", renamed.Files["en-US.restext"].Text);
        Assert.Contains("spare: 'int'", renamed.Files["_variables.yaml"].Text);
        Assert.Contains("Hospital2_Title=Hospital {spare}", renamed.Files["en-US.restext"].Text);
    }

    [Fact]
    public void Inverse_ReadsPassagesBackwards_AndLeavesDeletionsOut()
    {
        var map = Map("passages:\n  Hospital2: Hub\n  Extra Code: ~\n  Fever: { test.town: FeverHub, test.other: ~ }\nvariables:\n  spare: null\n");

        var inverse = map.Inverse();

        Assert.Equal(new Dictionary<string, string> { ["Hub"] = "Hospital2", ["FeverHub"] = "Fever" }, inverse.PassagesFor(Id));
        Assert.Empty(inverse.Deletions);
        Assert.Equal(["Extra Code"], map.DeletedFrom(Id, DeletedKind.Passage));
        Assert.Equal(["Extra Code", "Fever"], map.DeletedFrom("test.other", DeletedKind.Passage).Order());
        Assert.Equal(["spare"], map.DeletedFrom(Id, DeletedKind.Variable));
    }

    [Theory]
    [InlineData("passages:\n  A: 'not a name'\n")]
    [InlineData("passages:\n  A:\n")]
    [InlineData("types:\n  a: ~\n")]
    [InlineData("fields:\n  a.b: ~\n")]
    public void Parse_RefusesAPassageIdThatIsntAName_AndADeletionOfOtherKinds(string yaml)
    {
        Assert.Throws<RenameMapFormatException>(() => RenameMap.Parse(yaml, "bad.yaml"));
    }

    [Theory]
    [InlineData("manifest.yaml", "entry: 'Hub'", "entry: 'Hospital2'")]
    [InlineData("passages/00002-Fever.mws.yaml", "? \"Hub\" : \"Fever\"", "? \"Hospital2\" : \"Fever\"")]
    [InlineData("passages/00002-Fever.mws.yaml", "match: ['Hub'", "match: ['Hospital2'")]
    public void Verify_CatchesAMissedPassage(string path, string renamed, string missed)
    {
        var map = Map("passages:\n  Hospital2: Hub\n");
        var result = Renamer.Plan(map, [Town()]).Result.Single();
        var file = result.Files[path];
        Assert.Contains(renamed, file.Text);

        var failures = RenameVerifier.Verify(map, [Town()], [result.WithFiles([file with { Text = file.Text.Replace(renamed, missed) }])]).Failures;

        Assert.Contains(failures, f => f.Check == RenameVerifier.SameTree);
        Assert.Contains(failures, f => f.Check == RenameVerifier.OldName);
    }

    [Fact]
    public void Verify_CatchesASeedKeyRenamedWithItsPassage_AndADeletionThatTookTooMuch()
    {
        var map = Map("passages:\n  Hospital2: Hub\nvariables:\n  spare: ~\nkeys:\n  Extra_Text: ~\n");
        var module = Town(("passages/00003-Extra_Code.mws.yaml", "passage_id: 'Extra Code'\n"));
        var result = Renamer.Plan(map, [module]).Result.Single();
        var fever = result.Files["passages/00002-Fever.mws.yaml"];
        var variables = result.Files["_variables.yaml"];
        var french = result.Files["fr.restext"];

        Assert.Empty(RenameVerifier.Verify(map, [module], [result]).Failures);
        Assert.Single(Failures(fever with { Text = fever.Text.Replace("2, \"Hospital2\"", "2, \"Hub\"") }), f => f.Check == RenameVerifier.SameTree);
        Assert.Contains(Failures(variables with { Text = variables.Text.Replace("  round: 'int'", "") }), f => f.Check == RenameVerifier.SameTree);
        Assert.Contains(Failures(french with { Text = french.Text + "Extra_Text=Voir\n" }), f => f.Check == RenameVerifier.OldName);

        IReadOnlyList<VerificationFailure> Failures(SourceFile planted) => RenameVerifier.Verify(map, [module], [result.WithFiles([planted])]).Failures;
    }

    [Fact]
    public void Verify_FollowsRenamedFields_IntoMovedFiles()
    {
        var module = Module(Id,
            ("_variables.yaml", "types:\n  villager: { fields: { name: 'string' } }\nvariables:\n  mayor: 'villager'\n  gone: 'villager'\n"),
            ("passages/1-A.mws.yaml", "passage_id: 'A'\nnodes:\n- type: 'text'\n  value: '{mayor.name}'\n"),
            ("passages/2-B.mws.yaml", "passage_id: 'B'\nnodes:\n- type: 'text'\n  value: '{gone.name}'\n"));

        var renamed = Apply("fields:\n  villager.name: fullName\npassages:\n  A: Z_Hub\n  B: ~\nvariables:\n  gone: ~\n", module, out _);

        Assert.Contains("{mayor.fullName}", renamed.Files["passages/Z_Hub.mws.yaml"].Text);
    }
}

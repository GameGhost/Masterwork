using Masterwork.Authoring;
using Masterwork.Authoring.Renames;
using Masterwork.Authoring.Traces;

namespace Masterwork.Tests;

public class TraceReplayTests
{
    internal const string ModuleId = "test.traces";
    private static readonly TraceOptions Options = new() { Walks = 6, MaxSteps = 12 };

    [Fact]
    public void Replay_OnUnchangedContent_Passes()
    {
        var trace = Record(Fixture());

        var report = Replay(trace, Fixture());

        Assert.True(report.Passed, string.Join("\n", report.Differences));
        Assert.Equal(["en-US", "fr"], report.Locales);
        Assert.True(report.StepsCompared > 2 * Options.Walks, $"{report.StepsCompared} steps");
        Assert.Equal(2 * 3, report.PassagesCompared);
    }

    [Fact]
    public void Replay_AfterABehaviourChange_ReportsTheFirstDifferenceOfEachWalk()
    {
        var trace = Record(Fixture());
        var changed = Fixture(("passages/hall.mws.yaml", HallPassage.Replace("round + 10", "round + 11")));

        var report = Replay(trace, changed);

        Assert.False(report.Passed);
        var walkDifferences = report.Differences.Where(d => d.Seed is not null).ToList();
        Assert.NotEmpty(walkDifferences);
        Assert.Equal(walkDifferences.Count, walkDifferences.DistinctBy(d => (d.Locale, d.Seed)).Count());
        // The change first shows in the popup's sandbox, which is rendered with the passage.
        var alone = Assert.Single(report.Differences, d => d.Locale == "en-US" && d.Seed is null);
        Assert.Equal(("Hall", TraceAspect.Output, "round = 10", "round = 11"), (alone.PassageId, alone.Aspect, alone.RecordedLine.Trim(), alone.ReplayedLine.Trim()));
        Assert.Equal("Actions > - RenderedPopup > Sandbox", alone.Context);
    }

    [Fact]
    public void Replay_ComparesTheStateOfEachPassageRenderedAlone_NotOnlyItsOutput()
    {
        var trace = Record(Fixture());
        var start = Fixture().Files["passages/start.mws.yaml"].Text;
        // Start stores luck but never shows it.
        var changed = Fixture(("passages/start.mws.yaml", start.Replace("rand_between(1, 6, \"luck\")", "rand_between(7, 7, \"luck\")")));

        var report = Replay(trace, changed);

        var alone = Assert.Single(report.Differences, d => d.Locale == "en-US" && d.Seed is null && d.PassageId == "Start");
        Assert.Equal(TraceAspect.State, alone.Aspect);
        Assert.Equal("luck = 7", alone.ReplayedLine);
    }

    [Fact]
    public void Replay_ComparesAMapsEntries()
    {
        const string Variables = """
            types: { side: { values: ['left', 'right'] } }
            variables:
              round: 'int'
              townname: 'string'
              luck: 'int'
              doors: { type: 'map', keyType: 'side', itemType: 'int', default: 1 }
            """;
        var trace = Record(Fixture(("_variables.yaml", Variables)));

        var report = Replay(trace, Fixture(("_variables.yaml", Variables.Replace("default: 1", "default: 2"))));

        Assert.Contains(report.Differences, d => d.RecordedLine.Trim() == "doors = {left: 1, right: 1}" && d.ReplayedLine.Trim() == "doors = {left: 2, right: 2}");
    }

    [Fact]
    public void Replay_CountsDifferencesTheCallerExpects_InsteadOfFailing()
    {
        var trace = Record(Fixture());
        var changed = Fixture(("passages/hall.mws.yaml", HallPassage.Replace("round + 10", "round + 11")));

        var report = Replay(trace, changed, expected: _ => true);

        Assert.True(report.Passed, string.Join("\n", report.Differences));
        Assert.True(report.ExpectedDifferences > 0);
    }

    [Fact]
    public void Replay_OfARename_PassesThroughItsMap()
    {
        var trace = Record(Fixture());
        var map = RenameMap.Parse(RenameYaml, "01-test.yaml");
        var renamed = Rename(map, Fixture());

        Assert.True(Replay(trace, renamed, NameTranslation.BackThrough([map], ModuleId)).Passed);
        var untranslated = Replay(trace, renamed);
        Assert.False(untranslated.Passed);
        Assert.Contains(untranslated.Differences, d => d.ReplayedLine.Contains("roundNumber"));
    }

    [Fact]
    public void Replay_OfARenamedVariableInATimelineLabel_Passes()
    {
        var fixture = Fixture(("passages/hall.mws.yaml", HallPassage.Replace("snapshot: true", "snapshot: '{townname}, {round + 1} {icon:round}'")));
        var map = RenameMap.Parse(RenameYaml, "01-test.yaml");

        var report = Replay(Record(fixture), Rename(map, fixture), NameTranslation.BackThrough([map], ModuleId));

        Assert.True(report.Passed);
    }

    [Fact]
    public void Replay_OfARenameThatMissedAVar_Fails()
    {
        var trace = Record(Fixture());
        var map = RenameMap.Parse(RenameYaml, "01-test.yaml");
        var renamed = Rename(map, Fixture());
        var hall = renamed.Files["passages/hall.mws.yaml"];
        Assert.Contains("var: 'roundNumber'", hall.Text);
        var missed = renamed.WithFiles([hall with { Text = hall.Text.Replace("var: 'roundNumber'", "var: 'round'") }]);

        var report = Replay(trace, missed, NameTranslation.BackThrough([map], ModuleId));

        Assert.False(report.Passed);
        // The variable the missed var: wrote is shown beside the renamed one, not merged into it.
        Assert.Contains(report.Differences, d => d.PassageId == "Hall" && d.ReplayedLine.Trim().StartsWith("round (now round) = ", StringComparison.Ordinal));
    }

    [Fact]
    public void Replay_ThroughSeveralMaps_ReadsThemBackLastFirst()
    {
        var trace = Record(Fixture());
        var first = RenameMap.Parse(RenameYaml, "01-test.yaml");
        var second = RenameMap.Parse("variables:\n  roundNumber: currentRound\n  luck: { test.traces: luckRoll }\n", "02-test.yaml");
        var renamed = Rename(second, Rename(first, Fixture()));

        var report = Replay(trace, renamed, NameTranslation.BackThrough([first, second], ModuleId));

        Assert.True(report.Passed, string.Join("\n", report.Differences));
    }

    // A hub reached by name, by a computed target and through a variable, with a layout's link drawn around it, a popup
    // and a passage nothing reaches.
    private static ModuleSource HubFixture() => Fixture(
        ("_variables.yaml", "variables:\n  round: 'int'\n  townname: 'string'\n  luck: 'int'\n  Market_next: 'string'\n  unused: 'int'\n"),
        ("layouts/narration.mws.yaml", "format: 'mws/0.6'\nlayout_id: 'narration'\nfooter:\n- type: 'link'\n  label: 'Hall'\n  target: 'Hall'\n"),
        ("passages/market.mws.yaml", """
            format: 'mws/0.6'
            passage_id: 'Market'
            layout: 'narration'
            nodes:
            - type: 'assign'
              var: 'Market_next'
              expr: 'luck > 2 ? "Hall" : "Start"'
            - type: 'input'
              label: 'Next'
              var: 'Market_next'
              options:
              - value: 'Hall'
                label: 'Hall'
            - type: 'text'
              value: '{Market_next == "Hall" ? "The hall is open" : "Closed"}'
            - type: 'link'
              label: 'On'
              target: '${Market_next}'
            """),
        ("passages/Old Note.mws.yaml", "format: 'mws/0.6'\npassage_id: 'Old Note'\nlayout: 'narration'\nnodes:\n- type: 'text'\n  value: 'restext://Note_001'\n- type: 'assign'\n  var: 'unused'\n  expr: '1'\n"),
        ("passages/broken.mws.yaml", "format: 'mws/0.6'\npassage_id: 'Broken'\ncheck_progress: 'Hall'\nlayout: 'narration'\n"),
        ("en-US.restext", "Start_001=Round {round}\nHall_001=Welcome\nNote_001=Note\n"),
        ("fr.restext", "Start_001=Tour {round}\nHall_001=Bienvenue\nNote_001=Note\n"));

    [Fact]
    public void Replay_OfARenamedHubAndADeletedPassage_Passes()
    {
        var trace = Record(HubFixture());
        var map = RenameMap.Parse(
            "passages:\n  Hall: Gen1_Hall_R1_Hub\n  Broken: Gen1_Broken\n  Old Note: ~\nkeys:\n  Hall_001: Gen1_Hall_R1_Hub_Text\n  Note_001: ~\n" +
            "variables:\n  Market_next: Gen1_Market_next\n  unused: ~\n", "01-test.yaml");
        var renamed = Rename(map, HubFixture());

        var report = Replay(trace, renamed, NameTranslation.BackThrough([map], ModuleId));

        Assert.True(report.Passed, string.Join("\n", report.Differences));
        Assert.Equal(2 * 4, report.PassagesCompared);
        Assert.Contains("\"Hall_chrome_footer_link_0\"", trace.Replace("\\\"", "\""));
        Assert.False(Replay(trace, renamed).Passed);
    }

    [Fact]
    public void Replay_ThroughADeletionAfterARename_FollowsTheNameThatWasRecorded()
    {
        var trace = Record(HubFixture());
        var first = RenameMap.Parse("passages:\n  Old Note: Shared_Note\n  Hall: Hub\nvariables:\n  unused: spare\n", "01.yaml");
        var second = RenameMap.Parse("passages:\n  Shared_Note: ~\n  Hub: Gen1_Hub\nkeys:\n  Note_001: ~\nvariables:\n  spare: ~\n", "02.yaml");
        var renamed = Rename(second, Rename(first, HubFixture()));

        var report = Replay(trace, renamed, NameTranslation.BackThrough([first, second], ModuleId));

        Assert.True(report.Passed, string.Join("\n", report.Differences));
    }

    [Fact]
    public void Replay_OfADeletionThatLeftThePassage_Fails()
    {
        var map = RenameMap.Parse("passages:\n  Old Note: ~\n", "01-test.yaml");

        var report = Replay(Record(HubFixture()), HubFixture(), NameTranslation.BackThrough([map], ModuleId));

        Assert.All(report.Differences, d => Assert.Equal(("Old Note", "still in the module as Old Note"), (d.PassageId, d.Replayed)));
        Assert.Equal(2, report.Differences.Count);
    }

    [Fact]
    public void Replay_OfADeletionThatLeftItsVariable_Fails()
    {
        var trace = Record(HubFixture());
        var map = RenameMap.Parse("passages:\n  Old Note: ~\nkeys:\n  Note_001: ~\nvariables:\n  unused: ~\n", "01-test.yaml");
        var kept = Rename(map, HubFixture()).WithFiles([HubFixture().Files["_variables.yaml"]]);

        var report = Replay(trace, kept, NameTranslation.BackThrough([map], ModuleId));

        Assert.Contains(report.Differences, d => d.ReplayedLine.Trim() == "unused = 0");
    }

    [Fact]
    public void Replay_PlaysTheAssetPacksTheModuleDependsOn()
    {
        var module = Fixture(("manifest.yaml", FixtureManifest + "dependencies:\n- id: 'test.assets'\n  version: '1.0.0'\n"));
        var trace = Record(module, AssetPack("The Town"));

        Assert.True(Replay(trace, module, assetPacks: AssetPack("The Town")).Passed);
        var report = Replay(trace, module, assetPacks: AssetPack("The City"));
        // French has no chrome text of its own, so it falls back to the pack's English too.
        Assert.Equal(["en-US", "fr"], report.Differences.Select(d => d.Locale).Distinct());
        Assert.All(report.Differences, d => Assert.Equal(("\"The Town\"", "\"The City\""), (d.RecordedLine.Trim()[7..], d.ReplayedLine.Trim()[7..])));
        Assert.Throws<InvalidDataException>(() => PlayableModule.FromSource(module, []));
    }

    private static ModuleSource AssetPack(string chromeTitle) => new("test.assets",
    [
        new SourceFile("manifest.yaml", "type: 'assets'\nid: 'test.assets'\ntitle: 'Assets'\nversion: '1.0.0'\n"),
        new SourceFile("layouts/narration.mws.yaml", "format: 'mws/0.6'\nlayout_id: 'narration'\nheader:\n- type: 'text'\n  value: 'restext://Chrome_Title'\n"),
        new SourceFile("en-US.restext", $"Chrome_Title={chromeTitle}\n"),
    ]);

    private const string RenameYaml = """
        keys:
          Hall_001: Hall_Welcome
        variables:
          round: roundNumber
          townname: townName
        """;

    private static ModuleSource Rename(RenameMap map, ModuleSource module)
    {
        var plan = Renamer.Plan(map, [module]);
        Assert.False(plan.Rejected, string.Join("; ", plan.Problems));
        return plan.Result.Single();
    }

    private const string FixtureManifest = $"""
        type: 'module'
        id: '{ModuleId}'
        title: 'Traces'
        version: '1.0.0'
        entry: 'Start'

        """;

    private const string HallPassage = """
        format: 'mws/0.6'
        passage_id: 'Hall'
        layout: 'narration'
        nodes:
        - type: 'text'
          value: 'restext://Hall_001'
        - type: 'popup'
          label: 'Rest'
          okay: 'Rest'
          target: 'Start'
          snapshot: true
          content:
          - type: 'assign'
            var: 'round'
            expr: 'round + 10'
        - type: 'link'
          label: 'Back'
          target: 'Start'
        """;

    private static string Record(ModuleSource module, params ModuleSource[] assetPacks)
    {
        var trace = new StringWriter();
        TraceRecorder.Record(PlayableModule.FromSource(module, assetPacks), locales: null, Options, trace);
        return trace.ToString();
    }

    private static ReplayReport Replay(string trace, ModuleSource module, NameTranslation? names = null,
        ExpectedDifference? expected = null, params ModuleSource[] assetPacks) =>
        TraceReplayer.Replay(new StringReader(trace), PlayableModule.FromSource(module, assetPacks), names ?? NameTranslation.None, expected);

    // A town with a text input, a seeded draw, a computed target, an onclick, a popup that changes
    // state when accepted, and restext in two locales.
    internal static ModuleSource Fixture(params (string Path, string Text)[] replaced)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = FixtureManifest,
            ["_variables.yaml"] = """
                variables:
                  round: 'int'
                  townname: 'string'
                  luck: 'int'
                """,
            ["passages/start.mws.yaml"] = """
                format: 'mws/0.6'
                passage_id: 'Start'
                layout: 'narration'
                nodes:
                - type: 'input'
                  label: 'Town'
                  var: 'townname'
                - type: 'assign'
                  var: 'luck'
                  expr: 'rand_between(1, 6, "luck")'
                - type: 'text'
                  value: 'restext://Start_001'
                - type: 'link'
                  label: 'Hall'
                  target: 'Hall'
                  onclick:
                  - type: 'assign'
                    var: 'round'
                    expr: 'round + 1'
                - type: 'link'
                  label: 'Fate'
                  target: '${luck > 3 ? "Hall" : "Market"}'
                """,
            ["passages/hall.mws.yaml"] = HallPassage,
            ["passages/market.mws.yaml"] = """
                format: 'mws/0.6'
                passage_id: 'Market'
                layout: 'narration'
                nodes:
                - type: 'text'
                  value: 'Luck {luck} in {townname}'
                - type: 'link'
                  label: 'Back'
                  target: 'Start'
                """,
            ["en-US.restext"] = "Start_001=Round {round}\nHall_001=Welcome to {townname}, round {round}.\n",
            ["fr.restext"] = "Start_001=Tour {round}\nHall_001=Bienvenue à {townname}, tour {round}.\n",
        };
        foreach (var (path, text) in replaced)
        {
            files[path] = text;
        }

        return new ModuleSource(ModuleId, files.Select(f => new SourceFile(f.Key, f.Value)));
    }
}

using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class SnapshotLabelFallbackCheckTests
{
    private static readonly IModuleCheck Check = new SnapshotLabelFallbackCheck();

    // Hall has no title and Market has one.
    private static readonly (string, string)[] Passages =
    [
        ("passages/Hall.mws.yaml", Passage("Hall", "- type: 'break'")),
        ("passages/Market.mws.yaml", Titled("Market", "- type: 'break'")),
    ];

    private static string Titled(string id, string nodes) => Passage(id, nodes).Replace("layout:", "title: 'restext://Start_Title'\nlayout:");

    private static IReadOnlyList<CheckFinding> Landing(string nodes, params (string, string)[] more) => Run(Check, nodes, null, [.. Passages, .. more]);

    [Theory]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: 'Hall'\n  snapshot: true\n")]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  target: 'Hall'\n  snapshot: true\n")]
    public void ATimelineEntry_OnAPassageWithNoTitle_NeedsALabel(string nodes)
    {
        var finding = Assert.Single(Landing(nodes));

        Assert.Equal(("snapshot-label-fallback", CheckSeverity.Warning, "passages/Start.mws.yaml", 5), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("'Hall'", finding.Message);
    }

    [Theory]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: 'Market'\n  snapshot: true\n")]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: 'Hall'\n  snapshot: 'To the hall'\n")]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: 'Hall'\n  snapshot: false\n")]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: 'Hall'\n")]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: 'app::gameover'\n  snapshot: true\n")]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  snapshot: true\n")]
    [InlineData("- type: 'goto'\n  target: 'Hall'\n  snapshot: true\n")]
    public void NoEntry_OrOneThatIsNamed_IsFine(string nodes) => Assert.Empty(Landing(nodes));

    [Theory]
    // The goto's own snapshot, and the link's when the goto has none, decide whether there's an entry.
    [InlineData("false", "target: 'Hall'\n    snapshot: true", 1)]
    [InlineData("true", "target: 'Hall'", 1)]
    [InlineData("true", "target: 'Hall'\n    snapshot: false", 0)]
    [InlineData("false", "target: 'Hall'", 0)]
    // Its label likewise.
    [InlineData("true", "target: 'Hall'\n    snapshot: 'To the hall'", 0)]
    [InlineData("'To the hall'", "target: 'Hall'\n    snapshot: true", 0)]
    [InlineData("true", "target: 'Market'", 0)]
    public void AGotoInALink_ReplacesItsTargetAndLabel(string link, string go, int expected) =>
        Assert.Equal(expected, Landing($"- type: 'link'\n  label: 'x'\n  target: 'Hall'\n  snapshot: {link}\n  onclick:\n  - type: 'goto'\n    {go}\n").Count);

    [Fact]
    public void AGotoThatOnlySometimesRuns_LeavesTheLinksOwnTarget()
    {
        var finding = Assert.Single(Landing(
            "- type: 'link'\n  label: 'x'\n  target: 'Hall'\n  snapshot: true\n  onclick:\n  - type: 'conditional'\n    if: 'round == 1'\n    then:\n    - type: 'goto'\n      target: 'Market'\n"));

        Assert.Equal(5, finding.Line);
    }

    [Theory]
    [InlineData("${round == 1 ? \"Market\" : \"Hall\"}")]
    [InlineData("${[\"Market\", \"Hall\"].shuffled(\"x\")[0]}")]
    [InlineData("${townName}")]
    [InlineData("${next}")]
    public void AComputedTarget_CanBeAnyPassageItNames(string target) =>
        Assert.Contains("'Hall'", Assert.Single(Landing(
            Assign("townName", "round == 1 ? \"Hall\" : \"Market\"") + "- type: 'let'\n  var: 'next'\n  expr: 'townName'\n" +
            $"- type: 'link'\n  label: 'x'\n  target: '{target}'\n  snapshot: true\n")).Message);

    [Fact]
    public void AWordAComputedTargetOnlyCompares_IsNoTarget() =>
        Assert.Empty(Landing("- type: 'link'\n  label: 'x'\n  target: '${townName == \"Hall\" ? \"Market\" : \"Market\"}'\n  snapshot: true\n"));

    [Fact]
    public void TheEntryIsNamedAfterThePassageAGotoEndsOn()
    {
        const string Nodes = "- type: 'link'\n  label: 'x'\n  target: 'Gate'\n  snapshot: true\n";

        Assert.Empty(Landing(Nodes, ("passages/Gate.mws.yaml", Passage("Gate", "- type: 'goto'\n  target: 'Market'"))));
        Assert.Contains("'Hall'", Assert.Single(Landing(Nodes, ("passages/Gate.mws.yaml", Titled("Gate", "- type: 'goto'\n  target: 'Hall'")))).Message);
        // A passage that sometimes stays is one of the places the entry can be.
        Assert.Contains("'Gate'", Assert.Single(Landing(Nodes,
            ("passages/Gate.mws.yaml", Passage("Gate", "- type: 'conditional'\n  if: 'round == 1'\n  then:\n  - type: 'goto'\n    target: 'Market'")))).Message);
        // Passages that only lead to each other end nowhere.
        Assert.Empty(Landing(Nodes, ("passages/Gate.mws.yaml", Passage("Gate", "- type: 'goto'\n  target: 'Gate'"))));
    }

    [Fact]
    public void TheModulesFirstPassage_IsATargetToo() =>
        Assert.Contains("'Dawn'", Assert.Single(Landing("- type: 'link'\n  label: 'x'\n  target: '${module::entrypoint}'\n  snapshot: true\n",
            ("passages/Dawn.mws.yaml", Passage("Dawn", "- type: 'break'").Replace("layout:", "tags: ['Begins-Here']\nlayout:")))).Message);
}

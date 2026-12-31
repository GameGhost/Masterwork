using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class UnreachablePassageCheckTests
{
    private const string Break = "- type: 'break'";

    private static readonly (string, string) Entry = ("manifest.yaml", "id: 'test.typed'\ntitle: 'Typed'\nversion: '1.0.0'\nformat: 'mws/0.6'\nentry: 'Start'\n");

    // Start's nodes, in a module that also has Hall and Market.
    private static IReadOnlyList<CheckFinding> Found(string nodes, params (string Path, string Text)[] files) =>
        Run(new UnreachablePassageCheck(), nodes, "variables:\n  round: 'int'\n  Start_next: 'string'\n  names: { type: 'array', itemType: 'string' }\n",
            [Entry, ("passages/Hall.mws.yaml", Passage("Hall", Break)), ("passages/Market.mws.yaml", Passage("Market", Break)), .. files]);

    private static IEnumerable<string> Unreachable(string nodes, params (string, string)[] files) => Found(nodes, files).Select(f => f.File);

    private static string Link(string target) => $"- type: 'link'\n  label: 'x'\n  target: '{target}'\n";

    [Fact]
    public void APassageNothingLeadsTo_IsAWarningAtItsId()
    {
        var finding = Assert.Single(Found(Link("Hall")));

        Assert.Equal(("unreachable-passage", CheckSeverity.Warning, "passages/Market.mws.yaml", 2), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("'Market'", finding.Message);
    }

    [Theory]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  target: 'Hall'\n")]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  onclose:\n  - type: 'goto'\n    target: 'Hall'\n")]
    [InlineData("- type: 'link'\n  label: 'x'\n  onclick:\n  - type: 'goto'\n    target: 'Hall'\n")]
    [InlineData("- type: 'include_passage'\n  target: 'Hall'\n")]
    [InlineData("- type: 'conditional'\n  if: 'round == 1'\n  then:\n  - type: 'break'\n  else:\n  - type: 'goto'\n    target: 'Hall'\n")]
    [InlineData("- type: 'switch'\n  on: 'round'\n  cases:\n  - match: 1\n    nodes:\n    - type: 'goto'\n      target: 'Hall'\n")]
    public void EveryWayToAPassage_ReachesIt(string nodes) => Assert.Equal(["passages/Market.mws.yaml"], Unreachable(nodes));

    [Fact]
    public void ReachingAPassage_ReachesWhatItLeadsTo() =>
        Assert.Empty(Unreachable(Link("Hall"), ("passages/Hall.mws.yaml", Passage("Hall", Link("Market")))));

    [Fact]
    public void PassagesThatOnlyLeadToEachOther_AreUnreachable() => Assert.Equal(["passages/Hall.mws.yaml", "passages/Market.mws.yaml"], Unreachable(Break,
        ("passages/Hall.mws.yaml", Passage("Hall", Link("Market"))), ("passages/Market.mws.yaml", Passage("Market", Link("Hall")))));

    public static TheoryData<string> ComputedTargets =>
    [
        Link("${round == 1 ? \"Hall\" : \"Market\"}"),
        Link("${[\"Hall\", \"Market\"].shuffled(\"k\")[0]}"),
        Assign("Start_next", "\"Hall\"") + Assign("Start_next", "\"Market\"") + Link("${Start_next}"),
        "- type: 'let'\n  var: 'to'\n  expr: 'round == 1 ? \"Hall\" : \"Market\"'\n" + Link("${to}"),
        "- type: 'input'\n  var: 'Start_next'\n  options:\n  - value: 'Hall'\n    label: 'x'\n  - value: 'Market'\n    label: 'y'\n" + Link("${Start_next}"),
        "- type: 'foreach'\n  var: 'to'\n  in: '[\"Hall\", \"Market\"]'\n  do:\n  - type: 'link'\n    label: 'x'\n    target: '${to}'\n",
        Assign("names", "[]") + Assign("names[0]", "\"Hall\"") + Assign("names", "[..names, \"Market\"]") + Link("${names[round]}"),
        "- type: 'let'\n  var: 'to'\n  expr: '{ first: \"Hall\", second: \"Market\" }'\n" + Link("${round == 1 ? to.first : to.second}"),
        Link("${module::entrypoint}") + Link("Hall") + Link("Market"),
    ];

    [Theory]
    [MemberData(nameof(ComputedTargets))]
    public void AComputedTarget_ReachesEveryPassageItCanName(string nodes) => Assert.Empty(Found(nodes));

    [Fact]
    public void AValueOnlyAnUnreachablePassageAssigns_LeadsNowhere() => Assert.Equal(["passages/Hall.mws.yaml", "passages/Market.mws.yaml"],
        Unreachable(Link("${Start_next}"), ("passages/Hall.mws.yaml", Passage("Hall", Assign("Start_next", "\"Market\"")))));

    // Any passage might be where it goes, so none can be called unreachable.
    [Theory]
    [InlineData("${\"Ha\" + \"ll\"}")]
    [InlineData("${\"Hall{round}\"}")]
    [InlineData("${undeclared}")]
    [InlineData("${Start_next}")]
    public void ATargetThatCannotBeFollowed_IsReportedInstead(string target)
    {
        var finding = Assert.Single(Found("- type: 'input'\n  label: 'x'\n  var: 'Start_next'\n" + Link(target)));

        Assert.Equal(("passages/Start.mws.yaml", 10), (finding.File, finding.Line));
        Assert.Contains(target, finding.Message);
    }

    [Fact]
    public void ATargetThatCannotBeFollowed_InAnUnreachablePassage_DoesNotMatter() => Assert.Equal(["passages/Market.mws.yaml"],
        Unreachable(Link("Hall"), ("passages/Market.mws.yaml", Passage("Market", Link("${\"Ha\" + \"ll\"}")))));

    [Fact]
    public void ALayoutsLinks_ReachPassages() => Assert.Equal(["passages/Market.mws.yaml"],
        Unreachable(Break, ("layouts/narration.mws.yaml", "format: 'mws/0.6'\nlayout_id: 'narration'\nfooter:\n" + Link("Hall"))));

    // The entry decides, as in the app, which only looks for the tag without one.
    [Fact]
    public void ABeginsHerePassage_IsOnlyTheStartWithoutAnEntry()
    {
        (string, string) tagged = ("passages/Hall.mws.yaml", Passage("Hall", Link("Market")).Replace("layout:", "tags: ['Begins-Here']\nlayout:"));

        Assert.Equal(["passages/Hall.mws.yaml", "passages/Market.mws.yaml"], Unreachable(Break, tagged));
        Assert.Equal(["passages/Start.mws.yaml"], Unreachable(Break, tagged, ("manifest.yaml", Entry.Item2.Replace("entry: 'Start'\n", ""))));
    }

    [Fact]
    public void AModuleWithNoStart_IsReportedOnce() =>
        Assert.Equal(["manifest.yaml"], Unreachable(Break, ("manifest.yaml", Entry.Item2.Replace("entry: 'Start'\n", ""))));

    [Fact]
    public void APassageKeptOnPurpose_CanSuppressIt() => Assert.Empty(
        Unreachable(Link("Hall"), ("passages/Market.mws.yaml", Passage("Market", Break).Replace("layout:", "suppress: ['unreachable-passage']\nlayout:"))));

    // What a variable was given is worked out where it was given, not where it's read.
    [Fact]
    public void AnAssignedLet_KeepsTheValueOfThePassageThatAssignsIt()
    {
        var start = "- type: 'let'\n  var: 'pick'\n  expr: '\"Market\"'\n" + Assign("Start_next", "pick") + Link("Hall");

        Assert.Empty(Found(start, ("passages/Hall.mws.yaml", Passage("Hall", Link("${Start_next}")))));
        Assert.Empty(Found(start, ("passages/Hall.mws.yaml", Passage("Hall", "- type: 'let'\n  var: 'pick'\n  expr: '\"Other\"'\n" + Link("${Start_next}")))));
    }

    [Theory]
    [InlineData("Hall", "Market")]
    [InlineData("Market", "Hall")]
    public void AnIncludedPassage_SharesItsLets_BothWays(string outside, string inside)
    {
        var include = $"- type: 'let'\n  var: 'to'\n  expr: '\"{outside}\"'\n- type: 'include_passage'\n  target: 'Part'\n" + Link("${to}");
        var part = $"- type: 'conditional'\n  if: 'round == 1'\n  then:\n  - type: 'let'\n    var: 'to'\n    expr: '\"{inside}\"'\n" + Link("${to}");

        Assert.Empty(Found(include, ("passages/Part.mws.yaml", Passage("Part", "- type: 'break'\n" + part))));
        Assert.Empty(Found(include.Replace("  target: 'Part'\n" + Link("${to}"), "  target: 'Part'\n"), ("passages/Part.mws.yaml", Passage("Part", part))));
    }

    [Fact]
    public void ARecordFieldsDefault_IsAValueItCanGive() => Assert.Empty(Run(new UnreachablePassageCheck(), Link("${trip.to}"),
        "types:\n  journey:\n    fields:\n      to: { type: 'string', default: 'Hall' }\nvariables:\n  trip: 'journey'\n",
        Entry, ("passages/Hall.mws.yaml", Passage("Hall", Break))));
}

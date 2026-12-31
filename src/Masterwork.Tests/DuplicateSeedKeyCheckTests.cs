using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class DuplicateSeedKeyCheckTests
{
    private static IReadOnlyList<CheckFinding> Found(string nodes, params (string, string)[] files) => Run(new DuplicateSeedKeyCheck(), nodes, null, files);

    private static string Draw(string key) => Assign("round", $"rand_between(1, 6, \"{key}\")");

    [Fact]
    public void AKeyAtTwoCallSites_IsAnErrorAtTheSecond()
    {
        var finding = Assert.Single(Found(Draw("Start_Roll"), ("passages/Hall.mws.yaml", Passage("Hall", Draw("Start_Roll")))));

        Assert.Equal(("duplicate-seed-key", CheckSeverity.Error, "passages/Start.mws.yaml", 7), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("'Start_Roll'", finding.Message);
        Assert.Contains("passages/Hall.mws.yaml:7", finding.Message);
    }

    [Theory]
    [InlineData("- type: 'let'\n  var: 'x'\n  expr: '[1, 2].shuffled(\"k\")[0] + [3, 4].shuffled(\"k\")[0]'\n")]
    [InlineData("- type: 'text'\n  value: 'You rolled {rand_between(1, 6, \"k\")}'\n- type: 'text'\n  value: '{rand_between(1, 6, \"k\")}'\n")]
    [InlineData("- type: 'let'\n  var: 'x'\n  expr: '\"a {rand_between(1, 6, \\\"k\\\")} b\"'\n- type: 'let'\n  var: 'y'\n  expr: 'rand_between(1, 6, \"k\")'\n")]
    [InlineData("- type: 'link'\n  label: 'x'\n  target: '${[\"A\", \"B\"].shuffled(\"k\")[0]}'\n- type: 'switch'\n  on: 'round'\n  cases:\n  - match: 1\n    nodes:\n    - type: 'let'\n      var: 'x'\n      expr: 'rand_between(1, 6, \"k\")'\n")]
    public void ACallSite_CountsWhereverItIsWritten(string nodes) => Assert.Single(Found(nodes));

    [Fact]
    public void OneSiteThatRunsManyTimes_IsFine() => Assert.Empty(Found(
        "- type: 'foreach'\n  var: 'n'\n  in: 'names'\n  do:\n  - type: 'include_passage'\n    target: 'Hall'\n- type: 'include_passage'\n  target: 'Hall'\n",
        ("passages/Hall.mws.yaml", Passage("Hall", Draw("Hall_Roll")))));

    [Fact]
    public void DifferentKeys_AndTheSameWordElsewhere_AreFine() =>
        Assert.Empty(Found(Draw("a") + Draw("b") + "- type: 'let'\n  var: 'x'\n  expr: 'townName == \"a\"'\n"));

    // Only one language is shown, so a string's call is one site in all of them.
    [Fact]
    public void ACallInRestext_IsOneSiteForEveryLocaleAndReference() => Assert.Empty(Found(
        "- type: 'text'\n  value: 'restext://Start_Narrative'\n- type: 'text'\n  value: 'restext://Start_Narrative'\n",
        ("en-US.restext", "Start_Narrative=It took {rand_between(1, 6, \"k\")} days\n"), ("fr.restext", "Start_Narrative=Il a fallu {rand_between(1, 6, \"k\")} jours\n")));

    [Fact]
    public void ACallInRestextAndAnotherInAPassage_IsReportedAtTheText()
    {
        var finding = Assert.Single(Found(Draw("k"), ("en-US.restext", "Start_Narrative=It took {rand_between(1, 6, \"k\")} days\n")));

        Assert.Equal(("en-US.restext", 1), (finding.File, finding.Line));
    }

    [Fact]
    public void ABasePassageAnOverrideReplaces_DoesNotCount() => Assert.Empty(Found("- type: 'break'",
        ("passages/Hall.mws.yaml", Passage("Hall", Draw("Hall_Roll"))), ("passages-override/Hall.mws.yaml", Passage("Hall", Draw("Hall_Roll")))));
}

using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class InPlacePopupWriteCheckTests
{
    private const string Write = "  - type: 'assign'\n    var: 'round'\n    expr: 'round + 1'\n";

    private static readonly IModuleCheck Check = new InPlacePopupWriteCheck();

    [Theory]
    [InlineData("content")]
    [InlineData("onclose")]
    public void APopupThatStaysOnItsPassage_MustNotWrite(string field)
    {
        var finding = Assert.Single(Run(Check, $"- type: 'popup'\n  okay: '{{townName}}'\n  {field}:\n{Write}"));

        Assert.Equal(("in-place-popup-write", CheckSeverity.Warning, "passages/Start.mws.yaml", 5), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("'round'", finding.Message);
    }

    [Fact]
    public void AWriteInABranch_IsFound_AndAPopupIsReportedOnce()
    {
        var finding = Assert.Single(Run(Check,
            "- type: 'popup'\n  okay: 'x'\n  onclose:\n  - type: 'conditional'\n    if: 'round == 1'\n    then:\n" +
            "    - type: 'assign'\n      var: 'elder.name'\n      expr: 'townName'\n    - type: 'assign'\n      var: 'round'\n      expr: '2'\n"));

        Assert.Contains("'elder.name', 'round'", finding.Message);
    }

    [Theory]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  target: 'Start'\n  onclose:\n" + Write)]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  onclose:\n" + Write + "  - type: 'goto'\n    target: 'Start'\n")]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  content:\n  - type: 'let'\n    var: 'title'\n    expr: '1'\n")]
    [InlineData("- type: 'popup'\n  okay: 'x'\n  content:\n  - type: 'link'\n    label: 'x'\n    target: 'Start'\n    onclick:\n    - type: 'assign'\n      var: 'round'\n      expr: '2'\n")]
    [InlineData("- type: 'assign'\n  var: 'round'\n  expr: '2'\n- type: 'popup'\n  okay: 'x'\n")]
    public void APopupThatLeaves_OrOnlyDisplays_IsFine(string nodes) => Assert.Empty(Run(Check, nodes));

    [Fact]
    public void AGotoThatOnlySometimesRuns_LeavesThePopupInPlaceTheRestOfTheTime() =>
        Assert.Single(Run(Check,
            "- type: 'popup'\n  okay: 'x'\n  onclose:\n" + Write +
            "  - type: 'conditional'\n    if: 'round == 1'\n    then:\n    - type: 'goto'\n      target: 'Start'\n"));

    [Fact]
    public void ANestedPopup_IsReportedItself_RatherThanTheOneAroundIt()
    {
        var finding = Assert.Single(Run(Check,
            "- type: 'popup'\n  okay: 'x'\n  content:\n  - type: 'popup'\n    okay: 'x'\n    onclose:\n    - type: 'assign'\n      var: 'round'\n      expr: '2'\n"));

        Assert.Equal(8, finding.Line);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("    target: 'Start'\n", 0)]
    [InlineData("    onclick:\n    - type: 'goto'\n      target: 'Start'\n", 0)]
    public void WithNoOkay_ItsTheLinkInThePopupThatMustLeave(string link, int expected) =>
        Assert.Equal(expected, Run(Check, "- type: 'popup'\n  label: 'x'\n  content:\n" + Write + "  - type: 'link'\n    label: 'x'\n" + link).Count);

    [Theory]
    [InlineData("content")]
    [InlineData("onclose")]
    public void AWriteInAnIncludedPassage_IsThePopups(string field)
    {
        var hall = "format: 'mws/0.6'\npassage_id: 'Hall'\nlayout: 'narration'\nnodes:\n- type: 'assign'\n  var: 'round'\n  expr: '2'\n- type: 'include_passage'\n  target: 'Hall'\n";

        var finding = Assert.Single(Run(Check, $"- type: 'popup'\n  okay: 'x'\n  {field}:\n  - type: 'include_passage'\n    target: 'Hall'\n", null, ("passages/Hall.mws.yaml", hall)));

        Assert.Equal("passages/Start.mws.yaml", finding.File);
    }

    [Fact]
    public void ThePassageCanSuppressIt()
    {
        var hall = "format: 'mws/0.6'\npassage_id: 'Hall'\nsuppress: ['in-place-popup-write']\nlayout: 'narration'\nnodes:\n- type: 'popup'\n  okay: 'x'\n  onclose:\n" + Write;

        Assert.Empty(Run(Check, "- type: 'break'\n", null, ("passages/Hall.mws.yaml", hall)));
    }
}

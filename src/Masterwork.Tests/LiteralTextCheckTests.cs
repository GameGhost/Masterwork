using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class LiteralTextCheckTests
{
    private static readonly IModuleCheck Check = new LiteralTextCheck();

    [Theory]
    [InlineData("The harvest failed.")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("\t")]
    [InlineData("_._")]
    [InlineData("restext://Start_Title.")]
    [InlineData("{townName}, {round}")]
    public void AnythingPlayersWouldRead_BelongsInRestext(string value)
    {
        var finding = Assert.Single(Run(Check, $"- type: 'text'\n  value: \"{value.Replace("\t", "\\t")}\"\n"));

        Assert.Equal(("literal-text", CheckSeverity.Warning, "passages/Start.mws.yaml", 6), (finding.Check, finding.Severity, finding.File, finding.Line));
    }

    [Theory]
    [InlineData("")]
    [InlineData("restext://Start_Title")]
    [InlineData("{townName}")]
    [InlineData("**{townName}**{icon:s1_hearttoken}_{round}_")]
    [InlineData("{round > 1 ? \"restext://Start_Title\" : \"\"}")]
    public void PlaceholdersIconsAndFormatting_AreFine(string value) =>
        Assert.Empty(Run(Check, $"- type: 'text'\n  value: '{value}'\n"));

    [Theory]
    [InlineData("- type: 'link'\n  label: 'Go'\n  target: 'Start'\n")]
    [InlineData("- type: 'link'\n  label: '{townName}'\n  target: 'Start'\n  snapshot: 'You went'\n")]
    [InlineData("- type: 'popup'\n  label: 'Open'\n")]
    [InlineData("- type: 'popup'\n  okay: 'Close'\n")]
    [InlineData("- type: 'popup'\n  cancel: 'Close'\n")]
    [InlineData("- type: 'popup'\n  header:\n  - type: 'text'\n    value: 'Setup'\n")]
    [InlineData("- type: 'popup'\n  onclose:\n  - type: 'goto'\n    target: 'Start'\n    snapshot: 'You went'\n")]
    [InlineData("- type: 'section'\n  title: 'Score'\n  content: []\n")]
    [InlineData("- type: 'image'\n  asset: 'image://town'\n  title: 'The town'\n")]
    [InlineData("- type: 'audio_track'\n  asset: 'sfx://bell'\n  title: 'The bell'\n")]
    [InlineData("- type: 'input'\n  var: 'round'\n  label: 'Round'\n")]
    [InlineData("- type: 'input'\n  var: 'townName'\n  options:\n  - value: 'a'\n    label: 'Alpha'\n")]
    [InlineData("- type: 'checkpoint'\n  id: 'dawn'\n  display: 'Dawn'\n")]
    [InlineData("- type: 'conditional'\n  conditions:\n  - if: 'round'\n    then:\n    - type: 'text'\n      value: 'Late'\n")]
    [InlineData("- type: 'switch'\n  on: 'round'\n  cases: []\n  default:\n  - type: 'text'\n    value: 'Late'\n")]
    [InlineData("- type: 'foreach'\n  var: 'name'\n  in: 'names'\n  do:\n  - type: 'text'\n    value: 'Late'\n")]
    public void EveryFieldPlayersRead_IsChecked(string nodes) => Assert.Single(Run(Check, nodes));

    [Theory]
    [InlineData("- type: 'link'\n  label: '{townName}'\n  target: 'Start'\n  snapshot: true\n  style: 'button'\n  audio:\n    click: 'sfx://click'\n")]
    [InlineData("- type: 'popup'\n  layout: 'setup'\n  audio:\n    okay: 'sfx://click'\n")]
    [InlineData("- type: 'input'\n  var: 'townName'\n  options:\n  - value: 'a'\n    label: '{townName}'\n")]
    [InlineData("- type: 'checkpoint'\n  id: 'dawn'\n  diagnostic: 'at dawn'\n")]
    [InlineData("- type: 'let'\n  var: 'space'\n  expr: '\" \"'\n")]
    public void FieldsPlayersDontRead_ArentChecked(string nodes) => Assert.Empty(Run(Check, nodes));

    [Fact]
    public void APassagesOwnHeaders_AndALayout_AreChecked()
    {
        var findings = Run(Check, "- type: 'break'\n", null,
            ("passages/Hall.mws.yaml", "format: 'mws/0.6'\npassage_id: 'Hall'\ntitle: 'The hall'\nsubtitle: 'Late'\nlocation:\n  name: 'Hall'\nlayout: 'narration'\nnodes: []\n"),
            ("layouts/narration.mws.yaml", "format: 'mws/0.6'\nlayout_id: 'narration'\nheader:\n- type: 'text'\n  value: 'Town'\n"));

        Assert.Equal([("layouts/narration.mws.yaml", 5), ("passages/Hall.mws.yaml", 3), ("passages/Hall.mws.yaml", 4), ("passages/Hall.mws.yaml", 6)],
            findings.Select(f => (f.File, f.Line)));
    }
}

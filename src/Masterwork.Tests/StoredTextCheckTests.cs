using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class StoredTextCheckTests
{
    private static readonly IModuleCheck Check = new StoredTextCheck();

    [Theory]
    [InlineData("\"restext://Start_Title\"")]
    [InlineData("round > 1 ? \"restext://Start_Title\" : \"\"")]
    [InlineData("\"Go to \" + \"restext://Start_Title\"")]
    public void TextFromRestext_MustNotBeStored(string expr)
    {
        var finding = Assert.Single(Run(Check, Assign("townName", expr)));

        Assert.Equal(("stored-text", CheckSeverity.Error, "passages/Start.mws.yaml", 7), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("stores text from restext in 'townName'", finding.Message);
    }

    [Theory]
    [InlineData("names", "[..names, \"restext://Start_Title\"]")]
    [InlineData("elder.name", "\"restext://Start_Title\"")]
    [InlineData("elder", "{ name: \"restext://Start_Title\", born: \"spring\", sheep: 0 }")]
    public void TextFromRestext_MustNotBeStoredInsideAValueEither(string variable, string expr) =>
        Assert.Single(Run(Check, Assign(variable, expr)));

    [Fact]
    public void ALetMayHoldRestext_ToShowIt_ButNotToCompareOrStoreIt()
    {
        const string Let = "- type: 'let'\n  var: 'title'\n  expr: '\"restext://Start_Title\"'\n- type: 'text'\n  value: '{title}'\n";

        Assert.Empty(Run(Check, Let));
        Assert.Contains("compares text from restext", Assert.Single(Run(Check, Let + When("title == townName"))).Message);
        Assert.Contains("compares text from restext", Assert.Single(Run(Check, Let + Switch("title"))).Message);
        Assert.Contains("stores text from restext", Assert.Single(Run(Check, Let + Assign("townName", "title"))).Message);
    }

    [Theory]
    [InlineData("townName == \"restext://Start_Title\"")]
    [InlineData("names.contains(\"restext://Start_Title\")")]
    [InlineData("names.countif(\"restext://Start_Title\") > 0")]
    public void AComparisonWithRestext_IsReported(string condition) =>
        Assert.Contains("compares text from restext", Assert.Single(Run(Check, When(condition))).Message);

    [Fact]
    public void AMatchOnRestext_IsReported() =>
        Assert.Equal(8, Assert.Single(Run(Check, Switch("townName", "restext://Start_Title"))).Line);

    [Theory]
    [InlineData("{currentSeason}")]
    [InlineData("{duel}")]
    [InlineData("{elder.born}")]
    [InlineData("{seasons[0]}")]
    [InlineData("{seasons}")]
    [InlineData("{duel == \"won\" ? \"You won\" : duel}")]
    public void AChoiceValue_MustNotBeShown(string text) =>
        Assert.Contains("shows players a choice value", Assert.Single(Run(Check, Text(text))).Message);

    [Theory]
    [InlineData("{duel == \"won\" ? \"You won\" : \"You lost\"}")]
    [InlineData("{townName} in round {round}, {elder.name}")]
    [InlineData("{harvest[currentSeason]}")]
    public void TextChosenByAChoice_MayBeShown(string text) => Assert.Empty(Run(Check, Text(text)));

    [Fact]
    public void AChoiceValueShownThroughALetLoopOrRestext_IsReported()
    {
        var findings = Run(Check, """
            - type: 'let'
              var: 'when'
              expr: 'round > 1 ? currentSeason : "never"'
            - type: 'text'
              value: '{when}'
            - type: 'foreach'
              var: 'season'
              in: 'seasons'
              do:
              - type: 'text'
                value: '{season}'
            - type: 'text'
              value: 'restext://Start_Season'
            """, null, ("en-US.restext", "Start_Season=It is {currentSeason}.\n"), ("fr.restext", "Start_Season=C'est l'été.\n"));

        Assert.Equal([("en-US.restext", 1), ("passages/Start.mws.yaml", 9), ("passages/Start.mws.yaml", 15)],
            findings.Select(f => (f.File, f.Line)).Order());
    }

    [Fact]
    public void AChoiceValueInSaveMetadata_IsReported()
    {
        var findings = Run(Check, Text("Hello"), null,
            ("manifest.yaml", "id: 'test.typed'\ntitle: 'Typed'\nversion: '1.0.0'\nformat: 'mws/0.6'\nsave_metadata:\n- key: 'season'\n  value: '{currentSeason}'\n"));

        Assert.Equal("manifest.yaml", Assert.Single(findings).File);
    }

    [Fact]
    public void AnOptionStoringRestext_IsReported_ButItsLabelMayBeRestext()
    {
        var finding = Assert.Single(Run(Check, """
            - type: 'input'
              var: 'townName'
              options:
              - value: 'restext://Start_Title'
                label: 'restext://Start_Title'
            """));

        Assert.Equal(8, finding.Line);
    }

    [Fact]
    public void RestextThatRefersToItself_IsReadOnce() =>
        Assert.Single(Run(Check, Text("restext://Start_A"), null, ("en-US.restext", "Start_A={duel} restext://Start_B\nStart_B=restext://Start_A\n")));

    [Fact]
    public void TheCheckIsRegistered_AndOnByDefault() =>
        Assert.Contains(ModuleChecker.Run(Module(Text("{currentSeason}")), []).Findings, f => f.Check == StoredTextCheck.CheckId && f.Severity == CheckSeverity.Error);

    private static string Text(string value) => $"- type: 'text'\n  value: '{value}'\n";

    private static string When(string condition) => $"- type: 'conditional'\n  if: '{condition}'\n  then: []\n";

    private static string Switch(string on, string match = "x") => $"- type: 'switch'\n  on: '{on}'\n  cases:\n  - match: '{match}'\n    do: []\n";
}

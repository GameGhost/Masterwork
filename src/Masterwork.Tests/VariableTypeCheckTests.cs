using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class VariableTypeCheckTests
{
    private static readonly IModuleCheck Check = new VariableTypeCheck();

    [Theory]
    [InlineData("round", "\"three\"", "'round' is 'int', but this stores the word \"three\"")]
    [InlineData("townName", "0", "An unset string is \"\"")]
    [InlineData("festivalHeld", "1", "Use true or false")]
    [InlineData("festivalHeld", "\"yes\"", "'festivalHeld' is 'bool'")]
    [InlineData("names", "townName", "is an array of 'string', but this stores text")]
    [InlineData("names", "[round]", "An item of 'names' is 'string', but this stores a number")]
    [InlineData("currentSeason", "\"witch\"", "doesn't include \"witch\"")]
    [InlineData("currentSeason", "round > 1 ? \"spring\" : \"later\"", "doesn't include \"later\"")]
    [InlineData("currentSeason", "townName", "has to be shown to be one of spring, summer, autumn, winter")]
    [InlineData("duel", "\"fled\"", "doesn't include \"fled\"")]
    [InlineData("visitSeason", "currentSeason", "doesn't include \"autumn\", \"winter\"")]
    [InlineData("seasons", "[..seasons, \"monsoon\"]", "doesn't include \"monsoon\"")]
    [InlineData("harvest[currentSeason]", "\"lots\"", "but this stores the word \"lots\"")]
    [InlineData("elder.born", "\"monday\"", "doesn't include \"monday\"")]
    [InlineData("elder.age", "3", "has no field 'age'")]
    [InlineData("elder", "{ name: \"Ana\", born: \"spring\" }", "has no field 'sheep'")]
    [InlineData("elder", "{ name: \"Ana\", born: \"spring\", sheep: 1, age: 3 }", "which has no field 'age'")]
    [InlineData("elder", "{ name: \"Ana\", born: \"monday\", sheep: 1 }", "doesn't include \"monday\"")]
    public void AStoredValue_MustFitWhatItIsStoredIn(string variable, string expr, string message)
    {
        var finding = Assert.Single(Run(Check, Assign(variable, expr)));

        Assert.Equal(("variable-type", CheckSeverity.Error, "passages/Start.mws.yaml"), (finding.Check, finding.Severity, finding.File));
        Assert.Contains(message, finding.Message);
    }

    [Theory]
    [InlineData("currentSeason", "\"\"")]
    [InlineData("currentSeason", "visitSeason")]
    [InlineData("currentSeason", "seasons.shuffled()[0]")]
    [InlineData("currentSeason", "[\"spring\", \"autumn\"].shuffled()[0]")]
    [InlineData("elder", "{ name: \"Ana\", born: visitSeason, sheep: 1 }")]
    [InlineData("elder", "villagers[0]")]
    [InlineData("villagers", "[..villagers, elder]")]
    [InlineData("round", "harvest[currentSeason] + villagers.length()")]
    [InlineData("townName", "currentSeason")]
    [InlineData("settings", "{ volume: 3 }")]
    public void AValueThatFits_IsNotReported(string variable, string expr) => Assert.Empty(Run(Check, Assign(variable, expr)));

    [Theory]
    [InlineData("settings", "{ leader: elder }", "'leader' holds a record")]
    [InlineData("settings", "{ all: villagers }", "'all' holds a record")]
    [InlineData("names", "[names]", "spread it with '..'")]
    [InlineData("names", "[harvest]", "An array can't hold a map")]
    public void ALiteral_MustNotNestTooDeepThroughAVariable(string variable, string expr, string message) =>
        Assert.Contains(Run(Check, Assign(variable, expr)), f => f.Message.Contains(message));

    [Theory]
    [InlineData("duel == \"fled\"", "\"fled\", which it can never be. Its values are won, lost, drawn")]
    [InlineData("duel == 1", "the number 1")]
    [InlineData("duel != 0", "or \"\" when it's unset")]
    [InlineData("currentSeason == trial", "a value of the type 'verdict'")]
    [InlineData("seasons.countif(\"monsoon\") > 0", "\"monsoon\"")]
    [InlineData("seasons.contains(\"monsoon\")", "\"monsoon\"")]
    [InlineData("villagers.countif(\"born: monday\") > 0", "\"monday\"")]
    [InlineData("villagers.countif(\"age: >3\") > 0", "no field 'age'")]
    [InlineData("seasons.countif(round > 1 ? \"monsoon\" : \"spring\") > 0", "\"monsoon\"")]
    [InlineData("villagers.countif(\"age: >\" + round) > 0", "no field 'age'")]
    [InlineData("(round > 1 ? currentSeason : \"\") == \"monsoon\"", "\"monsoon\"")]
    [InlineData("[..seasons, \"\"].contains(\"monsoon\")", "\"monsoon\"")]
    [InlineData("elder == { name: \"Ana\", born: \"spring\", sheep: 1, age: 3 }", "no field 'age'")]
    [InlineData("elder == { name: \"Ana\", born: \"spring\" }", "leaves out its field 'sheep'")]
    [InlineData("elder == { name: \"Ana\", born: \"monday\", sheep: 1 }", "\"monday\"")]
    [InlineData("round == \"three\"", "This compares a number with \"three\"")]
    public void AWordAChoiceNeverHolds_IsReportedWhereItIsCompared(string condition, string message) =>
        Assert.Contains(message, Assert.Single(Run(Check, When(condition))).Message);

    [Theory]
    [InlineData("duel == \"\" || duel == \"won\"")]
    [InlineData("currentSeason == visitSeason")]
    [InlineData("seasons.contains(currentSeason) && seasons.countif(\"!=spring\") > 0")]
    [InlineData("townName == \"anything\"")]
    [InlineData("elder == { name: \"Ana\", born: \"spring\", sheep: 1 }")]
    [InlineData("villagers.countif(\"born: {currentSeason}\") > 0")]
    [InlineData("(round > 1 ? currentSeason : \"\") == \"spring\"")]
    public void AWordAChoiceCanHold_IsNotReported(string condition) => Assert.Empty(Run(Check, When(condition)));

    [Theory]
    [InlineData("harvest[\"spring\"]", null)]
    [InlineData("harvest[visitSeason]", null)]
    [InlineData("harvest[elder.born]", null)]
    [InlineData("harvest[\"monsoon\"]", "\"monsoon\" can't be shown")]
    [InlineData("harvest[\"\"]", "the empty string can't be shown")]
    [InlineData("harvest[townName]", "text can't be shown")]
    [InlineData("harvest[round]", "a number can't be shown")]
    [InlineData("harvest[trial]", "a value of the type 'verdict' can't be shown")]
    public void AMapKey_MustBeShownToBeOneOfItsKeys(string read, string? message)
    {
        var findings = Run(Check, Assign("round", read)).Concat(Run(Check, Assign(read, "round"))).ToList();

        if (message is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(2, findings.Count);
            Assert.All(findings, f => Assert.Contains(message, f.Message));
        }
    }

    [Fact]
    public void ALoopVariableOrLet_IsAKeyWhenItsSourceIs()
    {
        var findings = Run(Check, """
            - type: 'foreach'
              var: 'season'
              in: 'seasons'
              do:
              - type: 'assign'
                var: 'harvest[season]'
                expr: '0'
            - type: 'let'
              var: 'chosen'
              expr: 'round > 1 ? "spring" : currentSeason'
            - type: 'assign'
              var: 'harvest[chosen]'
              expr: '1'
            - type: 'foreach'
              var: 'name'
              in: 'names'
              do:
              - type: 'assign'
                var: 'harvest[name]'
                expr: '0'
            """);

        Assert.Equal(23, Assert.Single(findings).Line);
    }

    [Fact]
    public void ASwitchOnAChoice_MustCoverEveryValueOrHaveADefault()
    {
        const string Cases = """
            - type: 'switch'
              on: 'duel'
              cases:
              - match: 'won'
                do: []
              - match: ['drawn', 'fled']
                do: []

            """;

        var findings = Run(Check, Cases);

        Assert.Equal([6, 10], findings.Select(f => f.Line).Order());
        Assert.Contains(findings, f => f.Message.Contains("no default: and no case for lost"));
        Assert.Contains(findings, f => f.Message.Contains("\"fled\""));
        Assert.Single(Run(Check, Cases + "  default: []\n"));
    }

    [Fact]
    public void ASwitchOnALetThatMayBeUnset_MustStillCoverEveryValue() =>
        Assert.Contains("no case for guilty", Assert.Single(Run(Check, """
            - type: 'let'
              var: 'outcome'
              expr: 'round > 1 ? trial : ""'
            - type: 'switch'
              on: 'outcome'
              cases:
              - match: 'innocent'
                do: []
            """)).Message);

    [Fact]
    public void AnInputsOptions_MustFitItsVariable()
    {
        var findings = Run(Check, """
            - type: 'input'
              var: 'duel'
              options:
              - value: 'won'
                label: 'Won'
              - value: 'fled'
                label: 'Fled'
            - type: 'input'
              var: 'round'
              options:
              - value: '1'
                label: 'One'
            - type: 'input'
              var: 'currentSeason'
            """);

        Assert.Equal([10, 18], findings.Select(f => f.Line));
        Assert.Contains("\"fled\"", findings[0].Message);
        Assert.Contains("has to be shown to be one of", findings[1].Message);
    }

    [Fact]
    public void AStringThatOnlyHoldsNumbers_IsReported_AndSoIsEveryVariableItIsCopiedTo()
    {
        var findings = Run(Check, Assign("page", "deck[0]") + Assign("deck", "[3, 5]") + Assign("shown", "page") + Assign("total", "page + 1"), """
            variables:
              deck: { type: 'array', itemType: 'string' }
              page: 'string'
              shown: 'string'
              total: 'int'
            """);

        Assert.Equal([7, 10, 13], findings.Select(f => f.Line));
        Assert.Contains("'page' is 'string', but this stores a number", findings[0].Message);
    }

    // Both are in the canonical modules, found by the text-variables research.
    [Fact]
    public void TheMistakesTheModulesHave_AreReportedOnceTheirVariablesDeclareTheirValues()
    {
        var findings = Run(Check, When("generationTwoOutcome == \"witch\"") + When("allegianceChanged == 1"), """
            variables:
              generationTwoOutcome: { type: 'string', values: ['witchKilled', 'witchSpared'] }
              allegianceChanged: { type: 'string', values: ['yes', 'no'] }
            """);

        Assert.Equal([6, 9], findings.Select(f => f.Line));
        Assert.Contains("\"witch\"", findings[0].Message);
        Assert.Contains("the number 1", findings[1].Message);
    }

    [Theory]
    [InlineData("0.6", 3)]
    [InlineData("0.5", 0)]
    public void TheOldArrayNames_AreReportedInAV06Module(string format, int expected)
    {
        var findings = Run(Check, "- type: 'text'\n  value: 'Hello'\n", """
            types:
              hand:
                fields:
                  cards: 'int_array'
            variables:
              names: 'string_array'
              flags: { type: 'bool_array' }
            """,
            ("manifest.yaml", $"id: 'test.typed'\ntitle: 'Typed'\nversion: '1.0.0'\nformat: 'mws/{format}'\n"),
            ("passages/Start.mws.yaml", Passage("Start", "- type: 'text'\n  value: 'Hello'", format)));

        Assert.Equal(expected, findings.Count);
        Assert.All(findings, f => Assert.Contains("which v0.6 replaces", f.Message));
    }

    [Fact]
    public void ADefaultOutsideItsValues_IsAnError()
    {
        var module = Module("- type: 'text'\n  value: 'Hello'\n", "variables:\n  duel: { type: 'string', values: ['won', 'lost'], default: 'fled' }\n");

        Assert.Contains(ModuleChecker.Run(module, []).Findings, f => f.Severity == CheckSeverity.Error && f.Message.Contains("fled"));
    }

    [Fact]
    public void AProblemInRestext_IsReportedAtItsEntry()
    {
        var finding = Assert.Single(Run(Check, "- type: 'text'\n  value: 'restext://Start_Harvest'\n", null,
            ("en-US.restext", "Start_Title=Start\nStart_Harvest=You reap {harvest[round]}.\n")));

        Assert.Equal(("en-US.restext", 2), (finding.File, finding.Line));
    }

    [Fact]
    public void TheCheckIsRegistered_AndOnByDefault() =>
        Assert.Contains(ModuleChecker.Run(Module(Assign("round", "\"x\"")), []).Findings, f => f.Check == VariableTypeCheck.CheckId && f.Severity == CheckSeverity.Error);

    private static string When(string condition) => $"- type: 'conditional'\n  if: '{condition}'\n  then: []\n";
}

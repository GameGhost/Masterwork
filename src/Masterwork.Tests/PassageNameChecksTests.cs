using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class PassageNameChecksTests
{
    private const string Break = "- type: 'break'";

    [Theory]
    [InlineData("ATOW-Preparations")]
    [InlineData("9Note")]
    [InlineData("TITLE SCREEN")]
    [InlineData("GoodNote ")]
    [InlineData("Fièvre")]
    public void AnIdThatIsNotAValidKey_IsAnError(string id)
    {
        var finding = Assert.Single(Run(new PassageIdKeyFormCheck(), Break, null, ("passages/Other.mws.yaml", Passage(id, Break))));

        Assert.Equal(("passage-id-key-form", CheckSeverity.Error, "passages/Other.mws.yaml", 2), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains($"'{id}'", finding.Message);
    }

    [Theory]
    [InlineData("Gen1_Fever_R1_Hub")]
    [InlineData("_9note")]
    public void AnIdThatIsAValidKey_IsFine(string id) =>
        Assert.Empty(Run(new PassageIdKeyFormCheck(), Break, null, ("passages/Other.mws.yaml", Passage(id, Break))));

    [Theory]
    [InlineData("passages/00012-Hall.mws.yaml")]
    [InlineData("passages/hall.mws.yaml")]
    [InlineData("passages-override/_Hall.mws.yaml")]
    public void AFileNotNamedAfterItsPassage_IsAnError(string path)
    {
        var finding = Assert.Single(Run(new PassageFileNameCheck(), Break, null, (path, Passage("Hall", Break))));

        Assert.Equal(("passage-file-name", CheckSeverity.Error, path, 2), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("Hall.mws.yaml", finding.Message);
    }

    [Fact]
    public void AFileNamedAfterItsPassage_IsFine() =>
        Assert.Empty(Run(new PassageFileNameCheck(), Break, null, ("passages/Hall.mws.yaml", Passage("Hall", Break))));

    [Fact]
    public void ANextPassageVariable_MayStartWithAPassageId()
    {
        var findings = Run(new VariableCamelCaseCheck(), Break,
            "variables:\n  Gen1_Fever_R1_Hub_next: 'string'\n  Gen1_Fever_R1_Hub_next2: 'string'\n  Gen1_Fever_R2_Hub_next: 'string'\n",
            ("passages/Gen1_Fever_R1_Hub.mws.yaml", Passage("Gen1_Fever_R1_Hub", Break)));

        Assert.Contains("'Gen1_Fever_R2_Hub_next'", Assert.Single(findings).Message);
    }

    [Fact]
    public void Timeline_IsARoleWord() =>
        Assert.Empty(Run(new PassageKeyRoleCheck(), Break, null, ("en-US.restext", "Start_Timeline=Back at the start\nStart_Timeline_Return=Back again\n")));
}

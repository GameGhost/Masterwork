using Masterwork.Authoring;
using Masterwork.Authoring.Checks;
using Masterwork.Authoring.Names;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

/// <summary>What the module checks say about text maps.</summary>
public class TextMapCheckTests
{
    private const string Maps = TypedModule.Variables + """
        textMaps:
          SeasonName:
            keyType: 'season'
            default: 'restext://Season_None'
            values:
              spring: 'restext://Season_Spring'
          RoundName:
            keyType: 'int'
            values:
              1: 'restext://Season_Spring'
          Held:
            keyType: 'bool'
            values:
              true: 'restext://Season_Spring'
              false: 'restext://Season_None'

        """;

    private static readonly (string, string) Restext = ("en-US.restext", "Start_Title=Start\nSeason_None=none\nSeason_Spring=Spring in {townName}\n");

    // Reads every text map above, so none of them is unused.
    private const string ReadsAll = "- { type: 'text', value: '{SeasonName[[currentSeason]]}{RoundName[[round]]}{Held[[festivalHeld]]}' }\n";

    private static string Text(string value) => $"- type: 'text'\n  value: '{value}'\n";

    private static IReadOnlyList<CheckFinding> Check(IModuleCheck check, string nodes, string? variables = null, params (string Path, string Text)[] files) =>
        Run(check, nodes, variables ?? Maps, [Restext, .. files]);

    private static CheckFinding Only(IModuleCheck check, string nodes, string? variables = null, params (string Path, string Text)[] files) =>
        Assert.Single(Check(check, nodes, variables, files));

    private static string WithMap(string textMap) => TypedModule.Variables + "textMaps:\n  " + textMap + "\n";

    // ── Uses that are right ──────────────────────────────────────────────────

    [Fact]
    public void AModuleThatUsesItsTextMapsWell_HasNoFindings()
    {
        var nodes = ReadsAll + "- { type: 'let', var: 'name', expr: 'SeasonName[[villagers[0].born]]' }\n" + Text("{name}{RoundName[[round + 1]]}{SeasonName[[visitSeason]]}");

        Assert.Empty(ModuleChecker.Run(Module(nodes, Maps, Restext), [], [
            new UndeclaredVariableCheck(), new VariableTypeCheck(), new StoredTextCheck(), new TextMapCheck(), new UnusedTextMapCheck(),
            new TextMapPascalCaseCheck(), new LiteralTextCheck()]).Findings);
    }

    // ── variable-type: keys ──────────────────────────────────────────────────

    [Theory]
    [InlineData("{SeasonName[[trial]]}", "'SeasonName'")]
    [InlineData("{SeasonName[[\"winer\"]]}", "'SeasonName'")]
    [InlineData("{SeasonName[[townName]]}", "'SeasonName'")]
    [InlineData("{SeasonName[[round]]}", "'SeasonName'")]
    [InlineData("{RoundName[[currentSeason]]}", "'RoundName'")]
    [InlineData("{RoundName[[festivalHeld]]}", "'RoundName'")]
    [InlineData("{Held[[round]]}", "'Held'")]
    public void AKeyOfTheWrongType_IsAFinding(string value, string named) =>
        Assert.Contains(named, Only(new VariableTypeCheck(), Text(value)).Message);

    // ── undeclared-variable: names and brackets ──────────────────────────────

    [Theory]
    [InlineData("{Nope[[round]]}", "'Nope'", "isn't a declared text map")]
    [InlineData("{SeasonName[currentSeason]}", "'SeasonName'", "SeasonName[[key]]")]
    [InlineData("{SeasonName}", "'SeasonName'", "SeasonName[[key]]")]
    [InlineData("{harvest[[currentSeason]]}", "'harvest'", "harvest[key]")]
    public void AnUnknownTextMap_OrTheWrongBrackets_IsAFinding(string value, string named, string says)
    {
        var message = Only(new UndeclaredVariableCheck(), Text(value)).Message;

        Assert.Contains(named, message);
        Assert.Contains(says, message);
    }

    [Fact]
    public void TheWrongBracketsInRestext_AreFoundWhereItsWritten() =>
        Assert.Equal("en-US.restext", Only(new UndeclaredVariableCheck(), Text("restext://Start_Title"), files:
            ("en-US.restext", "Start_Title={SeasonName[currentSeason]}\nSeason_None=none\nSeason_Spring=Spring\n")).File);

    [Fact]
    public void AssigningToATextMap_IsAFinding() =>
        Assert.Contains("'SeasonName', which is a text map", Only(new UndeclaredVariableCheck(), Assign("SeasonName", "\"x\"")).Message);

    [Theory]
    [InlineData("town {place}")]
    [InlineData("restext://Place")]
    public void ATextThatReadsSomethingElse_IsAFinding(string text)
    {
        // The passage's own let doesn't count.
        var finding = Only(new UndeclaredVariableCheck(), "- { type: 'let', var: 'place', expr: '\"x\"' }\n" + Text("{Name[[round]]}"),
            WithMap($"Name: {{ keyType: 'int', values: {{ 1: '{text}' }} }}"),
            ("en-US.restext", "Start_Title=Start\nPlace=in {place}\n"));

        Assert.Contains("'place'", finding.Message);
        Assert.Contains("'Name'", finding.Message);
    }

    // ── text-map ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Name: { keyType: 'season', values: { spring: 'restext://A', summer: 'restext://A' } }", "autumn, winter")]
    [InlineData("Name: { keyType: 'bool', values: { true: 'restext://A' } }", "false")]
    public void ATextMapThatLeavesAKeyOut_WithNoDefault_IsAFinding(string map, string missing)
    {
        var message = Only(new TextMapCheck(), "", WithMap(map)).Message;

        Assert.Contains("'Name'", message);
        Assert.Contains(missing, message);
    }

    [Fact]
    public void ATextMapKeyedByInt_NeedsNoDefault() => Assert.Empty(Check(new TextMapCheck(), "", WithMap("Name: { keyType: 'int', values: { 1: 'a' } }")));

    [Fact]
    public void TextMapsThatLeadBackToThemselves_AreAFinding_ThroughRestextToo()
    {
        var message = Only(new TextMapCheck(), "", TypedModule.Variables + """
            textMaps:
              One: { keyType: 'int', values: { 1: 'restext://One' } }
              Two: { keyType: 'int', values: { 1: '{One[[round]]}' } }
              Outside: { keyType: 'int', values: { 1: '{One[[round]]}' } }
            """, ("en-US.restext", "Start_Title=Start\nOne={round == 1 ? Two[[round]] : \"\"}\n")).Message;

        Assert.Contains("One", message);
        Assert.Contains("Two", message);
        Assert.DoesNotContain("Outside", message);
    }

    [Fact]
    public void ATextThatDrawsAtRandom_IsAFinding() =>
        Assert.Contains("'Name'", Only(new TextMapCheck(), "", WithMap("Name: { keyType: 'int', values: { 1: '{rand_between(1, 6, \"k\")}' } }")).Message);

    [Theory]
    [InlineData("- { type: 'let', var: 'seasonName', expr: '1' }")]
    [InlineData("- { type: 'foreach', var: 'seasonname', in: 'names', do: [] }")]
    public void ALetOrLoopVariableWithATextMapsName_InAnyCase_IsAFinding(string node)
    {
        var finding = Only(new TextMapCheck(), node);

        Assert.Contains("'SeasonName'", finding.Message);
        Assert.Equal("passages/Start.mws.yaml", finding.File);
    }

    // ── stored-text ──────────────────────────────────────────────────────────

    [Fact]
    public void StoringOrComparingTextFromATextMap_IsAFinding_ThroughALetToo()
    {
        const string Let = "- { type: 'let', var: 'name', expr: 'SeasonName[[currentSeason]]' }\n";

        Assert.Contains("'SeasonName'", Only(new StoredTextCheck(), Assign("townName", "SeasonName[[currentSeason]]")).Message);
        Assert.Contains("'SeasonName'", Only(new StoredTextCheck(), Let + Assign("townName", "name")).Message);
        Assert.Contains("'SeasonName'", Only(new StoredTextCheck(), Let + "- { type: 'conditional', if: 'name == townName', then: [] }").Message);
    }

    [Fact]
    public void ShowingAChoiceThroughATextMap_IsRight_ButNotInsideOneOfItsTexts()
    {
        Assert.Empty(Check(new StoredTextCheck(), Text("{SeasonName[[currentSeason]]}")));
        Assert.Contains("'Name'", Only(new StoredTextCheck(), "", WithMap("Name: { keyType: 'int', values: { 1: 'In {currentSeason}' } }")).Message);
    }

    // ── The rest ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("seasonName", 1)]
    [InlineData("Season_Name", 1)]
    [InlineData("SeasonName2", 0)]
    public void ATextMapsName_IsPascalCase(string name, int findings)
    {
        var found = Check(new TextMapPascalCaseCheck(), "", WithMap($"{name}: {{ keyType: 'int', values: {{ 1: 'a' }} }}"));

        Assert.Equal(findings, found.Count);
        Assert.All(found, f => Assert.Contains($"'{name}'", f.Message));
        Assert.All(found, f => Assert.Equal(CheckSeverity.Warning, f.Severity));
    }

    [Fact]
    public void TheVariableNamingChecks_LeaveTextMapsAlone()
    {
        var variables = WithMap("PlayerStr: { keyType: 'int', values: { 1: 'a' } }");

        Assert.Empty(Check(new VariableCamelCaseCheck(), "", variables));
        Assert.Empty(Check(new VariableTypeMarkerCheck(), "", variables));
    }

    [Fact]
    public void ATextMapNothingReads_IsAWarning()
    {
        var finding = Only(new UnusedTextMapCheck(), Text("{RoundName[[round]]}{Held[[true]]}"));

        Assert.Contains("'SeasonName'", finding.Message);
        Assert.Equal(CheckSeverity.Warning, finding.Severity);
        Assert.Empty(Check(new UnusedTextMapCheck(), Text("restext://Start_Title"), files:
            ("en-US.restext", "Start_Title={SeasonName[[currentSeason]]}{RoundName[[1]]}{Held[[true]]}\n")));
    }

    [Fact]
    public void AnAssetPacksTextMaps_ArentUnused_WhenThePackIsCheckedAlone() =>
        Assert.Empty(Check(new UnusedTextMapCheck(), "", files: ("manifest.yaml", "type: 'assets'\nid: 'test.pack'\ntitle: 'Pack'\nversion: '1.0.0'\n")));

    [Fact]
    public void ATextMapReadOnlyByItsOwnText_IsUnused() =>
        Assert.Contains("'Name'", Only(new UnusedTextMapCheck(), "", WithMap("Name: { keyType: 'int', values: { 1: '{Name[[2]]}' } }")).Message);

    [Fact]
    public void WrittenText_IsAFindingOfLiteralText()
    {
        var finding = Only(new LiteralTextCheck(), "", WithMap("Name: { keyType: 'int', default: 'many', values: { 1: 'restext://Season_None' } }"));

        Assert.Contains("'Name'", finding.Message);
        Assert.Contains("'many'", finding.Message);
        Assert.Equal("_variables.yaml", finding.File);
    }

    [Fact]
    public void AJoinWithTextFromATextMap_IsRead() =>
        Assert.Contains("Spring", Only(new FragmentJoinCheck(), Text("{RoundName[[1]]}restext://Season_None")).Message);

    [Fact]
    public void PreviewsAboveATextMapsTexts_AreRegenerated_AndCheckedForBeingStale()
    {
        const string Stale = "textMaps:\n  Name:\n    keyType: 'int'\n    values:\n      # en-US.restext:9 | \"old\"\n      1: 'restext://Season_None'\n";
        var module = Module("", TypedModule.Variables + Stale, Restext, ("variables/more.yaml", Stale.Replace("Name:", "Other:").Replace("# en", "# ../en")));

        Assert.Equal(2, ModuleChecker.Run(module, [], [new StalePreviewCheck()]).Findings.Count);

        var regenerated = ModulePreviews.Regenerate(module);
        Assert.Contains("      # en-US.restext:2 | \"none\"\n      1: ", regenerated.Files["_variables.yaml"].Text);
        Assert.Contains("      # ../en-US.restext:2 | \"none\"\n      1: ", regenerated.Files["variables/more.yaml"].Text);
        Assert.Empty(ModuleChecker.Run(regenerated, [], [new StalePreviewCheck()]).Findings);
    }

    [Fact]
    public void AnInvalidTextMap_IsASourceErrorThatNamesIt() =>
        Assert.Contains("'Name'", Assert.Single(ModuleChecker.Run(Module("", WithMap("Name: { keyType: 'nope', values: { a: 'A' } }")), []).Findings,
            f => f.Severity == CheckSeverity.Error).Message);
}

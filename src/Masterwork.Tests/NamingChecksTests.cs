using Masterwork.Authoring;
using Masterwork.Authoring.Checks;

namespace Masterwork.Tests;

public sealed class NamingChecksTests
{
    [Fact]
    public void APassageKey_MustFollowItsPassageIdWithARoleWord()
    {
        var findings = Run(new PassageKeyRoleCheck(), Restext("""
            RumorCreep_Title=The Rumor
            RumorCreep_Narrative_01=It began quietly.
            RumorCreep_003=It spread.
            RumorCreep_Intro=An intro.
            Directive_EachPlayerPays1EstateTax=Each player pays 1 estate tax.
            """), Passage("RumorCreep"));

        Assert.Equal(
            [("passage-key-role", CheckSeverity.Warning, "en-US.restext", 3), ("passage-key-role", CheckSeverity.Warning, "en-US.restext", 4)],
            findings.Select(f => (f.Check, f.Severity, f.File, f.Line)));
        Assert.Contains("'003'", findings[0].Message);
        Assert.Contains("Title, Subtitle, Heading, Narrative, Directive, Click, Choice, Prompt, Button", findings[0].Message);
        Assert.Contains("docs/naming-convention.md", findings[0].Message);
    }

    [Fact]
    public void AKeysStem_IsTheLongestPassageIdItStartsWith()
    {
        var findings = Run(new PassageKeyRoleCheck(), Restext("""
            Setup_PlayerCount_Title=How many players?
            Setup_Greeting=Welcome.
            """), Passage("Setup"), Passage("Setup_PlayerCount"));

        var finding = Assert.Single(findings);
        Assert.Equal(2, finding.Line);
        Assert.Contains("passage ID Setup,", finding.Message);
    }

    [Fact]
    public void ARandomPoolMember_NeedsNoRoleWord()
    {
        var findings = Run(new PassageKeyRoleCheck(), Restext("""
            RumorD_TownHallScene_1=For such a small village...
            RumorD_TownHallScene_2=While the sights...
            """), Passage("RumorD"));

        Assert.Empty(findings);
    }

    [Fact]
    public void ASuppressedPassage_HidesTheFindingsForKeysItsIdIsTheStemOf()
    {
        var findings = Run(new PassageKeyRoleCheck(), Restext("""
            _9note_001=An authors' note.
            Hall_001=The hall.
            """), Passage("_9note", header: "suppress:\n- passage-key-role\n"), Passage("Hall"));

        Assert.Equal(2, Assert.Single(findings).Line);
    }

    [Fact]
    public void AKeyOnlyInAnotherLocale_IsCheckedThere()
    {
        var findings = Run(new PassageKeyRoleCheck(), Restext("Hall_Title=The hall"), Restext("Hall_Title=La salle\nHall_002=Le couloir", "fr"), Passage("Hall"));

        Assert.Equal(("fr.restext", 2), (Assert.Single(findings).File, findings[0].Line));
    }

    [Fact]
    public void ANumberedKey_MustBeARunOrRandomPoolMember()
    {
        var findings = Run(new NumberedKeyCheck(), Restext("""
            Hall_Narrative_01=One.
            Hall_Narrative_1=Unpadded, which run-numbering reports.
            Hall_TownHallScene_1=A random pool member.
            Hall_TownHallScene_01=A padded pool member.
            Hall_003=Numbered without a role.
            Hall_Narrative_Intro_02=A detail before the number.
            Setup_Greeting_1=A numbered shared key.
            Building_PetStore=Not numbered.
            Martial1_Title=A passage ID that ends in a digit.
            Martial1=Only the passage ID.
            """), Passage("Hall"), Passage("Martial1"));

        Assert.Equal([4, 5, 6, 7], findings.Select(f => f.Line));
        Assert.All(findings, f => Assert.Equal(("numbered-key", CheckSeverity.Warning), (f.Check, f.Severity)));
        Assert.Contains("Only a run is numbered", findings[1].Message);
        Assert.Contains("Its passage ID Hall isn't followed by", findings[1].Message);
        Assert.Contains("docs/naming-convention.md#runs", findings[1].Message);
        Assert.Contains("docs/naming-convention.md#random-pools", findings[0].Message);
    }

    [Fact]
    public void ANumberedSharedKey_CantBeSuppressed_ButANumberedPassageKeyCan()
    {
        var findings = Run(new NumberedKeyCheck(), Restext("""
            _9note_001=An authors' note.
            Setup_Greeting_1=Hello.
            """), Passage("_9note", header: "suppress:\n- numbered-key\n"), Passage("Setup_Other"));

        Assert.Equal(2, Assert.Single(findings).Line);
    }

    [Fact]
    public void ARunThatEachRoleNumbersFrom01InReadingOrder_Passes()
    {
        var findings = Run(new RunNumberingCheck(), Restext("""
            Hall_Narrative_01=One.
            Hall_Narrative_02=Two.
            Hall_Directive_01=Do this.
            Hall_Directive_02=Then this.
            Hall_Narrative_03=Three.
            """), Passage("Hall", Texts("Hall_Narrative_01", "Hall_Narrative_02", "Hall_Directive_01", "Hall_Narrative_03", "Hall_Directive_02")));

        Assert.Empty(findings);
    }

    [Fact]
    public void ARunsNumbers_MustHaveTwoDigits_StartAt01_AndHaveNoGapsOrRepeats()
    {
        var findings = Run(new RunNumberingCheck(), Restext("""
            Hall_Narrative_01=One.
            Hall_Narrative_2=Two, unpadded.
            Hall_Narrative_04=Four, after a gap.
            Hall_Narrative_004=Four again, padded to three digits.
            Gate_Directive_02=Starts at two.
            Gate_Directive_03=Three.
            """), Passage("Hall"), Passage("Gate"));

        Assert.All(findings, f => Assert.Equal(("run-numbering", CheckSeverity.Warning), (f.Check, f.Severity)));
        Assert.Equal(
            [(2, "two digits"), (3, "_03 is missing"), (4, "two digits"), (4, "same number as Hall_Narrative_04"), (5, "starts at 02")],
            findings.Select(f => (f.Line, Fragment(f.Message, "two digits", "_03 is missing", "same number as Hall_Narrative_04", "starts at 02"))));
        Assert.Contains("docs/naming-convention.md#runs", findings[0].Message);
    }

    [Fact]
    public void ARun_MustBeNumberedInTheOrderItsPassageReadsIt()
    {
        var findings = Run(new RunNumberingCheck(), Restext("""
            Hall_Narrative_01=One.
            Hall_Narrative_02=Two.
            Hall_Narrative_03=Three.
            """), Passage("Hall", Texts("Hall_Narrative_01", "Hall_Narrative_03", "Hall_Narrative_02", "Hall_Narrative_01")));

        var finding = Assert.Single(findings);
        Assert.Equal(2, finding.Line);
        Assert.Contains("Hall_Narrative_02 is read after Hall_Narrative_03", finding.Message);
        Assert.DoesNotContain("key form", finding.Message);
    }

    [Fact]
    public void ARunsFindings_AreHiddenByItsPassagesSuppress()
    {
        var findings = Run(new RunNumberingCheck(), Restext("""
            _9note_Narrative_1=One.
            _9note_Narrative_3=Three.
            """), Passage("_9note", header: "suppress:\n- run-numbering\n"));

        Assert.Empty(findings);
    }

    [Theory]
    [InlineData("9Note", "_9Note")]
    [InlineData("ATOW-Preparations", "ATOW_Preparations")]
    [InlineData("Variable List CoD", "Variable_List_CoD")]
    public void AKeyUnderAPassageIdWrittenAsAKey_IsThatPassagesKey(string id, string keyForm)
    {
        var restext = Restext($"""
            {keyForm}_Narrative=Fine.
            {keyForm}_003=Numbered without a role.
            """);

        var roleFinding = Assert.Single(Run(new PassageKeyRoleCheck(), restext, Passage(id)));
        Assert.Equal(2, roleFinding.Line);
        Assert.Contains($"starts with {keyForm}, the key form of passage ID {id}, but '003'", roleFinding.Message);
        var numberedFinding = Assert.Single(Run(new NumberedKeyCheck(), restext, Passage(id)));
        Assert.Contains($"{keyForm}, the key form of passage ID {id}", numberedFinding.Message);
        Assert.DoesNotContain("shared key", numberedFinding.Message);

        Assert.Empty(Run(new PassageKeyRoleCheck(), restext, Passage(id, header: "suppress:\n- passage-key-role\n")));
        Assert.Empty(Run(new NumberedKeyCheck(), restext, Passage(id, header: "suppress:\n- numbered-key\n")));
    }

    [Theory]
    [InlineData("9Note", "_9Note")]
    [InlineData("ATOW-Preparations", "ATOW_Preparations")]
    [InlineData("Variable List CoD", "Variable_List_CoD")]
    public void ARunUnderAPassageIdWrittenAsAKey_IsReadInThatPassage_AndNamedInKeyForm(string id, string keyForm)
    {
        var conforming = Run(new RunNumberingCheck(), Restext($"""
            {keyForm}_Narrative_01=One.
            {keyForm}_Narrative_02=Two.
            """), Passage(id, Texts($"{keyForm}_Narrative_01", $"{keyForm}_Narrative_02")));
        var misnumbered = Run(new RunNumberingCheck(), Restext($"""
            {keyForm}_Narrative_01=One.
            {keyForm}_Narrative_03=Three.
            """), Passage(id, Texts($"{keyForm}_Narrative_03", $"{keyForm}_Narrative_01")));

        Assert.Empty(conforming);
        Assert.Equal(
            [(1, $"The run {keyForm}_Narrative is numbered in the order"), (2, $"{keyForm}_Narrative_02 is missing")],
            misnumbered.Select(f => (f.Line, Fragment(f.Message, $"{keyForm}_Narrative_02 is missing", $"The run {keyForm}_Narrative is numbered in the order"))));
        Assert.All(misnumbered, f => Assert.Contains($"{keyForm} is the key form of passage ID {id}.", f.Message));
        Assert.Empty(Run(new RunNumberingCheck(), Restext($"{keyForm}_Narrative_01=One.\n{keyForm}_Narrative_03=Three."),
            Passage(id, header: "suppress:\n- run-numbering\n")));
    }

    [Fact]
    public void AKeysStem_IsTheLongestKeyFormItStartsWith()
    {
        var findings = Run(new PassageKeyRoleCheck(), Restext("""
            Setup_Player_Count_Title=How many players?
            Setup_Player_Greeting=Welcome.
            """), Passage("Setup-Player"), Passage("Setup-Player Count"));

        var finding = Assert.Single(findings);
        Assert.Equal(2, finding.Line);
        Assert.Contains("Setup_Player, the key form of passage ID Setup-Player,", finding.Message);
    }

    [Theory]
    [InlineData("A-B", "A_B")]
    [InlineData("A_B", "A-B")]
    public void OfTwoPassageIdsWithTheSameKeyForm_TheOneWrittenThatWayOwnsTheKeys(string first, string second)
    {
        var restext = Restext("A_B_001=Numbered without a role.");

        var finding = Assert.Single(Run(new PassageKeyRoleCheck(), restext, Passage(first), Passage(second)));
        Assert.Contains("the passage ID A_B,", finding.Message);
        Assert.Empty(Run(new PassageKeyRoleCheck(), restext, Passage("A_B", header: "suppress:\n- passage-key-role\n"), Passage("A-B")));
        Assert.Single(Run(new PassageKeyRoleCheck(), restext, Passage("A_B"), Passage("A-B", header: "suppress:\n- passage-key-role\n")));
    }

    [Fact]
    public void OfTwoPassageIdsWithTheSameKeyForm_NeitherWrittenThatWay_TheFirstInOrdinalOrderOwnsTheKeys()
    {
        var restext = Restext("A_B_001=Numbered without a role.");

        var finding = Assert.Single(Run(new PassageKeyRoleCheck(), restext, Passage("A-B"), Passage("A B")));
        Assert.Contains("the key form of passage ID A B,", finding.Message);
        Assert.Empty(Run(new PassageKeyRoleCheck(), restext, Passage("A-B"), Passage("A B", header: "suppress:\n- passage-key-role\n")));
        Assert.Single(Run(new PassageKeyRoleCheck(), restext, Passage("A-B", header: "suppress:\n- passage-key-role\n"), Passage("A B")));
    }

    [Fact]
    public void AVariable_MustBeCamelCase_ApartFromItsAllowedSuffixesAndReservedNames()
    {
        var findings = Run(new VariableCamelCaseCheck(), Variables("""
              _ProgressRound: 'int'
              playerNameA: 'string'
              bar1: 'int'
              agilityA_submitted: 'bool'
              Feverheart_next: 'string'
              EssentialSalts1_next2: 'string'
              ATOWStatue: 'string'
              max_score: 'int'
              Agility_submitted: 'bool'
              Elsewhere_next: 'string'
              Feverheart_later: 'string'
            """), Passage("Feverheart"), Passage("EssentialSalts1"));

        Assert.Equal([8, 9, 10, 11, 12], findings.Select(f => f.Line));
        Assert.All(findings, f => Assert.Equal(("variable-camel-case", CheckSeverity.Warning, "_variables.yaml"), (f.Check, f.Severity, f.File)));
        Assert.Contains("'ATOWStatue' isn't camelCase", findings[0].Message);
        Assert.Contains("docs/naming-convention.md#variables", findings[0].Message);
    }

    [Fact]
    public void AVariableFinding_IsAtItsDeclaration_WhichNoPassageCanSuppress()
    {
        var findings = Run(new VariableCamelCaseCheck(),
            ("variables/players.yaml", "standard_variables:\n- Townname\n"),
            Passage("Hall", "- type: 'text'\n  value: '{Townname}'\n", header: "suppress:\n- variable-camel-case\n"));

        Assert.Equal(("variables/players.yaml", 2), (Assert.Single(findings).File, findings[0].Line));
    }

    [Fact]
    public void AVariable_MustNotEndInATypeMarker_EvenBeforeItsPlayerLetterSlotDigitsOrSuffix()
    {
        var findings = Run(new VariableTypeMarkerCheck(), Variables("""
              playerCountText: 'string'
              strA: 'int'
              checkpoint: 'string'
              _rawStr: 'string'
              playtxt: 'string'
              nameStr: 'string'
              eliminatedArr: 'string_array'
              votesArray2: 'string_array'
              answerTxtB: 'string'
              playtxt_submitted: 'bool'
              nameStr2A: 'string'
            """));

        Assert.Equal([6, 7, 8, 9, 10, 11, 12], findings.Select(f => f.Line));
        Assert.All(findings, f => Assert.Equal(("variable-type-marker", CheckSeverity.Warning, "_variables.yaml"), (f.Check, f.Severity, f.File)));
        Assert.Contains("'playtxt' ends in the type marker 'txt'", findings[0].Message);
        Assert.Contains("docs/naming-convention.md#meaning-not-type", findings[0].Message);
    }

    [Fact]
    public void TypesFieldsAndValues_FollowTheConventionToo()
    {
        var declarations = ("_variables.yaml", """
            types:
              Season:
                values: ['spring', 'late summer', 'A', 'AB']
              villager:
                fields:
                  full_name: 'string'
                  nameStr: 'string'
                  mood: { type: 'string', values: ['Happy', 'sad'] }
              hallArr:
                values: ['open']
            variables:
              duel: { type: 'string', values: ['won', 'lost_badly'] }

            """);

        var camelCase = Run(new VariableCamelCaseCheck(), declarations);
        Assert.Equal([2, 3, 3, 6, 8, 12], camelCase.Select(f => f.Line));
        Assert.Contains("The type 'Season'", camelCase[0].Message);
        Assert.Contains("The value 'late summer' of 'Season'", camelCase[1].Message);
        Assert.Contains("The field 'full_name' of 'villager'", camelCase[3].Message);

        var markers = Run(new VariableTypeMarkerCheck(), declarations);
        Assert.Equal([7, 9], markers.Select(f => f.Line));
        Assert.Contains("The field 'nameStr' of 'villager'", markers[0].Message);
        Assert.Contains("The type 'hallArr'", markers[1].Message);
    }

    private static IReadOnlyList<CheckFinding> Run(IModuleCheck check, params (string Path, string Text)[] files) =>
        ModuleChecker.Run(Module(files), [], [check]).Findings;

    private static string Fragment(string message, params string[] fragments) => fragments.First(message.Contains);

    private static string Texts(params string[] keys) =>
        string.Concat(keys.Select(k => $"- type: 'text'\n  value: 'restext://{k}'\n"));

    private static (string, string) Restext(string entries, string locale = "en-US") => ($"{locale}.restext", entries + "\n");

    private static (string, string) Passage(string id, string nodes = "- type: 'text'\n  value: 'restext://Common_Close'\n", string header = "") =>
        ($"passages/{id}.mws.yaml", $"format: 'mws/0.6'\npassage_id: '{id}'\n{header}layout: 'narration'\nnodes:\n{nodes}");

    private static (string, string) Variables(string declarations) => ("_variables.yaml", $"variables:\n{declarations}\n");

    private static ModuleSource Module(params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = "id: 'test.naming'\ntitle: 'Naming'\nversion: '1.0.0'\n",
            ["_variables.yaml"] = "variables:\n  round: 'int'\n",
            ["en-US.restext"] = "Common_Close=Close\n",
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new ModuleSource("test.naming", all.Select(f => new SourceFile(f.Key, f.Value)));
    }
}

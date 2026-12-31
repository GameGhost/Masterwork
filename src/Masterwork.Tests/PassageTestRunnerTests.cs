using Masterwork.Authoring;
using Masterwork.Authoring.PassageTests;
using Masterwork.ModulePacker.PassageTests;

namespace Masterwork.Tests;

public sealed class PassageTestRunnerTests
{
    private const string Variables = """
        types:
          player: { values: ['A', 'B', 'C'] }
          fighter:
            fields: { name: 'string', life: { type: 'int', default: 10 } }
        variables:
          round: 'int'
          luck: 'int'
          festival: 'bool'
          town: 'string'
          mayor: 'player'
          deputy: 'player'
          players: { type: 'array', itemType: 'player' }
          playerName: { type: 'map', keyType: 'player', itemType: 'string' }
          fighters: { type: 'array', itemType: 'fighter' }
          champion: 'fighter'
        """;

    private const string English = """
        Hub_Title=Round {round}
        Hub_Visit=Visit the well
        Hub_Mayor={playerName[mayor]} runs {town}.
        Hub_SignIn=I am {playerName[p]}
        Hub_Go=Go
        Hub_Vote=Vote
        Hub_VoteOkay=Cast
        Hub_Notice=A notice.
        Hub_NoticeOkay=Got it
        Hub_Blank=
        Well_Low=Low water, {luck}.
        Well_High=High water, {luck}.
        Well_Flavor_Cold=It is cold.
        Well_Flavor_Dark=It is dark.
        Well_Back=Back
        """;

    private const string French = """
        Hub_Title=Manche {round}
        Hub_Visit=Visiter le puits
        Hub_Mayor={playerName[mayor]} dirige {town}.
        Hub_SignIn=Je suis {playerName[p]}
        Hub_Go=Aller
        Hub_Vote=Voter
        Hub_VoteOkay=Déposer
        Hub_Notice=Un avis.
        Hub_NoticeOkay=Compris
        Hub_Blank=
        Well_Low=Eau basse, {luck}.
        Well_High=Eau haute, {luck}.
        Well_Flavor_Cold=Il fait froid.
        Well_Flavor_Dark=Il fait noir.
        Well_Back=Retour
        """;

    private const string Hub = """
        format: 'mws/0.6'
        passage_id: 'Hub'
        title: 'restext://Hub_Title'
        layout: 'narration'
        nodes:
        - type: 'assign'
          var: 'round'
          expr: 'round + 1'
        - type: 'conditional'
          if: 'mayor != ""'
          then:
          - { type: 'text', value: 'restext://Hub_Mayor' }
        - type: 'conditional'
          if: 'round == 1'
          then:
          - type: 'popup'
            content:
            - { type: 'text', value: 'restext://Hub_Notice' }
            okay: 'restext://Hub_NoticeOkay'
        - { type: 'link', label: 'restext://Hub_Visit', target: 'Well', snapshot: true }
        - { type: 'link', label: 'restext://Hub_Go', target: 'Well', snapshot: true }
        - { type: 'link', label: 'restext://Hub_Go', target: 'End', snapshot: true }
        - type: 'foreach'
          var: 'p'
          in: 'players'
          do:
          - type: 'link'
            label: 'restext://Hub_SignIn'
            target: 'End'
            snapshot: true
        - type: 'popup'
          label: 'restext://Hub_Vote'
          content:
          - { type: 'input', var: 'luck', label: 'Luck', min: 1, max: 6 }
          - { type: 'input', var: 'playerName["A"]', label: 'Name' }
          - { type: 'input', var: 'festival', label: 'Festival' }
          - { type: 'input', var: 'mayor', label: 'Mayor', options: [{ value: 'A', label: 'a' }, { value: 'B', label: 'b' }] }
          okay: 'restext://Hub_VoteOkay'
          target: 'End'
          snapshot: true
        """;

    private const string Well = """
        format: 'mws/0.6'
        passage_id: 'Well'
        layout: 'narration'
        nodes:
        - { type: 'assign', var: 'luck', expr: 'rand_between(1, 6, "well_luck")' }
        - { type: 'let', var: 'flavor', expr: '["restext://Well_Flavor_Cold", "restext://Well_Flavor_Dark"].shuffled("well_flavor")[0]' }
        - { type: 'text', value: '{flavor}' }
        - type: 'conditional'
          if: 'luck <= 3'
          then:
          - { type: 'text', value: 'restext://Well_Low' }
          else:
          - { type: 'text', value: 'restext://Well_High' }
        - { type: 'link', label: 'restext://Well_Back', target: 'Hub', snapshot: true }
        """;

    private const string End = """
        format: 'mws/0.6'
        passage_id: 'End'
        layout: 'narration'
        nodes:
        - { type: 'link', label: 'Finish', target: 'app::gameover', snapshot: true }
        """;

    [Fact]
    public void AWalkToAPageAndBack_WithPinnedDraws_PassesInEveryLocale()
    {
        var report = Run("""
            start: Hub
            vars: { mayor: 'B', town: 'Ashford', playerName: { B: 'Ben' } }
            draws:
              well_luck: 5
              well_flavor: ['restext://Well_Flavor_Dark', 'restext://Well_Flavor_Cold']
            steps:
            - expect:
                passage: Hub
                vars: { round: 1, luck: 0, playerName: { A: '', B: 'Ben' } }
                shows: [Hub_Title, Hub_Mayor, Hub_Notice]
                offers: [Hub_Visit, Hub_NoticeOkay, Hub_Vote]
            - accept: Hub_NoticeOkay
            - expect: { hides: [Hub_Notice], shows: [Hub_Visit] }
            - follow: Hub_Visit
            - expect: { passage: Well, vars: { luck: 5 }, shows: [Well_High, Well_Flavor_Dark], hides: [Well_Low, Well_Flavor_Cold] }
            - follow: Well_Back
            - expect: { passage: Hub, vars: { round: 2, luck: 5 }, hides: [Hub_Notice] }
            """);

        Assert.Equal((1, 0), (report.Tests, report.Failures.Count));
        Assert.Equal(["en-US", "fr"], report.Locales);
    }

    [Fact]
    public void AFailingExpectation_NamesTheTestStepLocaleAndWhatWasFound()
    {
        var failures = Run("""
            start: Well
            draws: { well_luck: 2 }
            steps:
            - expect: { passage: Well }
            - expect: { passage: Hub, vars: { luck: 4, town: 'Ashford' }, shows: [Well_High], hides: [Well_Low], offers: [Hub_Visit] }
            - follow: Hub_Visit
            """).Failures;

        Assert.All(failures, f => Assert.Equal(("tests/hub.mwtest.yaml", "sample", "step 2 (expect)"), (f.File, f.Test, f.Step)));
        Assert.All(failures, f => Assert.Equal(8, f.Line));
        var french = failures.Where(f => f.Locale == "fr").Select(f => f.Found).ToList();
        Assert.Equal(6, french.Count);
        Assert.Equal(6, failures.Count(f => f.Locale == "en-US"));
        Assert.Equal("passage: expected Hub, found Well", french[0]);
        Assert.Equal("luck: expected 4, found 2", french[1]);
        Assert.Equal("town: expected \"Ashford\", found \"\"", french[2]);
        Assert.StartsWith("Well_High isn't shown: \"Eau haute, 2.\"; shown now:", french[3]);
        Assert.Contains("\"Eau basse, 2.\"", french[3]);
        Assert.Equal("Well_Low is shown: \"Eau basse, 2.\"", french[4]);
        Assert.Equal("Hub_Visit isn't offered; offered now: Well_Back -> Hub", french[5]);
    }

    [Fact]
    public void AnActionNotOffered_ListsWhatWas()
    {
        var found = Found("start: End\nsteps:\n- follow: Hub_Visit");

        Assert.Equal("not offered; offered now: \"Finish\" -> app::gameover", found);
    }

    [Fact]
    public void EqualLabels_AreAmbiguousUntilATargetTellsThemApart()
    {
        Assert.Contains("2 match", Found("start: Hub\nsteps:\n- follow: Hub_Go"));

        Assert.Empty(Run("start: Hub\nsteps:\n- follow: { key: Hub_Go, target: End }\n- expect: { passage: End }").Failures);
    }

    [Fact]
    public void LinksALoopRepeats_AreToldApartByTheLoopVariable()
    {
        const string Setup = "start: Hub\nvars: { players: ['A', 'C'], playerName: { A: 'Ada', B: 'Ben', C: 'Cy' } }\nsteps:\n";

        var ambiguous = Found(Setup + "- follow: Hub_SignIn");
        Assert.Contains("2 match", ambiguous);
        Assert.Contains("Hub_SignIn -> End with p: \"A\", Hub_SignIn -> End with p: \"C\"", ambiguous);

        Assert.Empty(Run(Setup + """
            - expect:
                offers: [{ key: Hub_SignIn, with: { p: 'A' } }]
                shows: [{ key: Hub_SignIn, with: { p: 'A' } }]
                hides: [{ key: Hub_SignIn, with: { p: 'B' } }]
            - follow: { key: Hub_SignIn, with: { p: 'C' } }
            - expect: { passage: End }
            """).Failures);
        Assert.StartsWith("Hub_SignIn with p: B isn't offered", Found(Setup + "- expect: { offers: [{ key: Hub_SignIn, with: { p: 'B' } }] }"));
    }

    [Fact]
    public void AHiddenText_IsFoundWhateverValuesItWasShownWith()
    {
        // Shown on the first turn of the loop, in a popup's own state, and before an accept changed the variable.
        var hub = Hub + """

            - type: 'popup'
              content:
              - { type: 'assign', var: 'luck', expr: '4' }
              - { type: 'text', value: 'restext://Well_Low' }
              okay: 'restext://Hub_VoteOkay'
            - { type: 'text', value: 'restext://Well_High' }
            """;
        const string Setup = "start: Hub\nvars: { round: 1, players: ['A', 'C'], playerName: { A: 'Ada', C: 'Cy' } }\nsteps:\n";
        (string, string) file = ("passages/Hub.mws.yaml", hub);

        Assert.Equal("Hub_SignIn is shown: \"I am Ada\"", Found(Setup + "- expect: { hides: [Hub_SignIn] }", file));
        Assert.Equal("Well_Low is shown: \"Low water, 4.\"", Found(Setup + "- expect: { hides: [Well_Low] }", file));
        Assert.Equal("Well_High is shown: \"High water, 0.\"", Found(Setup + "- accept: Hub_VoteOkay\n- expect: { vars: { luck: 4 }, hides: [Well_High] }", file));
        Assert.Empty(Run(Setup + "- expect: { shows: [{ key: Well_Low, with: { luck: 4 } }], hides: [{ key: Well_Low, with: { luck: 0 } }] }", file).Failures);
    }

    [Fact]
    public void InputsAreSetByVariable_AndCommittedByAccepting()
    {
        Assert.Empty(Run("""
            start: Hub
            steps:
            - input: { luck: 3, playerName: { A: 'Ada' }, festival: true, mayor: 'B' }
            - accept: Hub_Vote
            - expect: { passage: End, vars: { luck: 3, playerName: { A: 'Ada' }, festival: true, mayor: 'B' } }
            """).Failures);
    }

    [Theory]
    [InlineData("- accept: Hub_Vote", "can't be taken until its inputs are filled: luck, playerName[\"A\"]")]
    [InlineData("- input: { luck: 9 }", "luck: '9' isn't accepted; it takes a whole number from 1 to 6")]
    [InlineData("- input: { mayor: 'C' }", "mayor: 'C' isn't one of its options: A, B")]
    [InlineData("- input: { town: 'Ashford' }", "no input for town is shown; inputs shown: luck, playerName[\"A\"], festival, mayor")]
    public void AnInputThatCantBeGiven_Fails(string step, string expected)
    {
        // The mayor already holds one of the options, which the app keeps.
        Assert.Equal(expected, Found("start: Hub\nvars: { mayor: 'A', playerName: { A: 'Ada' } }\nsteps:\n" + step));
    }

    [Fact]
    public void RecordsMapsAndArrays_AreSetAndCheckedInPart()
    {
        const string Setup = "start: End\nvars: { champion: { name: 'Ada' }, fighters: [{ name: 'Ben' }, { life: 4 }], playerName: { C: 'Cy' }, players: ['B', 'A'] }\nsteps:\n";

        Assert.Empty(Run(Setup + """
            - expect:
                vars: { champion: { life: 10 }, fighters: [{ life: 10 }, { name: '', life: 4 }], playerName: { C: 'Cy' }, players: ['B', 'A'] }
            """).Failures);
        Assert.Equal("fighters: expected [{life: 10, name: \"Ben\"}], found [{life: 10, name: \"Ben\"}, {life: 4, name: \"\"}]",
            Found(Setup + "- expect: { vars: { fighters: [{ name: 'Ben' }] } }"));
        Assert.Equal("champion: expected {life: 3, name: \"Ada\"}, found {life: 10, name: \"Ada\"}",
            Found(Setup + "- expect: { vars: { champion: { life: 3 } } }"));
    }

    [Theory]
    [InlineData("rounds: 1", "rounds isn't a declared variable")]
    [InlineData("round: 'many'", "round: 'many' isn't a whole number")]
    [InlineData("mayor: 'E'", "mayor: 'E' isn't one of its values: A, B, C")]
    [InlineData("playerName: { E: 'Eve' }", "playerName: the map has no entry 'E'; its keys are A, B, C")]
    [InlineData("champion: { lives: 3 }", "champion: the record has no field 'lives'; its fields are name, life")]
    [InlineData("players: 'A'", "players: 'A' doesn't fit its type, array")]
    public void AVariableThatDoesntFitItsDeclaration_Fails(string variable, string expected)
    {
        Assert.Equal(expected, Found($"start: End\nvars: {{ {variable} }}\nsteps:\n- expect: {{ passage: End }}"));
        Assert.Equal(expected, Found($"start: End\nsteps:\n- expect: {{ vars: {{ {variable} }} }}"));
    }

    [Fact]
    public void APinnedDraw_CanGiveOneResultPerDraw_SoARedrawShows()
    {
        Assert.Empty(Run("""
            start: Well
            draws: { well_luck: [2, 6] }
            steps:
            - expect: { vars: { luck: 2 } }
            - follow: Well_Back
            - follow: Hub_Visit
            - expect: { vars: { luck: 6 } }
            """).Failures);
    }

    [Theory]
    [InlineData("well_luck: 7", "it draws from 1 to 6")]
    [InlineData("well_luck: high", "gives a number, but it's pinned to 'high'")]
    [InlineData("well_flavor: 1", "gives an order, but it's pinned to '1'")]
    [InlineData("well_flavor: ['restext://Well_Flavor_Dark']", "leaves out \"It is cold.\"")]
    [InlineData("well_flavor: ['damp']", "with 'damp', which isn't among its items")]
    [InlineData("well_lucky: 2", "nothing drew with the pinned seed key 'well_lucky'")]
    public void APinTheModuleCantDraw_Fails(string pin, string expected) =>
        Assert.Contains(expected, Found($"start: Well\ndraws: {{ {pin} }}\nsteps:\n- expect: {{ passage: Well }}"));

    [Fact]
    public void AnyOtherEngineWarning_FailsTheTest() =>
        Assert.Contains("'Missing' does not exist; nothing was inlined", Found("start: End\nsteps:\n- expect: { passage: End }",
            ("passages/End.mws.yaml", End + "\n- { type: 'include_passage', target: 'Missing' }")));

    [Fact]
    public void ReadingAMapWithAnUnsetKey_FailsTheTest_ButNotWhenOnlyTheTestReadsIt()
    {
        var reading = Hub.Replace("if: 'mayor != \"\"'", "if: 'true'");
        Assert.Contains("'playerName' was read with an unset key", Found("start: Hub\nsteps:\n- expect: { passage: Hub }", ("passages/Hub.mws.yaml", reading)));

        Assert.Empty(Run("start: Hub\nvars: { town: 'Ashford' }\nsteps:\n- expect: { hides: [{ key: Hub_Mayor, with: { town: 'Ashford' } }] }").Failures);
    }

    [Fact]
    public void AModuleError_FailsTheStepThatReachedIt()
    {
        var failure = Run("start: Hub\nsteps:\n- follow: Hub_Visit", ("passages/Well.mws.yaml", Well.Replace("'luck <= 3'", "'1 / 0 == 1'"))).Failures[0];

        Assert.Equal("step 1 (follow Hub_Visit)", failure.Step);
        Assert.StartsWith("DivideByZeroException", failure.Found);
        Assert.Contains("Nowhere", Found("start: Nowhere\nsteps:\n- expect: { passage: Hub }"));
    }

    [Fact]
    public void TheEndOfTheGame_IsAPassageToExpect_AndOffersNothing()
    {
        const string Finish = "start: End\nsteps:\n- follow: { target: 'app::gameover' }\n- expect: { passage: 'app::gameover' }";

        Assert.Empty(Run(Finish).Failures);
        Assert.Equal("not offered; offered now: none", Found(Finish + "\n- follow: { target: 'app::gameover' }"));
    }

    [Theory]
    [InlineData("shows: [Hub_Missing]", "Hub_Missing isn't a restext key of this module")]
    [InlineData("hides: [Hub_Blank]", "Hub_Blank is blank here")]
    [InlineData("shows: [Hub_SignIn]", "Hub_SignIn can't be expanded here: Unknown variable 'p'")]
    public void ATextThatCantBeChecked_Fails(string expectation, string expected) =>
        Assert.StartsWith(expected, Found($"start: Hub\nsteps:\n- expect: {{ {expectation} }}"));

    [Theory]
    [InlineData("tests: []", ":1: has no format: 'mwtest/0.1'")]
    [InlineData("format: 'mwtest/0.1'\ntests:\n- name: 'a'\n  start: Hub\n  steps:\n  - back: 1", ":6: 'back' isn't a step")]
    [InlineData("format: 'mwtest/0.1'\ntests:\n- name: 'a'\n  start: Hub\n  step: []", ":5: a test has no field 'step'")]
    [InlineData("format: 'mwtest/0.1'\ntests:\n- name: 'a'\n  start: Hub", ":3: a test needs steps:")]
    [InlineData("format: 'mwtest/0.1'\ntests:\n- { name: 'a', start: Hub, steps: [{ follow: X }] }\n- { name: 'a', start: Hub, steps: [{ follow: X }] }", ":4: another test in this file is named 'a'")]
    [InlineData("format: 'mwtest/0.1'\ntests:\n- { name: 'a', start: Hub, steps: [{ expect: { shows: [], vars: {} } }] }", ":3: expect: checks nothing")]
    [InlineData("format: 'mwtest/0.1'\ntests: [", "isn't valid YAML")]
    public void AFileThatIsntAPassageTestFile_IsRejectedWithItsLine(string text, string expected)
    {
        var ex = Assert.Throws<InvalidDataException>(() => PassageTestRunner.Run(Module(("tests/hub.mwtest.yaml", text)), []));

        Assert.StartsWith("tests/hub.mwtest.yaml", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void TheCommand_ReportsFailuresAndExitCodes()
    {
        var root = Path.Combine(Path.GetTempPath(), "mw-passage-test-" + Guid.NewGuid().ToString("n"));
        try
        {
            foreach (var file in Module().Files.Values)
            {
                Write(file.Path, file.Text);
            }

            Assert.Equal((PassageTestCommand.ExitPassed, "test.passages: no passage tests."), Command(root));

            Write("tests/hub.mwtest.yaml", TestFile("start: Hub\nsteps:\n- expect: { vars: { round: 1 } }"));
            Assert.Equal((PassageTestCommand.ExitPassed, "test.passages: 1 of 1 passage tests passed in en-US, fr."), Command(root));

            Write("tests/hub.mwtest.yaml", TestFile("start: Hub\nsteps:\n- expect: { vars: { round: 2 } }"));
            var (exit, output) = Command(root);
            Assert.Equal(PassageTestCommand.ExitFailed, exit);
            Assert.Contains("tests/hub.mwtest.yaml:6: [fr] \"sample\", step 1 (expect): round: expected 2, found 1", output);
            Assert.Contains("0 of 1 passage tests passed", output);

            Write("tests/hub.mwtest.yaml", "tests: []");
            Assert.Equal(PassageTestCommand.ExitUsage, Command(root).Exit);
            Assert.Equal(PassageTestCommand.ExitUsage, Command().Exit);
            Assert.Equal(PassageTestCommand.ExitUsage, Command(root, "--all").Exit);
            Assert.Equal(PassageTestCommand.ExitUsage, Command(Path.Combine(root, "missing")).Exit);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        void Write(string path, string text)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        static (int Exit, string Out) Command(params string[] args)
        {
            var output = new StringWriter();
            var exit = PassageTestCommand.Run(args, output, TextWriter.Null);
            return (exit, output.ToString().Trim());
        }
    }

    // The first failure in English.
    private static string Found(string test, params (string Path, string Text)[] files) => Run(test, files).Failures[0].Found;

    private static PassageTestReport Run(string test, params (string Path, string Text)[] files) =>
        PassageTestRunner.Run(Module([.. files, ("tests/hub.mwtest.yaml", TestFile(test))]), []);

    // One test, its fields starting at line 4.
    private static string TestFile(string test) =>
        "format: 'mwtest/0.1'\ntests:\n- name: 'sample'\n  " + test.ReplaceLineEndings("\n").Replace("\n", "\n  ");

    private static ModuleSource Module(params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = "id: 'test.passages'\ntitle: 'Passages'\nversion: '1.0.0'\nformat: 'mws/0.6'\n",
            ["_variables.yaml"] = Variables,
            ["en-US.restext"] = English,
            ["fr.restext"] = French,
            ["passages/Hub.mws.yaml"] = Hub,
            ["passages/Well.mws.yaml"] = Well,
            ["passages/End.mws.yaml"] = End,
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new ModuleSource("test.passages", all.Select(f => new SourceFile(f.Key, f.Value)));
    }
}

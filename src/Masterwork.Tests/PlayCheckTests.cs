using Masterwork.Authoring;
using Masterwork.Authoring.PlayChecks;
using Masterwork.ModulePacker.PlayChecks;

namespace Masterwork.Tests;

public sealed class PlayCheckTests
{
    private static readonly PlayCheckOptions Few = new() { Walks = 12, MaxSteps = 30 };

    private const string Next = "- { type: 'link', label: 'Next', target: 'Second', snapshot: true }";
    private const string Finish = "- { type: 'link', label: 'Finish', target: 'app::gameover', snapshot: true }";

    [Fact]
    public void AModuleThatPlaysThrough_PassesAndCountsItsEndings()
    {
        var report = Run(Module(Next, Finish));

        Assert.True(report.Passed);
        Assert.Equal(["en-US", "fr"], report.Locales);
        Assert.Equal((24, 48, 24), (report.Walks, report.Choices, report.Endings));
        Assert.Empty(report.Unreached);
    }

    [Fact]
    public void ABlankPageAfterAPopup_IsADeadEndWithTheStepsToIt()
    {
        // The passage comes back to itself with nothing left to show.
        var report = Run(Module(Next, """
            - type: 'conditional'
              if: '!asked'
              then:
              - type: 'popup'
                content:
                - { type: 'input', var: 'word', label: 'Password' }
                okay: 'Enter'
                onclose:
                - { type: 'assign', var: 'asked', expr: 'true' }
                target: 'Second'
                snapshot: true
            """));

        var failure = Assert.Single(report.Failures);
        Assert.Equal((PlayFailureKind.DeadEnd, "Second", 24), (failure.Kind, failure.Passage, failure.Walks));
        Assert.Equal(["en-US", "fr"], failure.Locales);
        Assert.Contains("blank", failure.Found);
        Assert.Equal(["First: follow \"Next\" (link_0)", "Second: enter word = P1, accept \"Enter\" (popup_0)"], failure.Steps);
    }

    [Theory]
    // A popup that opens by itself and leads nowhere, over a page with nothing else.
    [InlineData("- { type: 'popup', content: [{ type: 'text', value: 'Hi' }], okay: 'Ok' }")]
    // A popup nobody can close.
    [InlineData("- { type: 'popup', content: [{ type: 'text', value: 'Hi' }] }\n- { type: 'link', label: 'Finish', target: 'app::gameover' }")]
    // A link that only sets a variable.
    [InlineData("- { type: 'link', label: 'Mark', onclick: [{ type: 'assign', var: 'asked', expr: 'true' }] }")]
    // A goto that never runs.
    [InlineData("- { type: 'link', label: 'Go', onclick: [{ type: 'conditional', if: 'asked', then: [{ type: 'goto', target: 'First' }] }] }")]
    public void AScreenWhoseActionsLeadNowhere_IsADeadEnd(string second)
    {
        var failure = Assert.Single(Run(Module(Next, second)).Failures);

        Assert.Equal((PlayFailureKind.DeadEnd, "Second"), (failure.Kind, failure.Passage));
    }

    [Theory]
    [InlineData("- { type: 'popup', content: [{ type: 'text', value: 'Hi' }], okay: 'Ok' }\n- { type: 'link', label: 'Finish', target: 'app::gameover' }")]
    [InlineData("- { type: 'popup', label: 'More', content: [{ type: 'link', label: 'Finish', target: 'app::gameover' }] }")]
    [InlineData("- { type: 'popup', label: 'More', cancel: 'Close', content: [{ type: 'popup', label: 'Deeper', okay: 'Ok', target: 'app::gameover', content: [] }] }")]
    [InlineData("- { type: 'link', label: 'Go', onclick: [{ type: 'goto', target: 'app::gameover' }] }")]
    public void AScreenWithAWayForwardInAnyForm_IsntADeadEnd(string second)
    {
        var report = Run(Module(Next, second));

        Assert.True(report.Passed, string.Join("\n", report.Failures));
        Assert.Equal(24, report.Endings);
    }

    [Fact]
    public void AWalkTakesOnlyWhatAPlayerCouldPress()
    {
        // The link behind the popup would fail before the popup is accepted, and the inner popup has no okay to press.
        var report = Run(Module(Next, """
            - type: 'popup'
              content:
              - { type: 'popup', label: 'About', cancel: 'Close', content: [], onclose: [{ type: 'goto', target: 'Missing' }] }
              okay: 'Ok'
              onclose:
              - { type: 'assign', var: 'asked', expr: 'true' }
            - type: 'link'
              label: 'Go'
              onclick:
              - type: 'conditional'
                if: 'asked'
                then: [{ type: 'goto', target: 'app::gameover' }]
                else: [{ type: 'goto', target: 'Missing' }]
            """));

        Assert.True(report.Passed, string.Join("\n", report.Failures));
    }

    [Fact]
    public void AnException_IsReportedWithThePassageAndTheStepThatThrew()
    {
        var report = Run(Module(Next, "- { type: 'text', value: '{10 / zero}' }\n" + Finish));

        var failure = Assert.Single(report.Failures);
        Assert.Equal((PlayFailureKind.Exception, "Second"), (failure.Kind, failure.Passage));
        Assert.StartsWith("DivideByZeroException", failure.Found);
        Assert.Equal(["First: follow \"Next\" (link_0)"], failure.Steps);
    }

    [Fact]
    public void PassagesThatGoToEachOtherForever_AreAnException()
    {
        var failure = Assert.Single(Run(Module("- { type: 'link', label: 'Next', target: 'Second' }", "- { type: 'goto', target: 'Second' }")).Failures);

        Assert.Equal((PlayFailureKind.Exception, "Second"), (failure.Kind, failure.Passage));
        Assert.Contains("without showing a screen", failure.Found);
    }

    [Theory]
    [InlineData("- { type: 'text', value: '{names[holder]}' }", "'names' was read with an unset key")]
    [InlineData("- { type: 'include_passage', target: '${word}' }", "include_passage target '' does not exist")]
    public void AnEngineWarning_Fails(string node, string expected)
    {
        var report = Run(Module(Next, node + "\n" + Finish));

        var failure = Assert.Single(report.Failures);
        Assert.Equal((PlayFailureKind.Warning, "Second", 24), (failure.Kind, failure.Passage, failure.Walks));
        Assert.Contains(expected, failure.Found);
        Assert.Equal(24, report.Endings);
    }

    [Theory]
    [InlineData("'A': 'Ann', 'B': 'Bo'", true)]
    [InlineData("'A': 'Ann'", false)]
    public void ATextMapWithoutATextForAKeyReached_Fails(string values, bool passes)
    {
        var report = Run(Module("- { type: 'assign', var: 'holder', expr: '\"B\"' }\n" + Next, "- { type: 'text', value: '{PlayerName[[holder]]}' }\n" + Finish,
            ("_variables.yaml", $$"""
                types: { player: { values: ['A', 'B'] } }
                variables: { holder: 'player' }
                textMaps: { PlayerName: { keyType: 'player', values: { {{values}} } } }
                """),
            ("tests/a.mwtest.yaml", "format: 'mwtest/0.1'\ntests:\n- { name: 'a', start: Second, vars: { holder: A }, steps: [ { expect: { passage: Second } } ] }\n")));

        Assert.Empty(report.Tests!.Failures);
        Assert.Equal(passes, report.Passed);
        if (!passes)
        {
            var failure = Assert.Single(report.Failures);
            Assert.Equal((PlayFailureKind.Warning, "Second"), (failure.Kind, failure.Passage));
            Assert.Contains("Text map 'PlayerName' has no text for 'B'", failure.Found);
        }
    }

    [Fact]
    public void LocalesThatBranchDifferently_FailAtTheStepTheyPart()
    {
        var first = "- { type: 'let', var: 'side', expr: '\"restext://Side\"' }\n" +
            "- { type: 'link', label: 'Next', onclick: [{ type: 'conditional', if: 'side == \"Left\"', then: [{ type: 'goto', target: 'Second' }], else: [{ type: 'goto', target: 'Third' }] }] }";
        var report = Run(Module(first, Finish, ("passages/Third.mws.yaml", Passage("Third", Finish)),
            ("en-US.restext", "Side=Left\n"), ("fr.restext", "Side=Gauche\n")));

        var failure = Assert.Single(report.Failures);
        Assert.Equal((PlayFailureKind.LocalesDiffer, "First", 12), (failure.Kind, failure.Passage, failure.Walks));
        Assert.Equal(["fr"], failure.Locales);
        Assert.Contains("goes to Third where en-US goes to Second", failure.Found);
        Assert.Single(failure.Steps);
    }

    [Fact]
    public void ADeadEndInOneLocaleOnly_IsAlsoWhereTheLocalesPart()
    {
        var first = "- { type: 'link', label: 'Next', onclick: [{ type: 'conditional', if: '\"restext://Side\" == \"Left\"', then: [{ type: 'goto', target: 'Second' }], else: [{ type: 'goto', target: 'Third' }] }] }";
        var report = Run(Module(first, "[]", ("passages/Third.mws.yaml", Passage("Third", Finish)),
            ("en-US.restext", "Side=Left\n"), ("fr.restext", "Side=Gauche\n")));

        Assert.Equal([PlayFailureKind.LocalesDiffer, PlayFailureKind.DeadEnd], report.Failures.Select(f => f.Kind));
    }

    [Fact]
    public void WalksThatNeverEnd_AreListedWithoutFailing()
    {
        var report = Run(Module(Next, "- { type: 'link', label: 'Back', target: 'First' }"));

        Assert.True(report.Passed);
        Assert.Equal((12, 0), (report.Unfinished.Count, report.Endings));
        Assert.Empty(Run(Module(Next, Finish)).Unfinished);
    }

    [Fact]
    public void APageWithOnlyAnImage_IsntCalledBlank()
    {
        var failure = Assert.Single(Run(Module(Next, "- { type: 'image', asset: 'asset://map.png' }")).Failures);

        Assert.DoesNotContain("blank", failure.Found);
    }

    [Fact]
    public void PassagesNothingReached_AreListedWithoutFailing()
    {
        var files = new[]
        {
            ("passages/Hidden.mws.yaml", Passage("Hidden", Finish)),
            ("passages/Tested.mws.yaml", Passage("Tested", Finish)),
            ("passages/Included.mws.yaml", Passage("Included", "- { type: 'text', value: 'Hi' }")),
            ("passages/Orphan.mws.yaml", Passage("Orphan", Finish)),
        };
        var never = "- { type: 'include_passage', target: 'Included' }\n" +
            "- { type: 'conditional', if: 'asked', then: [{ type: 'link', label: 'A', target: 'Hidden' }, { type: 'link', label: 'B', target: 'Tested' }] }\n" + Next;

        Assert.Equal(["Hidden", "Tested"], Run(Module(never, Finish, files)).Unreached);

        var tested = Run(Module(never, Finish, [.. files, ("tests/a.mwtest.yaml", Test("Tested", "Tested"))]));
        Assert.Equal(["Hidden"], tested.Unreached);
        Assert.True(tested.Passed);
    }

    [Fact]
    public void AFailingPassageTest_Fails()
    {
        var report = Run(Module(Next, Finish, ("tests/a.mwtest.yaml", Test("First", "Second"))));

        Assert.False(report.Passed);
        Assert.Empty(report.Failures);
        Assert.Equal(2, report.Tests!.Failures.Count);
    }

    [Fact]
    public void AFailure_IsRepeatedByItsSeedAlone()
    {
        // Only some walks take the link that fails.
        var module = Module("- { type: 'link', label: 'Bad', target: 'Missing' }\n- { type: 'link', label: 'Again', target: 'First' }\n" + Next, Finish);
        var failure = Assert.Single(Run(module).Failures);
        Assert.InRange(failure.Walks, 1, 23);

        var again = Run(module, Few with { Seed = failure.Seed });

        Assert.Equal(1, again.Walks / again.Locales.Count);
        Assert.Null(again.Tests);
        Assert.Equal(failure.Steps, Assert.Single(again.Failures).Steps);
    }

    [Fact]
    public void TheCommand_ChecksEveryModuleInAFolder_AndSaysHowToRepeatAFailure()
    {
        var root = Path.Combine(Path.GetTempPath(), "mw-play-check-" + Guid.NewGuid().ToString("n"));
        try
        {
            Write("good", Module(Next, Finish));
            Write("pack", new ModuleSource("pack", [new SourceFile("manifest.yaml", "type: 'assets'\nid: 'pack'\ntitle: 'Pack'\nversion: '1.0.0'\n")]));
            Write("voices", new ModuleSource("voices", [new SourceFile("manifest.yaml", "type: 'voices'\nid: 'voices'\ntitle: 'Voices'\nversion: '1.0.0'\nfor: { module: 'test.play', min_version: '1.0.0' }\nvoices: []\n")]));
            Directory.CreateDirectory(Path.Combine(root, "docs"));

            var (exit, output) = Command(root, "--walks", "3");
            Assert.Equal(PlayCheckCommand.ExitPassed, exit);
            Assert.Contains("test.play: played through in en-US, fr", output);
            Assert.DoesNotContain("pack:", output);

            Write("bad", Module(Next, "[]"));
            (exit, output) = Command(root, "--walks", "3");
            Assert.Equal(PlayCheckCommand.ExitFailed, exit);
            Assert.Contains("dead end at Second", output);
            Assert.Contains("1. First: follow \"Next\" (link_0)", output);
            Assert.Contains($"Repeat: playcheck \"{Path.Combine(root, "bad")}\" \"{Path.Combine(root, "pack")}\" --seed 1", output);

            Assert.Equal(PlayCheckCommand.ExitFailed, Command(Path.Combine(root, "bad"), Path.Combine(root, "pack"), "--seed", "1").Exit);

            Assert.Equal(PlayCheckCommand.ExitUsage, Command().Exit);
            Assert.Equal(PlayCheckCommand.ExitUsage, Command(root, "--walks", "0").Exit);
            Assert.Equal(PlayCheckCommand.ExitUsage, Command(root, "--walks", "2", "--seed", "1").Exit);
            Assert.Equal(PlayCheckCommand.ExitUsage, Command(root, "--all").Exit);
            Assert.Equal(PlayCheckCommand.ExitUsage, Command(Path.Combine(root, "pack")).Exit);
            Assert.Equal(PlayCheckCommand.ExitUsage, Command(Path.Combine(root, "missing")).Exit);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        void Write(string directory, ModuleSource module)
        {
            foreach (var file in module.Files.Values)
            {
                var full = Path.Combine(root, directory, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, file.Text);
            }
        }

        static (int Exit, string Out) Command(params string[] args)
        {
            var output = new StringWriter();
            return (PlayCheckCommand.Run(args, output, TextWriter.Null), output.ToString());
        }
    }

    private static PlayCheckReport Run(ModuleSource module, PlayCheckOptions? options = null) =>
        Assert.Single(PlayChecker.Run([module], [], options ?? Few));

    private static string Test(string start, string expected) =>
        $"format: 'mwtest/0.1'\ntests:\n- {{ name: 'a', start: {start}, steps: [{{ expect: {{ passage: {expected} }} }}] }}\n";

    private static string Passage(string id, string nodes) =>
        $"format: 'mws/0.6'\npassage_id: '{id}'\nlayout: 'narration'\nnodes:{(nodes == "[]" ? " []" : "\n" + nodes)}\n";

    // Two passages in two locales: First, where the module starts, and Second.
    private static ModuleSource Module(string first, string second, params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["manifest.yaml"] = "id: 'test.play'\ntitle: 'Play'\nversion: '1.0.0'\nformat: 'mws/0.6'\nentry: 'First'\n",
            ["_variables.yaml"] = """
                types: { player: { values: ['A', 'B'] } }
                variables:
                  asked: 'bool'
                  word: 'string'
                  zero: 'int'
                  holder: 'player'
                  names: { type: 'map', keyType: 'player', itemType: 'string' }
                """,
            ["en-US.restext"] = "Unused=\n",
            ["fr.restext"] = "Unused=\n",
            ["passages/First.mws.yaml"] = Passage("First", first),
            ["passages/Second.mws.yaml"] = Passage("Second", second),
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new ModuleSource("test.play", all.Select(f => new SourceFile(f.Key, f.Value)));
    }
}

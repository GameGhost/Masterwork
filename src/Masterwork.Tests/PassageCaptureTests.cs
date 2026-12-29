using System.Text.Json;
using Masterwork.Authoring;
using Masterwork.Authoring.Captures;
using Masterwork.Authoring.Traces;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.Engine.Session;

namespace Masterwork.Tests;

public sealed class PassageCaptureTests
{
    private const string Hall = """
        format: 'mws/0.6'
        passage_id: 'Hall'
        layout: 'narration'
        nodes:
        - { type: 'text', value: 'restext://Hall_Welcome' }
        - { type: 'assign', var: 'visits', expr: 'visits + 1' }
        - type: 'conditional'
          if: '!ready'
          then:
          - type: 'popup'
            content:
            - { type: 'text', value: 'restext://Hall_Setup' }
            okay: 'restext://Hall_SetupOkay'
        - type: 'popup'
          label: 'restext://Hall_Vote'
          content:
          - { type: 'text', value: 'restext://Hall_Setup' }
          okay: 'restext://Hall_SetupOkay'
        """;

    [Fact]
    public void EachListedPassage_HasASaveInEveryLocale_ThatOpensItInTheGivenState()
    {
        var module = Module("""
            - name: 'Second visit'
              start: Hall
              vars: { visits: 1, ready: true, town: 'restext://Hall_Town' }
            - name: 'First visit'
              start: Hall
            """);

        var captures = PassageCaptures.Of(module, []);

        Assert.Equal(
            [("Second visit", "en-US"), ("Second visit", "fr"), ("First visit", "en-US"), ("First visit", "fr")],
            captures.Select(c => (c.Name, c.Locale)));
        Assert.All(captures, c => Assert.Equal(("Hall", null), (c.Start, c.Error)));
        Assert.Equal("Welcome to Ashford, 1.", Opened(module, captures[0]));
        Assert.Equal("Bienvenue à Frênaie, 1.", Opened(module, captures[1]));
        Assert.Equal("Welcome to , 0.", Opened(module, captures[2]));
    }

    [Fact]
    public void APopupThatDisplaysByItself_IsExpectedOpen()
    {
        var captures = PassageCaptures.Of(Module("""
            - { name: 'Setup', start: Hall }
            - { name: 'Ready', start: Hall, vars: { ready: true } }
            """), []);

        Assert.Equal([true, true, false, false], captures.Select(c => c.ShowsPopup));
        Assert.All(captures, c => Assert.Null(c.PopupToOpen));
    }

    [Fact]
    public void APopupNamedByItsLabel_IsToBeOpened_ByItsShownLabelAndItsPlaceAmongThoseWithTheSame()
    {
        var captures = PassageCaptures.Of(Module("""
            - { name: 'Vote', start: Hall, vars: { ready: true }, popup: Hall_Vote }
            - { name: 'First', start: Yard, popup: { key: Hall_Vote, layout: 'setup' } }
            - { name: 'Second', start: Yard, popup: { key: Hall_Vote, layout: 'prompt' } }
            """), []);

        Assert.Equal([new("Vote", 0), new("Voter", 0), new("Vote", 0), new("Voter", 0), new("Vote", 1), new PopupTrigger("Voter", 1)],
            captures.Select(c => c.PopupToOpen));
        Assert.All(captures, c => Assert.True(c.ShowsPopup));
    }

    [Theory]
    [InlineData("start: Cellar", "Cellar")]
    [InlineData("start: Hall, vars: { visitz: 1 }", "visitz isn't a declared variable")]
    [InlineData("start: Hall, vars: { visits: 'many' }", "visits: 'many' isn't a whole number")]
    [InlineData("start: Broken", "zero")]
    [InlineData("start: Gate", "goes on to Yard")]
    [InlineData("start: Hall, vars: { ready: true }, popup: Hall_Setup", "no popup labelled Hall_Setup")]
    [InlineData("start: Hall, popup: Hall_Vote", "covers it")]
    [InlineData("start: Yard, popup: Hall_Vote", "2 popups labelled Hall_Vote")]
    public void APassageThatCannotOpen_SaysWhy_AndTheRestStillHaveSaves(string capture, string why)
    {
        var captures = PassageCaptures.Of(Module($$"""
            - { name: 'Bad', {{capture}} }
            - { name: 'Good', start: Hall }
            """), []);

        Assert.All(captures.Where(c => c.Name == "Bad"), c =>
        {
            Assert.Null(c.Save);
            Assert.Contains(why, c.Error);
        });
        Assert.All(captures.Where(c => c.Name == "Good"), c => Assert.NotNull(c.Save));
        Assert.Equal(4, captures.Count);
    }

    [Theory]
    [InlineData("- { name: 'a', start: Hall, draws: { k: 1 } }", ":3: a capture has no field 'draws'")]
    [InlineData("- { start: Hall }", ":3: a capture needs a name:")]
    [InlineData("- { name: 'a', start: Hall, popup: { layout: 'setup' } }", ":3: a popup needs the key: of its label")]
    [InlineData("- { name: 'a' }", ":3: a capture needs a start:")]
    [InlineData("- { name: 'a', start: Hall }\n- { name: 'a', start: Hall }", ":4: another capture in this file is named 'a' too")]
    public void AMistakeInTheList_IsAnErrorWithItsLine(string captures, string message)
    {
        var ex = Assert.Throws<InvalidDataException>(() => PassageCaptures.Of(Module(captures), []));

        Assert.StartsWith("town.mwcaptures.yaml" + message, ex.Message);
    }

    [Fact]
    public void AnotherFormat_IsAnError()
    {
        var module = Module("[]").WithFiles([new SourceFile("town.mwcaptures.yaml", "format: 'mwtest/0.1'\n")]);

        Assert.Contains("this version of the tools reads 'mwcaptures/0.1'",
            Assert.Throws<InvalidDataException>(() => PassageCaptures.Of(module, [])).Message);
    }

    [Fact]
    public void AModuleWithoutAList_HasNoCaptures() =>
        Assert.Empty(PassageCaptures.Of(new ModuleSource("test.town", Module("[]").Files.Values.Where(f => !f.Path.EndsWith(".mwcaptures.yaml"))), []));

    // The first text shown once the save has been through a file and is resumed, as the app does it.
    private static string Opened(ModuleSource module, PassageCapture capture)
    {
        var save = JsonSerializer.Deserialize<SessionSave>(JsonSerializer.Serialize(capture.Save))!;
        var session = GameSession.Restore(PlayableModule.FromSource(module, []).Load(capture.Locale), save);
        Assert.Equal(capture.Start, session.CurrentRender.PassageId);
        return session.CurrentRender.Nodes.OfType<RenderedText>().First().Value;
    }

    private static ModuleSource Module(string captures) => new("test.town", new Dictionary<string, string>
    {
        ["manifest.yaml"] = "id: 'test.town'\ntitle: 'Town'\nversion: '1.0.0'\nformat: 'mws/0.6'\n",
        ["_variables.yaml"] = "variables:\n  visits: 'int'\n  ready: 'bool'\n  town: 'string'\n",
        ["en-US.restext"] = "Hall_Welcome=Welcome to {town}, {visits}.\nHall_Town=Ashford\nHall_Setup=Set up.\nHall_SetupOkay=Done\nHall_Vote=Vote\n",
        ["fr.restext"] = "Hall_Welcome=Bienvenue à {town}, {visits}.\nHall_Town=Frênaie\nHall_Setup=Installez.\nHall_SetupOkay=Fini\nHall_Vote=Voter\n",
        ["passages/Hall.mws.yaml"] = Hall,
        ["passages/Yard.mws.yaml"] = "format: 'mws/0.6'\npassage_id: 'Yard'\nlayout: 'narration'\nnodes:\n" + string.Concat(new[] { "setup", "prompt" }.Select(layout =>
            $"- {{ type: 'popup', layout: '{layout}', label: 'restext://Hall_Vote', okay: 'restext://Hall_SetupOkay', content: [{{ type: 'text', value: 'restext://Hall_Setup' }}] }}\n")),
        ["passages/Broken.mws.yaml"] = "format: 'mws/0.6'\npassage_id: 'Broken'\nlayout: 'narration'\nnodes:\n- { type: 'assign', var: 'visits', expr: '1 / visits' }\n",
        ["passages/Gate.mws.yaml"] = "format: 'mws/0.6'\npassage_id: 'Gate'\nlayout: 'narration'\nnodes:\n- { type: 'goto', target: 'Yard' }\n",
        ["town.mwcaptures.yaml"] = $"format: 'mwcaptures/0.1'\ncaptures:\n{captures}\n",
    }.Select(f => new SourceFile(f.Key, f.Value)));
}

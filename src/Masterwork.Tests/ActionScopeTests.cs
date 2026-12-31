using System.Text.Json;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.Engine.Session;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

/// <summary>
/// Which <c>let</c> and loop variables a link or popup sees when it's followed, accepted or shown, and
/// what its <c>snapshot:</c> label is filled from.
/// </summary>
public class ActionScopeTests
{
    private const string Variables = """
        types:
          suit: { values: ['hearts', 'spades', 'clubs'] }
        variables:
          suits: { type: 'array', itemType: 'suit', default: ['hearts', 'spades', 'clubs'] }
          suitName: { type: 'map', keyType: 'suit', itemType: 'string', default: 'Suit' }
          points: { type: 'map', keyType: 'suit', itemType: 'int', default: 5 }
          trump: 'suit'
          text: 'string'

        """;

    private const string NameSuits = """
        - type: 'assign'
          var: 'suitName["hearts"]'
          expr: '"Hearts"'
        - type: 'assign'
          var: 'suitName["spades"]'
          expr: '"Spades"'

        """;

    // `nodes`, once for each suit.
    private static string EachSuit(string nodes) => $"""
        - type: 'foreach'
          in: 'suits'
          var: 'suit'
          do:
        {Indent(nodes)}

        """;

    private static string Indent(string nodes) => string.Join("\n", nodes.TrimEnd().Split('\n').Select(line => "  " + line));

    private static LoadedModule Module(string first, string layout = "") => new ModuleLoader().LoadFromSources(
        [
            Passage("P1", first, "'Begins-Here'"),
            .. new[] { "P2", "At_hearts", "At_spades", "At_clubs" }.Select(id => Passage(id, "- type: 'break'", "")),
        ],
        Variables,
        layoutChromeYamls: layout.Length > 0 ? [layout] : []);

    private static string Passage(string id, string nodes, string tags) => $"""
        format: 'mws/0.6'
        passage_id: '{id}'
        tags: [{tags}]
        layout: 'narration'
        nodes:
        {nodes}
        """;

    private static GameSession Play(string first, string layout = "") => new(Module(first, layout), masterSeed: 1);

    private static List<RenderedLink> Links(GameSession session) => [.. session.CurrentRender.Actions.OfType<RenderedLink>()];

    private static List<RenderedPopup> Popups(GameSession session) => [.. session.CurrentRender.Actions.OfType<RenderedPopup>()];

    private static string Texts(IEnumerable<RenderedNode> nodes) => string.Join("|", nodes.OfType<RenderedText>().Select(t => t.Value));

    // ── Links ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "hearts")]
    [InlineData(1, "spades")]
    [InlineData(2, "clubs")]
    public async Task Link_InALoop_RunsOnclickAndTargetWithItsOwnValue(int turn, string suit)
    {
        var session = Play(EachSuit("""
            - type: 'link'
              label: '{suit}'
              target: '${"At_" + suit}'
              onclick:
              - type: 'assign'
                var: 'trump'
                expr: 'suit'
            """));

        await session.FollowLinkAsync(Links(session)[turn].Id);

        Assert.Equal($"At_{suit}", session.CurrentRender.PassageId);
        Assert.Equal(suit, session.Variables["trump"].AsString());
    }

    [Fact]
    public async Task Link_InALoop_UsesALetOfItsOwnTurn_AndOneItsOnclickSets()
    {
        var session = Play(EachSuit("""
            - type: 'let'
              var: 'place'
              expr: '"At_" + suit'
            - type: 'link'
              label: '{suit}'
              target: '${chosen}'
              onclick:
              - type: 'let'
                var: 'chosen'
                expr: 'place'
            """));

        await session.FollowLinkAsync(Links(session)[0].Id);

        Assert.Equal("At_hearts", session.CurrentRender.PassageId);
    }

    [Fact]
    public async Task Link_InALoop_GotoInOnclickUsesItsOwnValue()
    {
        var session = Play(EachSuit("""
            - type: 'link'
              label: '{suit}'
              onclick:
              - type: 'goto'
                target: '${"At_" + suit}'
            """));

        await session.FollowLinkAsync(Links(session)[0].Id);

        Assert.Equal("At_hearts", session.CurrentRender.PassageId);
    }

    [Fact]
    public async Task Link_ThatStaysOnThePassage_LeavesThePassagesLetsAsItsRenderDid()
    {
        var session = Play(EachSuit("""
            - type: 'link'
              label: '{suit}'
              onclick:
              - type: 'let'
                var: 'inside'
                expr: 'suit'
              - type: 'assign'
                var: 'points[inside]'
                expr: 'points[inside] + 1'
            """));

        await session.FollowLinkAsync(Links(session)[0].Id);
        await session.FollowLinkAsync(Links(session)[1].Id);

        Assert.Equal("clubs", session.PassageLets["suit"].AsString());
        Assert.False(session.PassageLets.ContainsKey("inside"));
        Assert.Equal([6L, 6L, 5L], new[] { "hearts", "spades", "clubs" }.Select(s => ((StoryValue.MapVal)session.Variables["points"]).Entries[s].AsInt()));
    }

    [Fact]
    public async Task Link_InsideALoopedPopup_UsesTheLoopValueAndThePopupsOwnLet()
    {
        var session = Play(EachSuit("""
            - type: 'popup'
              label: '{suit}'
              content:
              - type: 'let'
                var: 'place'
                expr: '"At_" + suit'
              - type: 'link'
                label: 'Leave'
                target: '${place}'
                onclick:
                - type: 'assign'
                  var: 'trump'
                  expr: 'suit'
            """));

        await session.FollowLinkAsync(Popups(session)[0].Actions.OfType<RenderedLink>().Single().Id);

        Assert.Equal("At_hearts", session.CurrentRender.PassageId);
        Assert.Equal("hearts", session.Variables["trump"].AsString());
    }

    // ── Popups ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "hearts")]
    [InlineData(1, "spades")]
    [InlineData(2, "clubs")]
    public async Task Popup_InALoop_RunsOncloseAndTargetWithItsOwnValue(int turn, string suit)
    {
        var session = Play(EachSuit("""
            - type: 'popup'
              label: '{suit}'
              okay: 'Okay'
              content: []
              target: '${"At_" + suit}'
              onclose:
              - type: 'assign'
                var: 'trump'
                expr: 'suit'
            """));

        await session.ClosePopupAsync(Popups(session)[turn].Id, accept: true);

        Assert.Equal($"At_{suit}", session.CurrentRender.PassageId);
        Assert.Equal(suit, session.Variables["trump"].AsString());
    }

    [Fact]
    public async Task Popup_InALoop_ShowsAndWritesItsOwnEntry()
    {
        var session = Play(NameSuits + EachSuit("""
            - type: 'popup'
              label: '{suitName[suit]}'
              okay: 'Okay'
              header:
              - type: 'text'
                value: 'For {suitName[suit]}'
              content:
              - type: 'assign'
                var: 'points[suit]'
                expr: 'points[suit] + 1'
              - type: 'text'
                value: '{suitName[suit]} has {points[suit]}'
              - type: 'input'
                var: 'suitName[suit]'
            """));
        var first = Popups(session)[0];

        Assert.Equal("For Hearts", Texts(first.Header));
        Assert.Equal("Hearts has 6", Texts(first.Content));

        session.UpdateInputDraft(first.Actions.OfType<RenderedInput>().Single().Id, "Cups");
        await session.ClosePopupAsync(first.Id, accept: true);

        Assert.Equal([6L, 5L, 5L], new[] { "hearts", "spades", "clubs" }.Select(s => ((StoryValue.MapVal)session.Variables["points"]).Entries[s].AsInt()));
        Assert.Equal(["Cups", "Spades", "Suit"], new[] { "hearts", "spades", "clubs" }.Select(s => ((StoryValue.MapVal)session.Variables["suitName"]).Entries[s].AsString()));
    }

    [Fact]
    public void Popup_LayoutChromeReadsTheLoopValue()
    {
        var session = Play(
            EachSuit("""
                - type: 'popup'
                  label: '{suit}'
                  layout: 'card'
                  okay: 'Okay'
                  content: []
                """),
            layout: """
                format: 'mws/0.6'
                layout_id: 'card'
                header:
                - type: 'text'
                  value: 'Card: {suit}'
                """);

        Assert.Equal(["Card: hearts", "Card: spades", "Card: clubs"], Popups(session).Select(p => Texts(p.Chrome.Header)));
    }

    [Fact]
    public void Popup_InsideAPopup_ReadsTheLetsAroundBoth()
    {
        var session = Play("""
            - type: 'let'
              var: 'outer'
              expr: '"one"'
            - type: 'popup'
              label: 'Open'
              content:
              - type: 'let'
                var: 'middle'
                expr: '"two"'
              - type: 'popup'
                label: 'Open'
                content:
                - type: 'text'
                  value: '{outer} {middle}'
            """);

        Assert.Equal("one two", Texts(Popups(session)[0].Actions.OfType<RenderedPopup>().Single().Content));
    }

    [Fact]
    public void Popup_LetSetInside_StaysInside()
    {
        var session = Play("""
            - type: 'let'
              var: 'shown'
              expr: '"before"'
            - type: 'popup'
              label: 'Open'
              content:
              - type: 'let'
                var: 'shown'
                expr: '"inside"'
            - type: 'text'
              value: '{shown}'
            """);

        Assert.Equal("before", Texts(session.CurrentRender.Nodes));
    }

    // The target is read from the live store, where a node after the popup may have written since.
    [Fact]
    public async Task Popup_TargetReadsAnAssignAfterThePopup()
    {
        var session = Play("""
            - type: 'popup'
              label: 'Open'
              okay: 'Okay'
              content: []
              target: '${text}'
            - type: 'assign'
              var: 'text'
              expr: '"P2"'
            """);

        await session.ClosePopupAsync(Popups(session)[0].Id, accept: true);

        Assert.Equal("P2", session.CurrentRender.PassageId);
    }

    [Fact]
    public async Task Popup_AcceptedAgain_StartsFromItsOwnLoopValue()
    {
        var session = Play(EachSuit("""
            - type: 'popup'
              label: '{suit}'
              okay: 'Okay'
              content: []
              onclose:
              - type: 'assign'
                var: 'points[suit]'
                expr: 'points[suit] + 1'
              - type: 'let'
                var: 'suit'
                expr: '"clubs"'
            """));

        await session.ClosePopupAsync(Popups(session)[0].Id, accept: true);
        await session.ClosePopupAsync(Popups(session)[0].Id, accept: true);

        Assert.Equal([7L, 5L, 5L], new[] { "hearts", "spades", "clubs" }.Select(s => ((StoryValue.MapVal)session.Variables["points"]).Entries[s].AsInt()));
    }

    // ── From one passage to the next ─────────────────────────────────────────

    [Theory]
    [InlineData("link")]
    [InlineData("goto")]
    public async Task Let_EndsWithItsPassage(string way)
    {
        const string SetsLets = """
            - type: 'let'
              var: 'text'
              expr: '"left over"'

            """;
        const string ShowsText = """
            - type: 'popup'
              label: 'Open'
              content:
              - type: 'text'
                value: '[{text}]'
            - type: 'text'
              value: '[{text}]'
            """;
        var leave = way == "goto" ? "- type: 'goto'\n  target: 'End'" : "- type: 'link'\n  label: 'Go'\n  target: 'End'";
        var module = new ModuleLoader().LoadFromSources(
            [Passage("P1", SetsLets + leave, "'Begins-Here'"), Passage("End", ShowsText, "")], Variables);
        var session = new GameSession(module, masterSeed: 1);
        if (way == "link")
        {
            await session.FollowLinkAsync(Links(session)[0].Id);
        }

        Assert.Equal("[]", Texts(session.CurrentRender.Nodes));
        Assert.Equal("[]", Texts(Popups(session)[0].Content));
        Assert.Empty(session.PassageLets);
    }

    // ── Timeline labels ──────────────────────────────────────────────────────

    private const string SetText = """
        - type: 'assign'
          var: 'text'
          expr: '"now " + suitName[suit]'
        """;

    public static TheoryData<string, string> LabelledActions() => new()
    {
        {
            "link", $$"""
            - type: 'link'
              label: '{suit}'
              target: 'P2'
              snapshot: '{suitName[suit]}, {text}'
              onclick:
            {{Indent(SetText)}}
            """
        },
        {
            "popup", $$"""
            - type: 'popup'
              label: '{suit}'
              okay: 'Okay'
              content: []
              target: 'P2'
              snapshot: '{suitName[suit]}, {text}'
              onclose:
            {{Indent(SetText)}}
            """
        },
        {
            "goto", $$"""
            - type: 'link'
              label: '{suit}'
              snapshot: 'not this {suit}'
              onclick:
            {{Indent(SetText)}}
              - type: 'goto'
                target: 'P2'
                snapshot: '{suitName[suit]}, {text}'
            """
        },
    };

    [Theory]
    [MemberData(nameof(LabelledActions))]
    public async Task SnapshotLabel_ShowsItsOwnValues_AsTheClickLeftThem_AndKeepsThemInASave(string kind, string action)
    {
        var module = Module(NameSuits + EachSuit(action));
        var session = new GameSession(module, masterSeed: 1);
        var first = session.CurrentRender.Actions[0];

        await (kind == "popup" ? session.ClosePopupAsync(first.Id, accept: true) : session.FollowLinkAsync(first.Id));

        Assert.Equal("Hearts, now Hearts", session.Current.DisplayLabel);
        var save = JsonSerializer.Deserialize<SessionSave>(JsonSerializer.Serialize(session.Serialize()))!;
        Assert.Equal("Hearts, now Hearts", GameSession.Restore(module, save).Current.DisplayLabel);
    }

    [Fact]
    public async Task SnapshotLabel_ShowsWhatThePlayerJustTyped()
    {
        var session = Play("""
            - type: 'input'
              var: 'text'
            - type: 'link'
              label: 'Go'
              target: 'P2'
              snapshot: 'Named {text}'
            """);
        session.UpdateInputDraft(session.CurrentRender.Actions.OfType<RenderedInput>().Single().Id, "Ada");

        await session.FollowLinkAsync(Links(session)[0].Id);

        Assert.Equal("Named Ada", session.Current.DisplayLabel);
    }
}

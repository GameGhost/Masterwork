using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

/// <summary>Writing one field, item or entry with a path in <c>var:</c>, and merging those writes when a popup is accepted.</summary>
public class PathWriteTests
{
    private const string Variables = """
        types:
          suit: { values: ['hearts', 'spades'] }
          card:
            fields:
              name: 'string'
              rank: { type: 'int', default: 2 }
              faceUp: 'bool'
              marks: { type: 'array', itemType: 'int', default: [7, 8] }
        variables:
          trump: 'suit'
          led: { type: 'suit', default: 'spades' }
          top: 'card'
          points: { type: 'map', keyType: 'suit', itemType: 'int', default: 5 }
          best: { type: 'map', keyType: 'suit', itemType: 'card' }
          hand: { type: 'array', itemType: 'card' }
          scores: { type: 'array', itemType: 'int', default: [3, 4, 5] }
          text: 'string'

        """;

    private const string DealHand = """
        - type: 'assign'
          var: 'hand'
          expr: '[{ name: "Ace", rank: 1, faceUp: false, marks: [] }, { name: "Two", rank: 2, faceUp: false, marks: [] }]'

        """;

    private static string Assign(string path, string expr) => $"""
        - type: 'assign'
          var: '{path}'
          expr: '{expr}'

        """;

    private static string Text(string value) => $"""
        - type: 'text'
          value: '{value}'

        """;

    private static string Passage(string id, string nodes) => $"""
        format: 'mws/0.6'
        passage_id: '{id}'
        tags: [{(id == "P1" ? "'Begins-Here'" : "")}]
        layout: 'narration'
        nodes:
        {nodes}
        """;

    private static GameSession Play(params string[] passageNodes) =>
        new(new ModuleLoader().LoadFromSources([.. passageNodes.Select((nodes, i) => Passage($"P{i + 1}", nodes))], Variables), masterSeed: 1);

    private static string Shown(GameSession session) => session.CurrentRender.Nodes.OfType<RenderedText>().Last().Value;

    // ── assign ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("points[led]", "points[led] + 1", "{points[\"hearts\"]} {points[\"spades\"]}", "5 6")]
    [InlineData("top.rank", "9", "{top.rank} {top.marks[0]}", "9 7")]
    [InlineData("best[led].rank", "9", "{best[\"hearts\"].rank} {best[\"spades\"].rank}", "2 9")]
    [InlineData("best[\"hearts\"].marks[1]", "0", "{best[\"hearts\"].marks[0]} {best[\"hearts\"].marks[1]} {best[\"spades\"].marks[1]}", "7 0 8")]
    [InlineData("hand[1].name", "\"King\"", "{hand[0].name} {hand[1].name} {hand[1].rank}", "Ace King 2")]
    [InlineData("scores[^1]", "0", "{scores[0]} {scores[1]} {scores[2]}", "3 4 0")]
    [InlineData("scores[scores[0] - 2]", "0", "{scores[0]} {scores[1]} {scores[2]}", "3 0 5")]
    public void Assign_WritesOnlyWhatThePathNames(string path, string expr, string value, string expected) =>
        Assert.Equal(expected, Shown(Play(DealHand + Assign(path, expr) + Text(value))));

    [Fact]
    public void Assign_InALoop_WritesTheEntryOfEachTurn() =>
        Assert.Equal("1 1", Shown(Play("""
            - type: 'let'
              var: 'suits'
              expr: '["hearts", "spades"]'
            - type: 'foreach'
              in: 'suits'
              var: 'suit'
              do:
              - type: 'assign'
                var: 'points[suit]'
                expr: '1'

            """ + Text("{points[\"hearts\"]} {points[\"spades\"]}"))));

    [Theory]
    [InlineData("points[trump]", "1", "points[\"\"]", "unset")]
    [InlineData("points[\"clubs\"]", "1", "points[\"clubs\"]", "hearts, spades")]
    [InlineData("points[^1]", "1", "points[^1]", "position")]
    [InlineData("hand[2].rank", "1", "hand[2].rank", "2 items")]
    [InlineData("hand[-1].rank", "1", "hand[-1].rank", "2 items")]
    [InlineData("hand[\"x\"].rank", "1", "hand[\"x\"].rank", "x")]
    [InlineData("best[led].suit", "1", "best[\"spades\"].suit", "'suit'")]
    [InlineData("nope[0]", "1", "nope[0]", "'nope'")]
    [InlineData("text[0]", "\"a\"", "text[0]", "string")]
    [InlineData("points.hearts", "1", "points.hearts", "map")]
    [InlineData("scores[0..1]", "1", "scores[0..1]", "path")]
    [InlineData("hand.count().rank", "1", "hand.count().rank", "path")]
    [InlineData("top.marks", "hand", "top.marks", "record")]
    [InlineData("top.marks[0]", "top", "top.marks[0]", "record")]
    [InlineData("scores[0]", "scores", "scores[0]", "array")]
    public void Assign_ToAnythingElse_FailsWithThePath(string path, string expr, string named, string problem)
    {
        var ex = Assert.Throws<StoryEvalException>(() => Play(DealHand + Assign(path, expr)));

        Assert.Contains($"'{named}'", ex.Message);
        Assert.Contains(problem, ex.Message);
    }

    [Fact]
    public async Task Assign_AfterATimelineEntry_LeavesWhatSteppingBackShows()
    {
        const string Shows = "{best[\"spades\"].rank} {hand[0].rank} {points[\"spades\"]}";
        var session = Play(
            DealHand + Text(Shows) + """
            - type: 'link'
              label: 'Go'
              target: 'P2'
              snapshot: true
            """,
            Assign("best[led].rank", "9") + Assign("hand[0].rank", "9") + Assign("points[led]", "9") + Text(Shows));

        await session.FollowLinkAsync(session.CurrentRender.Actions.OfType<RenderedLink>().Single().Id);
        Assert.Equal("9 9 9", Shown(session));

        session.StepBack();
        Assert.Equal("2 1 5", Shown(session));
        session.StepForward();
        Assert.Equal("9 9 9", Shown(session));
    }

    // ── input ────────────────────────────────────────────────────────────────

    private const string GoLink = """
        - type: 'link'
          label: 'Go'
          target: 'P2'
          snapshot: true

        """;

    private static string Input(string path) => $"""
        - type: 'input'
          var: '{path}'

        """;

    private static Task Go(GameSession session) =>
        session.FollowLinkAsync(session.CurrentRender.Actions.OfType<RenderedLink>().Last().Id);

    private static List<RenderedInput> Inputs(GameSession session) => session.CurrentRender.Actions.OfType<RenderedInput>().ToList();

    [Theory]
    [InlineData("best[led].name", InputValueType.String)]
    [InlineData("best[led].rank", InputValueType.Number)]
    [InlineData("best[led].faceUp", InputValueType.Boolean)]
    [InlineData("best[led].marks[0]", InputValueType.Number)]
    [InlineData("points[led]", InputValueType.Number)]
    [InlineData("top.rank", InputValueType.Number)]
    [InlineData("hand[0].faceUp", InputValueType.Boolean)]
    [InlineData("scores[^1]", InputValueType.Number)]
    public void Input_TakesItsControlFromTheTypeItWritesTo(string path, InputValueType expected) =>
        Assert.Equal(expected, Inputs(Play(DealHand + Input(path))).Single().InputType);

    [Fact]
    public async Task Input_WritesWhatItsPathNames()
    {
        var session = Play(Input("best[led].rank") + GoLink, Text("{best[\"hearts\"].rank} {best[\"spades\"].rank}"));

        session.UpdateInputDraft(Inputs(session).Single().Id, "9");
        await Go(session);

        Assert.Equal("2 9", Shown(session));
    }

    [Fact]
    public async Task Input_InALoop_WritesTheEntryOfItsOwnTurn()
    {
        var session = Play("""
            - type: 'let'
              var: 'suits'
              expr: '["hearts", "spades"]'
            - type: 'foreach'
              in: 'suits'
              var: 'suit'
              do:
              - type: 'input'
                var: 'points[suit]'

            """ + GoLink, Text("{points[\"hearts\"]} {points[\"spades\"]}"));

        session.UpdateInputDraft(Inputs(session)[0].Id, "1");
        session.UpdateInputDraft(Inputs(session)[1].Id, "2");
        await Go(session);

        Assert.Equal("1 2", Shown(session));
    }

    [Fact]
    public async Task Input_WithAnUnsetKey_FailsWhenItWrites_NotWhenItRenders()
    {
        var session = Play(Input("points[trump]") + GoLink, Text(""));
        session.UpdateInputDraft(Inputs(session).Single().Id, "9");

        var ex = await Assert.ThrowsAsync<StoryEvalException>(() => Go(session));

        Assert.Contains("points[\"\"]", ex.Message);
    }

    // What the app shows in a field on a passage stepped back to, and preselects among options.
    [Theory]
    [InlineData("best[led].rank", "2")]
    [InlineData("scores[^1]", "5")]
    [InlineData("led", "spades")]
    [InlineData("points[trump]", null)]
    [InlineData("hand[4].rank", null)]
    [InlineData("nope", null)]
    public void Input_ReadsTheValueItsPathNames(string path, string? expected)
    {
        var session = Play(Input(path));

        Assert.Equal(expected, Inputs(session).Single().Path.ReadFrom(session.Current.Variables)?.AsString());
    }

    // ── Accepting popups ─────────────────────────────────────────────────────

    // A popup that runs `content` and stays on the passage when accepted.
    private static string Popup(string content) => $"""
        - type: 'popup'
          label: 'Open'
          okay: 'Okay'
          content:
        {string.Join("\n", content.TrimEnd().Split('\n').Select(line => "  " + line))}

        """;

    private static async Task<string> AcceptBoth(string first, string second, string shows, bool reversed, string after = "")
    {
        var session = Play(DealHand + Popup(first) + Popup(second) + after + GoLink, Text(shows));
        var popups = session.CurrentRender.Actions.OfType<RenderedPopup>().ToList();
        foreach (var popup in reversed ? Enumerable.Reverse(popups) : popups)
        {
            foreach (var input in popup.Actions.OfType<RenderedInput>())
            {
                session.UpdateInputDraft(input.Id, "9");
            }

            await session.ClosePopupAsync(popup.Id, accept: true);
        }

        await Go(session);
        return Shown(session);
    }

    [Theory]
    [InlineData("points[\"hearts\"]", "points[\"spades\"]")]
    [InlineData("best[\"hearts\"].rank", "best[\"spades\"].rank")]
    [InlineData("best[\"hearts\"].rank", "best[\"hearts\"].marks[0]")]
    [InlineData("top.rank", "top.marks[0]")]
    [InlineData("hand[0].rank", "hand[1].rank")]
    public async Task TwoPopups_KeepBothWrites_AcceptedInEitherOrder(string one, string other)
    {
        foreach (var reversed in new[] { false, true })
        {
            Assert.Equal("9 9", await AcceptBoth(Assign(one, "9"), Assign(other, "9"), $"{{{one}}} {{{other}}}", reversed));
            Assert.Equal("9 9", await AcceptBoth(Input(one), Input(other), $"{{{one}}} {{{other}}}", reversed));
        }
    }

    [Fact]
    public async Task TwoPopups_WritingTheSameField_TheLastAcceptedWins()
    {
        Assert.Equal("4", await AcceptBoth(Assign("top.rank", "3"), Assign("top.rank", "4"), "{top.rank}", reversed: false));
        Assert.Equal("3", await AcceptBoth(Assign("top.rank", "3"), Assign("top.rank", "4"), "{top.rank}", reversed: true));
    }

    [Fact]
    public async Task AWriteAfterThePopupInItsPassage_IsKept() =>
        Assert.Equal("9 8 5", await AcceptBoth(
            Assign("best[\"hearts\"].rank", "9"), Assign("points[\"hearts\"]", "8"),
            "{best[\"hearts\"].rank} {points[\"hearts\"]} {best[\"spades\"].rank}", reversed: false,
            after: Assign("best[\"spades\"].rank", "5")));

    // An array of plain values has no fields to merge, and one that changed length has no matching items.
    [Theory]
    [InlineData("scores[0]", "9", "scores[1]", "9", "{scores[0]} {scores[1]}", "3 9")]
    [InlineData("hand", "[hand[0]]", "hand[1].rank", "9", "{hand.count()} {hand[1].rank}", "2 9")]
    public async Task OtherArrays_AreReplacedWhole(string one, string expr, string other, string otherExpr, string shows, string expected) =>
        Assert.Equal(expected, await AcceptBoth(Assign(one, expr), Assign(other, otherExpr), shows, reversed: false));

    [Fact]
    public async Task NestedPopup_LeavesByItsInnerPopup_WithBothWrites()
    {
        var session = Play(
            Popup(Assign("best[\"hearts\"].rank", "9") + Popup(Assign("best[\"spades\"].rank", "8"))) +
            Assign("best[\"spades\"].name", "\"Queen\"") + GoLink,
            Text("{best[\"hearts\"].rank} {best[\"spades\"].rank} {best[\"spades\"].name}"));
        var inner = session.CurrentRender.Actions.OfType<RenderedPopup>().Single().Actions.OfType<RenderedPopup>().Single();

        await session.ClosePopupAsync(inner.Id, accept: true);
        await Go(session);

        Assert.Equal("9 8 Queen", Shown(session));
    }

    // A popup that stays on its passage can be opened again, and its second answer may be the value the
    // passage started with.
    [Theory]
    [InlineData("points[\"hearts\"]", "5")]
    [InlineData("best[\"hearts\"].rank", "2")]
    [InlineData("top.rank", "2")]
    public async Task APopupAcceptedAgain_CanPutTheFirstValueBack(string path, string original)
    {
        var session = Play(Popup(Input(path)) + GoLink, Text($"{{{path}}}"));
        var popup = session.CurrentRender.Actions.OfType<RenderedPopup>().Single();
        foreach (var draft in new[] { "9", original })
        {
            session.UpdateInputDraft(popup.Actions.Single().Id, draft);
            await session.ClosePopupAsync(popup.Id, accept: true);
        }

        await Go(session);

        Assert.Equal(original, Shown(session));
    }

    [Theory]
    [InlineData("hand[5].rank")]
    [InlineData("top.suit")]
    [InlineData("points[\"clubs\"]")]
    public void Assign_ThatReadsItsOwnMissingPath_FailsWithThePath(string path) =>
        Assert.Contains($"'{path}'", Assert.Throws<StoryEvalException>(() => Play(DealHand + Assign(path, path + " + 1"))).Message);
}

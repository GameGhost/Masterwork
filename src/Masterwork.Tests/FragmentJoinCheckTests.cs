using Masterwork.Authoring.Checks;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class FragmentJoinCheckTests
{
    private static readonly IModuleCheck Check = new FragmentJoinCheck();

    private const string Break = "- type: 'break'\n";

    private static string Text(string key) => $"- type: 'text'\n  value: 'restext://{key}'\n";

    private static string Link(string key, string more = "") => $"- type: 'link'\n  label: 'restext://{key}'\n  target: 'Start'\n{more}";

    private static string Let(string variable, string expr) => $"- type: 'let'\n  var: '{variable}'\n  expr: '{expr}'\n";

    private static string If(string condition, string then, string? otherwise = null) =>
        $"- type: 'conditional'\n  if: '{condition}'\n  then:\n{Indent(then)}" + (otherwise is null ? "" : $"  else:\n{Indent(otherwise)}");

    private static string Switch(string on, params (string Match, string Nodes)[] cases) =>
        $"- type: 'switch'\n  on: '{on}'\n  cases:\n" + string.Concat(cases.Select(c => $"  - match: '{c.Match}'\n    nodes:\n{Indent(Indent(c.Nodes))}"));

    private static string Indent(string nodes) => string.Concat(nodes.TrimEnd('\n').Split('\n').Select(l => $"  {l}\n"));

    private static string Restext(params (string Key, string Value)[] entries) => string.Concat(entries.Select(e => $"{e.Key}={e.Value}\n"));

    // Findings for a passage whose keys A, B, C… have the texts given, in English only.
    private static IReadOnlyList<CheckFinding> Join(string nodes, params string[] texts) =>
        Run(Check, nodes, null, ("en-US.restext", Restext([.. texts.Select((t, i) => (((char)('A' + i)).ToString(), t))])));

    [Fact]
    public void TextNodesThatMeetWithNoSpace_AreReportedAtTheSecond()
    {
        var finding = Assert.Single(Join(Text("A") + Text("B"), "This test has been developed", "under supervision."));

        Assert.Equal(("fragment-join", CheckSeverity.Warning, "passages/Start.mws.yaml", 8), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("developed\" (A)", finding.Message);
        Assert.Contains("\"under supervision.\" (B)", finding.Message);
        Assert.Contains("en-US", finding.Message);
    }

    [Theory]
    [InlineData("One. ", "Two.")]
    [InlineData("One.", " Two.")]
    [InlineData("One. ", " Two.")]
    [InlineData("the town", ", although pensive, ")]
    [InlineData("the town", ".")]
    [InlineData("the town", "!")]
    [InlineData("(the town", ") ")]
    [InlineData("(", "the town)")]
    [InlineData("He said \"", "Go.\"")]
    [InlineData("\"Go.", "\" He left.")]
    [InlineData("the town", "'s well")]
    [InlineData("the town—", "a ruin")]
    [InlineData("the town ", "...")]
    [InlineData("Wait ", "...what?")]
    [InlineData("a score of ", ".5")]
    [InlineData("Fin\u00a0", "du jeu")]
    [InlineData("**One.** ", "**Two.**")]
    [InlineData("", "Two.")]
    public void PiecesThatJoinCorrectly_AreFine(string first, string second) => Assert.Empty(Join(Text("A") + Text("B"), first, second));

    [Theory]
    [InlineData("One.", "Two.")]
    [InlineData("**One.**", "**Two.**")]
    [InlineData("_One._", "Two.")]
    [InlineData("One.", "(Two.)")]
    [InlineData("employés**.", "« Ah")]
    [InlineData("said.", "\"Go.\"")]
    [InlineData("\"Go.\"", "He left.")]
    [InlineData("year 1890?", "4. What")]
    [InlineData("{townName}", "burned.")]
    [InlineData("{icon:s1_hearttoken}", "hearts")]
    // A space before a full stop or comma, on either side of the join.
    [InlineData("the Jail ", ". Hastily")]
    [InlineData("the Jail", " . Hastily")]
    [InlineData("the Jail ", ", hastily")]
    public void PiecesThatDont_AreFound(string first, string second) => Assert.Single(Join(Text("A") + Text("B"), first, second));

    [Theory]
    [InlineData("- type: 'break'\n")]
    [InlineData("- type: 'image'\n  asset: 'image://town'\n")]
    [InlineData("- type: 'input'\n  var: 'round'\n")]
    [InlineData("- type: 'popup'\n  label: 'restext://C'\n  style: 'button'\n")]
    [InlineData("- type: 'section'\n  content: []\n")]
    [InlineData("- type: 'include_passage'\n  target: 'Start'\n")]
    public void PiecesOnSeparateLines_DontMeet(string between) => Assert.Empty(Join(Text("A") + between + Text("B"), "One.", "Two.", "Open"));

    [Theory]
    [InlineData("  align: 'center'\n")]
    [InlineData("  style: 'heading'\n")]
    public void AlignedOrStyledText_StandsOnItsOwn(string field) => Assert.Empty(Join(Text("A") + Text("B") + field + Text("C"), "One.", "Two.", "Three."));

    [Theory]
    [InlineData("- type: 'let'\n  var: 'x'\n  expr: '1'\n")]
    [InlineData("- type: 'checkpoint'\n  id: 'dawn'\n")]
    [InlineData("- type: 'popup'\n  okay: 'restext://C'\n")]
    public void NodesThatShowNothingInTheText_DontSeparatePieces(string between) => Assert.Single(Join(Text("A") + between + Text("B"), "One.", "Two.", "Close"));

    // ── Links ────────────────────────────────────────────────────────────────

    [Fact]
    public void TextBesideALink_NeedsItsOwnSpace()
    {
        Assert.Single(Join(Text("A") + Link("B"), "completes the **Panacea**", "click here"));
        Assert.Single(Join(Link("A") + Text("B"), "Click here", "for an explanation."));
        Assert.Empty(Join(Text("A") + Link("B") + Text("C"), "Now ", "click here", " to go on."));
        // A button drops the spaces at its label's edges.
        Assert.Equal(2, Join(Text("A") + Link("B") + Text("C"), "Now", " click here ", "to go on.").Count);
    }

    [Fact]
    public void AFullStopAfterALink_AndTwoLinksTogether_AreFine()
    {
        Assert.Empty(Join(Link("A") + Text("B"), "Click here", "."));
        Assert.Empty(Join(Link("A") + Link("B"), "Accept", "Refuse"));
        Assert.Empty(Join(Link("A", "  style: 'button'\n") + Text("B"), "Accept", "Refuse"));
    }

    // ── Text put in by a let or a draw ───────────────────────────────────────

    [Fact]
    public void ADrawnFragment_IsJoinedToTheStringItGoesIn()
    {
        var nodes = Let("extra", "[\"\", \"restext://B\"].shuffled(\"k\")[0]") + Text("A");

        var finding = Assert.Single(Join(nodes, "loses 3VP{extra}.", "and discards 1 card"));
        Assert.Equal(9, finding.Line);
        Assert.Contains("(A)", finding.Message);
        Assert.Contains("(B)", finding.Message);
        Assert.Empty(Join(nodes, "loses 3VP{extra}.", " and discards 1 card"));
    }

    [Fact]
    public void AFragmentThatCanBeEmpty_LeavesNoSpaceBeforeAFullStop() =>
        Assert.Contains("space before", Assert.Single(Join(Let("extra", "round > 1 ? \"restext://B\" : \"\"") + Text("A"), "loses 3VP {extra}.", "and a card")).Message);

    [Fact]
    public void TheEndOfADrawnString_MeetsTheNextNode() =>
        Assert.Equal(2, Join(Let("flavor", "[\"restext://A\", \"restext://B\"].shuffled(\"k\")[0]") + "- type: 'text'\n  value: '{flavor}'\n" + Text("C"),
            "It is cold.", "A frog croaks.", "The bucket is empty.").Count);

    [Fact]
    public void NamesAndNumbers_AreValuesRatherThanPieces() =>
        Assert.Empty(Join(Let("n", "3") + Text("A"), "{round}VP, {townName}s, {n}VP and round{round}."));

    [Fact]
    public void ANumberCanBeSplitBetweenPieces() =>
        Assert.Empty(Join(Text("A") + Let("year", "rand_between(863, 871, \"k\")") + Text("B") + Text("C") + Text("D"), "_May 3, 1_", "_{year}_", " to 1", "{round}"));

    [Fact]
    public void TextWrittenInAStringsOwnPlaceholder_IsPartOfTheString() =>
        Assert.Empty(Join(Text("A"), "{round} winner{round == 1 ? \"\" : \"s\"} remain."));

    [Fact]
    public void AStringThatHoldsALetWithPlaceholdersOfItsOwn_IsRead() =>
        Assert.Single(Join(Let("who", "\"restext://B\"") + Text("A"), "Ask{who}.", "{townName} folk"));

    [Theory]
    [InlineData("title")]
    [InlineData("subtitle")]
    public void APassagesTitle_SeesItsLets(string field) =>
        Assert.Single(Run(Check, Break, null, ("en-US.restext", "A=The Fate{x}\nB=of Three\n"),
            ("passages/Hall.mws.yaml", $"format: 'mws/0.6'\npassage_id: 'Hall'\n{field}: 'restext://A'\nlayout: 'narration'\nnodes:\n{Let("x", "\"restext://B\"")}")));

    // ── Paths ────────────────────────────────────────────────────────────────

    [Fact]
    public void AnOptionalPiece_IsReadBothWays()
    {
        var nodes = Text("A") + If("round == 1", Text("B")) + Text("C");

        Assert.Empty(Join(nodes, "The town", ", although small,", " burned."));
        Assert.Contains("(A)", Assert.Single(Join(nodes, "The town", ", although small, ", "burned.")).Message);
        Assert.Contains("(A)", Assert.Single(Join(nodes, "the Jail ", "under Vlad", ". Hastily")).Message);
    }

    [Theory]
    [InlineData("townName == \"a\"", "townName == \"b\"")]
    [InlineData("townName == elder.name", "townName == visitSeason")]
    [InlineData("round >= 3", "round < 3")]
    [InlineData("round > 2 && festivalHeld", "round == 2")]
    [InlineData("festivalHeld", "!festivalHeld")]
    [InlineData("festivalHeld == true", "festivalHeld == false")]
    [InlineData("trial == \"guilty\"", "trial != \"guilty\"")]
    [InlineData("harvest[currentSeason] > 3", "harvest[currentSeason] == 1")]
    public void ConditionsThatCantBothHold_NeverPutTheirPiecesTogether(string first, string second) =>
        Assert.Empty(Join(Text("A") + If(first, Text("B")) + If(second, Text("B")) + Text("C"), "The ", "Order", " came."));

    [Theory]
    [InlineData("round >= 3", "round > 1")]
    [InlineData("townName == \"a\"", "festivalHeld")]
    public void ConditionsThatCan_Do(string first, string second) =>
        Assert.Single(Join(Text("A") + If(first, Text("B")) + If(second, Text("B")) + Text("C"), "The ", "Order", " came."));

    [Fact]
    public void AnAssignment_EndsWhatWasKnown() =>
        Assert.Single(Join(Text("A") + If("round == 1", Text("B")) + Assign("round", "round + 1") + If("round == 2", Text("B")) + Text("C"), "The ", "Order", " came."));

    [Fact]
    public void ALetChosenByACondition_IsKnownWithIt() =>
        Assert.Empty(Join(Let("x", "round == 1 ? \"restext://B\" : \"\"") + Text("A") + If("round == 1", Text("C")), "The town {x}", "burned", "."));

    [Fact]
    public void ASwitch_FollowsEachCase_AndNoneOfThem()
    {
        var nodes = Text("A") + Switch("townName", ("a", Text("B")), ("b", Text("B"))) + Text("C");

        Assert.Empty(Join(nodes, "Gain", " a coin", ". Go."));
        Assert.Contains("space before", Assert.Single(Join(nodes, "Gain ", "a coin", ". Go.")).Message);
    }

    [Fact]
    public void ASwitchThatCoversEveryDeclaredValue_HasNoOtherPath() =>
        Assert.Empty(Join(Text("A") + Switch("trial", ("innocent", Text("B")), ("guilty", Text("B"))) + Text("C"), "Gain ", "a coin", ". Go."));

    [Theory]
    [InlineData("- type: 'break'\n", 0)]
    [InlineData("- type: 'assign'\n  var: 'townName'\n  expr: 'elder.name'\n", 1)]
    public void AnIncludedPassage_OnlyChangesWhatItSets(string included, int expected) =>
        Assert.Equal(expected, Run(Check,
            If("townName == \"a\"", "- type: 'include_passage'\n  target: 'Hall'\n" + Text("A")) + If("townName == \"b\"", Text("B")), null,
            ("en-US.restext", "A=One.\nB=Two.\n"), ("passages/Hall.mws.yaml", Passage("Hall", included))).Count);

    [Fact]
    public void AGoto_EndsThePath() =>
        Assert.Empty(Join(Text("A") + If("round == 1", "- type: 'goto'\n  target: 'Start'\n", Text("B")) + Text("C"), "The town", " burned", ". Go."));

    [Fact]
    public void TextBeforeAGotoThatAlwaysRuns_IsNeverSeen() =>
        Assert.Empty(Join(If("round == 1", Text("A") + Text("B") + "- type: 'goto'\n  target: 'Start'\n"), "One.", "Two."));

    [Fact]
    public void AVariableComparedWithAnother_CanStillHoldAnyNumber() =>
        Assert.Single(Join(If("round == townName", Text("A")) + If("round == 2", Text("B")), "One.", "Two."));

    [Fact]
    public void ThePopupsButton_CountsAsText() =>
        Assert.Equal(2, Join(Text("A") + "- type: 'popup'\n  label: 'restext://B'\n" + Text("C"), "When ready,", "click here", "to start.").Count);

    [Theory]
    [InlineData("- type: 'link'\n  label: 'restext://C'\n  target: 'Start'\n  snapshot: 'restext://A'\n")]
    [InlineData("- type: 'link'\n  label: 'restext://C'\n  onclick:\n  - type: 'goto'\n    target: 'Start'\n    snapshot: 'restext://A'\n")]
    [InlineData("- type: 'popup'\n  okay: 'restext://C'\n  target: 'Start'\n  snapshot: 'restext://A'\n")]
    [InlineData("- type: 'popup'\n  okay: 'restext://C'\n  onclose:\n  - type: 'goto'\n    target: 'Start'\n    snapshot: 'restext://A'\n")]
    public void TimelineLabels_AreRead(string node) => Assert.Single(Join(Let("x", "\"restext://B\"") + node, "One{x}", "Two", "Go"));

    [Fact]
    public void ALinksTimelineLabel_SeesWhatItsClickSet() =>
        Assert.Single(Join("- type: 'link'\n  label: 'restext://C'\n  target: 'Start'\n  snapshot: 'restext://A'\n  onclick:\n" + Indent(Let("x", "\"restext://B\"")), "One{x}", "Two", "Go"));

    [Fact]
    public void ALoopsTurns_MeetEachOther()
    {
        const string Loop = "- type: 'foreach'\n  var: 'name'\n  in: 'names'\n  do:\n  - type: 'text'\n    value: 'restext://A'\n";

        Assert.Single(Join(Loop, "{name} gains 5VP."));
        Assert.Empty(Join(Loop + "  - type: 'break'\n", "{name} gains 5VP."));
    }

    [Fact]
    public void APopupsContent_IsReadWithThePassagesLets() =>
        Assert.Single(Join(Let("x", "\"restext://B\"") + "- type: 'popup'\n  okay: 'restext://C'\n  content:\n  - type: 'text'\n    value: 'restext://A'\n", "One{x}", "Two", "OK"));

    [Fact]
    public void ManyIndependentConditions_AreStillReadInTime()
    {
        // 2^24 paths if they were followed one by one, with every condition asked again at the end.
        var conditions = Enumerable.Range(0, 24).Select(i => $"harvest[seasons[{i}]] == 1").ToList();
        var nodes = string.Concat(conditions.Concat(conditions).Select(c => If(c, Text("A"))));

        // Each of the 48 can follow the one before it.
        Assert.Equal(47, Join(nodes, "One.").Count);
    }

    [Fact]
    public void EachPlayersOwnBranch_StaysApart_HoweverManyFactsThePlayersHave()
    {
        // Nothing says two players share a name, so only one of these shows.
        string[] players = ["A", "B", "C", "D", "E"];
        var nodes = string.Concat(players.Select(p => If($"townName == player{p}", If($"faction{p} == \"wolves\" || !faction{p}", Break, Text("A")))));
        var facts = string.Concat(players.Select(p => If($"faction{p} == \"wolves\"", Assign("round", "1"), If($"!faction{p}", Assign("round", "2")))));

        Assert.Empty(Join(facts + nodes + facts, "One."));
    }

    // ── Locales ──────────────────────────────────────────────────────────────

    [Fact]
    public void EachLocaleIsRead_AndAJoinIsReportedOnce()
    {
        IReadOnlyList<CheckFinding> InBoth(string english, string french) => Run(Check, Text("A") + Text("B"), null,
            ("en-US.restext", Restext(("A", english), ("B", "Two."))), ("fr.restext", Restext(("A", french), ("B", "Deux."))));

        Assert.Contains("en-US and fr", Assert.Single(InBoth("One.", "Un.")).Message);
        var french = Assert.Single(InBoth("One. ", "Un.")).Message;
        Assert.Contains("in fr", french);
        Assert.Contains("\"Un.\"", french);
        Assert.DoesNotContain("en-US", french);
    }

    [Fact]
    public void ALanguageWithoutSpacesBetweenWords_NeedsNone_ButStillHasNoneBeforeAFullStop()
    {
        IReadOnlyList<CheckFinding> InJapanese(string first, string second) => Run(Check, Text("A") + Text("B"), null,
            ("en-US.restext", "A=One. \nB=Two.\n"), ("ja.restext", Restext(("A", first), ("B", second))));

        Assert.Empty(InJapanese("一。", "二。"));
        Assert.Single(InJapanese("一 ", "。二"));
    }

    [Fact]
    public void AKeyALocaleDoesntHave_IsntReadThere() =>
        Assert.Empty(Run(Check, Text("A") + Text("B"), null, ("en-US.restext", "A=One. \nB=Two.\n"), ("fr.restext", "B=Deux.\n")));

    [Fact]
    public void ThePassageCanSuppressIt() =>
        Assert.Empty(Run(Check, Break, null, ("en-US.restext", "A=One.\nB=Two.\n"),
            ("passages/Hall.mws.yaml", $"format: 'mws/0.6'\npassage_id: 'Hall'\nsuppress: ['fragment-join']\nlayout: 'narration'\nnodes:\n{Text("A")}{Text("B")}")));
}

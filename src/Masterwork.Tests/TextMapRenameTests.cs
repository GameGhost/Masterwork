using Masterwork.Authoring;
using Masterwork.Authoring.Renames;
using Masterwork.Authoring.Traces;
using static Masterwork.Tests.RenamerTests;

namespace Masterwork.Tests;

/// <summary>Renaming and deleting text maps, and renaming what they're declared with: choices' values, types, variables and keys.</summary>
public class TextMapRenameTests
{
    private const string Id = "test.cards";

    private const string Variables = """
        types:
          suit:
            values: ['hearts', 'spades']
          mood:
            values: ['hearts', 'calm']
          card:
            fields:
              suit: { type: 'suit', default: 'hearts' }
        variables:
          trump: { type: 'suit', default: 'hearts' }
          led: 'suit'
          feeling: { type: 'mood', default: 'hearts' }
          top: 'card'
          wins: { type: 'map', keyType: 'suit', itemType: 'int' }
          town: { type: 'string', default: 'hearts' }
          played: { type: 'array', itemType: 'suit', default: ['spades', 'hearts'] }
        textMaps:
          # The suits, as players see them.
          SuitName:
            keyType: 'suit'
            values:
              # en-US.restext:2 | "Hearts in {town}"
              hearts: 'restext://Suit_Hearts'
              spades: 'Spades of {town}'
          MoodName:
            keyType: 'mood'
            default: '{SuitName[["hearts"]]}'
            values:
              hearts: 'Loving'

        """;

    private const string Passage = """
        format: 'mws/0.7'
        passage_id: 'Start'
        tags: ['Begins-Here']
        layout: 'narration'
        nodes:
        - type: 'let'
          var: 'drawn'
          expr: 'trump == "hearts" ? "hearts" : "spades"'
        - type: 'assign'
          var: 'led'
          expr: 'drawn'
        - type: 'assign'
          var: 'wins["hearts"]'
          expr: 'wins["hearts"] + played.countif("=hearts")'
        - type: 'conditional'
          if: 'feeling == "hearts" && top == { suit: "hearts" }'
          then: []
        - type: 'switch'
          on: 'led'
          cases:
          - match: 'hearts'
            do: []
          - match: '!="hearts"'
            do: []
        - type: 'input'
          var: 'trump'
          label: 'Trump'
          options:
          - { value: 'hearts', label: '{SuitName[["hearts"]]}' }
          - { value: 'spades', label: '{SuitName[[led]]}' }
        # ../en-US.restext:3 | "{SuitName[["hearts"]]} l..."
        - type: 'text'
          value: 'restext://Start_Led'
        - type: 'link'
          label: 'Go on'
          target: 'Start'
          snapshot: '{SuitName[[trump == "hearts" ? "spades" : trump]]}'

        """;

    private const string English = "Start_Title=hearts\nSuit_Hearts=Hearts in {town}\nStart_Led={SuitName[[\"hearts\"]]} leads, {MoodName[[feeling]]}\n";

    private static ModuleSource Cards(string? variables = null, string? passage = null, string? english = null) => new(Id, [
        new("manifest.yaml", $"id: '{Id}'\ntitle: 'Cards'\nversion: '1.0.0'\nformat: 'mws/0.7'\nentry_point: 'Start'\n"),
        new("_variables.yaml", variables ?? Variables),
        new("passages/Start.mws.yaml", passage ?? Passage),
        new("en-US.restext", english ?? English),
        new("fr.restext", "Start_Title=hearts\nSuit_Hearts=Cœur, {town}\nStart_Led={SuitName[[\"hearts\"]]} mène\n"),
    ]);

    private const string Everything = """
        keys:
          Suit_Hearts: Card_Hearts
        variables:
          town: village
        types:
          suit: colour
        values:
          suit.hearts: cups
        textMaps:
          SuitName: ColourName
        """;

    // A plan that applies.
    private static RenamePlan Apply(string yaml, ModuleSource module)
    {
        var plan = Renamer.Plan(RenameMap.Parse(yaml, "map"), [module]);
        Assert.Empty(plan.Problems);
        return plan;
    }

    [Fact]
    public void ATextMap_ItsKeyType_AValueAndAKey_AreRenamedInEveryUse()
    {
        var plan = Apply(Everything, Cards());

        Assert.Equal("""
            types:
              colour:
                values: ['cups', 'spades']
              mood:
                values: ['hearts', 'calm']
              card:
                fields:
                  suit: { type: 'colour', default: 'cups' }
            variables:
              trump: { type: 'colour', default: 'cups' }
              led: 'colour'
              feeling: { type: 'mood', default: 'hearts' }
              top: 'card'
              wins: { type: 'map', keyType: 'colour', itemType: 'int' }
              village: { type: 'string', default: 'hearts' }
              played: { type: 'array', itemType: 'colour', default: ['spades', 'cups'] }
            textMaps:
              # The suits, as players see them.
              ColourName:
                keyType: 'colour'
                values:
                  # en-US.restext:2 | "Hearts in {village}"
                  cups: 'restext://Card_Hearts'
                  spades: 'Spades of {village}'
              MoodName:
                keyType: 'mood'
                default: '{ColourName[["cups"]]}'
                values:
                  hearts: 'Loving'

            """, NewText(plan, "_variables.yaml", Id));
        Assert.Equal(
            Passage
                .Replace("trump == \"hearts\" ? \"hearts\" : \"spades\"", "trump == \"cups\" ? \"cups\" : \"spades\"")
                .Replace("wins[\"hearts\"]", "wins[\"cups\"]")
                .Replace("\"=hearts\"", "\"=cups\"")
                .Replace("{ suit: \"hearts\" }", "{ suit: \"cups\" }")
                .Replace("match: 'hearts'", "match: 'cups'")
                .Replace("!=\"hearts\"", "!=\"cups\"")
                .Replace("value: 'hearts'", "value: 'cups'")
                .Replace("SuitName[[\"hearts\"]]", "ColourName[[\"cups\"]]")
                .Replace("trump == \"hearts\" ? \"spades\"", "trump == \"cups\" ? \"spades\"")
                .Replace("SuitName", "ColourName"),
            NewText(plan, "passages/Start.mws.yaml", Id));
        Assert.Equal("Start_Title=hearts\nCard_Hearts=Hearts in {village}\nStart_Led={ColourName[[\"cups\"]]} leads, {MoodName[[feeling]]}\n", NewText(plan, "en-US.restext", Id));
    }

    [Fact]
    public void ARename_VerifiesAndReplaysAndCanBeReversed()
    {
        var before = Cards();
        var map = RenameMap.Parse(Everything, "map");
        var after = Renamer.Plan(map, [before]).Result;

        Assert.Empty(RenameVerifier.Verify(map, [before], after).Failures);
        Assert.Equal(before.Files.Values.Select(f => f.Text), Renamer.Plan(map.Inverse(), after).Result[0].Files.Values.Select(f => f.Text));

        var trace = new StringWriter();
        TraceRecorder.Record(PlayableModule.FromSource(before, []), null, new TraceOptions { Walks = 3, MaxSteps = 10 }, trace);
        var report = TraceReplayer.Replay(new StringReader(trace.ToString()), PlayableModule.FromSource(after[0], []), NameTranslation.BackThrough([map], Id));
        Assert.Empty(report.Differences);
    }

    [Fact]
    public void AMissedUse_FailsVerification()
    {
        var before = Cards();
        var map = RenameMap.Parse(Everything, "map");
        var after = Renamer.Plan(map, [before]).Result[0];

        Assert.Contains(Broken("_variables.yaml", "ColourName[[", "SuitName[["), f => f.Check == RenameVerifier.OldName);
        Assert.Contains(Broken("passages/Start.mws.yaml", "match: 'cups'", "match: 'hearts'"), f => f.Check == RenameVerifier.ValueUse);
        Assert.Contains(Broken("passages/Start.mws.yaml", "feeling == \"hearts\"", "feeling == \"cups\""), f => f.Check == RenameVerifier.ValueUse);

        IReadOnlyList<VerificationFailure> Broken(string path, string right, string wrong) => RenameVerifier.Verify(map, [before],
            [after.WithFiles([after.Files[path] with { Text = after.Files[path].Text.Replace(right, wrong) }])]).Failures;
    }

    [Theory]
    [InlineData("textMaps:\n  SuitName: MoodName\n", "MoodName")]
    [InlineData("textMaps:\n  SuitName: Town\n", "Town")]
    [InlineData("variables:\n  town: moodname\n", "MoodName")]
    [InlineData("values:\n  suit.hearts: spades\n", "suit.hearts")]
    [InlineData("values:\n  suit.hearts: cups\n  suit.spades: cups\n", "cups")]
    [InlineData("textMaps:\n  SuitName: ~\n", "SuitName")]
    [InlineData("keys:\n  SuitName: Other\n", "SuitName")]
    public void AClashOrADeletedTextMapStillRead_IsRejected(string yaml, string named)
    {
        var plan = Renamer.Plan(RenameMap.Parse(yaml, "map"), [Cards()]);

        Assert.True(plan.Rejected);
        Assert.Contains(plan.Problems, p => p.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public void AValueStoredInAnotherChoiceThatHasItToo_IsRejected_UnlessBothAreRenamed()
    {
        var module = Cards(Variables.Replace("'calm']", "'calm', 'spades']"), Passage + "- { type: 'assign', var: 'feeling', expr: 'trump' }\n");

        Assert.Contains(Renamer.Plan(RenameMap.Parse("values:\n  suit.hearts: cups\n", "map"), [module]).Problems, p => p.Contains("'mood'", StringComparison.Ordinal));
        Assert.Empty(Renamer.Plan(RenameMap.Parse("values:\n  suit.hearts: cups\n  mood.hearts: cups\n", "map"), [module]).Problems);
    }

    [Fact]
    public void TextEqualToAnOldValue_ThatIsntKnownToBeOne_IsLeftAndListed()
    {
        var plan = Apply("values:\n  suit.hearts: cups\n", Cards(passage: Passage + "- { type: 'assign', var: 'town', expr: '\"hearts\"' }\n"));

        Assert.EndsWith("'\"hearts\"' }\n", NewText(plan, "passages/Start.mws.yaml", Id));
        Assert.Contains(plan.Unparsed, u => u.Text == "hearts");
    }

    [Fact]
    public void AnUnreadTextMap_IsDeleted_WithTheKeysOnlyItUses()
    {
        var before = Cards(
            Variables.Replace("'{SuitName[[\"hearts\"]]}'", "'Calm'"),
            "format: 'mws/0.7'\npassage_id: 'Start'\nlayout: 'narration'\nnodes:\n- { type: 'text', value: '{MoodName[[feeling]]}' }\n",
            "Suit_Hearts=Hearts\n");
        before = before.WithFiles([before.Files["fr.restext"] with { Text = "Suit_Hearts=Cœur\n" }]);
        var map = RenameMap.Parse("textMaps:\n  SuitName: ~\nkeys:\n  Suit_Hearts: ~\n", "map");

        // The key alone is still used by the text map.
        Assert.Contains(Renamer.Plan(RenameMap.Parse("keys:\n  Suit_Hearts: ~\n", "map"), [before]).Problems, p => p.Contains("Suit_Hearts", StringComparison.Ordinal));

        var plan = Renamer.Plan(map, [before]);
        Assert.Empty(plan.Problems);
        Assert.Contains("textMaps:\n  # The suits, as players see them.\n  MoodName:", plan.Result[0].Files["_variables.yaml"].Text);
        Assert.Equal(1, plan.DeletedTextMaps);
        Assert.Empty(RenameVerifier.Verify(map, [before], plan.Result).Failures);
    }
}

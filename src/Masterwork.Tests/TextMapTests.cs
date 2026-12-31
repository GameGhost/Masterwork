using System.Text.Json;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;

namespace Masterwork.Tests;

/// <summary>Format v0.7's text maps: declaring them, and reading them in a session.</summary>
public class TextMapTests
{
    private const string Declarations = """
        types:
          suit: { values: ['hearts', 'spades'] }
        variables:
          trump: 'suit'
          count: { type: 'int', default: 2 }
          won: 'bool'
          suits: { type: 'array', itemType: 'suit', default: ['spades'] }
        textMaps:
          SuitName:
            keyType: 'suit'
            values:
              hearts: 'restext://Suit_Hearts'
              spades: 'restext://Suit_Spades'
          CountWord:
            keyType: 'int'
            default: 'restext://Number_Many'
            values:
              2: 'restext://Number_Two'
          Outcome:
            keyType: 'bool'
            values:
              true: 'Won with {SuitName[[trump]]}'
              false: 'Lost {count} times {icon:skull}'

        """;

    private const string English = """
        Suit_Hearts=Hearts
        Suit_Spades=the "Spades"
        Number_Two=two
        Number_Many=many
        Click={SuitName[[trump]]} it is
        """;

    private const string French = """
        Suit_Hearts=Cœurs
        Suit_Spades=Piques
        Number_Two=deux
        """;

    private static string Passage(string value, string nodes = "") => $"""
        format: 'mws/0.7'
        passage_id: 'P1'
        tags: ['Begins-Here']
        layout: 'narration'
        nodes:
        {nodes}
        - type: 'text'
          value: '{value}'
        """;

    private static GameSession Play(string value, string nodes = "", string variables = Declarations, ILogger<GameSession>? logger = null) =>
        new(new ModuleLoader().LoadFromSources([Passage(value, nodes)], variables, English), masterSeed: 1, logger: logger);

    private static string Shown(GameSession session) => session.CurrentRender.Nodes.OfType<RenderedText>().Last().Value;

    private static string Show(string value, string nodes = "", string variables = Declarations) => Shown(Play(value, nodes, variables));

    private static LoadedModule Load(string variables, params string[] additional) =>
        new ModuleLoader().LoadFromSources([], variables, additionalVariableYamls: additional);

    private static string Assign(string name, string expr) => $"- {{ type: 'assign', var: '{name}', expr: '{expr}' }}";

    private static string Let(string name, string expr) => $"- {{ type: 'let', var: '{name}', expr: '{expr}' }}";

    // ── Reading ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("{SuitName[[\"hearts\"]]}", "Hearts")]
    [InlineData("{CountWord[[count]]}", "two")]
    [InlineData("{Outcome[[count < 2]]}", "Lost 2 times {icon:skull}")]
    public void EachKeyType_GivesTheTextForItsKey(string value, string expected) => Assert.Equal(expected, Show(value));

    [Theory]
    [InlineData("{SuitName[[suits[0]]]}", "the \"Spades\"")]
    [InlineData("{SuitName[[ count > 1 ? suits[^1] : trump ]]}", "the \"Spades\"")]
    [InlineData("{count == 2 ? SuitName[[\"hearts\"]] : CountWord[[1]]}", "Hearts")]
    [InlineData("{SuitName[[\"hearts\"]].toUpper()}", "HEARTS")]
    public void AKeyIsAnyExpression_AndAReadIsPartOfOne(string value, string expected) => Assert.Equal(expected, Show(value));

    [Fact]
    public void AKeyWithNoText_GivesTheDefault_AnUnsetChoiceIncluded()
    {
        Assert.Equal("many", Show("{CountWord[[7]]}"));
        Assert.Equal("[none]", Show("[{Name[[trump]]}]", variables: """
            types: { suit: { values: ['hearts'] } }
            variables: { trump: 'suit' }
            textMaps: { Name: { keyType: 'suit', default: 'none', values: { hearts: 'Hearts' } } }
            """));
    }

    [Fact]
    public void AKeyWithNoTextAndNoDefault_GivesEmptyText_AndAWarning()
    {
        var logger = new CollectingLogger();

        Assert.Equal("[]", Shown(Play("[{SuitName[[trump]]}]", logger: logger)));
        Assert.Contains(logger.Warnings, w => w.Contains("SuitName", StringComparison.Ordinal));
    }

    [Fact]
    public void ATextsPlaceholders_AreFilledWhenItIsRead() =>
        Assert.Equal("Won with Hearts", Show("{Outcome[[true]]}", Assign("trump", "\"hearts\"")));

    [Theory]
    [InlineData("{icon:heart} restext://Suit_Spades {count}", "{icon:heart} the \"Spades\" 2")]
    [InlineData("{count} {count == 2 ? \"restext://Suit_Spades\" : \"\"}", "2 the \"Spades\"")]
    [InlineData("Won: {count == 2 ? \"restext://Suit_Spades\" : \"\"}", "Won: the \"Spades\"")]
    public void QuotesInRestext_StayAsWritten_BesidePlaceholdersAndInThem(string text, string expected) =>
        Assert.Equal(expected, Show("{Name[[1]]}", variables: Declarations + $"  Name: {{ keyType: 'int', values: {{ 1: '{text}' }} }}\n"));

    [Fact]
    public void ATextsPlaceholder_CantReadAPassagesLet()
    {
        const string Variables = """
            variables: { town: { type: 'string', default: 'Haven' } }
            textMaps: { Place: { keyType: 'bool', values: { true: 'in {town}', false: 'in {place}' } } }
            """;

        Assert.Equal("in Haven", Show("{Place[[true]]}", Let("town", "\"Shadow\""), Variables));
        Assert.Contains("place", Assert.Throws<StoryEvalException>(() => Show("{Place[[false]]}", Let("place", "\"Shadow\""), Variables)).Message);
    }

    [Fact]
    public void AKeyCanReadAPassagesLet() =>
        Assert.Equal("Hearts", Show("{SuitName[[mine]]}", Let("mine", "\"hearts\"")));

    [Fact]
    public void TextsThatLeadBackToThemselves_AreAnError_NotAnEndlessLoop() =>
        Assert.Contains("Loop", Assert.Throws<StoryEvalException>(() => Show("{Loop[[true]]}", variables: """
            textMaps:
              Loop: { keyType: 'bool', values: { true: '{Back[[true]]}', false: '' } }
              Back: { keyType: 'bool', values: { true: '{Loop[[true]]}', false: '' } }
            """)).Message);

    [Fact]
    public void ReadsWorkWhereverTextOrAnExpressionIsEvaluated()
    {
        var module = new ModuleLoader().LoadFromSources(
        [
            """
            format: 'mws/0.7'
            passage_id: 'P1'
            title: '{SuitName[["hearts"]]}'
            tags: ['Begins-Here']
            layout: 'narration'
            nodes:
            - { type: 'assign', var: 'trump', expr: '"hearts"' }
            - { type: 'let', var: 'name', expr: 'SuitName[[trump]]' }
            - { type: 'text', value: '{name}' }
            - type: 'popup'
              label: 'Open {SuitName[[trump]]}'
              content:
              - { type: 'assign', var: 'trump', expr: '"spades"' }
              - { type: 'text', value: 'Popup {SuitName[[trump]]}' }
            - { type: 'link', label: 'restext://Click', target: 'P2', snapshot: 'Chose {SuitName[[trump]]}' }
            """,
            """
            format: 'mws/0.7'
            passage_id: 'P2'
            layout: 'narration'
            nodes:
            - { type: 'text', value: 'End' }
            """,
        ], Declarations, English);
        var session = new GameSession(module, masterSeed: 1);
        var popup = session.CurrentRender.Nodes.OfType<RenderedPopup>().Single();
        var link = session.CurrentRender.Nodes.OfType<RenderedLink>().Single();

        Assert.Equal("Hearts", session.CurrentRender.Title);
        Assert.Equal("Hearts", Shown(session));
        Assert.Equal("Open Hearts", popup.Label);
        Assert.Equal("Popup the \"Spades\"", popup.Content.OfType<RenderedText>().Single().Value);
        Assert.Equal("Hearts it is", link.Label);
        Assert.Equal("Hearts", session.ExpandTemplate("{SuitName[[trump]]}"));

        session.FollowLinkAsync(link.Id).GetAwaiter().GetResult();
        Assert.Contains(session.Timeline, s => s.DisplayLabel == "Chose Hearts");
    }

    [Fact]
    public void AnIndexThatStartsWithAnArrayLiteral_NeedsParentheses() =>
        Assert.Equal("spades", Show("{suits[([0, 1])[0]]}"));

    // ── Not a variable ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("{SuitName[trump]}", "SuitName[[")]
    [InlineData("{SuitName}", "SuitName[[")]
    [InlineData("{suits[[0]]}", "suits[")]
    public void TheWrongBrackets_AreAnErrorThatSaysWhichToUse(string value, string expected) =>
        Assert.Contains(expected, Assert.Throws<StoryEvalException>(() => Show(value)).Message);

    [Theory]
    [InlineData("SuitName")]
    [InlineData("SuitName[[trump]]")]
    [InlineData("SuitName[\"hearts\"]")]
    public void NothingCanAssignToATextMap(string path) =>
        Assert.Contains("SuitName", Assert.Throws<StoryEvalException>(() => Show("", Assign(path, "\"x\""))).Message);

    [Fact]
    public void OneModuleInTwoLanguages_GivesEachItsText_AndNoTextMapReachesASave()
    {
        var english = new ModuleLoader().LoadFromSources([Passage("{SuitName[[trump]]} {CountWord[[7]]}", Assign("trump", "\"hearts\""))], Declarations, English);
        var french = new ModuleLoader().LoadFromSources([Passage("{SuitName[[trump]]} {CountWord[[7]]}", Assign("trump", "\"hearts\""))],
            Declarations, French, defaultRestextText: English);
        var session = new GameSession(english, masterSeed: 1);
        var save = session.Serialize();

        Assert.Equal("Hearts many", Shown(session));
        Assert.Equal("Cœurs many", Shown(GameSession.Restore(french, save))); // The French has no Number_Many.
        Assert.DoesNotContain("SuitName", JsonSerializer.Serialize(save), StringComparison.Ordinal);
        Assert.DoesNotContain("SuitName", session.Variables.Keys);
        Assert.DoesNotContain("SuitName", english.Variables.Keys);
    }

    // ── Declaring ────────────────────────────────────────────────────────────

    [Fact]
    public void ALaterFile_ReplacesATextMap_AndTypesAreShared()
    {
        var module = Load("types: { suit: { values: ['hearts'] } }",
            "textMaps: { Name: { keyType: 'suit', values: { hearts: 'one' } } }",
            "textMaps: { Name: { keyType: 'suit', values: { hearts: 'two' } } }");

        Assert.Equal("two", module.TextMaps["Name"].Texts["hearts"]);
        Assert.Empty(module.Warnings.Items);
    }

    [Theory]
    [InlineData("Name: { keyType: 'nope', values: { a: 'A' } }")]
    [InlineData("Name: { keyType: 'string', values: { a: 'A' } }")]
    [InlineData("Name: { keyType: 'card', values: { a: 'A' } }")]
    [InlineData("Name: { values: { a: 'A' } }")]
    [InlineData("Name: { keyType: 'suit', values: { clubs: 'Clubs' } }")]
    [InlineData("Name: { keyType: 'int', values: { two: 'two' } }")]
    [InlineData("Name: { keyType: 'int', values: { 2: 'two', 02: 'two' } }")]
    [InlineData("Name: { keyType: 'bool', values: { yes: 'Yes' } }")]
    [InlineData("Name: { keyType: 'suit', values: ['hearts'] }")]
    [InlineData("Name: { keyType: 'suit' }")]
    [InlineData("Name: { keyType: 'suit', values: { hearts: ['Hearts'] } }")]
    [InlineData("Name: { keyType: 'suit', default: ['x'], values: { hearts: 'Hearts' } }")]
    [InlineData("Name: 'suit'")]
    public void AnInvalidTextMap_StopsTheModuleFromLoading_NamingIt(string textMap)
    {
        const string Types = "types: { suit: { values: ['hearts', 'spades'] }, card: { fields: { rank: 'int' } } }\n";

        Assert.Contains("'Name'", Assert.Throws<MwsParseException>(() => Load($"{Types}textMaps: {{ {textMap} }}")).Message);
    }

    [Fact]
    public void AVariablesName_InAnyCase_CantBeATextMaps()
    {
        var error = Assert.Throws<MwsParseException>(() => Load("variables: { suitName: 'string' }",
            "textMaps: { SuitName: { keyType: 'int', values: { 1: 'one' } } }"));

        Assert.Contains("'SuitName'", error.Message);
        Assert.Contains("'suitName'", error.Message);
    }

    private sealed class CollectingLogger : ILogger<GameSession>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}

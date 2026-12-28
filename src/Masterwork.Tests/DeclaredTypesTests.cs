using System.Text.Json;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.Engine.Rendering;
using Masterwork.Engine.Session;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;

namespace Masterwork.Tests;

/// <summary>Format v0.6's declared types: choices, records, arrays with an item type, and maps.</summary>
public class DeclaredTypesTests
{
    private const string Types = """
        types:
          suit: { values: ['hearts', 'spades'] }
          card:
            fields:
              name: 'string'
              suit: 'suit'
              rank: { type: 'int', default: 2 }
              faceUp: 'bool'

        """;

    private static LoadedModule Load(string variablesYaml, params string[] additional) =>
        new ModuleLoader().LoadFromSources([], variablesYaml, additionalVariableYamls: additional);

    // One passage showing `value`, after running `nodes` (YAML list items).
    private static GameSession Play(string variablesYaml, string value, string nodes = "", ILogger<GameSession>? logger = null)
    {
        var passage = $"""
            format: 'mws/0.6'
            passage_id: 'P1'
            tags: ['Begins-Here']
            layout: 'narration'
            nodes:
            {nodes}
            - type: 'text'
              value: '{value}'
            """;
        return new GameSession(new ModuleLoader().LoadFromSources([passage], variablesYaml), masterSeed: 1, logger: logger);
    }

    private static string Shown(GameSession session) => session.CurrentRender.Nodes.OfType<RenderedText>().Last().Value;

    private static string Show(string variablesYaml, string value, string nodes = "") => Shown(Play(variablesYaml, value, nodes));

    // ── Declarations and starting values ─────────────────────────────────────

    [Fact]
    public void Choice_StartsUnset() =>
        Assert.Equal("[]", Show(Types + "variables: { trump: 'suit' }", "[{trump}]"));

    [Theory]
    [InlineData("{ type: 'suit', default: 'spades' }")]
    [InlineData("{ type: 'string', values: ['hearts', 'spades'], default: 'spades' }")]
    public void Choice_StartsAtItsDefault(string declaration) =>
        Assert.Equal("spades", Show(Types + $"variables: {{ trump: {declaration} }}", "{trump}"));

    [Fact]
    public void Record_StartsWithItsFieldsDefaults() =>
        Assert.Equal("[][] 2 0", Show(Types + "variables: { top: 'card' }", "[{top.name}][{top.suit}] {top.rank} {top.faceUp}"));

    [Fact]
    public void Array_StartsEmpty_OrAtItsDefault()
    {
        const string Variables = Types + """
            variables:
              hand: { type: 'array', itemType: 'card' }
              suits: { type: 'array', itemType: 'suit', default: ['spades', 'hearts'] }
              scores: { type: 'array', itemType: 'int', default: [3, 4] }
            """;
        Assert.Equal("0 spades 7", Show(Variables, "{hand.count()} {suits[0]} {scores[0] + scores[1]}"));
    }

    [Fact]
    public void Map_StartsWithAnEntryForEveryKey()
    {
        const string Variables = Types + """
            variables:
              wins: { type: 'map', keyType: 'suit', itemType: 'int' }
              lives: { type: 'map', keyType: 'suit', itemType: 'int', default: 3 }
              best: { type: 'map', keyType: 'suit', itemType: 'card' }
            """;
        Assert.Equal("0 0 3 3 2", Show(Variables,
            "{wins[\"hearts\"]} {wins[\"spades\"]} {lives[\"hearts\"]} {lives[\"spades\"]} {best[\"spades\"].rank}"));
    }

    [Fact]
    public void Types_AreSharedAcrossVariableFiles_ALaterFileReplacingOne()
    {
        var module = Load(
            "variables: { trump: { type: 'suit', default: 'clubs' } }",
            "types: { suit: { values: ['hearts'] } }",
            "types: { suit: { values: ['clubs'] } }");

        Assert.Equal(["clubs"], module.Variables["trump"].Values!);
    }

    [Theory]
    [InlineData("string_array")]
    [InlineData("int_array")]
    [InlineData("bool_array")]
    [InlineData("record_array")]
    public void OldArrayNames_StillLoad(string type) =>
        Assert.Equal("0", Show($"variables: {{ old: '{type}' }}", "{old.count()}"));

    [Fact]
    public void OldArrayNames_StartAtTheirDefault() =>
        Assert.Equal("7", Show("variables: { old: { type: 'int_array', default: [3, 4] } }", "{old[0] + old[1]}"));

    [Fact]
    public void TypesThatIsNotAMapping_Fails() =>
        Assert.Contains("'types'", Assert.Throws<MwsParseException>(() => Load("types: ['suit']")).Message);

    [Theory]
    [InlineData("'suits'", "suits")]
    [InlineData("['hearts']", "list")]
    [InlineData("{ default: 1 }", "type")]
    [InlineData("'array'", "itemType")]
    [InlineData("{ type: 'array' }", "itemType")]
    [InlineData("{ type: 'array', itemType: 'suits' }", "suits")]
    [InlineData("{ type: 'array', itemType: 'array' }", "array")]
    [InlineData("{ type: 'array', itemType: 'map' }", "map")]
    [InlineData("{ type: 'array', itemType: 'string_array' }", "string_array")]
    [InlineData("{ type: 'array', itemType: 'suit', default: ['clubs'] }", "clubs")]
    [InlineData("{ type: 'array', itemType: 'suit', default: 'hearts' }", "list")]
    [InlineData("{ type: 'array', itemType: 'card', default: ['ace'] }", "record")]
    [InlineData("'map'", "itemType")]
    [InlineData("{ type: 'map', itemType: 'int' }", "keyType")]
    [InlineData("{ type: 'map', keyType: 'suit' }", "itemType")]
    [InlineData("{ type: 'map', keyType: 'string', itemType: 'int' }", "string")]
    [InlineData("{ type: 'map', keyType: 'card', itemType: 'int' }", "card")]
    [InlineData("{ type: 'map', keyType: 'suit', itemType: 'map' }", "map")]
    [InlineData("{ type: 'map', keyType: 'suit', itemType: 'int', default: 'many' }", "many")]
    [InlineData("{ type: 'map', keyType: 'suit', itemType: 'card', default: 1 }", "record")]
    [InlineData("{ type: 'suit', default: 'clubs' }", "clubs")]
    [InlineData("{ type: 'suit', values: ['clubs'] }", "values")]
    [InlineData("{ type: 'int', values: ['1'] }", "values")]
    [InlineData("{ type: 'string', values: [] }", "values")]
    [InlineData("{ type: 'string', values: 'hearts' }", "values")]
    [InlineData("{ type: 'string', values: ['hearts', ''] }", "values")]
    [InlineData("{ type: 'string', values: ['hearts', 'hearts'] }", "hearts")]
    [InlineData("{ type: 'card', default: 'ace' }", "record")]
    [InlineData("{ type: 'int', default: 'many' }", "many")]
    [InlineData("{ type: 'bool', default: 'maybe' }", "maybe")]
    [InlineData("{ type: 'int', itemType: 'int' }", "itemType")]
    [InlineData("{ type: 'array', itemType: 'int', keyType: 'suit' }", "keyType")]
    public void InvalidDeclaration_FailsNamingTheVariable(string declaration, string problem)
    {
        var ex = Assert.Throws<MwsParseException>(() => Load(Types + $"variables: {{ broken: {declaration} }}"));

        Assert.Contains("'broken'", ex.Message);
        Assert.Contains(problem, ex.Message);
    }

    [Theory]
    [InlineData("int: { values: ['a'] }", "'int'")]
    [InlineData("record: { values: ['a'] }", "'record'")]
    [InlineData("string_array: { values: ['a'] }", "'string_array'")]
    [InlineData("bad: 'string'", "'bad'")]
    [InlineData("bad: {}", "'bad'")]
    [InlineData("bad: { values: ['a'], fields: { x: 'int' } }", "'bad'")]
    [InlineData("bad: { values: [''] }", "'bad'")]
    [InlineData("bad: { fields: {} }", "'bad'")]
    [InlineData("bad: { fields: { x: 'nope' } }", "'bad.x'")]
    [InlineData("other: { fields: { y: 'int' } }, bad: { fields: { x: 'other' } }", "'bad.x'")]
    [InlineData("bad: { fields: { x: 'bad' } }", "'bad.x'")]
    [InlineData("bad: { fields: { x: 'record' } }", "'bad.x'")]
    [InlineData("bad: { fields: { x: { type: 'array', itemType: 'bad' } } }", "'bad.x'")]
    public void InvalidType_FailsNamingTheType(string type, string named)
    {
        var ex = Assert.Throws<MwsParseException>(() => Load($"types: {{ {type} }}"));

        Assert.Contains(named, ex.Message);
    }

    // ── Reading a map ────────────────────────────────────────────────────────

    private const string Maps = Types + """
        variables:
          trump: 'suit'
          points: { type: 'map', keyType: 'suit', itemType: 'int', default: 5 }
          label: { type: 'map', keyType: 'suit', itemType: 'string', default: 'none' }
          best: { type: 'map', keyType: 'suit', itemType: 'card' }
          other: { type: 'map', keyType: 'suit', itemType: 'int', default: 5 }
          hand: { type: 'array', itemType: 'card' }
        """;

    private const string SetTrump = """
        - type: 'assign'
          var: 'trump'
          expr: '"spades"'
        """;

    [Fact]
    public void Map_IsReadByAChoiceValue() =>
        Assert.Equal("5 none 2", Show(Maps, "{points[trump]} {label[trump]} {best[trump].rank}", SetTrump));

    [Fact]
    public void Map_ReadWithAnUnsetKey_GivesTheItemTypesDefault_AndWarns()
    {
        var logger = new CapturingLogger();

        var session = Play(Maps, "{points[trump]}[{label[trump]}]{best[trump].rank}", logger: logger);

        Assert.Equal("0[]2", Shown(session));
        Assert.Equal(["points", "label", "best"],
            logger.Warnings.Select(w => new[] { "points", "label", "best" }.Single(name => w.Contains($"'{name}'"))));
    }

    [Theory]
    [InlineData("{points[\"clubs\"]}", "'clubs'")]
    [InlineData("{points[0]}", "'0'")]
    [InlineData("{points[^1]}", "'points'")]
    [InlineData("{points[0..1]}", "'points'")]
    public void Map_ReadWithAnythingElse_Fails(string value, string named)
    {
        var ex = Assert.Throws<StoryEvalException>(() => Play(Maps, value));

        Assert.Contains(named, ex.Message);
    }

    [Theory]
    [InlineData("points == other", "1")]
    [InlineData("points == label", "0")]
    [InlineData("points == trump", "0")]
    public void Maps_CompareByTheirEntries(string expression, string expected) =>
        Assert.Equal(expected, Show(Maps, $"{{{expression}}}"));

    // ── Nesting ──────────────────────────────────────────────────────────────

    [Fact]
    public void ARecordsFields_CanBeArraysAndMaps_EachReadByIndex()
    {
        const string Variables = """
            types:
              suit: { values: ['hearts', 'spades'] }
              hand:
                fields:
                  ranks: { type: 'array', itemType: 'int', default: [7, 9] }
                  tricks: { type: 'map', keyType: 'suit', itemType: 'int', default: 4 }
            variables:
              hands: { type: 'map', keyType: 'suit', itemType: 'hand' }
            """;
        Assert.Equal("9 4", Show(Variables, "{hands[\"spades\"].ranks[1]} {hands[\"hearts\"].tricks[\"spades\"]}"));
    }

    [Theory]
    [InlineData("best.top.rank")]
    [InlineData("hand[0].cards[1].rank")]
    [InlineData("{ top: { rank: 1 } }")]
    [InlineData("{ cards: [{ rank: 1 }] }")]
    [InlineData("[[1], [2]]")]
    public void NestingTooDeep_DoesNotParse(string expression) =>
        Assert.Throws<ExprParseException>(() => new ExpressionEvaluator().GetOrParse(expression));

    [Theory]
    [InlineData("{ top: card }", "'top'")]
    [InlineData("{ top: hand }", "'top'")]
    [InlineData("{ top: best }", "'top'")]
    [InlineData("[hand]", "array")]
    [InlineData("[best]", "map")]
    public void NestingTooDeep_ThroughAVariable_FailsWhenItRuns(string expression, string named)
    {
        var nodes = $"""
            - type: 'let'
              var: 'card'
              expr: 'best["hearts"]'
            - type: 'let'
              var: 'hand'
              expr: '[card]'
            - type: 'let'
              var: 'nested'
              expr: '{expression}'
            """;

        Assert.Contains(named, Assert.Throws<StoryEvalException>(() => Play(Maps, "", nodes)).Message);
    }

    // ── Saving and stepping back ─────────────────────────────────────────────

    [Fact]
    public async Task RecordsArraysAndMaps_SurviveASaveAndAStepBack()
    {
        const string Passages = """
            format: 'mws/0.6'
            passage_id: 'P1'
            tags: ['Begins-Here']
            layout: 'narration'
            nodes:
            - type: 'assign'
              var: 'hand'
              expr: '[{ name: "Ace", suit: "spades", rank: 1, faceUp: true }]'
            - type: 'text'
              value: '{hand[0].name} {points["hearts"]} {best["spades"].rank}'
            - type: 'link'
              label: 'Go'
              target: 'P2'
              snapshot: true
            """;
        const string Second = """
            format: 'mws/0.6'
            passage_id: 'P2'
            layout: 'narration'
            nodes:
            - type: 'assign'
              var: 'hand'
              expr: '[]'
            - type: 'assign'
              var: 'points'
              expr: 'other'
            - type: 'text'
              value: '{hand.count()}'
            """;
        var module = new ModuleLoader().LoadFromSources([Passages, Second], Maps);
        var session = new GameSession(module, masterSeed: 1);
        var before = Json(session.Variables);

        await session.FollowLinkAsync(session.CurrentRender.Actions.OfType<RenderedLink>().Single().Id);
        var after = Json(session.Variables);
        var restored = GameSession.Restore(module, JsonSerializer.Deserialize<SessionSave>(Json(session.Serialize()))!);

        Assert.Equal(after, Json(restored.Variables));
        Assert.Equal(Json(session.Serialize()), Json(restored.Serialize()));
        foreach (var played in new[] { session, restored })
        {
            played.StepBack();
            Assert.Equal(before, Json(played.Variables));
            Assert.Equal("Ace 5 2", Shown(played));
        }
    }

    // An unset key still reads as the item type's default, not the map's, after a save.
    [Fact]
    public void RestoredMap_StillReadsAnUnsetKey()
    {
        var module = new ModuleLoader().LoadFromSources(["""
            format: 'mws/0.6'
            passage_id: 'P1'
            tags: ['Begins-Here']
            layout: 'narration'
            nodes:
            - type: 'text'
              value: '{points[trump]}'
            """], Maps);
        var save = JsonSerializer.Deserialize<SessionSave>(Json(new GameSession(module, masterSeed: 1).Serialize()))!;

        Assert.Equal("0", Shown(GameSession.Restore(module, save)));
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private sealed class CapturingLogger : ILogger<GameSession>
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

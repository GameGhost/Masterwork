using System.Text.Json;
using Masterwork.Engine;
using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class GameSessionExpandTemplateTests
{
    private static GameSession Session() => new(new ModuleLoader().LoadFromSources(
    [
        """
        format: 'mws/0.6'
        passage_id: 'P1'
        tags:
        - 'Begins-Here'
        layout: 'narration'
        nodes:
        - type: 'assign'
          var: 'townName'
          expr: '"Haven"'
        - type: 'let'
          var: 'townName'
          expr: '"Shadow"'
        - type: 'text'
          value: 'Welcome'
        """,
    ]), masterSeed: 7);

    [Fact]
    public void ReadsTheLiveSessionVariables_IncludingTheCurrentPassagesAssigns() =>
        Assert.Equal("Town: Haven", Session().ExpandTemplate("Town: {townName}"));

    [Fact]
    public void ChangesNothing_EvenWhenTheTemplateDrawsARandomNumber()
    {
        var session = Session();
        var before = JsonSerializer.Serialize(session.Serialize());

        var first = session.ExpandTemplate("{rand_between(1, 1000000, \"k\")}");
        var second = session.ExpandTemplate("{rand_between(1, 1000000, \"k\")}");

        Assert.Equal(first, second);
        Assert.Equal(before, JsonSerializer.Serialize(session.Serialize()));
    }

    [Fact]
    public void AnUnknownVariable_Throws() =>
        Assert.Throws<StoryEvalException>(() => Session().ExpandTemplate("{nope}"));
}

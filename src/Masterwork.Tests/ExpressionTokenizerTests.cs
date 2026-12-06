using Masterwork.Engine.Expressions;

namespace Masterwork.Tests;

public class ExpressionTokenizerTests
{
    [Fact]
    public void Tokenize_GivesEachTokenItsSourceOffsets()
    {
        var tokens = ExpressionTokenizer.Tokenize("round >= 10 && name == \"a\\\"b\"");

        Assert.Equal(
            [
                (ExpressionTokenKind.Identifier, "round", 0, 5),
                (ExpressionTokenKind.Punctuation, ">=", 6, 8),
                (ExpressionTokenKind.Integer, "10", 9, 11),
                (ExpressionTokenKind.Punctuation, "&&", 12, 14),
                (ExpressionTokenKind.Identifier, "name", 15, 19),
                (ExpressionTokenKind.Punctuation, "==", 20, 22),
                (ExpressionTokenKind.String, "\"a\\\"b\"", 23, 29),
                (ExpressionTokenKind.End, "", 29, 29),
            ],
            tokens.Select(t => (t.Kind, t.Text, t.Start, t.End)));
    }

    [Fact]
    public void Tokenize_DecodesAStringLiteralsValue()
    {
        var token = ExpressionTokenizer.Tokenize("\"say \\\"hi\\\"\"")[0];

        Assert.Equal("say \"hi\"", token.Value);
    }

    [Fact]
    public void Tokenize_RejectsAnUnknownCharacter()
    {
        Assert.Throws<ExprParseException>(() => ExpressionTokenizer.Tokenize("global:name @"));
    }

    [Fact]
    public void FindVariableReferences_ReturnsOnlyIdentifiersThatReadAVariable()
    {
        var source = "entry.points + max(a, b) + { name: c }.name + arr.shuffled(\"k\")[0] + (true ? d : 0)";

        var references = new ExpressionParser().FindVariableReferences(source);

        Assert.Equal(["entry", "a", "b", "c", "arr", "d"], references.Select(r => r.Text));
        Assert.All(references, r => Assert.Equal(r.Text, source[r.Start..r.End]));
    }

    [Fact]
    public void FindVariableReferences_ThrowsForAnExpressionTheParserRejects()
    {
        Assert.Throws<ExprParseException>(() => new ExpressionParser().FindVariableReferences("global:nameA"));
    }

    [Fact]
    public void TemplatePlaceholders_FindsOutermostBalancedPairsAndSkipsAnUnclosedBrace()
    {
        var template = "A {x} {icon:s} {y == \"{z}\" ? 1 : 2} {unclosed";

        var placeholders = TemplatePlaceholders.Find(template).ToList();

        Assert.Equal(["x", "icon:s", "y == \"{z}\" ? 1 : 2"], placeholders.Select(p => p.Content));
        Assert.Equal([2, 6, 15], placeholders.Select(p => p.Start));
        Assert.Equal([false, true, false], placeholders.Select(p => p.IsIcon));
        Assert.All(placeholders, p => Assert.Equal(p.Content, template.Substring(p.ContentStart, p.Content.Length)));
    }
}

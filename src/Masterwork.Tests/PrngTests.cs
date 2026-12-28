using Masterwork.Engine;
using Masterwork.Engine.Session;

namespace Masterwork.Tests;

public class PrngTests
{
    [Fact]
    public void SameSeedAndKey_SameValue()
    {
        var a = new SessionPrng(42).RandBetween(1, 1000, "some_key");
        var b = new SessionPrng(42).RandBetween(1, 1000, "some_key");
        Assert.Equal(a, b);
    }

    [Fact]
    public void DifferentKeys_DifferentValues()
    {
        var prng = new SessionPrng(42);
        var a = prng.RandBetween(1, 1_000_000, "key_a");
        var b = prng.RandBetween(1, 1_000_000, "key_b");
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void RandBetween_AlwaysInRange()
    {
        var prng = new SessionPrng(7);
        for (var i = 0; i < 1000; i++)
        {
            var v = prng.RandBetween(6, 10, $"key_{i}");
            Assert.InRange(v, 6, 10);
        }
    }

    [Fact]
    public void Shuffled_ProducesPermutation()
    {
        var prng = new SessionPrng(1);
        var input = new List<StoryValue> { StoryValue.Of("a"), StoryValue.Of("b"), StoryValue.Of("c"), StoryValue.Of("d") };
        var result = prng.Shuffled(input, "shuffle_key");

        Assert.Equal(input.Count, result.Count);
        Assert.Equal(
            input.Select(v => v.AsString()).OrderBy(s => s),
            result.Select(v => v.AsString()).OrderBy(s => s));
    }

    [Fact]
    public void Shuffled_SameSeedSameOrder()
    {
        var input = new List<StoryValue> { StoryValue.Of("a"), StoryValue.Of("b"), StoryValue.Of("c"), StoryValue.Of("d"), StoryValue.Of("e") };

        var a = new SessionPrng(99).Shuffled(input, "k");
        var b = new SessionPrng(99).Shuffled(input, "k");

        Assert.Equal(a.Select(v => v.AsString()), b.Select(v => v.AsString()));
    }

    [Fact]
    public void DrawSource_DecidesTheDrawsItAnswers_AndTheRestStaySeeded()
    {
        var prng = new SessionPrng(42, new FixedDraws { Number = 5, Order = [StoryValue.Of("b"), StoryValue.Of("a")] });

        Assert.Equal(5, prng.RandBetween(1, 1000, "fixed"));
        Assert.Equal(["b", "a"], prng.Shuffled([StoryValue.Of("a"), StoryValue.Of("b")], "fixed").Select(v => v.AsString()));
        Assert.Equal(new SessionPrng(42).RandBetween(1, 1000, "other"), prng.RandBetween(1, 1000, "other"));
    }

    [Fact]
    public void DrawSource_IsToldWhichDrawOfTheKeyItIs_AgainAfterARestore()
    {
        var draws = new FixedDraws { Number = 5 };
        var prng = new SessionPrng(42, draws);
        prng.RandBetween(1, 10, "fixed");
        var before = prng.SnapshotOccurrences();
        prng.RandBetween(1, 10, "fixed");
        prng.RestoreOccurrences(before);
        prng.RandBetween(1, 10, "fixed");

        Assert.Equal([0, 1, 1], draws.Occurrences);
    }

    [Fact]
    public void DrawSource_CantGiveAResultTheDrawCouldnt()
    {
        var low = Assert.Throws<StoryEvalException>(() => new SessionPrng(42, new FixedDraws { Number = 0 }).RandBetween(1, 6, "fixed"));
        Assert.Contains("'fixed'", low.Message);
        Assert.Contains("1 to 6", low.Message);

        var prng = new SessionPrng(42, new FixedDraws { Order = [StoryValue.Of("a"), StoryValue.Of("a")] });
        Assert.Contains("'fixed'", Assert.Throws<StoryEvalException>(() => prng.Shuffled([StoryValue.Of("a"), StoryValue.Of("b")], "fixed")).Message);
    }

    private sealed class FixedDraws : IDrawSource
    {
        public long? Number { get; init; }
        public IReadOnlyList<StoryValue>? Order { get; init; }
        public List<int> Occurrences { get; } = [];

        public long? RandBetween(long min, long max, string seedKey, int occurrence)
        {
            Occurrences.Add(occurrence);
            return seedKey == "fixed" ? Number : null;
        }

        public IReadOnlyList<StoryValue>? Shuffled(IReadOnlyList<StoryValue> items, string seedKey, int occurrence) => Order;
    }
}

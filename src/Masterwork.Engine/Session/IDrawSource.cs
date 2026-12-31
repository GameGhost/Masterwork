namespace Masterwork.Engine.Session;

/// <summary>
/// Decides random draws in place of the seeded ones, such as a passage test's pinned draws.
/// <see cref="SessionPrng"/> asks it at each draw and makes the seeded draw when it gives
/// <see langword="null"/>. A draw is known by its seed key and its occurrence, the number of earlier
/// draws with that key. Rewinding restores that number, so a source that always gives the same answer
/// for the same draw keeps rewind exact. A save doesn't hold the source's answers.
/// </summary>
public interface IDrawSource
{
    /// <summary>The number to draw, from <paramref name="min"/> to <paramref name="max"/>, or <see langword="null"/> for the seeded draw.</summary>
    long? RandBetween(long min, long max, string seedKey, int occurrence);

    /// <summary>The order to put <paramref name="items"/> in, every item once, or <see langword="null"/> for the seeded order.</summary>
    IReadOnlyList<StoryValue>? Shuffled(IReadOnlyList<StoryValue> items, string seedKey, int occurrence);
}

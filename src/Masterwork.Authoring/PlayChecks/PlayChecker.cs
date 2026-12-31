using Masterwork.Authoring.Checks;
using Masterwork.Authoring.PassageTests;
using Masterwork.Authoring.Traces;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.PlayChecks;

/// <summary>How much of each module a play check plays.</summary>
public sealed record PlayCheckOptions
{
    /// <summary>Seeded random walks per locale; walk <c>n</c> uses seed <c>n</c>.</summary>
    public int Walks { get; init; } = 200;

    /// <summary>The most choices one walk makes before it stops.</summary>
    public int MaxSteps { get; init; } = 400;

    /// <summary>Plays only the walk with this seed, and no passage tests, to repeat a failure.</summary>
    public int? Seed { get; init; }
}

/// <summary>What kind of failure a walk ran into.</summary>
public enum PlayFailureKind
{
    /// <summary>The module threw.</summary>
    Exception,

    /// <summary>A screen has no way forward and isn't an ending.</summary>
    DeadEnd,

    /// <summary>The engine logged a warning.</summary>
    Warning,

    /// <summary>The same walk took other passages in another locale.</summary>
    LocalesDiffer,
}

/// <summary>One failure, with the walk that reaches it in the fewest steps.</summary>
/// <param name="Kind">What kind of failure it is.</param>
/// <param name="Passage">The passage it's in.</param>
/// <param name="Found">What was found.</param>
/// <param name="Locales">The locales it was found in.</param>
/// <param name="Walks">How many walks ran into it, counting each locale's.</param>
/// <param name="Locale">The locale <paramref name="Steps"/> were taken in.</param>
/// <param name="Seed">The seed of the walk that took them.</param>
/// <param name="Steps">The steps to it from the start of a new game.</param>
public sealed record PlayFailure(PlayFailureKind Kind, string Passage, string Found, IReadOnlyList<string> Locales, int Walks,
    string Locale, int Seed, IReadOnlyList<string> Steps);

/// <summary>What a play check of one module found.</summary>
/// <param name="Module">The module.</param>
/// <param name="Locales">The locales it was played in.</param>
/// <param name="Tests">What its passage tests found, or <see langword="null"/> when only one walk was asked for.</param>
/// <param name="Walks">The walks played, counting each locale's.</param>
/// <param name="Choices">The choices made across them.</param>
/// <param name="Endings">How many walks reached the end of the game.</param>
/// <param name="Unfinished">The seeds of the walks that made as many choices as they may without an ending or a dead end. They may be going around a loop.</param>
/// <param name="Failures">What the walks ran into, each different failure once, by passage.</param>
/// <param name="Unreached">The passages the module's start can lead to that no walk or test reached.</param>
public sealed record PlayCheckReport(ModuleSource Module, IReadOnlyList<string> Locales, PassageTestReport? Tests, int Walks, int Choices,
    int Endings, IReadOnlyList<int> Unfinished, IReadOnlyList<PlayFailure> Failures, IReadOnlyList<string> Unreached)
{
    /// <summary>Whether nothing failed. Unreached passages don't count.</summary>
    public bool Passed => Failures.Count == 0 && Tests is not { Failures.Count: > 0 };
}

/// <summary>
/// The <b>play check</b>: runs each module's passage tests, then plays it by seeded random walks in every locale it
/// ships, and fails on any exception, engine warning or dead end, and where locales take different passages.
/// Specified in <c>docs/passage-tests.md</c>.
/// </summary>
public static class PlayChecker
{
    /// <param name="modules">The modules.</param>
    /// <param name="assetPacks">The asset packs they depend on. Packs a module doesn't depend on are ignored.</param>
    /// <param name="options">How much to play.</param>
    /// <returns>One report per module, in the order given.</returns>
    /// <exception cref="InvalidDataException">A passage test file isn't valid, or a module depends on an asset pack that isn't among <paramref name="assetPacks"/>.</exception>
    public static IReadOnlyList<PlayCheckReport> Run(IReadOnlyList<ModuleSource> modules, IReadOnlyList<ModuleSource> assetPacks, PlayCheckOptions options)
    {
        var played = modules.Select(m => new Play(m, assetPacks, options)).ToList();
        var walks = played.SelectMany(p => p.Seeds.Select((seed, index) => (Play: p, Seed: seed, Index: index))).ToList();
        Parallel.ForEach(walks, w => w.Play.Walk(w.Index, w.Seed));
        return played.Select(p => p.Report()).ToList();
    }

    /// <summary>One module's play check: its tests are run when it's created, its walks from any thread.</summary>
    private sealed class Play
    {
        private readonly ModuleSource _module;
        private readonly IReadOnlyList<ModuleSource> _assetPacks;
        private readonly PlayCheckOptions _options;
        private readonly IReadOnlyList<(string Locale, LoadedModule Module)> _locales;
        private readonly PassageTestReport? _tests;
        private readonly SeedResult[] _results;

        public Play(ModuleSource module, IReadOnlyList<ModuleSource> assetPacks, PlayCheckOptions options)
        {
            _module = module;
            _assetPacks = assetPacks;
            _options = options;
            var playable = PlayableModule.FromSource(module, assetPacks);
            _locales = playable.Locales.Select(l => (l, playable.Load(l))).ToList();
            _tests = options.Seed is null ? PassageTestRunner.Run(PassageTestFile.ReadAll(module), _locales) : null;
            Seeds = options.Seed is { } seed ? [seed] : Enumerable.Range(1, options.Walks).ToList();
            _results = new SeedResult[Seeds.Count];
        }

        public IReadOnlyList<int> Seeds { get; }

        /// <summary>Plays one seed in every locale, keeping only what the report needs.</summary>
        public void Walk(int index, int seed)
        {
            var walks = _locales.Select(l => (l.Locale, Walk: PlayerWalk.Take(l.Module, seed, _options.MaxSteps))).ToList();
            var found = walks.SelectMany(w => w.Walk.Problems.Select(p => Failure(p, w.Locale, w.Walk)))
                .Concat(walks.Skip(1).Select(w => Difference(walks[0].Locale, walks[0].Walk, w.Walk) is { } p ? Failure(p, w.Locale, w.Walk) : null))
                .OfType<PlayFailure>()
                .ToList();
            _results[index] = new SeedResult(found, walks.Sum(w => w.Walk.Steps.Count), walks.Count(w => w.Walk.End == WalkEnd.GameOver), walks.Any(w => w.Walk.End == WalkEnd.MaxSteps),
                walks.SelectMany(w => w.Walk.Steps.SelectMany(s => s.Entered).Concat(w.Walk.Started)).ToHashSet(StringComparer.Ordinal));
        }

        public PlayCheckReport Report()
        {
            var failures = _results.SelectMany(r => r.Found)
                .GroupBy(f => (f.Kind, f.Passage, f.Found))
                .Select(g => g.MinBy(f => f.Steps.Count)! with
                {
                    Locales = g.Select(f => f.Locale).Distinct().Order(StringComparer.Ordinal).ToList(),
                    Walks = g.DistinctBy(f => (f.Locale, f.Seed)).Count(),
                })
                .OrderBy(f => f.Passage, StringComparer.Ordinal).ThenBy(f => f.Kind).ThenBy(f => f.Found, StringComparer.Ordinal)
                .ToList();
            return new PlayCheckReport(_module, _locales.Select(l => l.Locale).ToList(), _tests, Seeds.Count * _locales.Count,
                _results.Sum(r => r.Choices), _results.Sum(r => r.Endings), Seeds.Where((_, i) => _results[i].IsUnfinished).ToList(), failures, Unreached());
        }

        private List<string> Unreached()
        {
            var reached = _results.SelectMany(r => r.Reached).Concat(_tests is null ? [] : _tests.PassagesReached).ToHashSet(StringComparer.Ordinal);
            var reachable = UnreachablePassageCheck.Reachable(new ModuleCheckContext(_module, _assetPacks));
            return _locales.SelectMany(l => l.Module.Passages.Keys).Distinct(StringComparer.Ordinal)
                .Where(id => !reached.Contains(id) && reachable?.Contains(id) != false)
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        private static PlayFailure Failure(WalkProblem problem, string locale, PlayerWalk walk) =>
            new(problem.Kind, problem.Passage, problem.Found, [locale], 1, locale, walk.Seed, walk.Steps.Take(problem.Steps).Select(s => s.ToString()).ToList());

        // Where a walk first takes other passages than the same walk in the first locale. The step an
        // exception stopped, and what follows a dead end, have nothing to be compared with.
        private static WalkProblem? Difference(string firstLocale, PlayerWalk first, PlayerWalk walk)
        {
            if (!walk.Started.SequenceEqual(first.Started))
            {
                return Parted(walk.Started.FirstOrDefault() ?? "", walk.Started, first.Started, 0);
            }

            for (var i = 0; i < Math.Min(first.Steps.Count, walk.Steps.Count); i++)
            {
                if (!walk.Steps[i].Entered.SequenceEqual(first.Steps[i].Entered))
                {
                    return (i == walk.Steps.Count - 1 && walk.End == WalkEnd.Exception) || (i == first.Steps.Count - 1 && first.End == WalkEnd.Exception)
                        ? null
                        : Parted(walk.Steps[i].From, walk.Steps[i].Entered, first.Steps[i].Entered, i + 1);
                }
            }

            var last = Math.Min(first.Steps.Count, walk.Steps.Count);
            return first.Steps.Count == walk.Steps.Count || HasFailed(first) || HasFailed(walk)
                ? null
                : new WalkProblem(PlayFailureKind.LocalesDiffer, walk.Steps.Count > last ? walk.Steps[last].From : first.Steps[last].From,
                    walk.Steps.Count > last ? $"goes on where {firstLocale} ends" : $"ends where {firstLocale} goes on", last);

            static bool HasFailed(PlayerWalk walk) => walk.End is WalkEnd.DeadEnd or WalkEnd.Exception;

            WalkProblem Parted(string from, IReadOnlyList<string> entered, IReadOnlyList<string> firstEntered, int steps) =>
                new(PlayFailureKind.LocalesDiffer, from, $"goes to {Listed(entered)} where {firstLocale} goes to {Listed(firstEntered)}", steps);

            static string Listed(IReadOnlyList<string> entered) => entered.Count == 0 ? "no other passage" : string.Join(", then ", entered);
        }
    }

    private sealed record SeedResult(IReadOnlyList<PlayFailure> Found, int Choices, int Endings, bool IsUnfinished, IReadOnlySet<string> Reached);
}

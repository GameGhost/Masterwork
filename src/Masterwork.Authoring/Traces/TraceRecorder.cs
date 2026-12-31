using Masterwork.Engine;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>How much of a module a recording plays.</summary>
public sealed record TraceOptions
{
    /// <summary>Seeded random walks per locale; walk <c>n</c> uses seed <c>n</c>.</summary>
    public int Walks { get; init; } = 25;

    /// <summary>The most choices one walk makes before it stops.</summary>
    public int MaxSteps { get; init; } = 400;
}

/// <summary>What a recording covered in one locale.</summary>
/// <param name="Locale">The locale.</param>
/// <param name="Walks">The walks played.</param>
/// <param name="Choices">The choices made across them.</param>
/// <param name="PassagesReached">The passages some walk showed.</param>
/// <param name="Passages">The module's passages, each also rendered alone.</param>
public sealed record LocaleRecording(string Locale, int Walks, int Choices, int PassagesReached, int Passages);

/// <summary>
/// Records a <b>trace</b> of a module: per locale, seeded random walks that take a random choice at
/// each step (filling inputs by a fixed policy), then every passage rendered once from the initial
/// state, so passages no walk reached are still covered. Each step records what the player sees and
/// the variable state.
/// </summary>
public static class TraceRecorder
{
    /// <param name="module">The module to play.</param>
    /// <param name="locales">The locales to record, or <see langword="null"/> for every locale the module ships.</param>
    /// <param name="options">How many walks, and how long.</param>
    /// <param name="trace">Where the trace is written.</param>
    /// <exception cref="ArgumentException">The module doesn't ship one of <paramref name="locales"/>.</exception>
    public static IReadOnlyList<LocaleRecording> Record(PlayableModule module, IReadOnlyList<string>? locales, TraceOptions options, TextWriter trace)
    {
        locales ??= module.Locales;
        if (locales.FirstOrDefault(l => !module.Locales.Contains(l)) is { } missing)
        {
            throw new ArgumentException($"{module.Id} has no {missing}.restext.", nameof(locales));
        }

        TraceFile.Write(trace, new TraceEntry
        {
            Kind = TraceEntry.Header, Version = TraceFile.Version, Module = module.Id, Walks = options.Walks, MaxSteps = options.MaxSteps,
        });

        var recordings = new List<LocaleRecording>();
        foreach (var locale in locales)
        {
            var loaded = module.Load(locale);
            TraceFile.Write(trace, new TraceEntry { Kind = TraceEntry.LocaleStart, Locale = locale });
            var reached = new HashSet<string>(StringComparer.Ordinal);
            var choices = 0;
            for (var seed = 1; seed <= options.Walks; seed++)
            {
                choices += RecordWalk(loaded, seed, options.MaxSteps, trace, reached);
            }

            foreach (var passageId in loaded.Passages.Keys.Order(StringComparer.Ordinal))
            {
                TraceFile.Write(trace, RenderAlone(loaded, passageId, NameTranslation.None));
            }

            recordings.Add(new LocaleRecording(locale, options.Walks, choices, reached.Count, loaded.Passages.Count));
        }

        return recordings;
    }

    /// <summary>The trace entry for <paramref name="passageId"/> rendered alone from the initial state with seed 1, under its recorded ID.</summary>
    internal static TraceEntry RenderAlone(LoadedModule module, string passageId, NameTranslation names)
    {
        try
        {
            var session = new GameSession(module, 1, startPassageIdOverride: passageId);
            return new TraceEntry
            {
                Kind = TraceEntry.Passage,
                PassageId = names.Passage(passageId),
                Output = PlayerView.Output(session.CurrentRender, names),
                State = PlayerView.State(session.Variables, names),
            };
        }
        catch (Exception ex)
        {
            return new TraceEntry { Kind = TraceEntry.Passage, PassageId = names.Passage(passageId), Error = PlayerView.Error(ex, names) };
        }
    }

    // Returns the number of choices made.
    private static int RecordWalk(LoadedModule module, int seed, int maxSteps, TextWriter trace, HashSet<string> reached)
    {
        Playthrough walk;
        try
        {
            walk = new Playthrough(module, seed);
        }
        catch (Exception ex)
        {
            TraceFile.Write(trace, new TraceEntry { Kind = TraceEntry.WalkStart, Seed = seed, Error = PlayerView.Error(ex, NameTranslation.None) });
            return 0;
        }

        TraceFile.Write(trace, new TraceEntry { Kind = TraceEntry.WalkStart, Seed = seed });
        var random = new Random(seed);
        for (var step = 0; ; step++)
        {
            reached.Add(walk.Session.CurrentRender.PassageId);
            TraceFile.Write(trace, new TraceEntry
            {
                Kind = TraceEntry.Step,
                Output = PlayerView.Output(walk.Session.CurrentRender, NameTranslation.None),
                State = PlayerView.State(walk.Session.Variables, NameTranslation.None),
            });

            var choices = walk.Choices();
            if (step == maxSteps || walk.Session.IsGameOverRequested || choices.Count == 0)
            {
                return step;
            }

            var choice = choices[random.Next(choices.Count)];
            var error = walk.Choose(choice);
            TraceFile.Write(trace, new TraceEntry
            {
                Kind = TraceEntry.Choice, Action = choice.Id, Error = error is null ? null : PlayerView.Error(error, NameTranslation.None),
            });
            if (error is not null)
            {
                return step + 1;
            }
        }
    }
}

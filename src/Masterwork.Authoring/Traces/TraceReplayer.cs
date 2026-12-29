using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>What a <see cref="TraceDifference"/> is in.</summary>
public enum TraceAspect
{
    /// <summary>What the player sees.</summary>
    Output,

    /// <summary>The variable state.</summary>
    State,

    /// <summary>The recorded choice, or the error taking it threw.</summary>
    Choice,

    /// <summary>Starting the walk, or the error doing so threw.</summary>
    Start,
}

/// <summary>Where a replay first stopped matching its trace.</summary>
/// <param name="Locale">The locale replayed.</param>
/// <param name="Seed">The walk's seed, or <see langword="null"/> for a passage rendered alone.</param>
/// <param name="Step">The step in the walk (0 is the first passage shown), or <see langword="null"/> for a passage rendered alone.</param>
/// <param name="PassageId">The passage the replay was showing, by its recorded ID.</param>
/// <param name="Aspect">What differs.</param>
/// <param name="Recorded">The trace's text.</param>
/// <param name="Replayed">The replay's text.</param>
public sealed record TraceDifference(
    string Locale, int? Seed, int? Step, string? PassageId, TraceAspect Aspect, string Recorded, string Replayed)
{
    /// <summary>The first line, counted from 1, where the two texts differ.</summary>
    public int Line => FirstDifferingLine().Index + 1;

    /// <summary>The recorded text's first differing line, or empty when it ended first.</summary>
    public string RecordedLine => FirstDifferingLine().Recorded;

    /// <summary>The replayed text's first differing line, or empty when it ended first.</summary>
    public string ReplayedLine => FirstDifferingLine().Replayed;

    /// <summary>
    /// Where the differing line sits in a render, as the properties enclosing it, such as
    /// <c>Actions &gt; - RenderedPopup &gt; Sandbox</c>; empty at the top level.
    /// </summary>
    public string Context
    {
        get
        {
            var lines = Recorded.Split('\n');
            var index = FirstDifferingLine().Index;
            var indent = index < lines.Length ? Indent(lines[index]) : 0;
            var path = new List<string>();
            for (var i = Math.Min(index, lines.Length) - 1; i >= 0 && indent > 0; i--)
            {
                if (Indent(lines[i]) < indent)
                {
                    indent = Indent(lines[i]);
                    if (indent > 0)
                    {
                        var line = lines[i].Trim();
                        path.Add(line.StartsWith("- ", StringComparison.Ordinal) || !line.Contains(": ") ? line : line[..line.IndexOf(": ", StringComparison.Ordinal)]);
                    }
                }
            }

            path.Reverse();
            return string.Join(" > ", path);
        }
    }

    /// <inheritdoc/>
    public override string ToString()
    {
        var where = Seed is null ? $"passage {PassageId} rendered alone" : $"walk {Seed}, step {Step}" + (PassageId is null ? "" : $" ({PassageId})");
        var context = Context;
        return $"{Locale}, {where}: {Aspect.ToString().ToLowerInvariant()} differs at line {Line}" + (context.Length > 0 ? $", in {context}" : "") + ":\n" +
               $"    recorded: {RecordedLine.Trim()}\n" +
               $"    replayed: {ReplayedLine.Trim()}";
    }

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private (int Index, string Recorded, string Replayed) FirstDifferingLine()
    {
        var recorded = Recorded.Split('\n');
        var replayed = Replayed.Split('\n');
        var i = 0;
        while (i < recorded.Length && i < replayed.Length && recorded[i] == replayed[i])
        {
            i++;
        }

        return (i, i < recorded.Length ? recorded[i] : "", i < replayed.Length ? replayed[i] : "");
    }
}

/// <summary>Decides whether a difference was intended, so the replay counts it instead of failing on it.</summary>
public delegate bool ExpectedDifference(TraceDifference difference);

/// <summary>The outcome of a replay.</summary>
/// <param name="Locales">The locales replayed.</param>
/// <param name="Walks">The walks replayed.</param>
/// <param name="StepsCompared">The walk steps whose output and state were compared.</param>
/// <param name="PassagesCompared">The passages rendered alone and compared.</param>
/// <param name="ExpectedDifferences">Differences the caller's <see cref="ExpectedDifference"/> accepted.</param>
/// <param name="Differences">The first unexpected difference in each walk, and each passage rendered alone that differs.</param>
public sealed record ReplayReport(
    IReadOnlyList<string> Locales, int Walks, int StepsCompared, int PassagesCompared, int ExpectedDifferences,
    IReadOnlyList<TraceDifference> Differences)
{
    /// <summary>Whether everything matched, apart from expected differences.</summary>
    public bool Passed => Differences.Count == 0;
}

/// <summary>
/// Replays a trace on a module, usually the same module after a change: each walk takes the
/// recorded choices again, and what the player sees and the variable state must match the trace
/// exactly. Names are printed back through a <see cref="NameTranslation"/>, so a rename compares
/// byte for byte with the recording.
/// </summary>
public static class TraceReplayer
{
    /// <param name="trace">The trace, as <see cref="TraceRecorder.Record"/> wrote it.</param>
    /// <param name="module">The module to replay it on.</param>
    /// <param name="names">Prints the module's names as the recorded ones.</param>
    /// <param name="isExpected">Accepts intended differences; <see langword="null"/> expects none.</param>
    /// <exception cref="InvalidDataException">The trace isn't one, is of another format version, or was recorded for another module.</exception>
    public static ReplayReport Replay(TextReader trace, PlayableModule module, NameTranslation names, ExpectedDifference? isExpected = null)
    {
        var replay = new ReplayRun(module, names, isExpected);
        var first = true;
        foreach (var entry in TraceFile.Read(trace))
        {
            if (first)
            {
                CheckHeader(entry, module);
                first = false;
                continue;
            }

            replay.Apply(entry);
        }

        if (first)
        {
            throw new InvalidDataException("The trace is empty.");
        }

        return replay.Report();
    }

    private static void CheckHeader(TraceEntry header, PlayableModule module)
    {
        if (header.Kind != TraceEntry.Header)
        {
            throw new InvalidDataException("This isn't a trace: it doesn't start with a trace header.");
        }

        if (header.Version != TraceFile.Version)
        {
            throw new InvalidDataException($"The trace is format {header.Version}; this tool reads format {TraceFile.Version}. Record it again.");
        }

        if (header.Module != module.Id)
        {
            throw new InvalidDataException($"The trace was recorded for {header.Module}, not {module.Id}.");
        }
    }

    // A replay in progress: entries arrive in recorded order.
    private sealed class ReplayRun(PlayableModule module, NameTranslation translation, ExpectedDifference? isExpected)
    {
        private NameTranslation _names = NameTranslation.None;
        private readonly List<string> _locales = [];
        private readonly List<TraceDifference> _differences = [];
        private string _locale = "";
        private LoadedModule? _loaded;
        private Playthrough? _walk;
        private int _seed;
        private int _step;
        private bool _walkFailed;
        private int _walks;
        private int _steps;
        private int _passages;
        private int _expected;

        public void Apply(TraceEntry entry)
        {
            switch (entry.Kind)
            {
                case TraceEntry.LocaleStart:
                    StartLocale(entry.Locale ?? throw Malformed(entry));
                    break;
                case TraceEntry.WalkStart when _loaded is not null:
                    StartWalk(entry);
                    break;
                case TraceEntry.Step when _loaded is not null && !_walkFailed && _walk is not null:
                    _steps++;
                    var render = _walk.Session.CurrentRender;
                    _ = Compare(TraceAspect.Output, Recorded(entry.Output, isState: false), PlayerView.Output(render, _names), _names.Passage(render.PassageId)) &&
                        Compare(TraceAspect.State, Recorded(entry.State, isState: true), PlayerView.State(_walk.Session.Variables, _names), _names.Passage(render.PassageId));
                    break;
                case TraceEntry.Choice when _loaded is not null && !_walkFailed && _walk is not null:
                    TakeChoice(entry);
                    break;
                case TraceEntry.Passage when _loaded is not null:
                    if (_names.CurrentPassage(entry.PassageId ?? throw Malformed(entry)) is not { } passageId)
                    {
                        if (_loaded.Passages.Keys.FirstOrDefault(p => _names.Passage(p) == entry.PassageId) is { } kept)
                        {
                            Compare(TraceAspect.Output, "(deleted by a rename map)", $"still in the module as {kept}", entry.PassageId, alone: true);
                        }

                        break;
                    }

                    _passages++;
                    var replayed = TraceRecorder.RenderAlone(_loaded, passageId, _names);
                    _ = Compare(TraceAspect.Output, Text(entry), Text(replayed), entry.PassageId, alone: true) &&
                        Compare(TraceAspect.State, Recorded(entry.State, isState: true), replayed.State ?? "", entry.PassageId, alone: true);
                    break;
                case TraceEntry.LocaleStart or TraceEntry.WalkStart or TraceEntry.Step or TraceEntry.Choice or TraceEntry.Passage:
                    break; // the locale or walk already failed: nothing more to compare in it
                default:
                    throw Malformed(entry);
            }
        }

        public ReplayReport Report() => new(_locales, _walks, _steps, _passages, _expected, _differences);

        private void StartLocale(string locale)
        {
            _locale = locale;
            _locales.Add(locale);
            _walk = null;
            if (!module.Locales.Contains(locale))
            {
                _loaded = null;
                _differences.Add(new TraceDifference(locale, null, null, null, TraceAspect.Start, $"{locale}.restext", "(none)"));
                return;
            }

            _loaded = module.Load(locale);
            _names = translation.For(_loaded);
        }

        private void StartWalk(TraceEntry entry)
        {
            _walks++;
            _seed = entry.Seed ?? throw Malformed(entry);
            _step = 0;
            _walkFailed = false;
            string? error = null;
            try
            {
                _walk = new Playthrough(_loaded!, _seed);
            }
            catch (Exception ex)
            {
                _walk = null;
                error = PlayerView.Error(ex, _names);
            }

            if (Compare(TraceAspect.Start, entry.Error ?? "", error ?? "", null) && _walk is null)
            {
                _walkFailed = true; // failed to start as recorded: nothing more in this walk
            }
        }

        private void TakeChoice(TraceEntry entry)
        {
            var id = entry.Action ?? throw Malformed(entry);
            var passageId = _names.Passage(_walk!.Session.CurrentRender.PassageId);
            var choice = _walk.Choices().FirstOrDefault(c => _names.ActionId(c.Id) == id);
            if (choice is null)
            {
                // Even an expected difference ends the walk here: there's no choice to follow.
                Compare(TraceAspect.Choice, $"choose {id}", $"{id} isn't offered", passageId);
                _walkFailed = true;
                return;
            }

            var error = _walk.Choose(choice);
            _step++;
            var errorText = error is null ? null : PlayerView.Error(error, _names);
            if (Compare(TraceAspect.Choice, entry.Error ?? "", errorText ?? "", passageId) && errorText is not null)
            {
                _walkFailed = true; // threw as recorded: the recording stopped here too
            }
        }

        // Records a difference unless the texts match or the caller expects it. A walk stops being
        // compared at its first unexpected difference, since everything after it differs too.
        private bool Compare(TraceAspect aspect, string recorded, string replayed, string? passageId, bool alone = false)
        {
            if (recorded == replayed)
            {
                return true;
            }

            var difference = new TraceDifference(_locale, alone ? null : _seed, alone ? null : _step, passageId, aspect, recorded, replayed);
            if (isExpected?.Invoke(difference) == true)
            {
                _expected++;
                return true;
            }

            _differences.Add(difference);
            if (!alone)
            {
                _walkFailed = true;
            }

            return false;
        }

        private string Text(TraceEntry passage) => passage.Error is { } error ? "THROWS " + error : Recorded(passage.Output, isState: false);

        private string Recorded(string? text, bool isState) => PlayerView.WithoutDeleted(text ?? "", isState, _names);

        private static InvalidDataException Malformed(TraceEntry entry) => new($"Malformed trace entry of kind '{entry.Kind}'.");
    }
}

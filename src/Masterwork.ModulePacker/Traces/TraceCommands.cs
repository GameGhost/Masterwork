using System.Globalization;
using System.IO.Compression;
using System.Text;
using Masterwork.Authoring.Renames;
using Masterwork.Authoring.Traces;

namespace Masterwork.ModulePacker.Traces;

/// <summary>
/// The <c>record</c> and <c>replay</c> modes: the behaviour check. <c>record</c> writes a trace of a
/// module's playthroughs; <c>replay</c> plays the trace again on the module after a change, through
/// the rename maps that change applied, and fails on any difference.
/// </summary>
public static class TraceCommands
{
    public const int ExitPassed = 0;
    public const int ExitFailed = 1;
    public const int ExitUsage = 2;

    public const string Usage =
        "  Masterwork.ModulePacker record <module-directory> [asset-pack-directory ...] --out <trace> [--locale <locale> ...]\n" +
        "                                 [--walks <n>, default 25] [--max-steps <n>, default 400]\n" +
        "      Records a trace of the module: seeded random walks, then every passage rendered alone, in every locale it\n" +
        "      ships unless --locale names some. Pass the asset packs it depends on. The trace is gzipped JSON Lines.\n" +
        "  Masterwork.ModulePacker replay <trace> <module-directory> [asset-pack-directory ...] [--map <map.yaml|map-directory> ...]\n" +
        "      Replays a trace on the module, printing its names back through the rename maps (in the order applied).\n" +
        "      Exit 0 no differences, 1 differences, 2 bad arguments or unreadable input.";

    /// <summary>Runs <c>record</c>.</summary>
    /// <param name="args">The arguments after the mode word.</param>
    public static int Record(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParse(args, ["--out", "--locale", "--walks", "--max-steps"], stderr, out var positional, out var options))
        {
            return ExitUsage;
        }

        if (positional.Count < 1 || !options.TryGetValue("--out", out var outs) || outs.Count != 1)
        {
            return UsageError(stderr, "record needs a module directory and one --out trace file.");
        }

        var traceOptions = new TraceOptions();
        if (!TryCount(options, "--walks", traceOptions.Walks, stderr, out var walks) ||
            !TryCount(options, "--max-steps", traceOptions.MaxSteps, stderr, out var maxSteps))
        {
            return ExitUsage;
        }

        try
        {
            var module = PlayableModule.FromDirectory(positional[0], positional.Skip(1).ToList());
            var locales = options.GetValueOrDefault("--locale");
            if (locales?.FirstOrDefault(l => !module.Locales.Contains(l)) is { } missing)
            {
                stderr.WriteLine($"{module.Id} has no {missing}.restext; it ships {string.Join(", ", module.Locales)}.");
                return ExitUsage;
            }

            var path = Path.GetFullPath(outs[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            IReadOnlyList<LocaleRecording> recordings;
            using (var trace = new StreamWriter(new GZipStream(File.Create(path), CompressionLevel.Optimal), new UTF8Encoding(false)))
            {
                recordings = TraceRecorder.Record(module, locales, traceOptions with { Walks = walks, MaxSteps = maxSteps }, trace);
            }

            foreach (var r in recordings)
            {
                stdout.WriteLine($"{module.Id} {r.Locale}: {r.Walks} walks, {r.Choices} choices, {r.PassagesReached} of {r.Passages} passages reached; all {r.Passages} rendered alone.");
            }

            stdout.WriteLine($"Wrote {outs[0]}.");
            return ExitPassed;
        }
        catch (Exception ex) when (IsInputError(ex))
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }
    }

    /// <summary>Runs <c>replay</c>.</summary>
    /// <param name="args">The arguments after the mode word.</param>
    public static int Replay(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        if (!TryParse(args, ["--map"], stderr, out var positional, out var options))
        {
            return ExitUsage;
        }

        if (positional.Count < 2)
        {
            return UsageError(stderr, "replay needs a trace and a module directory.");
        }

        ReplayReport report;
        string moduleId;
        try
        {
            var maps = options.GetValueOrDefault("--map", []).SelectMany(RenameMap.LoadAll).ToList();
            if (maps.Select(m => (Map: m, Problems: m.Validate())).FirstOrDefault(m => m.Problems.Count > 0) is { Map: not null } invalid)
            {
                stderr.WriteLine($"{invalid.Map.Source} is rejected, so it can't be read backwards: {string.Join(" ", invalid.Problems)}");
                return ExitUsage;
            }

            var module = PlayableModule.FromDirectory(positional[1], positional.Skip(2).ToList());
            moduleId = module.Id;
            using var trace = new StreamReader(new GZipStream(File.OpenRead(positional[0]), CompressionMode.Decompress), Encoding.UTF8);
            report = TraceReplayer.Replay(trace, module, NameTranslation.BackThrough(maps, module.Id));
        }
        catch (Exception ex) when (IsInputError(ex))
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }

        stdout.WriteLine($"{moduleId} {string.Join(", ", report.Locales)}: {report.Walks} walks, {report.StepsCompared} steps and {report.PassagesCompared} passages compared.");
        if (report.Passed)
        {
            stdout.WriteLine("Replayed with no differences.");
            return ExitPassed;
        }

        stdout.WriteLine($"{report.Differences.Count} differences (the first in each walk, and each passage rendered alone):");
        foreach (var difference in report.Differences)
        {
            stdout.WriteLine($"  {difference.ToString().Replace("\n", "\n  ", StringComparison.Ordinal)}");
        }

        return ExitFailed;
    }

    private static bool IsInputError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or RenameMapFormatException;

    // Options in valueOptions take the next argument as their value and may repeat.
    private static bool TryParse(IReadOnlyList<string> args, string[] valueOptions, TextWriter stderr,
        out List<string> positional, out Dictionary<string, List<string>> options)
    {
        positional = [];
        options = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                positional.Add(args[i]);
                continue;
            }

            if (!valueOptions.Contains(args[i]))
            {
                UsageError(stderr, $"Unknown option {args[i]}.");
                return false;
            }

            if (i + 1 >= args.Count)
            {
                UsageError(stderr, $"{args[i]} needs a value.");
                return false;
            }

            if (!options.TryGetValue(args[i], out var values))
            {
                options[args[i]] = values = [];
            }

            values.Add(args[++i]);
        }

        return true;
    }

    private static bool TryCount(Dictionary<string, List<string>> options, string option, int fallback, TextWriter stderr, out int count)
    {
        count = fallback;
        if (!options.TryGetValue(option, out var values))
        {
            return true;
        }

        if (values.Count == 1 && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out count) && count > 0)
        {
            return true;
        }

        UsageError(stderr, $"{option} takes one positive whole number.");
        return false;
    }

    private static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        stderr.WriteLine("Usage:");
        stderr.WriteLine(Usage);
        return ExitUsage;
    }
}

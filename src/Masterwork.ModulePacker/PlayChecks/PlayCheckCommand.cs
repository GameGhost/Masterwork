using System.Globalization;
using Masterwork.Authoring;
using Masterwork.Authoring.PlayChecks;
using Masterwork.ModuleFormat;

namespace Masterwork.ModulePacker.PlayChecks;

/// <summary>The <c>playcheck</c> mode, which plays modules through by their passage tests and random walks.</summary>
public static class PlayCheckCommand
{
    public const int ExitPassed = 0;
    public const int ExitFailed = 1;
    public const int ExitUsage = 2;

    public const string Usage =
        "  Masterwork.ModulePacker playcheck <directory> [directory ...] [--walks <n>, default 200] [--max-steps <n>, default 400] [--seed <n>]\n" +
        "      Runs each module's passage tests, then random walks in every locale it ships, and lists every exception, engine\n" +
        "      warning, dead end and difference between locales, with the steps to it. Give modules and the asset packs they\n" +
        "      depend on, or a folder that holds them. --seed plays only that walk, to repeat a failure.\n" +
        "      Exit 0 every module passed, 1 something failed, 2 bad arguments or unreadable input.";

    /// <summary>Runs <c>playcheck</c>.</summary>
    /// <param name="args">The arguments after the mode word.</param>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        var directories = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                directories.Add(args[i]);
            }
            else if (args[i] is not ("--walks" or "--max-steps" or "--seed"))
            {
                return UsageError(stderr, $"Unknown option {args[i]}.");
            }
            else if (i + 1 < args.Count && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0 &&
                counts.TryAdd(args[i], count))
            {
                i++;
            }
            else
            {
                return UsageError(stderr, $"{args[i]} takes one positive whole number.");
            }
        }

        if (directories.Count == 0)
        {
            return UsageError(stderr, "playcheck needs a module directory, or a folder of modules.");
        }

        if (counts.ContainsKey("--walks") && counts.ContainsKey("--seed"))
        {
            return UsageError(stderr, "--seed plays one walk, so it can't be used with --walks.");
        }

        var options = new PlayCheckOptions();
        options = options with
        {
            Walks = counts.GetValueOrDefault("--walks", options.Walks),
            MaxSteps = counts.GetValueOrDefault("--max-steps", options.MaxSteps),
            Seed = counts.TryGetValue("--seed", out var seed) ? seed : null,
        };

        IReadOnlyList<PlayCheckReport> reports;
        List<ModuleSource> packs;
        try
        {
            var sources = directories.SelectMany(PackagesIn).Select(ModuleSource.Load).Select(s => (Source: s, Type: TypeOf(s))).ToList();
            packs = sources.Where(s => s.Type == "assets").Select(s => s.Source).ToList();
            var modules = sources.Where(s => s.Type == "module").Select(s => s.Source).ToList();
            if (modules.Count == 0)
            {
                return UsageError(stderr, $"There's no module in {string.Join(", ", directories)}.");
            }

            reports = PlayChecker.Run(modules, packs, options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or MwsParseException)
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }

        foreach (var report in reports)
        {
            Write(report, packs, counts.TryGetValue("--max-steps", out var maxSteps) ? maxSteps : null, stdout);
        }

        return reports.All(r => r.Passed) ? ExitPassed : ExitFailed;
    }

    private static void Write(PlayCheckReport report, IReadOnlyList<ModuleSource> packs, int? maxSteps, TextWriter stdout)
    {
        var locales = string.Join(", ", report.Locales);
        var failed = report.Failures.Count + (report.Tests?.FailedTests ?? 0);
        stdout.WriteLine($"{report.Module.Id}: {(report.Passed ? "played through" : $"{failed} {(failed == 1 ? "failure" : "failures")}")} in {locales}. " +
            (report.Tests is { } tests ? $"{tests.Tests - tests.FailedTests} of {tests.Tests} passage tests passed; " : "") +
            $"{report.Walks} walks made {report.Choices} choices, and {report.Endings} reached an ending.");

        foreach (var failure in report.Tests?.Failures ?? [])
        {
            stdout.WriteLine($"  passage test {failure}");
        }

        foreach (var failure in report.Failures)
        {
            stdout.WriteLine($"  {Describe(failure.Kind)} {failure.Passage}: {failure.Found}");
            stdout.WriteLine($"    In {string.Join(", ", failure.Locales)}, on {failure.Walks} of {report.Walks} walks. The shortest is seed {failure.Seed} in {failure.Locale}, after {failure.Steps.Count} steps:");
            for (var i = 0; i < failure.Steps.Count; i++)
            {
                stdout.WriteLine($"      {i + 1}. {failure.Steps[i]}");
            }

            stdout.WriteLine($"    Repeat: playcheck {string.Join(" ", packs.Prepend(report.Module).Select(s => $"\"{Path.TrimEndingDirectorySeparator(s.Directory)}\""))} --seed {failure.Seed}" +
                (maxSteps is null ? "" : $" --max-steps {maxSteps}"));
        }

        if (report.Unfinished.Count > 0)
        {
            stdout.WriteLine($"  {report.Unfinished.Count} seeds made the most choices allowed without reaching an ending, so check they aren't in a loop: {string.Join(", ", report.Unfinished)}");
        }

        if (report.Tests is not null && report.Unreached.Count > 0)
        {
            stdout.WriteLine($"  {report.Unreached.Count} reachable passages that no walk or test reached: {string.Join(", ", report.Unreached)}");
        }
    }

    private static string Describe(PlayFailureKind kind) => kind switch
    {
        PlayFailureKind.DeadEnd => "dead end at",
        PlayFailureKind.Warning => "engine warning in",
        PlayFailureKind.LocalesDiffer => "locales part at",
        _ => "exception in",
    };

    // The directory itself, or, when it isn't a package, the packages directly in it.
    private static IEnumerable<string> PackagesIn(string directory) => File.Exists(Path.Combine(directory, "manifest.yaml"))
        ? [directory]
        : Directory.EnumerateDirectories(directory).Where(d => File.Exists(Path.Combine(d, "manifest.yaml"))).Order(StringComparer.Ordinal);

    // A manifest without a type is a module's.
    private static string TypeOf(ModuleSource source) => new ManifestParser().Parse(source.Files["manifest.yaml"].Text).ModuleType;

    private static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        stderr.WriteLine("Usage:");
        stderr.WriteLine(Usage);
        return ExitUsage;
    }
}

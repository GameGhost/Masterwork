using Masterwork.Authoring;
using Masterwork.Authoring.PassageTests;
using Masterwork.ModuleFormat;

namespace Masterwork.ModulePacker.PassageTests;

/// <summary>The <c>test</c> mode, which runs a module's passage tests in every locale it ships.</summary>
public static class PassageTestCommand
{
    public const int ExitPassed = 0;
    public const int ExitFailed = 1;
    public const int ExitUsage = 2;

    public const string Usage =
        "  Masterwork.ModulePacker test <module-directory> [asset-pack-directory ...]\n" +
        "      Runs the module's passage tests (*.mwtest.yaml) in every locale it ships, and lists every failure.\n" +
        "      Pass the asset packs it depends on.\n" +
        "      Exit 0 every test passed (or there are none), 1 a test failed, 2 bad arguments or unreadable input.";

    /// <summary>Runs <c>test</c>.</summary>
    /// <param name="args">The arguments after the mode word.</param>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        if (args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal)) is { } option)
        {
            return UsageError(stderr, $"Unknown option {option}.");
        }

        if (args.Count == 0)
        {
            return UsageError(stderr, "test needs a module directory.");
        }

        ModuleSource module;
        PassageTestReport report;
        try
        {
            module = ModuleSource.Load(args[0]);
            report = PassageTestRunner.Run(module, args.Skip(1).Select(ModuleSource.Load).ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or MwsParseException)
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }

        foreach (var failure in report.Failures)
        {
            stdout.WriteLine(failure);
        }

        var failed = report.Failures.DistinctBy(f => (f.File, f.Test)).Count();
        stdout.WriteLine(report.Tests == 0
            ? $"{module.Id}: no passage tests."
            : $"{module.Id}: {report.Tests - failed} of {report.Tests} passage tests passed in {string.Join(", ", report.Locales)}.");
        return failed > 0 ? ExitFailed : ExitPassed;
    }

    private static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        stderr.WriteLine("Usage:");
        stderr.WriteLine(Usage);
        return ExitUsage;
    }
}

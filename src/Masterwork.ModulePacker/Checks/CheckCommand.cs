using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Masterwork.Authoring;
using Masterwork.Authoring.Checks;

namespace Masterwork.ModulePacker.Checks;

/// <summary>
/// The <c>check</c> mode, which runs a module's checks without packing it, and the gate the
/// <c>module</c> and <c>standalone</c> modes pass before they pack.
/// </summary>
public static class CheckCommand
{
    public const int ExitPassed = 0;
    public const int ExitFailed = 1;
    public const int ExitUsage = 2;

    public const string Usage =
        "  Masterwork.ModulePacker check <module-directory> [asset-pack-directory ...] [--json <output.json>|-]\n" +
        "      Runs the module checks its project file (*.mwproj) configures, without packing, and lists every finding.\n" +
        "      Pass the asset packs it depends on. --json - writes JSON to stdout and the list to stderr.\n" +
        "      Exit 0 no errors (warnings allowed), 1 an error, 2 bad arguments or unreadable input.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Runs <c>check</c>.</summary>
    /// <param name="args">The arguments after the mode word.</param>
    /// <param name="checks">The checks to run; by default <see cref="ModuleChecks.All"/>.</param>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, IReadOnlyList<IModuleCheck>? checks = null)
    {
        var directories = new List<string>();
        string? json = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--json" when i + 1 >= args.Count:
                    return UsageError(stderr, "--json needs a value.");
                case "--json":
                    json = args[++i];
                    break;
                case var a when a.StartsWith("--", StringComparison.Ordinal):
                    return UsageError(stderr, $"Unknown option {a}.");
                default:
                    directories.Add(args[i]);
                    break;
            }
        }

        if (directories.Count == 0)
        {
            return UsageError(stderr, "check needs a module directory.");
        }

        ModuleCheckReport report;
        try
        {
            report = Check(directories[0], directories.Skip(1).ToList(), checks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }

        var listOut = json == "-" ? stderr : stdout;
        foreach (var finding in report.Findings)
        {
            listOut.WriteLine($"{Where(finding)}: {SeverityLabel(finding.Severity)} {finding.Check}: {finding.Message}");
        }

        listOut.WriteLine($"{report.ModuleId}: {Count(report.Errors, "error")}, {Count(report.Warnings, "warning")}.");
        if (json == "-")
        {
            stdout.WriteLine(ToJson(report));
        }
        else if (json is not null)
        {
            File.WriteAllText(json, ToJson(report), new UTF8Encoding(false));
        }

        return report.HasErrors ? ExitFailed : ExitPassed;
    }

    /// <summary>
    /// Runs the module's checks before packing: prints each error in full and the warnings as one count
    /// per check, and returns whether packing may go ahead, which only an error stops.
    /// </summary>
    /// <param name="checks">The checks to run; by default <see cref="ModuleChecks.All"/>.</param>
    public static bool PackGate(string moduleDirectory, IReadOnlyList<string> assetPackDirectories, TextWriter stderr, IReadOnlyList<IModuleCheck>? checks = null)
    {
        var report = Check(moduleDirectory, assetPackDirectories, checks);
        foreach (var group in report.Findings.Where(f => f.Severity == CheckSeverity.Warning).GroupBy(f => f.Check).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            stderr.WriteLine($"Warning: {group.Count()} '{group.Key}' finding(s) in {report.ModuleId}; run 'check' to list them.");
        }

        foreach (var error in report.Findings.Where(f => f.Severity == CheckSeverity.Error))
        {
            stderr.WriteLine($"Error: {Where(error)}: {error.Check}: {error.Message}");
        }

        if (report.HasErrors)
        {
            stderr.WriteLine($"Not packed: {report.Errors} module check error(s) in {report.ModuleId}.");
        }

        return !report.HasErrors;
    }

    private static ModuleCheckReport Check(string moduleDirectory, IReadOnlyList<string> assetPackDirectories, IReadOnlyList<IModuleCheck>? checks)
    {
        foreach (var directory in assetPackDirectories.Prepend(moduleDirectory).Where(d => !Directory.Exists(d)))
        {
            throw new DirectoryNotFoundException($"Directory not found: {directory}");
        }

        return ModuleChecker.Run(ModuleSource.Load(moduleDirectory), assetPackDirectories.Select(ModuleSource.Load).ToList(), checks);
    }

    private static string Where(CheckFinding finding) =>
        finding.File.Length == 0 ? "(module)"
        : finding.Line > 0 ? $"{finding.File}:{finding.Line}"
        : finding.File;

    private static string SeverityLabel(CheckSeverity severity) => severity == CheckSeverity.Error ? "error" : "warning";

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private static string ToJson(ModuleCheckReport report) => JsonSerializer.Serialize(new
    {
        module = report.ModuleId,
        passed = !report.HasErrors,
        counts = new { errors = report.Errors, warnings = report.Warnings },
        findings = report.Findings.Select(f => new { check = f.Check, severity = SeverityLabel(f.Severity), file = f.File, line = f.Line, message = f.Message }),
    }, JsonOptions);

    private static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        stderr.WriteLine("Usage:");
        stderr.WriteLine(Usage);
        return ExitUsage;
    }
}

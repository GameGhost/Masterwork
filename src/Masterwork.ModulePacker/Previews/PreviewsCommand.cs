using Masterwork.Authoring;
using Masterwork.Authoring.Names;

namespace Masterwork.ModulePacker.Previews;

/// <summary>
/// The <c>previews</c> mode: regenerates the restext preview comments in modules' passages and layouts, in
/// place. Writes nothing unless every module can be read.
/// </summary>
public static class PreviewsCommand
{
    public const int ExitPassed = 0;
    public const int ExitUsage = 2;

    public const string Usage =
        "  Masterwork.ModulePacker previews <module-directory> [module-directory ...]\n" +
        "      Regenerates the restext preview comments (# ../en-US.restext:12 | \"...\") in each module's passages and\n" +
        "      layouts from its restext, in place. Only those comments change.\n" +
        "      Exit 0 done, 2 bad arguments or unreadable input.";

    /// <param name="args">The arguments after the mode word.</param>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        var option = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal));
        if (args.Count == 0 || option is not null)
        {
            stderr.WriteLine(option is null ? "previews needs a module directory." : $"Unknown option {option}.");
            stderr.WriteLine("Usage:");
            stderr.WriteLine(Usage);
            return ExitUsage;
        }

        try
        {
            var modules = args.Select(ModuleSource.Load).Select(m => (Before: m, After: ModulePreviews.Regenerate(m))).ToList();
            foreach (var (before, after) in modules)
            {
                var written = after.WriteChanges(before).Count;
                stdout.WriteLine($"{before.Id}: {written} file{(written == 1 ? "" : "s")} changed.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }

        return ExitPassed;
    }
}

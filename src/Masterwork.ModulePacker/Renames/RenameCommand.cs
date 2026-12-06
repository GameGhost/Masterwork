using Masterwork.Authoring;
using Masterwork.Authoring.Renames;

namespace Masterwork.ModulePacker.Renames;

/// <summary>
/// The <c>rename</c> mode: applies rename maps to module directories in place, after verifying the
/// result against the modules as they were. Writes nothing unless every map applies and verifies.
/// </summary>
public static class RenameCommand
{
    public const int ExitPassed = 0;
    public const int ExitFailed = 1;
    public const int ExitUsage = 2;

    public const string Usage =
        "  Masterwork.ModulePacker rename <map.yaml|map-directory> <module-directory> [module-directory ...] [--reverse] [--dry-run]\n" +
        "      Applies a rename map, or every *.yaml map in a directory in name order, to the modules in place. Each map\n" +
        "      is checked against the modules first and the result verified against them after: a rejected map or a\n" +
        "      failed check writes nothing. --reverse applies the maps backwards, last first. --dry-run reports only.\n" +
        "      Exit 0 applied (or would apply), 1 rejected or failed verification, 2 bad arguments or unreadable input.";

    /// <param name="args">The arguments after the mode word.</param>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        var reverse = args.Contains("--reverse");
        var dryRun = args.Contains("--dry-run");
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var unknown = args.Where(a => a.StartsWith("--", StringComparison.Ordinal) && a is not ("--reverse" or "--dry-run")).ToList();
        if (positional.Count < 2 || unknown.Count > 0)
        {
            stderr.WriteLine(unknown.Count > 0 ? $"Unknown option {unknown[0]}." : "rename needs a map and at least one module directory.");
            stderr.WriteLine("Usage:");
            stderr.WriteLine(Usage);
            return ExitUsage;
        }

        List<RenameMap> maps;
        List<ModuleSource> originals;
        try
        {
            maps = LoadMaps(positional[0]);
            originals = positional.Skip(1).Select(ModuleSource.Load).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or RenameMapFormatException)
        {
            stderr.WriteLine(ex.Message);
            return ExitUsage;
        }

        if (reverse)
        {
            var invalid = maps.Select(m => (Map: m, Problems: m.Validate())).FirstOrDefault(m => m.Problems.Count > 0);
            if (invalid.Map is not null)
            {
                stdout.WriteLine($"{invalid.Map.Source}: rejected, so it can't be reversed:");
                WriteList(stdout, invalid.Problems);
                stdout.WriteLine("Nothing written.");
                return ExitFailed;
            }

            maps = maps.AsEnumerable().Reverse().Select(m => m.Inverse()).ToList();
        }

        var modules = (IReadOnlyList<ModuleSource>)originals;
        foreach (var map in maps)
        {
            var plan = Renamer.Plan(map, modules);
            if (plan.Rejected)
            {
                stdout.WriteLine($"{map.Source}: rejected:");
                WriteList(stdout, plan.Problems);
                stdout.WriteLine("Nothing written.");
                return ExitFailed;
            }

            stdout.WriteLine($"{map.Source}: {plan.Changes.Count} files, {plan.VariableReferences} variable references, {plan.KeyReferences} key references.");
            var verification = RenameVerifier.Verify(map, modules, plan.Result);
            if (!verification.Passed)
            {
                stdout.WriteLine($"{map.Source}: verification failed:");
                WriteList(stdout, verification.Failures.Select(f => f.ToString()));
                stdout.WriteLine("Nothing written.");
                return ExitFailed;
            }

            stdout.WriteLine($"  Verified: {verification.ValuesCompared} values parse to the same tree, no old name remains, restext references and locale keys hold.");
            if (plan.Unparsed.Count > 0)
            {
                stdout.WriteLine($"  {plan.Unparsed.Count} values couldn't be parsed and were left as they are:");
                WriteList(stdout, plan.Unparsed.Select(u => $"{u.Where}: {u.Error}: {u.Text}"));
            }

            if (plan.CommentMentions.Count > 0)
            {
                stdout.WriteLine($"  {plan.CommentMentions.Count} hand-written comments mention an old variable name; reword them by hand:");
                WriteList(stdout, plan.CommentMentions.Select(c => $"{c.Where}: '{c.Name}': {c.Comment}"));
            }

            modules = plan.Result;
        }

        if (dryRun)
        {
            stdout.WriteLine("Dry run: nothing written.");
            return ExitPassed;
        }

        var written = modules.Zip(originals).Sum(pair => pair.First.WriteChanges(pair.Second).Count);
        stdout.WriteLine($"Wrote {written} files.");
        return ExitPassed;
    }

    private static List<RenameMap> LoadMaps(string path)
    {
        if (Directory.Exists(path))
        {
            return Directory.EnumerateFiles(path, "*.yaml").Order(StringComparer.Ordinal).Select(RenameMap.Load).ToList();
        }

        return File.Exists(path) ? [RenameMap.Load(path)] : throw new FileNotFoundException($"No rename map at {path}.");
    }

    private static void WriteList(TextWriter writer, IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            writer.WriteLine($"    {line}");
        }
    }
}

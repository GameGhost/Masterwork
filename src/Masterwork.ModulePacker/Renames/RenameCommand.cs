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
        "      Applies a rename map, or every *.yaml map in a directory in name order, to the modules in place: names, and\n" +
        "      passages, keys, variables and text maps to delete. Each map is\n" +
        "      checked against the modules first and the result verified against them after: a rejected map or a\n" +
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
            maps = [.. RenameMap.LoadAll(positional[0])];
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

            foreach (var map in maps.Where(m => m.Deletions.Count > 0))
            {
                stdout.WriteLine($"{map.Source}: the {map.Deletions.Count} names it deletes can't be brought back, so they're left out.");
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

            stdout.WriteLine($"{map.Source}: {plan.Changes.Count} files, {plan.VariableReferences} variable references, {plan.KeyReferences} key references" +
                (map.Passages.Count + map.ModulePassages.Count > 0 ? $", {plan.PassageReferences} passage references" : "") +
                (map.Types.Count + map.Fields.Count > 0 ? $", {plan.TypeReferences} type names, {plan.FieldReferences} field names" : "") +
                (map.Values.Count > 0 ? $", {plan.ValueReferences} choice values" : "") +
                (map.TextMaps.Count > 0 ? $", {plan.TextMapReferences} text map references." : "."));
            if (map.Deletions.Count > 0)
            {
                stdout.WriteLine($"  Deleted {plan.DeletedFiles.Count} passage files, {plan.DeletedKeyLines} restext lines" +
                    (plan.DeletedTextMaps > 0 ? $", {plan.DeletedDeclarations} variable declarations and {plan.DeletedTextMaps} text maps." : $" and {plan.DeletedDeclarations} variable declarations."));
                if (plan.NotFound.Count > 0)
                {
                    stdout.WriteLine($"  {plan.NotFound.Count} names to delete aren't in any of these modules; check their spelling:");
                    WriteList(stdout, plan.NotFound.Select(d => $"{(d.Kind == DeletedKind.TextMap ? "text map" : d.Kind.ToString().ToLowerInvariant())} '{d.Name}'" + (d.ModuleId is null ? "" : $" (in {d.ModuleId})")));
                }
            }

            var verification = RenameVerifier.Verify(map, modules, plan.Result);
            if (!verification.Passed)
            {
                stdout.WriteLine($"{map.Source}: verification failed:");
                WriteList(stdout, verification.Failures.Select(f => f.ToString()));
                stdout.WriteLine("Nothing written.");
                return ExitFailed;
            }

            stdout.WriteLine($"  Verified: {verification.ValuesCompared} values parse to the same tree, no old name remains, restext references and locale keys hold.");
            if (plan.PassageWords.Count > 0)
            {
                stdout.WriteLine($"  {plan.PassageWords.Count} texts outside a target equal an old passage ID and were renamed; check that each means the passage:");
                WriteList(stdout, plan.PassageWords.Select(w => $"{w.Where}: '{w.Name}' is now '{w.NewName}'"));
            }

            if (plan.Unparsed.Count > 0)
            {
                stdout.WriteLine($"  {plan.Unparsed.Count} values couldn't be read, or aren't known to be what an old name means, so any old name in them was left:");
                WriteList(stdout, plan.Unparsed.Select(u => $"{u.Where}: {u.Error}: {u.Text}"));
            }

            if (plan.CommentMentions.Count > 0)
            {
                stdout.WriteLine($"  {plan.CommentMentions.Count} hand-written comments and lines of text mention an old name; reword them by hand:");
                WriteList(stdout, plan.CommentMentions.Select(c => $"{c.Where}: '{c.Name}': {c.Comment}"));
            }

            modules = plan.Result;
        }

        if (dryRun)
        {
            stdout.WriteLine("Dry run: nothing written.");
            return ExitPassed;
        }

        var removed = modules.Zip(originals).Sum(pair => pair.Second.Files.Keys.Count(p => !pair.First.Files.ContainsKey(p)));
        var written = modules.Zip(originals).Sum(pair => pair.First.WriteChanges(pair.Second).Count);
        stdout.WriteLine($"Wrote {written} files" + (removed > 0 ? $" and removed {removed} old ones." : "."));
        return ExitPassed;
    }

    private static void WriteList(TextWriter writer, IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            writer.WriteLine($"    {line}");
        }
    }
}

// PROTOTYPE for Masterwork-Modules#102. Throwaway.
// intent-review <before-module> <before-pack> <after-module> <after-pack> [--expect <passage> ...] [--walks n] [--seeds k] [--out report.md]
using Masterwork.Authoring.Prototype102;
using Masterwork.Authoring.Traces;

namespace Masterwork.ModulePacker.Traces;

public static class Prototype102Command
{
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        var positional = new List<string>();
        var expected = new HashSet<string>(StringComparer.Ordinal);
        int walks = 25, seeds = 3;
        string? output = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--expect": expected.Add(args[++i]); break;
                case "--walks": walks = int.Parse(args[++i]); break;
                case "--seeds": seeds = int.Parse(args[++i]); break;
                case "--out": output = args[++i]; break;
                default: positional.Add(args[i]); break;
            }
        }

        var before = PlayableModule.FromDirectory(positional[0], [positional[1]]);
        var after = PlayableModule.FromDirectory(positional[2], [positional[3]]);
        var report = DifferentialReview.Run(before, after, new ReviewOptions(walks, 400, seeds, expected), stderr);
        if (output is null) stdout.Write(report); else File.WriteAllText(output, report);
        return 0;
    }
}

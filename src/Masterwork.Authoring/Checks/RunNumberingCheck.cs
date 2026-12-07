using System.Globalization;
using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Checks;

/// <summary>
/// The <c>run-numbering</c> naming check: each run (the keys <c>&lt;PassageId&gt;_&lt;Role&gt;_&lt;digits&gt;</c>
/// of one passage and role) is numbered with two digits from <c>01</c>, with no gaps or repeats, in the
/// order its passage reads the keys (document order, each key's first reference). Specified in
/// <c>docs/module-project.md</c>.
/// </summary>
public sealed class RunNumberingCheck : IModuleCheck
{
    /// <summary>The check's id.</summary>
    public const string CheckId = "run-numbering";

    /// <inheritdoc/>
    public string Id => CheckId;

    /// <inheritdoc/>
    public CheckSeverity DefaultSeverity => CheckSeverity.Warning;

    /// <inheritdoc/>
    public IEnumerable<CheckIssue> Run(ModuleCheckContext module, YamlMappingNode options)
    {
        var runs = NamingConvention.Keys(module)
            .Where(k => k.IsRunMember)
            .GroupBy(k => (Stem: k.Stem!, Role: k.Parts[0]));
        var issues = new List<CheckIssue>();
        foreach (var run in runs)
        {
            var members = run.Select(k => new Member(k, k.Parts[1], Value(k.Parts[1]))).ToList();
            var name = $"{run.Key.Stem.KeyForm}_{run.Key.Role}";
            CheckNumbers(name, members, issues);
            CheckReadingOrder(name, members, ReadingOrder(module, run.Key.Stem.PassageId), issues);
        }

        return issues;
    }

    private static void CheckNumbers(string run, List<Member> members, List<CheckIssue> issues)
    {
        foreach (var member in members.Where(m => m.Number.Length != 2))
        {
            issues.Add(Issue(member, $"{member.Key.Key} isn't numbered with two digits. A run is numbered {run}_01, {run}_02 and so on."));
        }

        // Stable, so of two keys with the same number the one written first counts as the original.
        var byNumber = members.OrderBy(m => m.Value).ToList();
        if (byNumber[0].Value != 1)
        {
            issues.Add(Issue(byNumber[0], $"The run {run} starts at {Format(byNumber[0].Value)}, not 01."));
        }

        for (var i = 1; i < byNumber.Count; i++)
        {
            var (previous, member) = (byNumber[i - 1], byNumber[i]);
            if (member.Value == previous.Value)
            {
                issues.Add(Issue(member, $"{member.Key.Key} has the same number as {previous.Key.Key}, so the run {run} repeats a number."));
            }
            else if (member.Value > previous.Value + 1)
            {
                var missing = member.Value == previous.Value + 2
                    ? $"{run}_{Format(previous.Value + 1)} is missing"
                    : $"{run}_{Format(previous.Value + 1)} to _{Format(member.Value - 1)} are missing";
                issues.Add(Issue(member, $"{member.Key.Key} follows {previous.Key.Key} in its run, so {missing}. A run has no gaps."));
            }
        }
    }

    private static void CheckReadingOrder(string run, List<Member> members, List<string> readingOrder, List<CheckIssue> issues)
    {
        var byKey = members.ToDictionary(m => m.Key.Key, StringComparer.Ordinal);
        Member? highest = null;
        foreach (var member in readingOrder.Select(byKey.GetValueOrDefault).OfType<Member>())
        {
            if (highest is not null && member.Value < highest.Value)
            {
                issues.Add(Issue(member, $"{member.Key.Key} is read after {highest.Key.Key} but numbered before it. " +
                                         $"The run {run} is numbered in the order its passage reads it."));
            }
            else
            {
                highest = member;
            }
        }
    }

    // The restext keys the passages with this id reference, each once, in document order.
    private static List<string> ReadingOrder(ModuleCheckContext module, string passageId)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var passage in module.Passages.Where(p => p.Id == passageId))
        {
            foreach (var scalar in YamlValues.Walk(passage.Root, FileRole.Passage))
            {
                foreach (Match match in ModuleScanner.RestextReference().Matches(scalar.Node.Value ?? ""))
                {
                    if (seen.Add(match.Groups[1].Value))
                    {
                        keys.Add(match.Groups[1].Value);
                    }
                }
            }
        }

        return keys;
    }

    // A run member always has a stem. When its key form isn't the passage ID, the message names the passage too.
    private static CheckIssue Issue(Member member, string message)
    {
        var stem = member.Key.Stem!;
        var passage = stem.IsPassageId ? "" : $" {stem.KeyForm} is the key form of passage ID {stem.PassageId}.";
        return new(member.Key.File, member.Key.Line, message + passage + NamingConvention.SeeSection("runs"), stem.PassageId);
    }

    private static int Value(string digits) => int.TryParse(digits, out var value) ? value : int.MaxValue;

    private static string Format(int value) => value.ToString("D2", CultureInfo.InvariantCulture);

    private sealed record Member(NamedKey Key, string Number, int Value);
}

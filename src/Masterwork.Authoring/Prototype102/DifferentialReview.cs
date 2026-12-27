// PROTOTYPE for Masterwork-Modules#102 ("How are intent changes reviewed with traces?").
// Throwaway: lives only on the prototype/102-intent-review branch. No tests, minimal error handling.
//
// The idea: instead of replaying recorded choices on the changed module (which stops at the first
// difference and depends on the same choices still being offered), collect the states that walks
// on BOTH modules reach, render every one of them on both modules, and group what differs by
// passage. Each state is re-rendered under a few extra master seeds too, so a draw inside the
// passage takes its other outcomes even when no walk happened to draw them.
using System.Text;
using Masterwork.Engine;
using Masterwork.Engine.Session;
using Masterwork.ModuleFormat;
using Masterwork.Authoring.Traces;

namespace Masterwork.Authoring.Prototype102;

public sealed record ReviewOptions(int Walks = 25, int MaxSteps = 400, int ExtraSeeds = 3, IReadOnlySet<string>? Expected = null);

public static class DifferentialReview
{
    private sealed record Origin(string Locale, string Description, long MasterSeed);

    private sealed record Change(string PassageId, string Aspect, IReadOnlyList<string> Hunks)
    {
        public string Signature => PassageId + "\u0001" + Aspect + "\u0001" + string.Join("\u0002", Hunks);
    }

    public static string Run(PlayableModule before, PlayableModule after, ReviewOptions options, TextWriter progress)
    {
        var changes = new Dictionary<string, (Change Change, List<Origin> Origins)>(StringComparer.Ordinal);
        var stats = new StringBuilder();
        var totalStates = 0;
        var totalRenders = 0;

        foreach (var locale in before.Locales.Intersect(after.Locales))
        {
            var b = before.Load(locale);
            var a = after.Load(locale);
            var states = new Dictionary<string, (SessionSave Save, string Description)>(StringComparer.Ordinal);
            var reached = new HashSet<string>(StringComparer.Ordinal);
            Collect(b, "walk on before", options, states, reached);
            Collect(a, "walk on after", options, states, reached);
            progress.WriteLine($"{locale}: {states.Count} distinct states from walks on both modules");
            totalStates += states.Count;

            foreach (var (_, (save, description)) in states)
            {
                foreach (var seed in Seeds(save.MasterSeed, options.ExtraSeeds))
                {
                    var reseeded = save with { MasterSeed = seed };
                    var rb = Render(b, reseeded);
                    var ra = Render(a, reseeded);
                    totalRenders += 2;
                    Compare(rb, ra, new Origin(locale, description, seed), changes);
                }
            }

            // Every passage alone from the initial state, so passages no walk reached are covered.
            var alone = b.Passages.Keys.Union(a.Passages.Keys).Order(StringComparer.Ordinal).ToList();
            foreach (var passageId in alone)
            {
                foreach (var seed in Seeds(1, options.ExtraSeeds))
                {
                    var rb = RenderAlone(b, passageId, seed);
                    var ra = RenderAlone(a, passageId, seed);
                    totalRenders += 2;
                    Compare(rb, ra, new Origin(locale, $"{passageId} rendered alone", seed), changes);
                }
            }

            stats.AppendLine($"- {locale}: {states.Count} distinct states; {reached.Count} passages reached by walks; {alone.Count} rendered alone; each also under {options.ExtraSeeds} extra master seeds.");
        }

        return Report(changes.Values.ToList(), stats.ToString(), totalStates, totalRenders, options.Expected ?? new HashSet<string>());
    }

    private static IEnumerable<long> Seeds(long original, int extra)
    {
        yield return original;
        for (var i = 1; i <= extra; i++)
        {
            yield return 1_000_000 + i;
        }
    }

    // Seeded random walks, as the recorder takes them; each step's state is kept as a one-snapshot
    // save (plus any active state), keyed so the same state reached twice is compared once.
    private static void Collect(LoadedModule module, string label, ReviewOptions options,
        Dictionary<string, (SessionSave, string)> states, HashSet<string> reached)
    {
        for (var seed = 1; seed <= options.Walks; seed++)
        {
            Playthrough walk;
            try { walk = new Playthrough(module, seed); }
            catch { continue; }

            var random = new Random(seed);
            for (var step = 0; step <= options.MaxSteps; step++)
            {
                var session = walk.Session;
                reached.Add(session.CurrentRender.PassageId);
                var full = session.Serialize();
                var save = new SessionSave(full.MasterSeed, [full.Timeline[full.HistoryIndex]], 0, full.ActiveState);
                states.TryAdd(Key(save), (save, $"{label}, walk {seed}, step {step} ({session.CurrentRender.PassageId})"));

                var choices = walk.Choices();
                if (session.IsGameOverRequested || choices.Count == 0)
                {
                    break;
                }

                if (walk.Choose(choices[random.Next(choices.Count)]) is not null)
                {
                    break;
                }
            }
        }
    }

    private static string Key(SessionSave save)
    {
        var s = save.Timeline[0];
        var sb = new StringBuilder(s.PassageId).Append('|');
        foreach (var (k, v) in s.Variables.OrderBy(p => p.Key, StringComparer.Ordinal)) sb.Append(k).Append('=').Append(v).Append(';');
        sb.Append('|');
        foreach (var (k, v) in s.SeedOccurrences.OrderBy(p => p.Key, StringComparer.Ordinal)) sb.Append(k).Append('=').Append(v).Append(';');
        if (save.ActiveState is { } act)
        {
            sb.Append("|active:").Append(act.PassageId).Append('|');
            foreach (var (k, v) in act.Variables.OrderBy(p => p.Key, StringComparer.Ordinal)) sb.Append(k).Append('=').Append(v).Append(';');
            foreach (var (k, v) in act.SeedOccurrences.OrderBy(p => p.Key, StringComparer.Ordinal)) sb.Append(k).Append('=').Append(v).Append(';');
        }

        return sb.ToString();
    }

    private sealed record Rendered(string PassageId, string Output, string State);

    private static Rendered Render(LoadedModule module, SessionSave save)
    {
        var passageId = save.ActiveState?.PassageId ?? save.Timeline[0].PassageId;
        try
        {
            var session = GameSession.Restore(module, save);
            return new Rendered(session.CurrentRender.PassageId,
                PlayerView.Output(session.CurrentRender, NameTranslation.None),
                PlayerView.State(session.Variables, NameTranslation.None));
        }
        catch (Exception ex)
        {
            return new Rendered(passageId, "THROWS " + PlayerView.Error(ex, NameTranslation.None), "");
        }
    }

    private static Rendered RenderAlone(LoadedModule module, string passageId, long seed)
    {
        try
        {
            var session = new GameSession(module, seed, startPassageIdOverride: passageId);
            return new Rendered(session.CurrentRender.PassageId,
                PlayerView.Output(session.CurrentRender, NameTranslation.None),
                PlayerView.State(session.Variables, NameTranslation.None));
        }
        catch (Exception ex)
        {
            return new Rendered(passageId, "THROWS " + PlayerView.Error(ex, NameTranslation.None), "");
        }
    }

    private static void Compare(Rendered b, Rendered a, Origin origin, Dictionary<string, (Change, List<Origin>)> changes)
    {
        foreach (var (aspect, x, y) in new[] { ("what the player sees", b.Output, a.Output), ("state after the passage", b.State, a.State) })
        {
            if (x == y)
            {
                continue;
            }

            var change = new Change(b.PassageId, aspect, Hunks(x, y));
            if (!changes.TryGetValue(change.Signature, out var entry))
            {
                entry = (change, []);
                changes[change.Signature] = entry;
            }

            entry.Item2.Add(origin);
        }
    }

    // A line diff (LCS) reduced to its changed lines, each pair shown as one word-level edit where
    // a line was replaced, so a long text line reads as "…ever before[-!-]".
    private static List<string> Hunks(string before, string after)
    {
        var x = before.Split('\n');
        var y = after.Split('\n');
        var n = x.Length;
        var m = y.Length;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        for (var j = m - 1; j >= 0; j--)
            lcs[i, j] = x[i] == y[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var hunks = new List<string>();
        var removed = new List<string>();
        var added = new List<string>();
        void Flush()
        {
            var pairs = Math.Min(removed.Count, added.Count);
            for (var k = 0; k < pairs; k++) hunks.Add("~ " + WordDiff(removed[k].Trim(), added[k].Trim()));
            foreach (var r in removed.Skip(pairs)) hunks.Add("- " + r.Trim());
            foreach (var a in added.Skip(pairs)) hunks.Add("+ " + a.Trim());
            removed.Clear();
            added.Clear();
        }

        int p = 0, q = 0;
        while (p < n || q < m)
        {
            if (p < n && q < m && x[p] == y[q]) { Flush(); p++; q++; }
            else if (q < m && (p == n || lcs[p, q + 1] >= lcs[p + 1, q])) { added.Add(y[q]); q++; }
            else { removed.Add(x[p]); p++; }
        }

        Flush();
        return hunks;
    }

    private static string WordDiff(string a, string b)
    {
        var pre = 0;
        while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
        var suf = 0;
        while (suf < a.Length - pre && suf < b.Length - pre && a[a.Length - 1 - suf] == b[b.Length - 1 - suf]) suf++;
        var start = Math.Max(0, pre - 40);
        var lead = (start > 0 ? "…" : "") + a[start..pre];
        var tailEnd = Math.Min(a.Length, a.Length - suf + 40);
        var trail = a[(a.Length - suf)..tailEnd] + (tailEnd < a.Length ? "…" : "");
        var del = a[pre..(a.Length - suf)];
        var ins = b[pre..(b.Length - suf)];
        return lead + (del.Length > 0 ? $"[-{del}-]" : "") + (ins.Length > 0 ? $"{{+{ins}+}}" : "") + trail;
    }

    private static string Report(List<(Change Change, List<Origin> Origins)> changes, string stats, int states, int renders, IReadOnlySet<string> expected)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Intent review (prototype)");
        sb.AppendLine();
        sb.AppendLine($"{states} distinct states, {renders} renders compared.");
        sb.Append(stats);
        sb.AppendLine();

        var byPassage = changes.GroupBy(c => c.Change.PassageId).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        var declared = byPassage.Where(g => expected.Contains(g.Key)).ToList();
        var undeclared = byPassage.Where(g => !expected.Contains(g.Key)).ToList();
        var notSeen = expected.Where(e => byPassage.All(g => g.Key != e)).ToList();

        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.AppendLine($"- Passages declared as changed, and changed: {Names(declared.Select(g => g.Key))}");
        sb.AppendLine($"- **Passages changed but not declared: {Names(undeclared.Select(g => g.Key))}**");
        sb.AppendLine($"- Passages declared but never seen to change: {Names(notSeen)}");
        sb.AppendLine();

        foreach (var (title, groups) in new[] { ("Changed, not declared", undeclared), ("Declared changes", declared) })
        {
            if (groups.Count == 0) continue;
            sb.AppendLine($"## {title}");
            sb.AppendLine();
            foreach (var g in groups)
            {
                sb.AppendLine($"### {g.Key}");
                sb.AppendLine();
                foreach (var (change, origins) in g.OrderByDescending(c => c.Origins.Count))
                {
                    var locales = string.Join(", ", origins.Select(o => o.Locale).Distinct());
                    var ex = origins[0];
                    sb.AppendLine($"**{change.Aspect}** — in {origins.Count} renders ({locales}); e.g. {ex.Description}, master seed {ex.MasterSeed}");
                    sb.AppendLine();
                    sb.AppendLine("```diff");
                    foreach (var h in change.Hunks.Take(12)) sb.AppendLine(h);
                    if (change.Hunks.Count > 12) sb.AppendLine($"… {change.Hunks.Count - 12} more changed lines");
                    sb.AppendLine("```");
                    sb.AppendLine();
                }
            }
        }

        return sb.ToString();
    }

    private static string Names(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }
}

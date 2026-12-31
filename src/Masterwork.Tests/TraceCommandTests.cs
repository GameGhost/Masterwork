using Masterwork.ModulePacker.Renames;
using Masterwork.ModulePacker.Traces;

namespace Masterwork.Tests;

public sealed class TraceCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mw-trace-test-" + Guid.NewGuid().ToString("n"));
    private readonly string _module;
    private readonly string _trace;

    public TraceCommandTests()
    {
        _module = Path.Combine(_root, "traces");
        _trace = Path.Combine(_root, "out", "traces.trace");
        foreach (var file in TraceReplayTests.Fixture().Files.Values)
        {
            Write(_module, file.Path, file.Text);
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void RecordThenReplay_OfARename_PassesWithItsMapAndFailsWithout()
    {
        var record = RunRecord(_module, "--out", _trace, "--walks", "4", "--max-steps", "10");
        Assert.Equal(TraceCommands.ExitPassed, record.Exit);
        Assert.Contains("en-US: 4 walks", record.Out);
        Assert.Contains("fr: 4 walks", record.Out);

        var maps = Path.Combine(_root, "renames");
        Write(maps, "01-rounds.yaml", "variables:\n  round: roundNumber\n");
        Write(maps, "02-towns.yaml", "variables:\n  townname: townName\n");
        Assert.Equal(RenameCommand.ExitPassed, RenameCommand.Run([maps, _module], TextWriter.Null, TextWriter.Null));

        var passed = RunReplay(_trace, _module, "--map", maps);
        Assert.Equal(TraceCommands.ExitPassed, passed.Exit);
        Assert.Contains("no differences", passed.Out);

        var failed = RunReplay(_trace, _module, "--map", Path.Combine(maps, "01-rounds.yaml"));
        Assert.Equal(TraceCommands.ExitFailed, failed.Exit);
        Assert.Contains("replayed: Var: \"townName\"", failed.Out);
    }

    [Fact]
    public void Record_OnlyTheLocalesAsked()
    {
        Assert.Equal(TraceCommands.ExitPassed, RunRecord(_module, "--out", _trace, "--locale", "fr", "--walks", "2").Exit);

        var replay = RunReplay(_trace, _module);

        Assert.Equal(TraceCommands.ExitPassed, replay.Exit);
        Assert.Contains("fr: 2 walks", replay.Out);
        Assert.DoesNotContain("en-US", replay.Out);
    }

    [Fact]
    public void BadArgumentsAndUnreadableInput_ExitWithUsage()
    {
        Assert.Equal(TraceCommands.ExitUsage, RunRecord(_module).Exit);
        Assert.Equal(TraceCommands.ExitUsage, RunRecord(_module, "--out", _trace, "--walks", "none").Exit);
        Assert.Equal(TraceCommands.ExitUsage, RunRecord(_module, "--out", _trace, "--locale", "de").Exit);
        Assert.Equal(TraceCommands.ExitUsage, RunReplay(Path.Combine(_root, "missing.trace"), _module).Exit);

        Assert.Equal(TraceCommands.ExitPassed, RunRecord(_module, "--out", _trace, "--walks", "1").Exit);
        Write(_root, "bad.yaml", "variables:\n  round: same\n  luck: same\n");
        var rejected = RunReplay(_trace, _module, "--map", Path.Combine(_root, "bad.yaml"));
        Assert.Equal(TraceCommands.ExitUsage, rejected.Exit);
        Assert.Contains("bad.yaml is rejected", rejected.Err);

        Write(_module, "manifest.yaml", File.ReadAllText(Path.Combine(_module, "manifest.yaml")).Replace(TraceReplayTests.ModuleId, "test.other"));
        var other = RunReplay(_trace, _module);
        Assert.Equal(TraceCommands.ExitUsage, other.Exit);
        Assert.Contains("recorded for test.traces", other.Err);
    }

    private static void Write(string directory, string path, string text)
    {
        var full = Path.Combine(directory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static (int Exit, string Out, string Err) RunRecord(params string[] args) => Run(TraceCommands.Record, args);

    private static (int Exit, string Out, string Err) RunReplay(params string[] args) => Run(TraceCommands.Replay, args);

    private static (int Exit, string Out, string Err) Run(Func<IReadOnlyList<string>, TextWriter, TextWriter, int> command, string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = command(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }
}

using System.Text;
using Masterwork.ModulePacker.Renames;

namespace Masterwork.Tests;

public sealed class RenameCommandTests : IDisposable
{
    private const string Passage = "passages/a.mws.yaml";
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mw-rename-test-" + Guid.NewGuid().ToString("n"));
    private readonly string _module;

    public RenameCommandTests()
    {
        _module = Path.Combine(_root, "a-time-of-war");
        Directory.CreateDirectory(Path.Combine(_module, "passages"));
        Directory.CreateDirectory(Path.Combine(_module, "assets"));
        Write(_module, "manifest.yaml", "type: 'module'\nid: 'renegade.a_time_of_war'\n");
        Write(_module, "_variables.yaml", "variables:\n  round: 'int'\n  other: 'int'\n", bom: true);
        Write(_module, Passage, "# ../.source/Atow.cs:1\n---\npassage_id: 'A'\nnodes:\n- type: 'assign'\n  var: 'round'\n  expr: 'round + 1'\n", bom: true);
        Write(_module, "en-US.restext", "A_001=Round {round}\n");
        Write(_module, "assets/notes.md", "round A_001\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Run_WritesTheRenameInPlace_KeepingByteOrderMarks()
    {
        var map = Write(_root, "renames/01-round.yaml", "variables:\n  round: roundNumber  # the round being played\n");

        var (exit, output, _) = Run(map, _module);

        Assert.Equal(RenameCommand.ExitPassed, exit);
        Assert.Equal([.. Bom, .. Encoding.UTF8.GetBytes("# ../.source/Atow.cs:1\n---\npassage_id: 'A'\nnodes:\n- type: 'assign'\n  var: 'roundNumber'\n  expr: 'roundNumber + 1'\n")],
            File.ReadAllBytes(Path.Combine(_module, Passage)));
        Assert.Equal("A_001=Round {roundNumber}\n", Read("en-US.restext"));
        Assert.Equal("round A_001\n", Read("assets/notes.md"));
        Assert.Contains("4 variable references", output);
        Assert.Contains("same tree", output);
    }

    [Fact]
    public void Run_AppliesADirectoryOfMapsInNameOrder_AndReverseUndoesThem()
    {
        var renames = Path.Combine(_root, "renames");
        Write(_root, "renames/02-second.yaml", "variables:\n  roundNumber: currentRound\nkeys:\n  A_Title: A_Heading\n");
        Write(_root, "renames/01-first.yaml", "variables:\n  round: roundNumber\nkeys:\n  A_001: A_Title\n");
        var original = Read(Passage);

        Assert.Equal(RenameCommand.ExitPassed, Run(renames, _module).Exit);
        Assert.Contains("var: 'currentRound'", Read(Passage));
        Assert.Equal("A_Heading=Round {currentRound}\n", Read("en-US.restext"));

        Assert.Equal(RenameCommand.ExitPassed, Run(renames, _module, "--reverse").Exit);
        Assert.Equal(original, Read(Passage));
        Assert.Equal("A_001=Round {round}\n", Read("en-US.restext"));
    }

    [Fact]
    public void Run_RejectsAMapWithAReport_AndWritesNothing()
    {
        var map = Write(_root, "bad.yaml", "variables:\n  round: other\n");
        var before = Read(Passage);

        var (exit, output, _) = Run(map, _module);

        Assert.Equal(RenameCommand.ExitFailed, exit);
        Assert.Contains("'round' becomes 'other'", output);
        Assert.Contains("Nothing written", output);
        Assert.Equal(before, Read(Passage));
    }

    [Fact]
    public void Run_DryRunReportsWithoutWriting()
    {
        var map = Write(_root, "map.yaml", "variables:\n  round: roundNumber\n");
        var before = Read(Passage);

        var (exit, output, _) = Run(map, _module, "--dry-run");

        Assert.Equal(RenameCommand.ExitPassed, exit);
        Assert.Contains("3 files", output);
        Assert.Equal(before, Read(Passage));
    }

    [Fact]
    public void Run_MovesAndDeletesFiles_AndReverseBringsBackOnlyTheRenames()
    {
        Write(_module, "passages/b.mws.yaml", "passage_id: 'B'\n");
        Write(_module, "passages/a.md", "A note.\n");
        var map = Write(_root, "map.yaml", "passages:\n  A: a\n  B: ~\n");

        var (exit, output, _) = Run(map, _module);

        Assert.Equal((RenameCommand.ExitPassed, ""), (exit, exit == 0 ? "" : output));
        Assert.Equal(["a.md", "a.mws.yaml"], Directory.GetFiles(Path.Combine(_module, "passages")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.StartsWith("\ufeff# ../.source/Atow.cs:1\n---\npassage_id: 'a'\n", Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_module, "passages/a.mws.yaml"))));
        Assert.Contains("Deleted 1 passage files", output);

        (exit, output, _) = Run(map, _module, "--reverse");
        Assert.Equal(RenameCommand.ExitPassed, exit);
        Assert.Contains("the 1 names it deletes can't be brought back", output);
        Assert.Contains("passage_id: 'A'", File.ReadAllText(Path.Combine(_module, "passages/A.mws.yaml")));
    }

    [Fact]
    public void Run_ReportsTextRenamedOutsideATarget()
    {
        Write(_module, "passages/b.mws.yaml", "passage_id: 'B'\nnodes:\n- type: 'assign'\n  var: 'round'\n  expr: '\"A\"'\n");
        var map = Write(_root, "map.yaml", "passages:\n  A: Hub\n");

        var (_, output, _) = Run(map, _module, "--dry-run");

        Assert.Contains("1 texts outside a target", output);
        Assert.Contains("passages/b.mws.yaml:5: 'A' is now 'Hub'", output);
    }

    [Fact]
    public void Run_RefusesBadArguments()
    {
        Assert.Equal(RenameCommand.ExitUsage, Run(Path.Combine(_root, "missing.yaml"), _module).Exit);
        Assert.Equal(RenameCommand.ExitUsage, Run(Write(_root, "map.yaml", "renames: {}\n")).Exit);
        var map = Write(_root, "good.yaml", "variables:\n  round: roundNumber\n");
        Write(_module, "manifest.yaml", "id: [unclosed\n");
        Assert.Equal(RenameCommand.ExitUsage, Run(map, _module).Exit);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(_module, path));

    private static string Write(string directory, string path, string text, bool bom = false)
    {
        var full = Path.Combine(directory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, [.. bom ? Bom : [], .. Encoding.UTF8.GetBytes(text)]);
        return full;
    }

    private static (int Exit, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = RenameCommand.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }
}

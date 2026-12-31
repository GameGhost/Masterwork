using System.Text.Json;
using Masterwork.Authoring.Checks;
using Masterwork.ModulePacker.Checks;
using static Masterwork.Tests.ModuleCheckerTests;

namespace Masterwork.Tests;

public sealed class CheckCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mw-check-test-" + Guid.NewGuid().ToString("n"));
    private readonly string _module;

    private readonly IModuleCheck[] _checks =
    [
        new FakeCheck("names", CheckSeverity.Warning, _ =>
        [
            new CheckIssue("passages/start.mws.yaml", 6, "Bad name one."),
            new CheckIssue("en-US.restext", 1, "Bad name two."),
        ]),
        new FakeCheck("logic", CheckSeverity.Error, _ => [new CheckIssue("passages/start.mws.yaml", 2, "Bad logic.")]),
    ];

    public CheckCommandTests()
    {
        _module = Path.Combine(_root, "checks");
        foreach (var file in Module().Files.Values)
        {
            Write(file.Path, file.Text);
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Check_ListsEveryFinding_AndFailsOnAnError()
    {
        var (exit, stdout, _) = Run(_checks, _module);

        Assert.Equal(CheckCommand.ExitFailed, exit);
        Assert.Equal(
            [
                "en-US.restext:1: warning names: Bad name two.",
                "passages/start.mws.yaml:2: error logic: Bad logic.",
                "passages/start.mws.yaml:6: warning names: Bad name one.",
                "test.checks: 1 error, 2 warnings.",
            ],
            Lines(stdout));
    }

    [Fact]
    public void Check_PassesWithOnlyWarnings()
    {
        Write("checks.mwproj", "format: 'mwproj/0.1'\nchecks:\n  logic: warning\n");

        var (exit, stdout, _) = Run(_checks, _module);

        Assert.Equal(CheckCommand.ExitPassed, exit);
        Assert.Equal("test.checks: 0 errors, 3 warnings.", Lines(stdout)[^1]);
    }

    [Fact]
    public void Check_JsonToStdout_PutsTheListOnStderr()
    {
        var (exit, stdout, stderr) = Run(_checks, _module, "--json", "-");

        Assert.Equal(CheckCommand.ExitFailed, exit);
        Assert.Contains("passages/start.mws.yaml:2: error logic: Bad logic.", stderr);
        using var json = JsonDocument.Parse(stdout);
        var root = json.RootElement;
        Assert.Equal("test.checks", root.GetProperty("module").GetString());
        Assert.False(root.GetProperty("passed").GetBoolean());
        Assert.Equal(1, root.GetProperty("counts").GetProperty("errors").GetInt32());
        Assert.Equal(2, root.GetProperty("counts").GetProperty("warnings").GetInt32());
        var first = root.GetProperty("findings")[0];
        Assert.Equal(
            ("names", "warning", "en-US.restext", 1, "Bad name two."),
            (first.GetProperty("check").GetString(), first.GetProperty("severity").GetString(), first.GetProperty("file").GetString(),
             first.GetProperty("line").GetInt32(), first.GetProperty("message").GetString()));
    }

    [Fact]
    public void Check_JsonToAFile_KeepsTheListOnStdout()
    {
        var output = Path.Combine(_root, "report.json");

        var (_, stdout, _) = Run(_checks, _module, "--json", output);

        Assert.Contains("test.checks: 1 error, 2 warnings.", stdout);
        using var json = JsonDocument.Parse(File.ReadAllText(output));
        Assert.Equal(3, json.RootElement.GetProperty("findings").GetArrayLength());
    }

    [Fact]
    public void Check_ReadsTheAssetPacksGiven()
    {
        var pack = Path.Combine(_root, "pack");
        Directory.CreateDirectory(pack);
        File.WriteAllText(Path.Combine(pack, "manifest.yaml"), "id: 'test.pack'\n");
        var packs = new FakeCheck("packs", CheckSeverity.Error, m => m.AssetPacks.Select(p => new CheckIssue("", 0, p.Id)));

        var (_, stdout, _) = Run([packs], _module, pack);

        Assert.Contains("(module): error packs: test.pack", stdout);
    }

    [Fact]
    public void BadArgumentsAndUnreadableInput_ExitWithUsage()
    {
        Assert.Equal(CheckCommand.ExitUsage, Run(_checks).Exit);
        Assert.Equal(CheckCommand.ExitUsage, Run(_checks, _module, "--json").Exit);
        Assert.Equal(CheckCommand.ExitUsage, Run(_checks, _module, "--fix").Exit);
        Assert.Equal(CheckCommand.ExitUsage, Run(_checks, Path.Combine(_root, "missing")).Exit);
        Assert.Equal(CheckCommand.ExitUsage, Run(_checks, _root).Exit);
    }

    [Fact]
    public void PackGate_WithOnlyWarnings_Packs_AndCountsThemPerCheck()
    {
        Write("checks.mwproj", "format: 'mwproj/0.1'\nchecks:\n  logic: off\n");
        var stderr = new StringWriter();

        Assert.True(CheckCommand.PackGate(_module, [], stderr, _checks));

        Assert.Equal(["Warning: 2 'names' finding(s) in test.checks; run 'check' to list them."], Lines(stderr.ToString()));
    }

    [Fact]
    public void PackGate_WithAnError_DoesntPack_AndPrintsErrorsInFull()
    {
        var stderr = new StringWriter();

        Assert.False(CheckCommand.PackGate(_module, [], stderr, _checks));

        Assert.Equal(
            [
                "Warning: 2 'names' finding(s) in test.checks; run 'check' to list them.",
                "Error: passages/start.mws.yaml:2: logic: Bad logic.",
                "Not packed: 1 module check error(s) in test.checks.",
            ],
            Lines(stderr.ToString()));
    }

    [Fact]
    public void PackGate_WithTheRealChecks_StopsOnMoreThanOneProjectFile()
    {
        Write("a.mwproj", "format: 'mwproj/0.1'\n");
        Write("b.mwproj", "format: 'mwproj/0.1'\n");
        var stderr = new StringWriter();

        Assert.False(CheckCommand.PackGate(_module, [], stderr));

        Assert.Contains("project-file: The module has 2 project files", stderr.ToString());
    }

    private static (int Exit, string Out, string Err) Run(IReadOnlyList<IModuleCheck> checks, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = CheckCommand.Run(args, stdout, stderr, checks);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    private void Write(string path, string text)
    {
        var full = Path.Combine(_module, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}

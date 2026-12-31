using Masterwork.Authoring;
using Masterwork.Authoring.Checks;
using Masterwork.ModuleFormat;
using Masterwork.ModulePacker.Previews;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

public sealed class RestextPreviewTests : IDisposable
{
    private const string Restext = "# Comment\nHall_Title=The hall\nHall_Narrative=A very long story about the hall and its people\nHall_Click=Say \"yes\"\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"previews-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static IReadOnlyList<CheckFinding> Stale(string nodes, params (string, string)[] files) =>
        TypedModule.Run(new StalePreviewCheck(), nodes, null, [("en-US.restext", Restext), .. files]);

    // Regenerates Start's previews through the command and gives its nodes back.
    private string Regenerated(string nodes, params (string Path, string Text)[] files)
    {
        var module = Module(nodes, null, [("en-US.restext", Restext), .. files]);
        foreach (var file in module.Files.Values)
        {
            var path = Path.Combine(_root, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Text);
        }

        Assert.Equal(0, PreviewsCommand.Run([_root], TextWriter.Null, TextWriter.Null));
        return StartNodes();
    }

    private string StartNodes()
    {
        var text = File.ReadAllText(Path.Combine(_root, "passages/Start.mws.yaml"));
        return text[(text.IndexOf("nodes:", StringComparison.Ordinal) + "nodes:\n".Length)..];
    }

    [Fact]
    public void APreviewWithTheRightLineAndText_IsFine() => Assert.Empty(Stale(
        "- type: 'text'\n  # ../en-US.restext:2 | \"The hall\"\n  value: 'restext://Hall_Title'\n" +
        "- type: 'text'\n  # ../en-US.restext:3 | \"A very long story about t...\"\n  value: 'restext://Hall_Narrative'"));

    [Theory]
    [InlineData("# ../en-US.restext:3 | \"The hall\"")]
    [InlineData("# ../en-US.restext:2 | \"The old hall\"")]
    [InlineData("# ../en-US.overrides.restext | \"The hall\"")]
    public void APreviewWithTheWrongLineOrText_IsReportedWhereItIs(string preview)
    {
        var finding = Assert.Single(Stale($"- type: 'text'\n  {preview}\n  value: 'restext://Hall_Title'"));

        Assert.Equal(("stale-preview", CheckSeverity.Warning, "passages/Start.mws.yaml", 6), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains("# ../en-US.restext:2 | \"The hall\"", finding.Message);
    }

    [Fact]
    public void APreviewAboveSomethingThatIsNotAReference_IsStale() =>
        Assert.Single(Stale("- type: 'text'\n  # ../en-US.restext:2 | \"The hall\"\n  value: 'The hall'"));

    [Fact]
    public void AReferenceWithNoPreview_IsNotStale() => Assert.Empty(Stale("- type: 'text'\n  value: 'restext://Hall_Title'"));

    [Fact]
    public void APreviewFollowsAnOverride_ToTheOverridesFile() => Assert.Contains("../en-US.overrides.restext:1 | \"The great hall\"", Assert.Single(Stale(
        "- type: 'text'\n  # ../en-US.restext:2 | \"The hall\"\n  value: 'restext://Hall_Title'",
        ("en-US.overrides.restext", "Hall_Title=The great hall\n"))).Message);

    [Fact]
    public void TheCommand_RewritesAddsAndRemovesPreviews_AndLeavesOtherComments() => Assert.Equal(
        """
        # A note by hand.
        - type: 'text'
          # ../en-US.restext:2 | "The hall"
          value: 'restext://Hall_Title' # ./Start.mws.yaml
        - type: 'link'
          # ../en-US.restext:4 | "Say \"yes\""
          label: 'restext://Hall_Click'
        - type: 'text'
          value: 'plain'

        """.ReplaceLineEndings("\n"),
        Regenerated("""
        # A note by hand.
        - type: 'text'
          # ../en-US.restext:99 | "Old"
          value: 'restext://Hall_Title' # ./Start.mws.yaml
        - type: 'link'
          label: 'restext://Hall_Click'
        - type: 'text'
          # ../en-US.restext:2 | "The hall"
          value: 'plain'
        """.ReplaceLineEndings("\n")));

    [Fact]
    public void SeveralReferencesOnALine_EachNameTheirKey() => Assert.Equal(
        "- type: 'let'\n  var: 'x'\n" +
        "  # ../en-US.restext:2 | Hall_Title | \"The hall\"\n" +
        "  # ../en-US.restext:4 | Hall_Click | \"Say \\\"yes\\\"\"\n" +
        "  expr: 'round == 1 ? \"restext://Hall_Title\" : \"restext://Hall_Click\"'\n",
        Regenerated("- type: 'let'\n  var: 'x'\n  expr: 'round == 1 ? \"restext://Hall_Title\" : \"restext://Hall_Click\"'"));

    // A line inside a value that spans lines is text, so nothing is put in it or taken out.
    [Fact]
    public void AValueOverSeveralLines_KeepsItsText() => Assert.Equal(
        "- type: 'let'\n  var: 'x'\n" +
        "  # ../en-US.restext:2 | \"The hall\"\n" +
        "  expr: >-\n    round == 1 ? \"\" :\n    # ../en-US.restext:9 | \"text\"\n    \"restext://Hall_Title\"\n" +
        "- type: 'text'\n" +
        "  # ../en-US.restext:4 | \"Say \\\"yes\\\"\"\n" +
        "  value: 'one\n    restext://Hall_Click'\n",
        Regenerated("- type: 'let'\n  var: 'x'\n  expr: >-\n    round == 1 ? \"\" :\n    # ../en-US.restext:9 | \"text\"\n    \"restext://Hall_Title\"\n- type: 'text'\n  value: 'one\n    restext://Hall_Click'"));

    [Fact]
    public void ASecondRun_ChangesNothing_AndNothingIsStaleAfterTheFirst()
    {
        var first = Regenerated("- type: 'text'\n  # ../en-US.restext:99 | \"Old\"\n  value: 'restext://Hall_Title'\n");
        var output = new StringWriter();

        Assert.Equal(0, PreviewsCommand.Run([_root], output, TextWriter.Null));

        Assert.Equal(first, StartNodes());
        Assert.Contains("0 files changed", output.ToString());
        Assert.Empty(ModuleChecker.Run(ModuleSource.Load(_root), [], [new StalePreviewCheck()]).Findings);
    }

    [Fact]
    public void ACrlfFile_StaysOne()
    {
        Regenerated("- type: 'break'", ("passages/Hall.mws.yaml", Passage("Hall", "- type: 'text'\n  value: 'restext://Hall_Title'").Replace("\n", "\r\n")));

        var text = File.ReadAllText(Path.Combine(_root, "passages/Hall.mws.yaml"));
        Assert.Contains("restext:2 | \"The hall\"\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
    }

    [Fact]
    public void AFileThatIsNotYaml_StopsTheCommand_AndNothingIsWritten()
    {
        Regenerated("- type: 'break'");
        var good = Path.Combine(_root, "passages/A.mws.yaml");
        File.WriteAllText(good, Passage("A", "- type: 'text'\n  value: 'restext://Hall_Title'"));
        File.WriteAllText(Path.Combine(_root, "passages/Bad.mws.yaml"), "nodes: [\n");
        var before = File.ReadAllText(good);
        var error = new StringWriter();

        Assert.Equal(PreviewsCommand.ExitUsage, PreviewsCommand.Run([_root], TextWriter.Null, error));

        Assert.Contains("passages/Bad.mws.yaml", error.ToString());
        Assert.Equal(before, File.ReadAllText(good));
    }

    [Fact]
    public void NoModule_IsAUsageError() => Assert.Equal(PreviewsCommand.ExitUsage, PreviewsCommand.Run([], TextWriter.Null, TextWriter.Null));

    // Text at the end of a file with no last line break, and a value nested beside a block value.
    [Theory]
    [InlineData("- type: 'let'\n  var: 'x'\n  expr: |-\n    1\n    # ../en-US.restext:1 | \"text\"")]
    [InlineData("- type: 'let'\n  expr: |\n    1\n    # ../en-US.restext:1 | \"text\"\n\n  # ../en-US.restext:2 | \"The hall\"\n  var: 'restext://Hall_Title'\n")]
    public void ABlockValuesLastLine_IsText(string nodes)
    {
        var regenerated = RestextPreviews.Regenerate(nodes, key => new RestextPreviewEntry("../en-US.restext:2", "The hall"));

        Assert.Equal(nodes, regenerated);
    }

    // YAML ends a line at these characters too; an editor and a restext link count only line feeds.
    [Theory]
    [InlineData('\u2028')]
    [InlineData('\u2029')]
    [InlineData('\u0085')]
    public void AUnicodeLineBreakInAValue_MovesNothing(char separator)
    {
        var nodes = $"- type: 'text'\n  value: 'a{separator}b'\n- type: 'text'\n  # ../en-US.restext:2 | \"The hall\"\n  value: 'restext://Hall_Title'\n- type: 'text'\n  value: 'a{separator}b'";

        Assert.Equal(nodes, RestextPreviews.Regenerate(nodes, _ => new RestextPreviewEntry("../en-US.restext:2", "The hall")));
    }

    [Fact]
    public void AHandWrittenCommentAboutARestextFile_IsKept()
    {
        const string nodes = "# en-US.restext | keep this short\n- type: 'break'\n";

        Assert.Equal(nodes, RestextPreviews.Regenerate(nodes, _ => null));
    }
}

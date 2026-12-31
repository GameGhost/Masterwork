using System.IO.Compression;
using Masterwork.Authoring;
using Masterwork.Authoring.Checks;
using Masterwork.ModuleFormat;
using static Masterwork.Tests.TypedModule;

namespace Masterwork.Tests;

/// <summary>Module notes: markdown kept beside a module's source, left out of its bundle and checked for orphans.</summary>
public sealed class ModuleNoteTests : IDisposable
{
    private const string Break = "- type: 'break'";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mw-notes-test-" + Guid.NewGuid().ToString("n"));
    private readonly string _module;

    public ModuleNoteTests()
    {
        _module = Path.Combine(_root, "module");
        Write(_module, "manifest.yaml", "id: 'test.notes'\ntitle: 'Notes'\nversion: '1.0.0'\n");
        Write(_module, "passages/Hall.mws.yaml", Passage("Hall", Break));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Packing_LeavesOutMarkdownInAnyFolder_ExceptARootLicenceOrNotice()
    {
        WriteNotes(_module);

        Assert.Equal(["LICENCE.md", "LICENSE.md", "NOTICE.md"], Markdown(ModulePackage.WriteToBytes(_module)));
    }

    [Fact]
    public void AnAssetPack_FollowsTheSameConvention()
    {
        WriteNotes(_module);

        Assert.Equal(["LICENCE.md", "LICENSE.md", "NOTICE.md"], Markdown(AssetPackPackage.WriteToBytes(_module)));
    }

    [Fact]
    public void AStandaloneBundle_LeavesOutItsAssetPacksMarkdownToo()
    {
        var pack = Path.Combine(_root, "pack");
        Write(pack, "manifest.yaml", "id: 'test.pack'\n");
        Write(pack, "assets/icons/README.md", "Icons.\n");
        Write(pack, "assets/icons/star.txt", "*");
        Write(pack, "layouts/hub.md", "The hub layout.\n");
        WriteNotes(_module);

        var names = Names(ModulePackage.WriteStandaloneToBytes(_module, [pack]));

        Assert.Equal(["LICENCE.md", "LICENSE.md", "NOTICE.md"], names.Where(n => n.EndsWith(".md", StringComparison.Ordinal)));
        Assert.Contains("assets/icons/star.txt", names);
    }

    [Theory]
    [InlineData("'docs/credits.md'", "docs/credits.md")]
    [InlineData("'docs/*.md'", "docs/credits.md")]
    [InlineData("'docs/**/*.md'", "docs/credits.md", "docs/more/thanks.md")]
    [InlineData("'docs/**'", "docs/credits.md", "docs/more/thanks.md")]
    [InlineData("'doc?/credits.md'", "docs/credits.md")]
    [InlineData("'*.md'", "README.md")]
    [InlineData("'README.md', 'docs/more/thanks.md'", "README.md", "docs/more/thanks.md")]
    [InlineData("'docs'")]
    [InlineData("'credits.md'")]
    [InlineData("'docs/creditsxmd'")]
    public void TheProjectFile_IncludesMarkdownByPathOrPattern(string include, params string[] packed)
    {
        Write(_module, "README.md", "Readme.\n");
        Write(_module, "docs/credits.md", "Credits.\n");
        Write(_module, "docs/more/thanks.md", "Thanks.\n");
        Write(_module, "module.mwproj", $"format: 'mwproj/0.1'\npack:\n  include: [{include}]\n");

        Assert.Equal(packed, Markdown(ModulePackage.WriteToBytes(_module, Project().Packs)));
        Assert.Equal(packed, Markdown(ModulePackage.WriteStandaloneToBytes(_module, [], Project().Packs)));
    }

    [Fact]
    public void AnInclude_NeverPacksSourceOrDesignTimeFiles()
    {
        Write(_module, ".source/_report.md", "Report.\n");
        Write(_module, "docs/.source/draft.md", "Draft.\n");
        Write(_module, ".source/Module.cs", "// Cradle\n");
        Write(_module, "tests/hall.mwtest.yaml", "format: 'mwtest/0.1'\n");
        Write(_module, "notes/x.md", "A note.\n");
        Write(_module, "module.mwproj", "format: 'mwproj/0.1'\npack:\n  include: ['**', '.source/**', '.source/_report.md']\n");

        Assert.Equal(["manifest.yaml", "notes/x.md", "passages/Hall.mws.yaml"], Names(ModulePackage.WriteToBytes(_module, Project().Packs)));
    }

    [Theory]
    [InlineData("pack: 'docs/credits.md'\n", 2, CheckSeverity.Error, "pack: must be a mapping")]
    [InlineData("pack:\n  include: 'docs/credits.md'\n", 3, CheckSeverity.Error, "include: must be a list")]
    [InlineData("pack:\n  include:\n  - ''\n", 4, CheckSeverity.Error, "include: must be a list")]
    [InlineData("pack:\n  exclude: []\n", 3, CheckSeverity.Warning, "unknown field 'exclude'")]
    public void APackSection_ThatCantBeRead_IsAFinding(string pack, int line, CheckSeverity severity, string message)
    {
        var finding = Assert.Single(ModuleChecker.Run(Module(Break, null, ("module.mwproj", "format: 'mwproj/0.1'\n" + pack)), [], []).Findings);

        Assert.Equal((ModuleChecker.ProjectFileCheck, severity, "module.mwproj", line), (finding.Check, finding.Severity, finding.File, finding.Line));
        Assert.Contains(message, finding.Message);
    }

    [Theory]
    [InlineData("passages/Hallway.md")]
    [InlineData("passages/start.md")]
    [InlineData("passages-override/Hallway.md")]
    public void ANoteThatMatchesNoPassage_IsAnOrphan(string path)
    {
        var finding = Assert.Single(Run(new OrphanNoteCheck(), Break, null, (path, "A note.\n")));

        Assert.Equal(("orphan-note", CheckSeverity.Warning, path, 0), (finding.Check, finding.Severity, finding.File, finding.Line));
    }

    [Fact]
    public void ANoteNamedAfterAPassageOrItsFile_IsNotAnOrphan() =>
        Assert.Empty(Run(new OrphanNoteCheck(), Break, null,
            ("passages/Start.md", "By ID.\n"),
            ("passages/00002-Hall.mws.yaml", Passage("Hall", Break)),
            ("passages/00002-Hall.md", "By file.\n"),
            ("passages/Hall.md", "By ID, not file.\n"),
            ("passages-override/Start.mws.yaml", Passage("Start", Break))));

    [Fact]
    public void MarkdownOutsideThePassagesFolder_IsNotAnOrphan() =>
        Assert.Empty(Run(new OrphanNoteCheck(), Break, null, ("README.md", "Readme.\n"), ("notes/doctor.md", "A note.\n"), ("layouts/hub.md", "A note.\n")));

    [Fact]
    public void TheOrphanCheck_ReadsThePassagesFolderTheManifestNames()
    {
        var finding = Assert.Single(Run(new OrphanNoteCheck(), Break, null,
            ("manifest.yaml", "id: 'test.typed'\npassages: 'story'\n"),
            ("story/Hall.mws.yaml", Passage("Hall", Break)),
            ("story/Hall.md", "A note.\n"),
            ("story/Gone.md", "A note.\n"),
            ("passages/Other.md", "Not a passage folder here.\n")));

        Assert.Equal("story/Gone.md", finding.File);
    }

    [Fact]
    public void PassagesAtTheModuleRoot_LeaveItsReadmeAlone()
    {
        var module = new ModuleSource("test.flat",
            [new SourceFile("manifest.yaml", "id: 'test.flat'\n"), new SourceFile("Start.mws.yaml", Passage("Start", Break)), new SourceFile("README.md", "Readme.\n")]);

        Assert.Empty(ModuleChecker.Run(module, [], [new OrphanNoteCheck()]).Findings);
    }

    [Fact]
    public void TheOrphanCheck_IsOneAProjectFileCanName() =>
        Assert.Contains(ModuleChecks.All, c => c.Id == "orphan-note");

    private ProjectFile Project() => ProjectFile.Of(ModuleSource.Load(_module))!;

    private static void WriteNotes(string directory)
    {
        foreach (var path in new[]
        {
            "notes/x.md", "passages/Hall.md", "README.md", "VIEW-REQUIREMENTS.md", "assets/LICENSE.md", "docs/NOTICE.MD",
            "LICENSE.md", "LICENCE.md", "NOTICE.md",
        })
        {
            Write(directory, path, "Text.\n");
        }
    }

    private static List<string> Markdown(byte[] package) => Names(package).Where(n => n.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).ToList();

    private static List<string> Names(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        return archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToList();
    }

    private static void Write(string directory, string path, string text)
    {
        var full = Path.Combine(directory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }
}

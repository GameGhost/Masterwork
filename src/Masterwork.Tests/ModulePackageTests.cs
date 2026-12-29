using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class ModulePackageTests
{
    private static string MakeSourceDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir, "assets", "images"));

        File.WriteAllText(Path.Combine(dir, "manifest.yaml"), """
            id: 'test.module'
            title: 'Test Module'
            version: '1.0.0'
            """);
        File.WriteAllText(Path.Combine(dir, "_variables.yaml"), """
            standard_variables: []
            variables:
              foo:
                type: 'int'
                default: 0
            """);
        File.WriteAllText(Path.Combine(dir, "en-US.restext"), "Greeting=Hello");
        File.WriteAllText(Path.Combine(dir, "es.restext"), "Greeting=Hola");
        File.WriteAllText(Path.Combine(dir, "001-Start.mws.yaml"), """
            format: 'mws/0.3'
            passage_id: 'Start'
            tags:
            - 'Begins-Here'
            layout: 'hub'
            nodes: []
            """);
        File.WriteAllBytes(Path.Combine(dir, "assets", "images", "icon.png"), [1, 2, 3, 4]);

        return dir;
    }

    [Fact]
    public void WriteThenRead_RoundTripsAllContent()
    {
        var dir = MakeSourceDirectory();
        try
        {
            var bytes = ModulePackage.WriteToBytes(dir);
            var contents = ModulePackage.ReadFromBytes(bytes);

            Assert.Contains("id: 'test.module'", contents.ManifestYaml);
            Assert.Contains("foo:", contents.VariablesYaml);
            Assert.Equal("Greeting=Hello", contents.RestextByLocale["en-US"]);
            Assert.Equal("Greeting=Hola", contents.RestextByLocale["es"]);
            Assert.Single(contents.PassageYamls);
            Assert.Contains("passage_id: 'Start'", contents.PassageYamls[0]);
            Assert.True(contents.Assets.ContainsKey("assets/images/icon.png"));
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, contents.Assets["assets/images/icon.png"]);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadFromBytes_PassagesAndOverrideSubfolders_SeparatedCorrectly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(dir, "passages"));
        Directory.CreateDirectory(Path.Combine(dir, "passages-override"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "manifest.yaml"), """
                id: 'test.module'
                title: 'Test Module'
                version: '1.0.0'
                """);
            File.WriteAllText(Path.Combine(dir, "passages", "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'hub'
                nodes: []
                """);
            File.WriteAllText(Path.Combine(dir, "passages-override", "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'hub'
                nodes:
                - type: 'text'
                  value: 'Hand-authored'
                """);

            var bytes = ModulePackage.WriteToBytes(dir);
            var contents = ModulePackage.ReadFromBytes(bytes);

            Assert.Single(contents.PassageYamls);
            Assert.Single(contents.OverridePassageYamls);
            Assert.Contains("nodes: []", contents.PassageYamls[0]);
            Assert.Contains("Hand-authored", contents.OverridePassageYamls[0]);

            var module = new ModuleLoader().LoadFromSources(
                contents.PassageYamls, contents.VariablesYaml, overridePassageYamls: contents.OverridePassageYamls);
            var text = Assert.IsType<TextNode>(module.Passages["Start"].Nodes.Single());
            Assert.Equal("Hand-authored", text.Value);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadFromBytes_LayoutsFolder_RoundTripsAndLoads()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(dir, "layouts"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "manifest.yaml"), """
                id: 'test.module'
                title: 'Test Module'
                version: '1.0.0'
                """);
            File.WriteAllText(Path.Combine(dir, "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'hub_early'
                nodes: []
                """);
            File.WriteAllText(Path.Combine(dir, "layouts", "hub_early.mws.yaml"), """
                format: 'mws/0.4'
                layout_id: 'hub_early'
                header:
                - type: 'text'
                  value: 'Chrome text'
                """);

            var bytes = ModulePackage.WriteToBytes(dir);
            var contents = ModulePackage.ReadFromBytes(bytes);

            Assert.Single(contents.LayoutYamls);
            Assert.Contains("layout_id: 'hub_early'", contents.LayoutYamls[0]);

            var module = new ModuleLoader().LoadFromSources(
                contents.PassageYamls, layoutChromeYamls: contents.LayoutYamls);
            var text = Assert.IsType<TextNode>(module.LayoutChrome["hub_early"].Header.Single());
            Assert.Equal("Chrome text", text.Value);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadContents_LoadIntoModuleLoader_ProducesPlayableModule()
    {
        var dir = MakeSourceDirectory();
        try
        {
            var bytes = ModulePackage.WriteToBytes(dir);
            var contents = ModulePackage.ReadFromBytes(bytes);
            var restext = ModuleLocales.SelectRestext(contents.RestextByLocale, preferredLocale: null);

            var module = new ModuleLoader().LoadFromSources(contents.PassageYamls, contents.VariablesYaml, restext);

            Assert.Equal("Start", module.StartPassageId);
            Assert.True(module.Variables.ContainsKey("foo"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void WriteToBytes_SourceFolderAndReadme_ExcludedFromPackage()
    {
        var dir = MakeSourceDirectory();
        Directory.CreateDirectory(Path.Combine(dir, ".source"));
        try
        {
            File.WriteAllText(Path.Combine(dir, ".source", "Module_Eng_v1.cs"), "// Cradle source");
            File.WriteAllText(Path.Combine(dir, ".source", "en-US.common.restext"), "Common_001=Hello");
            File.WriteAllText(Path.Combine(dir, "README.md"), "# Module readme");
            File.WriteAllText(Path.Combine(dir, "VIEW-REQUIREMENTS.md"), "# View requirements");
            File.WriteAllText(Path.Combine(dir, ModulePackage.RetiredLogicLintAllowlist), "literals: []");
            File.WriteAllText(Path.Combine(dir, "module.mwproj"), "format: 'mwproj/0.1'");
            Directory.CreateDirectory(Path.Combine(dir, "tests"));
            File.WriteAllText(Path.Combine(dir, "tests", "hub.mwtest.yaml"), "format: 'mwtest/0.1'");
            File.WriteAllText(Path.Combine(dir, "module.mwcaptures.yaml"), "format: 'mwcaptures/0.1'");

            var bytes = ModulePackage.WriteToBytes(dir);

            using var stream = new MemoryStream(bytes);
            using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
            Assert.DoesNotContain(archive.Entries, e => e.FullName.StartsWith(".source/", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.Equals("README.md", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.Equals("VIEW-REQUIREMENTS.md", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.Equals(ModulePackage.RetiredLogicLintAllowlist, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.EndsWith(".mwproj", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.EndsWith(ModulePackage.PassageTestExtension, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.EndsWith(ModulePackage.CaptureListExtension, StringComparison.OrdinalIgnoreCase));
            // Confirm the package isn't just empty — other root content still made it in.
            Assert.Contains(archive.Entries, e => e.FullName.Equals("manifest.yaml", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadManifestOnly_ReturnsManifestYamlWithoutTouchingOtherEntries()
    {
        var dir = MakeSourceDirectory();
        try
        {
            var bytes = ModulePackage.WriteToBytes(dir);
            var manifestYaml = ModulePackage.ReadManifestOnly(bytes);

            Assert.NotNull(manifestYaml);
            Assert.Contains("id: 'test.module'", manifestYaml);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadManifestOnly_NoManifest_ReturnsNull()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'hub'
                nodes: []
                """);

            var bytes = ModulePackage.WriteToBytes(dir);

            Assert.Null(ModulePackage.ReadManifestOnly(bytes));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ExtractEntriesAsync_StreamsEveryEntryClassifiedTheSameAsReadFromBytes()
    {
        var dir = MakeSourceDirectory();
        try
        {
            var bytes = ModulePackage.WriteToBytes(dir);
            var expected = ModulePackage.ReadFromBytes(bytes);

            var entries = new List<ModulePackageEntry>();
            var progress = new RecordingProgress<(int Done, int Total)>();

            await ModulePackage.ExtractEntriesAsync(bytes, entry =>
            {
                entries.Add(entry);
                return ValueTask.CompletedTask;
            }, progress);

            var manifestEntry = Assert.Single(entries, e => e.Kind == ModulePackageEntryKind.Manifest);
            Assert.Equal(expected.ManifestYaml, System.Text.Encoding.UTF8.GetString(manifestEntry.Bytes));

            var restextEntries = entries.Where(e => e.Kind == ModulePackageEntryKind.Restext).ToList();
            Assert.Equal(expected.RestextByLocale.Count, restextEntries.Count);
            foreach (var entry in restextEntries)
            {
                Assert.Equal(expected.RestextByLocale[entry.Locale!], System.Text.Encoding.UTF8.GetString(entry.Bytes));
            }

            var assetEntry = Assert.Single(entries, e => e.Kind == ModulePackageEntryKind.Asset);
            Assert.Equal("assets/images/icon.png", assetEntry.Path);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, assetEntry.Bytes);

            // Progress is reported at least once at the start (0 done) and once at the end (all done),
            // and the reported total matches how many entries the zip actually contains.
            Assert.NotEmpty(progress.Reports);
            Assert.Equal(0, progress.Reports[0].Done);
            var finalReport = progress.Reports[^1];
            Assert.Equal(finalReport.Total, finalReport.Done);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadFromBytes_VariablesFolder_RoundTripsAndMerges()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(dir, "variables"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "manifest.yaml"), """
                id: 'test.module'
                title: 'Test Module'
                version: '1.0.0'
                """);
            File.WriteAllText(Path.Combine(dir, "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'narration'
                nodes: []
                """);
            File.WriteAllText(Path.Combine(dir, "variables", "scoring.yaml"), """
                variables:
                  mwA: bool
                """);

            var bytes = ModulePackage.WriteToBytes(dir);
            var contents = ModulePackage.ReadFromBytes(bytes);

            Assert.Single(contents.AdditionalVariableYamls);
            Assert.Contains("mwA: bool", contents.AdditionalVariableYamls[0]);

            var module = new ModuleLoader().LoadFromSources(
                contents.PassageYamls, additionalVariableYamls: contents.AdditionalVariableYamls);
            Assert.Equal(VarKind.Boolean, module.Variables["mwA"].VarType);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string MakeAssetPackDirectory(string id = "test.assets")
    {
        var dir = Path.Combine(Path.GetTempPath(), "mw-assetpack-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(dir, "layouts"));
        Directory.CreateDirectory(Path.Combine(dir, "assets", "images"));

        File.WriteAllText(Path.Combine(dir, "manifest.yaml"), $"""
            id: '{id}'
            title: 'Test Assets'
            version: '0.1.0'
            """);
        File.WriteAllText(Path.Combine(dir, "_variables.yaml"), """
            variables:
              sharedVar:
                type: 'bool'
                default: false
            """);
        File.WriteAllText(Path.Combine(dir, "layouts", "note.mws.yaml"), """
            format: 'mws/0.6'
            layout_id: 'note'
            """);
        File.WriteAllBytes(Path.Combine(dir, "assets", "images", "shared.png"), [9, 9, 9]);

        return dir;
    }

    [Fact]
    public void WriteStandaloneToBytes_MergesAssetPackContentAndBlanksDependencies()
    {
        var moduleDir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(moduleDir, "passages"));
        var assetPackDir = MakeAssetPackDirectory();
        try
        {
            File.WriteAllText(Path.Combine(moduleDir, "manifest.yaml"), """
                id: 'test.module'
                title: 'Test Module'
                version: '1.0.0'
                # A comment right above dependencies, like the real modules have.
                dependencies:
                - id: 'test.assets'
                  version: '0.1.0'
                """);
            File.WriteAllText(Path.Combine(moduleDir, "passages", "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'note'
                nodes: []
                """);

            var bytes = ModulePackage.WriteStandaloneToBytes(moduleDir, [assetPackDir]);
            var contents = ModulePackage.ReadFromBytes(bytes);

            Assert.DoesNotContain("dependencies:\n-", contents.ManifestYaml);
            Assert.Contains("dependencies: []", contents.ManifestYaml);
            Assert.Contains("id: 'test.module'", contents.ManifestYaml);

            Assert.Single(contents.LayoutYamls);
            Assert.Contains("layout_id: 'note'", contents.LayoutYamls[0]);
            Assert.True(contents.Assets.ContainsKey("assets/images/shared.png"));

            Assert.Single(contents.AdditionalVariableYamls);
            Assert.Contains("sharedVar:", contents.AdditionalVariableYamls[0]);

            var module = new ModuleLoader().LoadFromSources(
                contents.PassageYamls, layoutChromeYamls: contents.LayoutYamls,
                additionalVariableYamls: contents.AdditionalVariableYamls);
            Assert.True(module.LayoutChrome.ContainsKey("note"));
            Assert.True(module.Variables.ContainsKey("sharedVar"));
        }
        finally
        {
            Directory.Delete(moduleDir, recursive: true);
            Directory.Delete(assetPackDir, recursive: true);
        }
    }

    [Fact]
    public void WriteStandaloneToBytes_ModuleOwnFileWinsOnPathCollision()
    {
        var moduleDir = Path.Combine(Path.GetTempPath(), "mw-package-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(moduleDir, "passages"));
        Directory.CreateDirectory(Path.Combine(moduleDir, "layouts"));
        var assetPackDir = MakeAssetPackDirectory();
        try
        {
            File.WriteAllText(Path.Combine(moduleDir, "manifest.yaml"), """
                id: 'test.module'
                title: 'Test Module'
                version: '1.0.0'
                dependencies: []
                """);
            File.WriteAllText(Path.Combine(moduleDir, "passages", "001-Start.mws.yaml"), """
                format: 'mws/0.3'
                passage_id: 'Start'
                tags:
                - 'Begins-Here'
                layout: 'note'
                nodes: []
                """);
            File.WriteAllText(Path.Combine(moduleDir, "layouts", "note.mws.yaml"), """
                format: 'mws/0.6'
                layout_id: 'note'
                header:
                - type: 'text'
                  value: 'Module-owned override'
                """);

            var bytes = ModulePackage.WriteStandaloneToBytes(moduleDir, [assetPackDir]);
            var contents = ModulePackage.ReadFromBytes(bytes);

            var layoutYaml = Assert.Single(contents.LayoutYamls);
            Assert.Contains("Module-owned override", layoutYaml);
        }
        finally
        {
            Directory.Delete(moduleDir, recursive: true);
            Directory.Delete(assetPackDir, recursive: true);
        }
    }
}

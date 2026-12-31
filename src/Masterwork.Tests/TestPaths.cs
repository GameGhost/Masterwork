namespace Masterwork.Tests;

/// <summary>Locations in the source tree, for tests that read the repo's own files.</summary>
internal static class TestPaths
{
    /// <summary>The <c>src</c> directory: the one holding <c>Masterwork.slnx</c>, above the test output.</summary>
    public static string SrcDirectory { get; } = FindSrcDirectory();

    private static string FindSrcDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Masterwork.slnx")))
            {
                return directory.FullName;
            }
        }
        throw new InvalidOperationException("Masterwork.slnx not found above the test output directory.");
    }
}

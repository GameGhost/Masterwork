using System.Xml.Linq;

namespace Masterwork.Tests;

public class AppStringsTests
{
    private static readonly string ResourcesDirectory = Path.Combine(FindSrcDirectory(), "Masterwork.App.Shared", "Resources");

    [Fact]
    public void EveryKey_HasAFrenchEntry()
    {
        var english = Keys("AppStrings.resx");
        var french = Keys("AppStrings.fr-CA.resx");

        Assert.Empty(english.Except(french));
        Assert.Empty(french.Except(english));
    }

    private static IReadOnlySet<string> Keys(string fileName) =>
        XDocument.Load(Path.Combine(ResourcesDirectory, fileName)).Root!
            .Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet(StringComparer.Ordinal);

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

using Masterwork.App.Shared.Services;

namespace Masterwork.Tests;

public class SaveNamePromptTests
{
    [Fact]
    public void ThePrompt_StartsEmpty()
    {
        Assert.Equal("", new SaveNamePrompt().Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void LeavingThePromptBlank_SavesWithoutAName(string text)
    {
        Assert.Null(new SaveNamePrompt { Text = text }.Name);
    }

    [Fact]
    public void ATypedName_IsSavedWithoutSurroundingSpaces()
    {
        Assert.Equal("Before the flood", new SaveNamePrompt { Text = "  Before the flood " }.Name);
    }
}

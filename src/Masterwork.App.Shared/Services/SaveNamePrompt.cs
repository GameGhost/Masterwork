namespace Masterwork.App.Shared.Services;

/// <summary>
/// The "Save and Quit" name prompt. It starts empty, with no name suggested, and a name is optional:
/// a save left unnamed is headed by its date (<see cref="SaveHeading"/>).
/// </summary>
public sealed class SaveNamePrompt
{
    /// <summary>What the player has typed.</summary>
    public string Text { get; set; } = "";

    /// <summary>The name to save with, or <see langword="null"/> when the prompt was left blank.</summary>
    public string? Name => string.IsNullOrWhiteSpace(Text) ? null : Text.Trim();
}

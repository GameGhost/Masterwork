namespace Masterwork.Authoring.Renames;

/// <summary>What a <see cref="DeletedName"/> names.</summary>
public enum DeletedKind
{
    /// <summary>A passage, deleted with its file.</summary>
    Passage,

    /// <summary>A restext key, deleted from every locale.</summary>
    Key,

    /// <summary>A variable, whose declaration is deleted.</summary>
    Variable,

    /// <summary>A text map, whose declaration is deleted.</summary>
    TextMap,
}

/// <summary>A rename map entry with no new name (<c>Old: ~</c>): what it names is deleted.</summary>
/// <param name="ModuleId">The only module it's deleted from, or null for every module.</param>
public sealed record DeletedName(DeletedKind Kind, string Name, string? ModuleId);

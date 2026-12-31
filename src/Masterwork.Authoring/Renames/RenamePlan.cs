namespace Masterwork.Authoring.Renames;

/// <summary>A replacement of <paramref name="Length"/> characters at <paramref name="Start"/> in a file's text.</summary>
public sealed record TextEdit(int Start, int Length, string Replacement);

/// <summary>A place in a module's source.</summary>
/// <param name="Line">The 1-based line.</param>
public sealed record SourceLocation(string ModuleId, string Path, int Line)
{
    /// <inheritdoc/>
    public override string ToString() => $"{ModuleId}: {Path}:{Line}";
}

/// <summary>The edits a rename makes to one file, and the file's text after them.</summary>
public sealed record FileChange(string ModuleId, string Path, IReadOnlyList<TextEdit> Edits, string NewText)
{
    /// <summary>Where the file is after the rename: a passage's file, and the note beside it, are named after its ID.</summary>
    public string NewPath { get; init; } = Path;
}

/// <summary>A file the map deletes, with the passage in it.</summary>
public sealed record DeletedFile(string ModuleId, string Path);

/// <summary>A value that may hold a name to change but was left as it was: it couldn't be parsed or located, it reads a field of a value whose type isn't known, or it equals a choice's old value but isn't known to be one.</summary>
public sealed record UnparsedValue(SourceLocation Where, string Text, string Error);

/// <summary>A hand-written comment, or a line of a text file, that mentions an old name and is left for a person to reword.</summary>
public sealed record CommentMention(SourceLocation Where, string Name, string Comment);

/// <summary>
/// Text outside a target that equals a renamed passage's old ID and was renamed with it, such as a string literal in
/// an expression or a <c>match:</c> pattern. It may not mean the passage, so a person should look at it.
/// </summary>
public sealed record PassageWord(SourceLocation Where, string Name, string NewName);

/// <summary>
/// What applying a <see cref="RenameMap"/> to a set of modules would do, worked out by
/// <see cref="Renamer.Plan"/> without writing anything. A rejected plan changes nothing.
/// </summary>
public sealed class RenamePlan
{
    internal RenamePlan(IReadOnlyList<string> problems, IReadOnlyList<ModuleSource> result, IReadOnlyList<UnparsedValue> unparsed)
    {
        Problems = problems;
        Result = result;
        Unparsed = unparsed;
    }

    /// <summary>Why the map was rejected; empty when it wasn't.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>Whether the map was rejected, in which case nothing changes.</summary>
    public bool Rejected => Problems.Count > 0;

    /// <summary>The files the rename changes or moves, with their edits.</summary>
    public IReadOnlyList<FileChange> Changes { get; init; } = [];

    /// <summary>The files of the passages the map deletes.</summary>
    public IReadOnlyList<DeletedFile> DeletedFiles { get; init; } = [];

    /// <summary>The modules as they'd be after the rename (unchanged when rejected).</summary>
    public IReadOnlyList<ModuleSource> Result { get; }

    /// <summary>Values that may hold a name to change but weren't edited.</summary>
    public IReadOnlyList<UnparsedValue> Unparsed { get; }

    /// <summary>Hand-written comments and lines of text files that mention an old name, which aren't rewritten.</summary>
    public IReadOnlyList<CommentMention> CommentMentions { get; init; } = [];

    /// <summary>Text outside a target that was renamed because it equals an old passage ID.</summary>
    public IReadOnlyList<PassageWord> PassageWords { get; init; } = [];

    /// <summary>How many variable names were replaced.</summary>
    public int VariableReferences { get; init; }

    /// <summary>How many restext keys were replaced.</summary>
    public int KeyReferences { get; init; }

    /// <summary>How many type names were replaced.</summary>
    public int TypeReferences { get; init; }

    /// <summary>How many field names were replaced, generated previews' aside.</summary>
    public int FieldReferences { get; init; }

    /// <summary>How many choice values were replaced, generated previews' aside.</summary>
    public int ValueReferences { get; init; }

    /// <summary>How many text map names were replaced.</summary>
    public int TextMapReferences { get; init; }

    /// <summary>How many passage IDs were replaced, each passage's own included.</summary>
    public int PassageReferences { get; init; }

    /// <summary>How many restext lines were deleted, in every locale.</summary>
    public int DeletedKeyLines { get; init; }

    /// <summary>How many variable declarations were deleted.</summary>
    public int DeletedDeclarations { get; init; }

    /// <summary>How many text map declarations were deleted.</summary>
    public int DeletedTextMaps { get; init; }

    /// <summary>The names to delete that no module has, which may be misspelled.</summary>
    public IReadOnlyList<DeletedName> NotFound { get; init; } = [];
}

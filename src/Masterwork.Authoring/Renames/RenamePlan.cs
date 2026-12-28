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
public sealed record FileChange(string ModuleId, string Path, IReadOnlyList<TextEdit> Edits, string NewText);

/// <summary>A value that may hold a name to change but was left as it is: it couldn't be parsed or located, or it reads a field of a value whose type isn't known.</summary>
public sealed record UnparsedValue(SourceLocation Where, string Text, string Error);

/// <summary>A hand-written comment that mentions an old variable name, left for a person to reword.</summary>
public sealed record CommentMention(SourceLocation Where, string Name, string Comment);

/// <summary>
/// What applying a <see cref="RenameMap"/> to a set of modules would do, worked out by
/// <see cref="Renamer.Plan"/> without writing anything. A rejected plan changes nothing.
/// </summary>
public sealed class RenamePlan
{
    internal RenamePlan(
        IReadOnlyList<string> problems,
        IReadOnlyList<FileChange> changes,
        IReadOnlyList<ModuleSource> result,
        IReadOnlyList<UnparsedValue> unparsed,
        IReadOnlyList<CommentMention> commentMentions,
        int variableReferences,
        int keyReferences,
        int typeReferences,
        int fieldReferences)
    {
        Problems = problems;
        Changes = changes;
        Result = result;
        Unparsed = unparsed;
        CommentMentions = commentMentions;
        VariableReferences = variableReferences;
        KeyReferences = keyReferences;
        TypeReferences = typeReferences;
        FieldReferences = fieldReferences;
    }

    /// <summary>Why the map was rejected; empty when it wasn't.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>Whether the map was rejected, in which case nothing changes.</summary>
    public bool Rejected => Problems.Count > 0;

    /// <summary>The files the rename changes, with their edits.</summary>
    public IReadOnlyList<FileChange> Changes { get; }

    /// <summary>The modules as they'd be after the rename (unchanged when rejected).</summary>
    public IReadOnlyList<ModuleSource> Result { get; }

    /// <summary>Values that may hold a name to change but weren't edited.</summary>
    public IReadOnlyList<UnparsedValue> Unparsed { get; }

    /// <summary>Hand-written comments that mention an old variable name, which aren't rewritten.</summary>
    public IReadOnlyList<CommentMention> CommentMentions { get; }

    /// <summary>How many variable names were replaced.</summary>
    public int VariableReferences { get; }

    /// <summary>How many restext keys were replaced.</summary>
    public int KeyReferences { get; }

    /// <summary>How many type names were replaced.</summary>
    public int TypeReferences { get; }

    /// <summary>How many field names were replaced, generated previews' aside.</summary>
    public int FieldReferences { get; }
}

namespace Masterwork.Authoring.Checks;

/// <summary>The module checks the packer runs and a project file can name.</summary>
public static class ModuleChecks
{
    /// <summary>Every module check, in the order they run.</summary>
    public static IReadOnlyList<IModuleCheck> All { get; } = [
        new UndeclaredVariableCheck(),
        new VariableTypeCheck(),
        new StoredTextCheck(),
        new TextMapCheck(),
        new UnusedTextMapCheck(),
        new PassageKeyRoleCheck(),
        new NumberedKeyCheck(),
        new RunNumberingCheck(),
        new VariableCamelCaseCheck(),
        new VariableTypeMarkerCheck(),
        new TextMapPascalCaseCheck(),
        new InPlacePopupWriteCheck(),
        new SnapshotLabelFallbackCheck(),
        new FragmentJoinCheck(),
        new LiteralTextCheck(),
        new UnreachablePassageCheck(),
        new DuplicateSeedKeyCheck(),
        new PassageIdKeyFormCheck(),
        new PassageFileNameCheck(),
        new OrphanNoteCheck(),
        new StalePreviewCheck(),
    ];
}

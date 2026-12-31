namespace Masterwork.ModuleFormat;

/// <summary>
/// The kind of value a variable is declared to hold. <c>Masterwork.Engine.StoryValue</c> has a single
/// array kind, so the four old <c>*_array</c> kinds, still read for v0.5 modules, differ only in the
/// declaration.
/// </summary>
public enum VarKind
{
    String,
    Integer,
    Boolean,
    Record,
    StringArray,
    IntArray,
    BooleanArray,
    RecordArray,
    Array,
    Map,
}

/// <summary>Converts between <see cref="VarKind"/> and its <c>_variables.yaml</c> text form.</summary>
public static class VarKindText
{
    /// <summary>Renders a <see cref="VarKind"/> as the lowercase token written to <c>_variables.yaml</c>.</summary>
    public static string ToYaml(this VarKind kind) => kind switch
    {
        VarKind.String => "string",
        VarKind.Integer => "int",
        VarKind.Boolean => "bool",
        VarKind.Record => "record",
        VarKind.StringArray => "string_array",
        VarKind.IntArray => "int_array",
        VarKind.BooleanArray => "bool_array",
        VarKind.RecordArray => "record_array",
        VarKind.Array => "array",
        VarKind.Map => "map",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Parses a built-in type's <c>_variables.yaml</c> name, the old <c>*_array</c> names included.
    /// Returns <see langword="false"/> for any other name, such as one the module declares.
    /// </summary>
    public static bool TryParse(string text, out VarKind kind)
    {
        VarKind? parsed = text switch
        {
            "string" => VarKind.String,
            "int" => VarKind.Integer,
            "bool" => VarKind.Boolean,
            "record" => VarKind.Record,
            "string_array" => VarKind.StringArray,
            "int_array" => VarKind.IntArray,
            "bool_array" => VarKind.BooleanArray,
            "record_array" => VarKind.RecordArray,
            "array" => VarKind.Array,
            "map" => VarKind.Map,
            _ => null,
        };
        kind = parsed ?? default;
        return parsed is not null;
    }
}

/// <summary>
/// A declared type and (rarely) an explicit default, from <c>_variables.yaml</c>
/// (or the fixed typing rule the engine applies to legacy standard variables — see
/// <see cref="Masterwork.ModuleFormat.VariableManifest"/>). Describes a session variable, a field of a
/// record type, or the items or keys of an array or map.
/// </summary>
public class VarDef
{
    /// <summary>The variable or field name; for an <see cref="ItemType"/> or <see cref="KeyType"/>, the type's name.</summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// The type's name as the declaration gives it: a built-in one (<c>int</c>, <c>string_array</c>) or one
    /// the module declares. <see langword="null"/> for a legacy <c>standard_variables:</c> entry.
    /// </summary>
    public string? TypeName { get; set; }

    /// <summary>The declared kind of value.</summary>
    public VarKind VarType { get; set; } = VarKind.String;

    /// <summary>
    /// Explicit default, typed per <see cref="VarType"/>: a <see cref="long"/>, <see cref="bool"/> or
    /// <see cref="string"/>, a list of them for an array, or the value every entry of a map starts at.
    /// <see langword="null"/> when none is declared: the variable then starts at its type's empty value
    /// (empty string, <c>0</c>, <c>false</c>, empty array), a declared record at its fields' defaults,
    /// and a map with every entry at its item type's default. Never set for a record.
    /// </summary>
    public object? Default { get; set; }

    /// <summary>A choice's allowed values, for a <see cref="VarKind.String"/>. The engine doesn't enforce them.</summary>
    public IReadOnlyList<string>? Values { get; set; }

    /// <summary>A declared record type's fields by name. <see langword="null"/> for the bare <c>record</c> type.</summary>
    public IReadOnlyDictionary<string, VarDef>? Fields { get; set; }

    /// <summary>The type of an array's (the old <c>*_array</c> kinds included) or <see cref="VarKind.Map"/>'s items.</summary>
    public VarDef? ItemType { get; set; }

    /// <summary>The choice type a <see cref="VarKind.Map"/> is keyed by; its <see cref="Values"/> are the keys.</summary>
    public VarDef? KeyType { get; set; }

    /// <summary>
    /// <see langword="true"/> for variables read from a legacy <c>standard_variables:</c> list
    /// (nameA-E, townname, playerCount, ...). The extractor no longer generates this — see
    /// <see cref="Masterwork.ModuleFormat.VariableManifest"/>'s class remarks.
    /// </summary>
    public bool IsStandard { get; set; }
}

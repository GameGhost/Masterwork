using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Types;

/// <summary>
/// What's known, without running it, about one value an expression can give. An expression that can give
/// several kinds, such as a ternary, has a list of them.
/// </summary>
internal abstract record Shape
{
    /// <summary>Nothing is known.</summary>
    /// <param name="Reported">Whether the reason is already a finding, so nothing that follows from it needs another.</param>
    public sealed record Unknown(bool Reported) : Shape;

    /// <summary>An int.</summary>
    /// <param name="Value">Its value, for a literal.</param>
    /// <param name="DeclaredAsText">Whether it was read from a variable declared <c>string</c>, which <c>""</c> can still mean is unset.</param>
    public sealed record Number(long? Value = null, bool DeclaredAsText = false) : Shape;

    /// <summary>A bool.</summary>
    public sealed record Flag : Shape;

    /// <summary>A string.</summary>
    /// <param name="Words">The only words it can be, or null for any text. An unset choice's <c>""</c> isn't listed.</param>
    /// <param name="Choice">For a value of a declared choice, its type's name, or <c>string</c> when its values are declared inline.</param>
    /// <param name="FromRestext">Whether it may hold text from restext or a text map, which differs by language.</param>
    /// <param name="ShowsChoice">Whether a choice value was spliced into it.</param>
    /// <param name="TextMap">The text map that <paramref name="FromRestext"/> text was read from, or null when it came straight from restext.</param>
    /// <param name="Literal">The place it was written, for a literal when those are collected.</param>
    public sealed record Text(
        IReadOnlyList<string>? Words = null, string? Choice = null, bool FromRestext = false, bool ShowsChoice = false,
        string? TextMap = null, WordUse? Literal = null) : Shape;

    /// <summary>An array.</summary>
    /// <param name="Items">What its items can be; none for an empty array.</param>
    public sealed record List(IReadOnlyList<Shape> Items) : Shape;

    /// <summary>A map.</summary>
    /// <param name="KeyType">The name of its key type.</param>
    /// <param name="Keys">Its keys.</param>
    /// <param name="Items">What its entries can be.</param>
    public sealed record Map(string KeyType, IReadOnlyList<string> Keys, IReadOnlyList<Shape> Items) : Shape;

    /// <summary>A record.</summary>
    /// <param name="Fields">Its fields, or null when they aren't declared.</param>
    /// <param name="Type">Its declared type's name, or null for a literal or a bare <c>record</c>.</param>
    /// <param name="Literal">The literal it was written as, if any.</param>
    public sealed record Record(IReadOnlyDictionary<string, IReadOnlyList<Shape>>? Fields, string? Type, RecordLiteralUse? Literal = null) : Shape;

    /// <summary>What a variable, field, item or entry of a declared type can hold.</summary>
    public static Shape Of(VarDef type) => type.VarType switch
    {
        VarKind.Integer => new Number(),
        VarKind.Boolean => new Flag(),
        VarKind.String => new Text(type.Values, type.Values is null ? null : type.TypeName),
        VarKind.Record => new Record(
            type.Fields?.ToDictionary(f => f.Key, f => (IReadOnlyList<Shape>)[Of(f.Value)], StringComparer.Ordinal),
            type.Fields is null ? null : type.TypeName),
        VarKind.Map => new Map(type.KeyType!.TypeName!, type.KeyType.Values!, [Of(type.ItemType!)]),
        _ => new List([Of(type.ItemType!)]),
    };

    /// <summary>Whether this is a record, or an array or map with a record in it.</summary>
    public bool HoldsRecord => this switch
    {
        Record => true,
        List list => list.Items.Any(i => i is Record),
        Map map => map.Items.Any(i => i is Record),
        _ => false,
    };

    /// <summary>Whether showing this would show players a choice value.</summary>
    public bool HoldsChoice => this switch
    {
        Text text => text.Choice is not null || text.ShowsChoice,
        List list => list.Items.Any(i => i.HoldsChoice),
        Map map => map.Items.Any(i => i.HoldsChoice),
        _ => false,
    };

    /// <summary>Whether this may hold text from restext, at any depth.</summary>
    public bool HoldsRestext => this switch
    {
        Text text => text.FromRestext,
        List list => list.Items.Any(i => i.HoldsRestext),
        Map map => map.Items.Any(i => i.HoldsRestext),
        Record record => record.Fields?.Values.Any(f => f.Any(v => v.HoldsRestext)) ?? false,
        _ => false,
    };

    /// <summary>Where the text in these values that differs by language is from, for a message.</summary>
    public static string SourceOfText(IEnumerable<Shape> values) =>
        values.Select(v => v.TextMapRead).FirstOrDefault(m => m is not null) is { } textMap ? $"text from the text map '{textMap}'" : "text from restext";

    // The text map that text held here, at any depth, was read from.
    private string? TextMapRead => this switch
    {
        Text text => text.TextMap,
        List list => list.Items.Select(i => i.TextMapRead).FirstOrDefault(m => m is not null),
        Map map => map.Items.Select(i => i.TextMapRead).FirstOrDefault(m => m is not null),
        Record record => record.Fields?.Values.SelectMany(f => f).Select(v => v.TextMapRead).FirstOrDefault(m => m is not null),
        _ => null,
    };

    /// <summary>The value for a message, such as <c>the word "witch"</c>.</summary>
    public string Describe() => this switch
    {
        Number { Value: { } value } => $"the number {value}",
        Number => "a number",
        Flag => "a bool",
        Text { Choice: { } choice, Words: { } words } => choice == "string" ? $"one of the words {WordList(words)}" : $"a value of the type '{choice}'",
        Text { FromRestext: true } => SourceOfText([this]),
        Text { Words: [""] } => "the empty string",
        Text { Words: { Count: > 0 } words } => (words.Count == 1 ? "the word " : "the words ") + WordList([.. words.Select(w => $"\"{w}\"")]),
        Text => "text",
        List => "an array",
        Map => "a map",
        Record { Type: { } type } => $"a record of the type '{type}'",
        Record => "a record",
        _ => "a value",
    };

    /// <summary>A declared type for a message, such as <c>an array of 'player'</c>.</summary>
    public static string Describe(VarDef type) => type switch
    {
        { VarType: VarKind.Map } => $"a map of {Name(type.ItemType!)} by '{type.KeyType!.TypeName}'",
        { ItemType: { } item } => $"an array of {Name(item)}",
        { Values: { } values, TypeName: "string" } => $"a string with the values {WordList(values)}",
        _ => Name(type),
    };

    /// <summary>Words for a message, cut short when there are many.</summary>
    public static string WordList(IReadOnlyCollection<string> words) =>
        string.Join(", ", words.Take(12)) + (words.Count > 12 ? ", …" : "");

    private static string Name(VarDef type) => $"'{type.TypeName ?? type.VarType.ToYaml()}'";
}

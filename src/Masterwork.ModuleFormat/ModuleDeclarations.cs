namespace Masterwork.ModuleFormat;

/// <summary>What a module's variable files declare, besides the types that <see cref="IVariableManifest"/> has already filled in.</summary>
/// <param name="Variables">The session variables, by name.</param>
/// <param name="TextMaps">The text maps, by name. None shares a variable's name, ignoring case.</param>
public sealed record ModuleDeclarations(
    IReadOnlyDictionary<string, VarDef> Variables, IReadOnlyDictionary<string, TextMapDef> TextMaps)
{
    /// <summary>No declarations.</summary>
    public static ModuleDeclarations Empty { get; } = new(new Dictionary<string, VarDef>(), new Dictionary<string, TextMapDef>());
}

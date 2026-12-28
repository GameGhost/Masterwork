namespace Masterwork.ModuleFormat;

/// <summary>
/// Parses a module's variable declarations into a flat name-&gt;<see cref="VarDef"/> map.
/// </summary>
public interface IVariableManifest
{
    /// <summary>
    /// Parses every variable file of a module together, since a type declared in one file can be used in
    /// any other. A type or variable in a later file replaces the one of the same name in an earlier file.
    /// </summary>
    /// <param name="yamlTexts">The full contents of <c>_variables.yaml</c> and then each <c>variables/*.yaml</c> file, in load order.</param>
    /// <param name="warnings">Collector for unmatched/wrong-shaped field warnings. Pass <see langword="null"/> to discard them.</param>
    /// <exception cref="MwsParseException">A type or variable declaration is invalid; the message names it.</exception>
    IReadOnlyDictionary<string, VarDef> Parse(IReadOnlyList<string> yamlTexts, ModuleWarnings? warnings = null);
}

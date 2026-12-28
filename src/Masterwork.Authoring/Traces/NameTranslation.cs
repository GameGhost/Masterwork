using System.Text;
using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using Masterwork.Authoring.Renames;
using Masterwork.Authoring.Types;
using Masterwork.Engine.Expressions;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// Prints the names a replayed module uses as the names its trace was recorded with, so a rename
/// replays byte for byte: each rename map read backwards, the last map first.
/// </summary>
public sealed partial class NameTranslation
{
    private static readonly IReadOnlyDictionary<string, VarDef> NoVariables = new Dictionary<string, VarDef>();

    private readonly IReadOnlyList<(IReadOnlyDictionary<string, string> Variables, RenameMap Map)> _steps;
    private readonly IReadOnlyDictionary<string, VarDef> _declared;

    private NameTranslation(IReadOnlyList<(IReadOnlyDictionary<string, string>, RenameMap)> steps, IReadOnlyDictionary<string, VarDef> declared)
    {
        _steps = steps;
        _declared = declared;
    }

    /// <summary>No translation: the replayed module uses the recorded names.</summary>
    public static NameTranslation None { get; } = new([], NoVariables);

    /// <summary>Current names back to old ones, through <paramref name="maps"/> as applied to module <paramref name="moduleId"/>.</summary>
    /// <param name="maps">The rename maps, in the order they were applied.</param>
    /// <param name="moduleId">The module replayed, which picks each map's per-module variable names.</param>
    /// <exception cref="InvalidOperationException">A map has problems, so it can't be read backwards.</exception>
    public static NameTranslation BackThrough(IReadOnlyList<RenameMap> maps, string moduleId) =>
        new(maps.Reverse().Select(m => m.Inverse()).Select(m => (m.VariablesFor(moduleId), m)).ToList(), NoVariables);

    /// <summary>This translation for a loaded module, whose declared variables say which type each field is of.</summary>
    internal NameTranslation For(LoadedModule module) => new(_steps, module.Variables);

    /// <summary>The declared type of variable <paramref name="name"/> in the module replayed, or null when that isn't known.</summary>
    internal VarDef? TypeOf(string name) => _declared.GetValueOrDefault(name);

    /// <summary>The recorded name of a field of the declared type <paramref name="type"/>.</summary>
    internal string Field(string type, string field)
    {
        foreach (var (_, map) in _steps)
        {
            (type, field) = (map.Type(type), map.Field(type, field));
        }

        return field;
    }

    /// <summary>The recorded name of variable <paramref name="name"/>.</summary>
    public string Variable(string name)
    {
        foreach (var (variables, _) in _steps)
        {
            name = variables.GetValueOrDefault(name, name);
        }

        return name;
    }

    /// <summary>The recorded name of restext key <paramref name="key"/>.</summary>
    public string Key(string key)
    {
        foreach (var (_, map) in _steps)
        {
            key = map.Keys.GetValueOrDefault(key, key);
        }

        return key;
    }

    /// <summary>An expression with its variable references and the fields of session variables translated. One that doesn't parse is translated as a message.</summary>
    public string InExpression(string expression)
    {
        if (_steps.Count == 0)
        {
            return expression;
        }

        List<(NameAt At, string Name)> names;
        try
        {
            names = [.. ValueNames.InExpression(expression).Select(n => (n, Variable(n.Name))), .. Fields(expression)];
        }
        catch (ExprParseException)
        {
            return InMessage(expression);
        }

        var result = new StringBuilder(expression);
        foreach (var (at, name) in names.OrderByDescending(n => n.At.Start))
        {
            result.Remove(at.Start, at.Name.Length).Insert(at.Start, name);
        }

        return KeysIn(result.ToString());
    }

    private IEnumerable<(NameAt, string)> Fields(string expression)
    {
        var uses = new FieldUses();
        var typer = new ExpressionTyper(_declared, name => TypeOf(name) is { } type ? [Shape.Of(type)] : null, _ => null, (_, _) => [], uses);
        typer.Expression(expression, new ValueSite((_, _) => { }, i => new SourcePlace("", i)));
        return uses.All.Where(u => u.Type is not null).DistinctBy(u => u.Place).Select(u => (new NameAt(u.Place.Start, u.Field), Field(u.Type!, u.Field)));
    }

    /// <summary>Text whose placeholders aren't filled yet, with the names in each translated as in an expression.</summary>
    public string InTemplate(string template)
    {
        var result = new StringBuilder();
        var last = 0;
        foreach (var placeholder in TemplatePlaceholders.Find(template).Where(p => !p.IsIcon))
        {
            result.Append(KeysIn(template[last..placeholder.ContentStart])).Append(InExpression(placeholder.Content));
            last = placeholder.End - 1;
        }

        return result.Append(KeysIn(template[last..])).ToString();
    }

    /// <summary>Text with each <c>restext://</c> key translated, such as an unresolved reference shown as is.</summary>
    public string KeysIn(string text) =>
        _steps.Count == 0 ? text : ModuleScanner.RestextReference().Replace(text, m => "restext://" + Key(m.Groups[1].Value));

    /// <summary>
    /// Free text such as an error message: each <c>restext://</c> key and every other word that's a
    /// renamed variable is translated, and so is a word written as a field when only one renamed field has that name.
    /// </summary>
    public string InMessage(string text)
    {
        if (_steps.Count == 0)
        {
            return text;
        }

        var result = new StringBuilder();
        var last = 0;
        foreach (Match reference in ModuleScanner.RestextReference().Matches(text))
        {
            result.Append(Words(text[last..reference.Index]))
                .Append("restext://").Append(Key(reference.Groups[1].Value));
            last = reference.Index + reference.Length;
        }

        return result.Append(Words(text[last..])).ToString();
    }

    private string Words(string text) =>
        Word().Replace(text, w => w.Groups["field"].Success && AnyField(w.Value) is { } field ? field : Variable(w.Value));

    // A message doesn't say whose field it names.
    private string? AnyField(string name)
    {
        var types = _steps.SelectMany(s => s.Map.Fields.Keys.Concat(s.Map.Types.Keys)).Distinct(StringComparer.Ordinal);
        return types.Select(t => Field(t, name)).Where(f => f != name).Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;
    }

    // The engine writes a field as 'name' after the word, or after a dot in a path.
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?<field>(?<=(?:[Ff]ield|Property) '|[A-Za-z0-9_\])]\.))?[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Word();
}

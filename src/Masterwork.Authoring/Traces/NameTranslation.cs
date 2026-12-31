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
    private const string ChromeActions = "_chrome_";


    // The maps read backwards, the last first, with the names each gives the module.
    private readonly IReadOnlyList<Step> _steps;

    // The maps as they were applied, to follow a recorded name to what it's called now.
    private readonly IReadOnlyList<AppliedMap> _applied;
    private readonly ModuleDeclarations _declared;

    private NameTranslation(IReadOnlyList<Step> steps, IReadOnlyList<AppliedMap> applied, ModuleDeclarations declared)
    {
        _steps = steps;
        _applied = applied;
        _declared = declared;
    }

    private sealed record Step(IReadOnlyDictionary<string, string> Variables, IReadOnlyDictionary<string, string> Passages, RenameMap Map);

    private sealed record AppliedMap(
        IReadOnlyDictionary<string, string> Variables, IReadOnlySet<string> DeletedVariables,
        IReadOnlyDictionary<string, string> Passages, IReadOnlySet<string> DeletedPassages);

    /// <summary>No translation: the replayed module uses the recorded names.</summary>
    public static NameTranslation None { get; } = new([], [], ModuleDeclarations.Empty);

    /// <summary>Current names back to old ones, through <paramref name="maps"/> as applied to module <paramref name="moduleId"/>.</summary>
    /// <param name="maps">The rename maps, in the order they were applied.</param>
    /// <param name="moduleId">The module replayed, which picks each map's per-module variable names.</param>
    /// <exception cref="InvalidOperationException">A map has problems, so it can't be read backwards.</exception>
    public static NameTranslation BackThrough(IReadOnlyList<RenameMap> maps, string moduleId) =>
        new(
            [.. maps.Reverse().Select(m => m.Inverse()).Select(m => new Step(m.VariablesFor(moduleId), m.PassagesFor(moduleId), m))],
            [.. maps.Select(m => new AppliedMap(
                m.VariablesFor(moduleId), m.DeletedFrom(moduleId, DeletedKind.Variable), m.PassagesFor(moduleId), m.DeletedFrom(moduleId, DeletedKind.Passage)))],
            ModuleDeclarations.Empty);

    /// <summary>This translation for a loaded module, whose declared variables say which type each field is of.</summary>
    internal NameTranslation For(LoadedModule module) => new(_steps, _applied, new ModuleDeclarations(module.Variables, module.TextMaps));

    /// <summary>The declared type of variable <paramref name="name"/> in the module replayed, or null when that isn't known.</summary>
    internal VarDef? TypeOf(string name) => _declared.Variables.GetValueOrDefault(name);

    /// <summary>The declared type of what a path names, or null when that isn't known.</summary>
    internal VarDef? TypeOf(Masterwork.Engine.VariablePath path) => path.DeclaredType(_declared.Variables);

    /// <summary>The recorded name of a field of the declared type <paramref name="type"/>.</summary>
    internal string Field(string type, string field)
    {
        foreach (var (_, _, map) in _steps)
        {
            (type, field) = (map.Type(type), map.Field(type, field));
        }

        return field;
    }

    /// <summary>The recorded form of a value of the choice type <paramref name="type"/>.</summary>
    internal string Value(string type, string value)
    {
        foreach (var (_, _, map) in _steps)
        {
            (type, value) = (map.Type(type), map.Value(type, value));
        }

        return value;
    }

    /// <summary>The recorded name of text map <paramref name="name"/>.</summary>
    internal string TextMap(string name)
    {
        foreach (var (_, _, map) in _steps)
        {
            name = map.TextMaps.GetValueOrDefault(name, name);
        }

        return name;
    }

    /// <summary>The recorded name of variable <paramref name="name"/>.</summary>
    public string Variable(string name)
    {
        foreach (var (variables, _, _) in _steps)
        {
            name = variables.GetValueOrDefault(name, name);
        }

        return name;
    }

    /// <summary>The recorded ID of passage <paramref name="id"/>, or of text that equals a passage's ID.</summary>
    public string Passage(string id)
    {
        foreach (var (_, passages, _) in _steps)
        {
            id = passages.GetValueOrDefault(id, id);
        }

        return id;
    }

    /// <summary>The recorded ID of an action: one of a layout's starts with the ID of its passage.</summary>
    public string ActionId(string id) =>
        id.IndexOf(ChromeActions, StringComparison.Ordinal) is > 0 and var end ? Passage(id[..end]) + id[end..] : id;

    /// <summary>What the recorded passage <paramref name="recorded"/> is called now, or null when a map deleted it.</summary>
    public string? CurrentPassage(string recorded) => Current(recorded, m => m.Passages, m => m.DeletedPassages);

    /// <summary>Whether any map deleted a variable.</summary>
    public bool DeletesVariables => _applied.Any(m => m.DeletedVariables.Count > 0);

    /// <summary>Whether a map deleted the recorded variable <paramref name="recorded"/>.</summary>
    public bool IsDeletedVariable(string recorded) => Current(recorded, m => m.Variables, m => m.DeletedVariables) is null;

    private string? Current(string recorded, Func<AppliedMap, IReadOnlyDictionary<string, string>> renames, Func<AppliedMap, IReadOnlySet<string>> deleted)
    {
        foreach (var map in _applied)
        {
            if (deleted(map).Contains(recorded))
            {
                return null;
            }

            recorded = renames(map).GetValueOrDefault(recorded, recorded);
        }

        return recorded;
    }

    /// <summary>The recorded name of restext key <paramref name="key"/>.</summary>
    public string Key(string key)
    {
        foreach (var (_, _, map) in _steps)
        {
            key = map.Keys.GetValueOrDefault(key, key);
        }

        return key;
    }

    /// <summary>An expression with its variable references, the text maps it reads, the fields and choice values of session variables and the text that equals a passage's ID translated. One that doesn't parse is translated as a message.</summary>
    public string InExpression(string expression)
    {
        if (_steps.Count == 0)
        {
            return expression;
        }

        List<(NameAt At, string Name)> names;
        try
        {
            names = [.. ValueNames.InExpression(expression).Select(n => (n, Variable(n.Name))),
                .. ValueNames.TextMapsInExpression(expression).Select(n => (n, TextMap(n.Name))),
                .. FieldsAndValues(expression),
                .. ValueNames.WordsInExpression(expression).Select(w => (Word: w, Name: Passage(w.Name))).Where(w => w.Name != w.Word.Name)];
        }
        catch (ExprParseException)
        {
            return InMessage(expression);
        }

        var result = new StringBuilder(expression);
        foreach (var (at, name) in names.Where(n => n.Name != n.At.Name).DistinctBy(n => n.At.Start).OrderByDescending(n => n.At.Start))
        {
            result.Remove(at.Start, at.Name.Length).Insert(at.Start, name);
        }

        return KeysIn(result.ToString());
    }

    private IEnumerable<(NameAt, string)> FieldsAndValues(string expression)
    {
        var uses = new FieldUses();
        var typer = new ExpressionTyper(_declared, name => TypeOf(name) is { } type ? [Shape.Of(type)] : null, _ => null, (_, _) => [], uses);
        typer.Expression(expression, new ValueSite((_, _) => { }, i => new SourcePlace("", i)));
        return uses.All.Where(u => u.Type is not null).DistinctBy(u => u.Place).Select(u => (new NameAt(u.Place.Start, u.Field), Field(u.Type!, u.Field)))
            .Concat(uses.Words.Where(w => w.Types.Count > 0).Select(w => (new NameAt(w.Place.Start, w.Word), Value(w.Types.Order(StringComparer.Ordinal).First(), w.Word))));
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
    /// renamed variable or text map is translated, and so are a passage's ID, and a word written as a field or in quotes
    /// when only one renamed field or choice value has that name.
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
        Word().Replace(text, w =>
            w.Groups["passage"].Success ? Passage(w.Value)
            : w.Groups["field"].Success && AnyField(w.Value) is { } field ? field
            : w.Groups["value"].Success && AnyValue(w.Value) is { } value ? value
            : Variable(w.Value) is var variable && variable != w.Value ? variable
            : TextMap(w.Value));

    // A message doesn't say whose field or value it names.
    private string? AnyField(string name) => Any(name, m => m.Fields.Keys, Field);

    private string? AnyValue(string name) => Any(name, m => m.Values.Keys, Value);

    private string? Any(string name, Func<RenameMap, IEnumerable<string>> named, Func<string, string, string> recorded)
    {
        var types = _steps.SelectMany(s => named(s.Map).Concat(s.Map.Types.Keys)).Distinct(StringComparer.Ordinal);
        return types.Select(t => recorded(t, name)).Where(f => f != name).Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;
    }

    // The engine writes a field as 'name' after the word, or after a dot in a path, and a passage's ID as 'name' too. A choice's value is
    // in quotes, or in the list of a map's keys.
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?<passage>(?<=(?:Passage|requires) '))?(?<field>(?<=(?:[Ff]ield|Property) '|[A-Za-z0-9_\])]\.))?(?<value>(?<=['""]|keys are (?:\w+, )*))?[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Word();
}

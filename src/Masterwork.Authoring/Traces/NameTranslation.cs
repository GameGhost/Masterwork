using System.Text;
using System.Text.RegularExpressions;
using Masterwork.Authoring.Names;
using Masterwork.Authoring.Renames;
using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// Prints the names a replayed module uses as the names its trace was recorded with, so a rename
/// replays byte for byte: each rename map read backwards, the last map first.
/// </summary>
public sealed partial class NameTranslation
{
    private readonly IReadOnlyList<(IReadOnlyDictionary<string, string> Variables, IReadOnlyDictionary<string, string> Keys)> _steps;

    private NameTranslation(IReadOnlyList<(IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>)> steps) => _steps = steps;

    /// <summary>No translation: the replayed module uses the recorded names.</summary>
    public static NameTranslation None { get; } = new([]);

    /// <summary>Current names back to old ones, through <paramref name="maps"/> as applied to module <paramref name="moduleId"/>.</summary>
    /// <param name="maps">The rename maps, in the order they were applied.</param>
    /// <param name="moduleId">The module replayed, which picks each map's per-module variable names.</param>
    /// <exception cref="InvalidOperationException">A map has problems, so it can't be read backwards.</exception>
    public static NameTranslation BackThrough(IReadOnlyList<RenameMap> maps, string moduleId) =>
        new(maps.Reverse().Select(m => m.Inverse()).Select(m => (m.VariablesFor(moduleId), m.Keys)).ToList());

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
        foreach (var (_, keys) in _steps)
        {
            key = keys.GetValueOrDefault(key, key);
        }

        return key;
    }

    /// <summary>An expression with its variable references translated. One that doesn't parse is translated as a message.</summary>
    public string InExpression(string expression)
    {
        if (_steps.Count == 0)
        {
            return expression;
        }

        List<NameAt> names;
        try
        {
            names = ValueNames.InExpression(expression);
        }
        catch (ExprParseException)
        {
            return InMessage(expression);
        }

        var result = new StringBuilder(expression);
        foreach (var name in Enumerable.Reverse(names))
        {
            result.Remove(name.Start, name.Name.Length).Insert(name.Start, Variable(name.Name));
        }

        return KeysIn(result.ToString());
    }

    /// <summary>Text with each <c>restext://</c> key translated, such as an unresolved reference shown as is.</summary>
    public string KeysIn(string text) =>
        _steps.Count == 0 ? text : ModuleScanner.RestextReference().Replace(text, m => "restext://" + Key(m.Groups[1].Value));

    /// <summary>
    /// Free text such as an error message: each <c>restext://</c> key and every other word that's a
    /// renamed variable is translated.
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
            result.Append(Word().Replace(text[last..reference.Index], w => Variable(w.Value)))
                .Append("restext://").Append(Key(reference.Groups[1].Value));
            last = reference.Index + reference.Length;
        }

        return result.Append(Word().Replace(text[last..], w => Variable(w.Value))).ToString();
    }

    [GeneratedRegex("(?<![A-Za-z0-9_])[A-Za-z_][A-Za-z0-9_]*")]
    private static partial Regex Word();
}

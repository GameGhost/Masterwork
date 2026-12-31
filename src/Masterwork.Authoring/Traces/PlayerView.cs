using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// What a trace records of a playthrough, as text with one value per line so two recordings can be
/// compared line by line: the render the player sees, and the variable state. Names are printed
/// through a <see cref="NameTranslation"/>.
/// </summary>
internal static class PlayerView
{
    private const string StateHeading = "state";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Every public property of the render, recursively, minus the deferred logic it carries: a
    /// link's <c>onclick</c> and a popup's <c>onclose</c> nodes, which hold variable names and show
    /// their effect in the next render. An unevaluated <c>${…}</c> target, an unfilled timeline label, a
    /// passage's ID and an input's variable are printed through the translation; a popup's sandbox is printed as state.
    /// </summary>
    public static string Output(PassageRenderResult render, NameTranslation names)
    {
        var output = new StringBuilder();
        Write(output, 0, null, render, names);
        return output.ToString();
    }

    /// <summary>One <c>name = value</c> line per session variable, by recorded name.</summary>
    public static string State(IReadOnlyDictionary<string, StoryValue> variables, NameTranslation names)
    {
        var state = new StringBuilder();
        WriteState(state, 0, variables, names);
        return state.ToString();
    }

    /// <summary>
    /// Recorded text without the lines of the variables the replay's maps deleted, in the state itself or in a popup's
    /// sandbox in the output.
    /// </summary>
    public static string WithoutDeleted(string recorded, bool isState, NameTranslation names)
    {
        if (!names.DeletesVariables)
        {
            return recorded;
        }

        var kept = new StringBuilder(recorded.Length);
        var state = isState ? 0 : int.MaxValue; // how far the state's lines are indented
        foreach (var line in recorded.Split('\n').SkipLast(1))
        {
            var content = line.TrimStart(' ');
            var indent = line.Length - content.Length;
            if (indent < state && !isState)
            {
                state = content is StateHeading || content.EndsWith(": " + StateHeading, StringComparison.Ordinal) ? indent + 2 : int.MaxValue;
            }
            else if (indent == state && content.IndexOf(" = ", StringComparison.Ordinal) is > 0 and var end && names.IsDeletedVariable(content[..end]))
            {
                continue;
            }

            kept.Append(line).Append('\n');
        }

        return kept.ToString();
    }

    /// <summary>An exception as a trace records it: its type and its message, names translated.</summary>
    public static string Error(Exception exception, NameTranslation names) => $"{exception.GetType().Name}: {names.InMessage(exception.Message)}";

    // Two variables that print as the same recorded name, such as one a rename missed beside the one
    // it renamed, are each shown with their current name too.
    private static void WriteState(StringBuilder output, int depth, IReadOnlyDictionary<string, StoryValue> variables, NameTranslation names)
    {
        var lines = variables
            .Select(kv => (Recorded: names.Variable(kv.Key), Current: kv.Key, Value: Value(kv.Value, names.TypeOf(kv.Key), names)))
            .GroupBy(v => v.Recorded, StringComparer.Ordinal)
            .SelectMany(g => g.Count() == 1
                ? g.Select(v => $"{v.Recorded} = {v.Value}")
                : g.Select(v => $"{v.Recorded} (now {v.Current}) = {v.Value}"))
            .Order(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            Line(output, depth, line);
        }
    }

    private static void Write(StringBuilder output, int depth, string? label, object? value, NameTranslation names)
    {
        var prefix = label switch
        {
            null => "",
            "-" => "- ",
            _ => label + ": ",
        };

        switch (value)
        {
            case null:
                Line(output, depth, prefix + "null");
                return;
            case string text:
                Line(output, depth, prefix + Quote(names.KeysIn(text)));
                return;
            case bool flag:
                Line(output, depth, prefix + (flag ? "true" : "false"));
                return;
            case Enum or int or long or double or decimal:
                Line(output, depth, prefix + Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            case StoryValue story:
                Line(output, depth, prefix + Value(story, null, names));
                return;
            case VariableStore store:
                Line(output, depth, prefix + StateHeading);
                WriteState(output, depth + 1, store.SessionSnapshot(), names);
                return;
            case IEnumerable items:
                var list = items.Cast<object?>().ToList();
                Line(output, depth, prefix + (list.Count == 0 ? "[]" : "list"));
                foreach (var item in list)
                {
                    Write(output, depth + 1, "-", item, names);
                }

                return;
        }

        var type = value.GetType();
        Line(output, depth, prefix + type.Name);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            // An input's Var shows its path already, and an action's Lets are the passage's own working values.
            if (property.PropertyType == typeof(VariablePath) || (value is RenderedAction && property.Name == nameof(RenderedAction.Lets)))
            {
                continue;
            }

            if (property.Name == "EqualityContract" || property.GetIndexParameters().Length > 0 || IsDeferredLogic(property.PropertyType))
            {
                continue;
            }

            var propertyValue = property.GetValue(value);
            if (propertyValue is string name && value is RenderedInput && property.Name == nameof(RenderedInput.Var))
            {
                propertyValue = names.InExpression(name);
            }
            else if (value is RenderedInput { Options: { } options } input && property.Name == nameof(RenderedInput.Options))
            {
                propertyValue = options.Select(o => o with { Value = Word(o.Value, names.TypeOf(input.Path), names) }).ToList();
            }
            else if (propertyValue is string id && NamesPassage(value, property.Name) && !id.StartsWith("${", StringComparison.Ordinal))
            {
                propertyValue = names.Passage(id);
            }
            else if (propertyValue is string action && value is RenderedAction && property.Name == nameof(RenderedAction.Id))
            {
                propertyValue = names.ActionId(action);
            }
            else if (propertyValue is string target && property.Name is nameof(RenderedLink.Target) or nameof(PassageRenderResult.PendingGoto) &&
                     target.StartsWith("${", StringComparison.Ordinal) && target.EndsWith('}'))
            {
                propertyValue = "${" + names.InExpression(target[2..^1]) + "}";
            }
            else if (propertyValue is string timelineLabel && value is RenderedAction && property.Name == nameof(RenderedLink.SnapshotLabel))
            {
                Line(output, depth + 1, $"{property.Name}: {Quote(names.InTemplate(timelineLabel))}");
                continue;
            }

            Write(output, depth + 1, property.Name, propertyValue, names);
        }
    }

    // An input option's value may be one too: it's stored as it is.
    private static bool NamesPassage(object owner, string property) => (owner, property) is
        (PassageRenderResult, nameof(PassageRenderResult.PassageId) or nameof(PassageRenderResult.PendingGoto)) or
        (RenderedLink or RenderedPopup, nameof(RenderedLink.Target)) or
        (RenderedInputOption, nameof(RenderedInputOption.Value));

    private static bool IsDeferredLogic(Type type) =>
        typeof(Node).IsAssignableFrom(type) || typeof(IEnumerable<Node>).IsAssignableFrom(type);

    // The declared type says which type's fields a record has, when it's known.
    public static string Value(StoryValue value, VarDef? type, NameTranslation names) => value switch
    {
        StoryValue.IntVal i => i.Value.ToString(CultureInfo.InvariantCulture),
        StoryValue.StringVal s => Quote(names.Passage(Word(s.Value, type, names))),
        StoryValue.BoolVal b => b.Value ? "true" : "false",
        StoryValue.ArrayVal a => "[" + string.Join(", ", a.Items.Select(i => Value(i, type?.ItemType, names))) + "]",
        StoryValue.RecordVal r => Members(r.Properties.Select(p => (type?.Fields is null ? p.Key : names.Field(type.TypeName!, p.Key), Value(p.Value, type?.Fields?.GetValueOrDefault(p.Key), names)))),
        StoryValue.MapVal m => Members(m.Entries.Select(e => (Word(e.Key, type?.KeyType, names), Value(e.Value, type?.ItemType, names)))),
        _ => value.ToString() ?? "",
    };

    private static string Word(string value, VarDef? type, NameTranslation names) =>
        type is { Values: not null, TypeName: { } name } ? names.Value(name, value) : value;

    private static string Members(IEnumerable<(string Name, string Value)> members) =>
        "{" + string.Join(", ", members.OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => $"{m.Name}: {m.Value}")) + "}";

    private static string Quote(string text) => JsonSerializer.Serialize(text, Json);

    private static void Line(StringBuilder output, int depth, string text) => output.Append(' ', depth * 2).Append(text).Append('\n');
}

using Masterwork.Authoring.Names;
using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.ModuleFormat;

namespace Masterwork.Authoring.Types;

/// <summary>The rule a problem with a value breaks, each a module check of its own.</summary>
internal enum ValueRule
{
    /// <summary>A value doesn't fit its declared type: the <c>variable-type</c> check.</summary>
    VariableType,

    /// <summary>A session variable or logic uses text from restext, or players see a choice value: the <c>stored-text</c> check.</summary>
    StoredText,
}

/// <summary>Where a value being read is.</summary>
/// <param name="Report">Reports a problem there.</param>
/// <param name="Locate">Where the character at an offset into the value sits in its file, or null when that isn't known.</param>
internal sealed record ValueSite(Action<ValueRule, string> Report, Func<int, SourcePlace?> Locate)
{
    /// <summary>A part of the value, whose offsets <paramref name="offset"/> turns into the value's own.</summary>
    public ValueSite Part(Func<int, int> offset) => this with { Locate = i => Locate(offset(i)) };
}

/// <summary>
/// Works out what each expression of a module can give, from the declared types and what's known of the
/// lets in scope, without running it. Along the way it reports what breaks the declared types, and
/// collects where record fields are named.
/// </summary>
/// <param name="declared">The declared session variables, whose types a value stored in one has to fit, and the text maps.</param>
/// <param name="read">What reading a session variable can give, or null when it isn't declared.</param>
/// <param name="lets">What the let or loop variable of a name can hold, or null when there's none in scope.</param>
/// <param name="restext">Each value a restext key has, one per locale, with where it is.</param>
/// <param name="uses">Collects the record fields and choice values named, when they're wanted.</param>
internal sealed class ExpressionTyper(
    ModuleDeclarations declared,
    Func<string, IReadOnlyList<Shape>?> read,
    Func<string, IReadOnlyList<Shape>?> lets,
    Func<string, ValueSite, IEnumerable<(string Text, ValueSite Site)>> restext,
    FieldUses? uses = null)
{
    private static readonly ExpressionParser Parser = new();
    // The restext keys being read, in case one refers to itself.
    private readonly HashSet<string> _reading = new(StringComparer.Ordinal);

    private static readonly ExpressionEvaluator Patterns = new();
    private static readonly IReadOnlyList<Shape> Reported = [new Shape.Unknown(true)];
    private static readonly IReadOnlyList<Shape> NotKnown = [new Shape.Unknown(false)];

    // An expression being read: where its names are, and where it is.
    private readonly record struct Source(ExpressionTokens Tokens, ValueSite Site);

    // ── Whole values ─────────────────────────────────────────────────────────

    /// <summary>What an expression can give. One that doesn't parse is <c>undeclared-variable</c>'s to report.</summary>
    public IReadOnlyList<Shape> Expression(string text, ValueSite site)
    {
        try
        {
            var expr = Parser.ParseWithTokens(text, out var tokens);
            return Infer(expr, new Source(tokens, site));
        }
        catch (ExprParseException)
        {
            return Reported;
        }
    }

    /// <summary>Text with <c>{…}</c> placeholders and <c>restext://</c> references, and what's spliced into it.</summary>
    /// <param name="shown">Whether players see it, so that a choice value in it is a problem.</param>
    public Shape.Text Template(string text, ValueSite site, bool shown)
    {
        bool fromRestext = false, showsChoice = false;
        string? textMap = null;
        var last = 0;
        foreach (var placeholder in TemplatePlaceholders.Find(text).Where(p => !p.IsIcon))
        {
            References(text[last..placeholder.Start]);
            last = placeholder.End;
            var values = Expression(placeholder.Content, site.Part(i => i + placeholder.ContentStart));
            fromRestext |= values.Any(v => v.HoldsRestext);
            textMap ??= values.OfType<Shape.Text>().Select(t => t.TextMap).FirstOrDefault(m => m is not null);
            if (values.Any(v => v.HoldsChoice))
            {
                showsChoice = true;
                if (shown)
                {
                    site.Report(ValueRule.StoredText,
                        $"{{{placeholder.Content}}} shows players a choice value, which is the same word in every language. " +
                        "Give it text here, with a text map, a ternary or a switch.");
                }
            }
        }

        References(text[last..]);
        return new Shape.Text(FromRestext: fromRestext, ShowsChoice: showsChoice, TextMap: textMap);

        void References(string plain)
        {
            foreach (var key in ModuleScanner.RestextReference().Matches(plain).Select(m => m.Groups[1].Value))
            {
                fromRestext = true;
                if (!_reading.Add(key))
                {
                    continue;
                }

                foreach (var (value, valueSite) in restext(key, site))
                {
                    showsChoice |= Template(value, valueSite, shown).ShowsChoice;
                }

                _reading.Remove(key);
            }
        }
    }

    /// <summary>A word that's a whole value, or part of one.</summary>
    /// <param name="offset">Where it starts in the value at <paramref name="site"/>.</param>
    public Shape.Text Word(string word, ValueSite site, int offset = 0) =>
        new([word], Literal: uses is not null && site.Locate(offset) is { } place ? uses.Word(word, place) : null);

    /// <summary>The declared type of what a <c>var:</c> names, or null when it isn't known or the path is already reported.</summary>
    public VarDef? Target(string path, ValueSite site)
    {
        if (!ModuleScanner.IsPath(path))
        {
            return declared.Variables.GetValueOrDefault(path);
        }

        try
        {
            var expr = Parser.ParseWithTokens(path, out var tokens);
            return Target(expr, new Source(tokens, site));
        }
        catch (ExprParseException)
        {
            return null;
        }
    }

    private VarDef? Target(Expr path, Source source)
    {
        switch (path)
        {
            case Expr.VarRef variable:
                return declared.Variables.GetValueOrDefault(variable.Name);

            case Expr.PropertyAccess access:
                if (Target(access.Target, source) is not { } record)
                {
                    return null;
                }

                Field([Shape.Of(record)], access.Property, source.Site.Locate(source.Tokens.Of(access).Start), source.Site);
                return record.Fields?.GetValueOrDefault(access.Property);

            case Expr.IndexAccess { Arg: IndexArg.Single } access:
                if (Target(access.Target, source) is not { } container)
                {
                    Infer(access.Arg, source);
                    return null;
                }

                if (container.VarType is VarKind.String)
                {
                    source.Site.Report(ValueRule.VariableType, "A path can't write one character of a string. Assign the whole string.");
                    return null;
                }

                Index([Shape.Of(container)], access.Arg, source);
                return container.ItemType;

            default:
                source.Site.Report(ValueRule.VariableType, "This isn't a path: only a variable's fields, items and entries can be written.");
                return null;
        }
    }

    // ── Storing ──────────────────────────────────────────────────────────────

    /// <summary>Reports each way a value being stored doesn't fit the type of what it's stored in.</summary>
    /// <param name="what">What it's stored in, for messages.</param>
    public void Store(IReadOnlyList<Shape> values, VarDef type, string what, ValueSite site)
    {
        if (type.Values is not null)
        {
            uses?.Meet(values, type.TypeName!, type.Values, site.Locate(0));
        }

        // Several numbers, or several words, are one problem.
        var numbers = values.OfType<Shape.Number>().ToList();
        var words = values.OfType<Shape.Text>().Where(t => t is { Words: not null, Choice: null }).ToList();
        foreach (var value in values.Except(numbers).Except(words))
        {
            Store(value, type, what, site);
        }

        if (numbers.Count > 0)
        {
            Store(numbers is [var number] ? number : new Shape.Number(), type, what, site);
        }

        if (words.Count > 0)
        {
            Store(new Shape.Text([.. words.SelectMany(w => w.Words!).Distinct(StringComparer.Ordinal)]), type, what, site);
        }
    }

    private void Store(Shape value, VarDef type, string what, ValueSite site)
    {
        switch (value, type.VarType)
        {
            case (Shape.Unknown, _):
            case (Shape.Number, VarKind.Integer):
            case (Shape.Flag, VarKind.Boolean):
            case (Shape.Text, VarKind.String) when type.Values is null:
                return;

            case (Shape.Text { Words: { } words }, VarKind.String):
                if (Outside(words, type.Values!) is { Count: > 0 } outside)
                {
                    site.Report(ValueRule.VariableType, $"{what} is {Shape.Describe(type)}, which doesn't include {Quoted(outside)}.{Among(type)}");
                }

                return;

            case (Shape.List list, not (VarKind.String or VarKind.Integer or VarKind.Boolean or VarKind.Record or VarKind.Map)):
                Store(list.Items, type.ItemType!, $"An item of {what}", site);
                return;

            case (Shape.Map map, VarKind.Map) when map.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(type.KeyType!.Values!):
                Store(map.Items, type.ItemType!, $"An entry of {what}", site);
                return;

            case (Shape.Record record, VarKind.Record):
                StoreRecord(record, type, what, site);
                return;
        }

        var hint = (value, type.VarType) switch
        {
            (Shape.Number { Value: 0 }, VarKind.String) => " An unset string is \"\".",
            (Shape.Number { Value: 0 or 1 }, VarKind.Boolean) => " Use true or false.",
            (Shape.Text, VarKind.String) => $" It has to be shown to be one of {Shape.WordList(type.Values!)}.",
            _ => "",
        };
        site.Report(ValueRule.VariableType, $"{what} is {Shape.Describe(type)}, but this stores {value.Describe()} in it.{hint}");
    }

    private void StoreRecord(Shape.Record record, VarDef type, string what, ValueSite site)
    {
        if (type.Fields is not { } fields || record.Fields is not { } values || record.Type == type.TypeName)
        {
            return;
        }

        record.Literal?.Types.Add(type.TypeName!);
        var missing = fields.Keys.Except(values.Keys, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            site.Report(ValueRule.VariableType, $"{what} is '{type.TypeName}', but the record stored in it has no {FieldList(missing)}.");
        }

        var unknown = values.Keys.Except(fields.Keys, StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            site.Report(ValueRule.VariableType, $"{what} is '{type.TypeName}', which has no {FieldList(unknown)}. Its fields are {Shape.WordList([.. fields.Keys])}.");
        }

        foreach (var (name, field) in fields)
        {
            if (values.TryGetValue(name, out var value))
            {
                Store(value, field, $"The field '{name}' of {what}", site);
            }
        }
    }

    // ── Comparing ────────────────────────────────────────────────────────────

    // Two values tested for equality, by ==, != or except().
    private void Compare(IReadOnlyList<Shape> left, IReadOnlyList<Shape> right, ValueSite site)
    {
        if (left.Concat(right).Any(v => v.HoldsRestext))
        {
            site.Report(ValueRule.StoredText,
                $"This compares {Shape.SourceOfText(left.Concat(right))}, which differs by language. Compare a choice value, a number or a bool instead.");
        }

        CompareRecords(left, right, site);
        CompareRecords(right, left, site);
        CompareWords(left, right, site);
        CompareWords(right, left, site, reversed: true);
    }

    // A record literal compared with a declared record names that type's fields, and equals it only when it
    // has all of them.
    private void CompareRecords(IReadOnlyList<Shape> records, IReadOnlyList<Shape> others, ValueSite site)
    {
        foreach (var record in records.OfType<Shape.Record>())
        {
            foreach (var literal in others.OfType<Shape.Record>())
            {
                if (record is not { Type: { } type, Fields: { } fields } || literal is not { Literal: { } use, Fields: { } values })
                {
                    continue;
                }

                use.Types.Add(type);
                if (fields.Keys.Except(values.Keys, StringComparer.Ordinal).ToList() is { Count: > 0 } missing)
                {
                    site.Report(ValueRule.VariableType, $"This compares a '{type}' with a record that leaves out its {FieldList(missing)}, so they can never be equal.");
                }

                if (values.Keys.Except(fields.Keys, StringComparer.Ordinal).ToList() is { Count: > 0 } unknown)
                {
                    site.Report(ValueRule.VariableType,
                        $"This compares a '{type}' with a record, but '{type}' has no {FieldList(unknown)}. Its fields are {Shape.WordList([.. fields.Keys])}.");
                }

                foreach (var (name, value) in values.Where(v => fields.ContainsKey(v.Key)))
                {
                    CompareWords(fields[name], value, site);
                }
            }
        }
    }

    // What the values on one side can never equal, going by the declared type of the other side. Two choices
    // with no word in common are reported from one side only.
    private void CompareWords(IReadOnlyList<Shape> known, IReadOnlyList<Shape> others, ValueSite site, bool reversed = false)
    {
        if (known.Count == 0)
        {
            return;
        }

        Meet(known, [.. known, .. others], site);

        if (ChoiceWords(known) is { Count: > 0 } words)
        {
            var choice = known.First(k => k is Shape.Text { Choice: not null });
            foreach (var other in others)
            {
                var never = other switch
                {
                    Shape.Text { Choice: not null, Words: { } values } when !reversed && !values.Intersect(words, StringComparer.Ordinal).Any() => other.Describe(),
                    Shape.Text { Choice: null, Words: { } values } when Outside(values, words) is { Count: > 0 } outside => Quoted(outside),
                    Shape.Number { Value: { } number } when !words.Contains($"{number}") => other.Describe(),
                    Shape.Number { Value: null } when words.All(w => !long.TryParse(w, out _)) => other.Describe(),
                    Shape.Flag => other.Describe(),
                    _ => null,
                };
                if (never is not null)
                {
                    site.Report(ValueRule.VariableType,
                        $"This compares {choice.Describe()} with {never}, which it can never be. " +
                        $"Its values are {Shape.WordList(words)}{(other is Shape.Number { Value: 0 } ? ", or \"\" when it's unset" : "")}.");
                }
            }
        }
        else if (known.All(k => k is Shape.Number) || known.All(k => k is Shape.Flag))
        {
            foreach (var literals in others.OfType<Shape.Text>().Where(t => t.Choice is null).Select(t => t.Words).OfType<IReadOnlyList<string>>())
            {
                if (literals.Count > 0 && literals.All(w => !long.TryParse(w, out _)) && !(literals is [""] && known.Any(k => k is Shape.Number { DeclaredAsText: true })))
                {
                    site.Report(ValueRule.VariableType, $"This compares {known[0].Describe()} with {Quoted(literals)}, which it can never be.");
                }
            }
        }
    }

    // What is compared with a choice, or with a list of them, is one of its words.
    private void Meet(IReadOnlyList<Shape> known, IReadOnlyList<Shape> others, ValueSite site)
    {
        if (uses is null)
        {
            return;
        }

        foreach (var choice in known.OfType<Shape.Text>().Where(t => t is { Choice: not null, Words: not null }))
        {
            uses.Meet(others, choice.Choice!, choice.Words!, site.Locate(0));
        }

        var items = known.OfType<Shape.List>().SelectMany(l => l.Items).ToList();
        if (items.Count > 0)
        {
            Meet(items, [.. others.OfType<Shape.List>().SelectMany(l => l.Items)], site);
        }
    }

    /// <summary>Tests values against a pattern string, as a <c>match:</c> or <c>countif()</c> does.</summary>
    public void Match(IReadOnlyList<Shape> values, string pattern, ValueSite site)
    {
        // A field pattern ("hearts: >=3") tests records.
        var colon = pattern.IndexOf(':');
        if (colon > 0 && values.Any(v => v is Shape.Record))
        {
            var name = pattern[..colon].Trim();
            var start = pattern.IndexOf(name, StringComparison.Ordinal);
            Match(Field(values, name, site.Locate(start), site), pattern[(colon + 1)..], site.Part(i => i + colon + 1));
            return;
        }

        var operand = pattern.Trim();
        var op = Operators.FirstOrDefault(o => operand.StartsWith(o, StringComparison.Ordinal)) ?? "";
        if (op is not ("" or "=" or "!="))
        {
            return;
        }

        operand = operand[op.Length..].Trim();
        var at = pattern.IndexOf(op, StringComparison.Ordinal) + op.Length;
        at += pattern[at..].Length - pattern[at..].TrimStart().Length;
        if (operand.Contains('{'))
        {
            return; // Only known in play.
        }

        (operand, at) = operand is ['"', .. var inner, '"'] ? (inner, at + 1) : (operand, at);
        Shape tested = operand.Contains("restext://", StringComparison.Ordinal) ? new Shape.Text(FromRestext: true)
            : long.TryParse(operand, out var number) ? new Shape.Number(number)
            : Word(operand, site, at);
        Compare(values, [tested], site);
    }

    private static readonly string[] Operators = [">=", "<=", "!=", "=", ">", "<"];

    /// <summary>The words of a choice no pattern matches, or none when the values aren't all choices.</summary>
    public static IReadOnlyList<string> Unmatched(IReadOnlyList<Shape> values, IReadOnlyList<string> patterns)
    {
        return [.. ChoiceWords(values).Where(word => !patterns.Any(p => Matches(word, p)))];
    }

    // Every word a value can be, when it's known to be a choice's or one of some literals: none when it can be
    // anything else. "" is an unset choice, so it's never listed.
    private static List<string> ChoiceWords(IReadOnlyList<Shape> values) =>
        values.All(v => v is Shape.Text { Words: not null }) && values.Any(v => v is Shape.Text { Choice: not null })
            ? [.. values.Cast<Shape.Text>().SelectMany(t => t.Words!).Where(w => w.Length > 0).Distinct(StringComparer.Ordinal)]
            : [];

    private static bool Matches(string word, string pattern)
    {
        try
        {
            return Patterns.MatchesPattern(StoryValue.Of(word), pattern);
        }
        catch (Exception ex) when (ex is StoryEvalException or FormatException)
        {
            return false;
        }
    }

    // ── Expressions ──────────────────────────────────────────────────────────

    private IReadOnlyList<Shape> Infer(Expr expr, Source source)
    {
        switch (expr)
        {
            case Expr.IntLiteral number:
                return [new Shape.Number(number.Value)];
            case Expr.BoolLiteral:
                return [new Shape.Flag()];
            case Expr.StringLiteral literal:
                return [Literal(literal, source)];
            case Expr.VarRef variable:
                return lets(variable.Name) ?? read(variable.Name) ?? Reported;
            case Expr.TextMapRead read:
                return TextMap(read, source);
            case Expr.PropertyAccess access:
                return Field(Infer(access.Target, source), access.Property, source.Site.Locate(source.Tokens.Of(access).Start), source.Site);
            case Expr.IndexAccess access:
                return Index(Infer(access.Target, source), access.Arg, source);
            case Expr.Unary unary:
                var operand = Infer(unary.Operand, source);
                return unary.Op == "!" ? [new Shape.Flag()]
                    : [new Shape.Number(operand is [Shape.Number { Value: { } value }] ? -value : null)];
            case Expr.Binary binary:
                return Binary(binary, source);
            case Expr.Ternary ternary:
                Infer(ternary.Condition, source);
                return Union(Infer(ternary.WhenTrue, source), Infer(ternary.WhenFalse, source));
            case Expr.MethodCall call:
                return Method(call, source);
            case Expr.FunctionCall call:
                foreach (var arg in call.Args)
                {
                    Infer(arg, source);
                }

                return [new Shape.Number()];
            case Expr.ArrayLiteral array:
                return Array(array, source);
            case Expr.RecordLiteral record:
                return Record(record, source);
            default:
                return NotKnown;
        }
    }

    private Shape Literal(Expr.StringLiteral literal, Source source)
    {
        if (!TemplatePlaceholders.Find(literal.Value).Any(p => !p.IsIcon) && !literal.Value.Contains("restext://", StringComparison.Ordinal))
        {
            return Word(literal.Value, source.Site, source.Tokens.Of(literal).Start + 1);
        }

        return Template(literal.Value, Inside(literal, source), shown: false);
    }

    private static ValueSite Inside(Expr.StringLiteral literal, Source source)
    {
        var offsets = ValueNames.LiteralOffsets(source.Tokens.Of(literal));
        return source.Site.Part(i => offsets[i]);
    }

    private IReadOnlyList<Shape> Field(IReadOnlyList<Shape> records, string name, SourcePlace? place, ValueSite site)
    {
        IReadOnlyList<Shape> result = [];
        foreach (var value in records)
        {
            Use(value, name, place);
            if (value is Shape.Record { Fields: { } fields } record)
            {
                if (!fields.TryGetValue(name, out var field))
                {
                    site.Report(ValueRule.VariableType,
                        $"{(record.Type is null ? "The record" : $"The type '{record.Type}'")} has no field '{name}'. Its fields are {Shape.WordList([.. fields.Keys])}.");
                    field = Reported;
                }

                result = Union(result, field);
            }
            else if (value is Shape.Record or Shape.Unknown)
            {
                result = Union(result, value is Shape.Unknown ? [value] : NotKnown);
            }
            else
            {
                site.Report(ValueRule.VariableType, $"'.{name}' reads a field, but only a record has fields, and this is {value.Describe()}.");
                result = Union(result, Reported);
            }
        }

        return result;
    }

    private void Use(Shape value, string field, SourcePlace? place)
    {
        if (uses is null || place is not { } at)
        {
            return;
        }

        switch (value)
        {
            case Shape.Record { Literal: { } literal }:
                literal.Fields.Add((field, at));
                break;
            case Shape.Record { Type: { } type }:
                uses.Add(new FieldUse(type, field, at));
                break;
            case Shape.Record { Fields: null } or Shape.Unknown:
                uses.Add(new FieldUse(null, field, at));
                break;
        }
    }

    private IReadOnlyList<Shape> Index(IReadOnlyList<Shape> containers, IndexArg arg, Source source)
    {
        var index = Infer(arg, source);
        IReadOnlyList<Shape> result = [];
        foreach (var container in containers)
        {
            switch (container)
            {
                case Shape.Map map when arg is IndexArg.Single { FromEnd: false }:
                    CheckKey(map, index, source.Site);
                    result = Union(result, map.Items);
                    break;
                case Shape.Map:
                    source.Site.Report(ValueRule.VariableType, "A map has no positions: read it by one key.");
                    result = Union(result, Reported);
                    break;
                case Shape.List list:
                    if (index.OfType<Shape.Text>().FirstOrDefault(t => t.Words is { Count: > 0 } words && words.All(w => !long.TryParse(w, out _))) is { } word)
                    {
                        source.Site.Report(ValueRule.VariableType, $"An array is read by position, not by {word.Describe()}.");
                    }

                    result = Union(result, arg is IndexArg.Range ? [list] : list.Items);
                    break;
                case Shape.Text text:
                    result = Union(result, [Part(text)]);
                    break;
                case Shape.Unknown:
                    result = Union(result, [container]);
                    break;
                default:
                    source.Site.Report(ValueRule.VariableType, $"Brackets read an array, a map or a string, and this is {container.Describe()}.");
                    result = Union(result, Reported);
                    break;
            }
        }

        return result;
    }

    // Reads a text map with a key. A name that isn't one is undeclared-variable's to report.
    private IReadOnlyList<Shape> TextMap(Expr.TextMapRead read, Source source)
    {
        var keys = Infer(read.Key, source);
        if (!declared.TextMaps.TryGetValue(read.Name, out var textMap))
        {
            return Reported;
        }

        if (textMap.KeyType is { Values: { } keyWords, TypeName: { } type })
        {
            uses?.Meet(keys, type, keyWords, source.Site.Locate(0));
        }

        foreach (var key in keys.Where(k => !IsKey(k, textMap.KeyType)))
        {
            var problem = key is Shape.Text { Choice: null, Words: { } words } && textMap.KeyType.Values is { } values ? Quoted(Outside(words, values)) : key.Describe();
            source.Site.Report(ValueRule.VariableType,
                $"The text map '{read.Name}' is keyed by {Shape.Describe(textMap.KeyType)}, and {problem} can't be shown to be one.{(textMap.KeyType.Values is null ? "" : Among(textMap.KeyType))}");
        }

        return [new Shape.Text(FromRestext: true, TextMap: read.Name)];
    }

    // An unset choice is a key too, and gives the default. A value nothing is known of may be right.
    private static bool IsKey(Shape key, VarDef type) => (key, type.VarType) switch
    {
        (Shape.Unknown, _) or (Shape.Number, VarKind.Integer) or (Shape.Flag, VarKind.Boolean) => true,
        (Shape.Text { Words: { } words }, VarKind.String) => Outside(words, type.Values!).Count == 0,
        _ => false,
    };

    private IReadOnlyList<Shape> Infer(IndexArg arg, Source source)
    {
        switch (arg)
        {
            case IndexArg.Single single:
                return Infer(single.Value, source);
            case IndexArg.Range range:
                return new[] { range.Start, range.End }.OfType<Expr>().Aggregate((IReadOnlyList<Shape>)[], (all, bound) => Union(all, Infer(bound, source)));
            default:
                return NotKnown;
        }
    }

    // A key has to be shown to be one of the map's: any other word stops the game when it's read.
    private void CheckKey(Shape.Map map, IReadOnlyList<Shape> keys, ValueSite site)
    {
        uses?.Meet(keys, map.KeyType, map.Keys, site.Locate(0));
        foreach (var key in keys)
        {
            var problem = key switch
            {
                Shape.Unknown { Reported: true } => null,
                Shape.Text { Words: [""] } => "the empty string",
                Shape.Text { Words: { } words } when Outside(words, map.Keys) is not { Count: > 0 } => null,
                Shape.Text { Words: { } words, Choice: null } => Quoted(Outside(words, map.Keys)),
                _ => key.Describe(),
            };
            if (problem is not null)
            {
                site.Report(ValueRule.VariableType,
                    $"This map is keyed by '{map.KeyType}' ({Shape.WordList(map.Keys)}), and {problem} can't be shown to be one of its keys.");
            }
        }
    }

    private IReadOnlyList<Shape> Binary(Expr.Binary binary, Source source)
    {
        var left = Infer(binary.Left, source);
        var right = Infer(binary.Right, source);
        switch (binary.Op)
        {
            case "==" or "!=":
                Compare(left, right, source.Site);
                return [new Shape.Flag()];
            case "&&" or "||" or "<" or "<=" or ">" or ">=":
                return [new Shape.Flag()];
            case "+":
                var both = left.Concat(right).ToList();
                return both.Any(v => v is Shape.Text) ? [Joined(both.OfType<Shape.Text>())]
                    : both.OfType<Shape.Unknown>().FirstOrDefault() is { } unknown ? [unknown]
                    : [new Shape.Number()];
            default:
                return [new Shape.Number()];
        }
    }

    private IReadOnlyList<Shape> Method(Expr.MethodCall call, Source source)
    {
        var target = Infer(call.Target, source);
        var args = call.Args.Select(a => Infer(a, source)).ToList();
        var items = target.OfType<Shape.List>().SelectMany(l => l.Items).ToList();
        switch (call.Method)
        {
            case "count" or "length":
                return [new Shape.Number()];

            case "countif":
                if (call.Args is [var pattern] && items.Count > 0)
                {
                    Named(pattern, args[0], source, (text, site) => Match(items, text, site), text => text.Contains(':') ? text[..text.IndexOf(':')].Trim() : null);
                }

                return [new Shape.Number()];

            case "contains":
                // An array contains items, and a string text.
                var searched = args.SelectMany(a => a).ToList();
                if (items.Count > 0)
                {
                    Compare(items, searched, source.Site);
                }
                else if (target.Concat(searched).Any(v => v.HoldsRestext))
                {
                    Compare(target, [.. searched.Where(a => a.HoldsRestext)], source.Site);
                }

                return [new Shape.Flag()];

            case "except" when args is [var removed]:
                Compare(items, [.. removed.SelectMany(r => r is Shape.List list ? list.Items : [r])], source.Site);
                return target;

            case "toSorted":
                if (call.Args is [_, var field])
                {
                    Named(field, args[1], source, (text, site) => Field(items, text, site.Locate(0), site), text => text);
                }

                return target;

            case "shuffled":
                return target;

            case "toLower" or "toUpper" or "replace" or "substr":
                return [Joined(target.Concat(args.SelectMany(a => a)).OfType<Shape.Text>())];

            default:
                return NotKnown;
        }
    }

    // Reads an argument whose text names a field, wherever that text is written in it. Text that comes from a
    // variable is written elsewhere, where nothing says it names a field, so it's a use of unknown type.
    private void Named(Expr arg, IReadOnlyList<Shape> values, Source source, Action<string, ValueSite> read, Func<string, string?> field)
    {
        switch (arg)
        {
            case Expr.StringLiteral literal:
                read(literal.Value, Inside(literal, source));
                break;

            case Expr.Ternary ternary:
                Named(ternary.WhenTrue, values, source, read, field);
                Named(ternary.WhenFalse, values, source, read, field);
                break;

            // The start of joined text can name the field; what follows is only known in play, as a placeholder is.
            case Expr.Binary { Op: "+" } joined when Start(joined) is { } start && field(start.Value) is { } name && name != start.Value:
                read(start.Value + "{}", Inside(start, source));
                break;

            default:
                foreach (var word in values.OfType<Shape.Text>().SelectMany(t => t.Words ?? []))
                {
                    read(word, source.Site with { Locate = _ => null });
                    if (field(word) is { } named && source.Site.Locate(0) is { } place)
                    {
                        uses?.Add(new FieldUse(null, named, place));
                    }
                }

                break;
        }
    }

    // The literal joined text starts with, if it starts with one.
    private static Expr.StringLiteral? Start(Expr expr) => expr switch
    {
        Expr.StringLiteral literal => literal,
        Expr.Binary { Op: "+" } joined => Start(joined.Left),
        _ => null,
    };

    private IReadOnlyList<Shape> Array(Expr.ArrayLiteral array, Source source)
    {
        IReadOnlyList<Shape> items = [];
        foreach (var element in array.Elements)
        {
            if (element is ArrayElement.Spread spread)
            {
                items = Union(items, [.. Infer(spread.Value, source).SelectMany(v => v is Shape.List list ? list.Items : [new Shape.Unknown(v is Shape.Unknown { Reported: true })])]);
                continue;
            }

            var values = Infer(((ArrayElement.Item)element).Value, source);
            if (values.FirstOrDefault(v => v is Shape.List or Shape.Map) is { } nested)
            {
                source.Site.Report(ValueRule.VariableType, $"An array can't hold {nested.Describe()}.{Hint(nested)}");
                values = Reported;
            }

            items = Union(items, values);
        }

        return [new Shape.List(items)];

        static string Hint(Shape nested) => nested is Shape.List ? " To add its items, spread it with '..'." : "";
    }

    private IReadOnlyList<Shape> Record(Expr.RecordLiteral record, Source source)
    {
        var literal = new RecordLiteralUse();
        uses?.Add(literal);
        foreach (var token in source.Tokens.FieldsOf(record))
        {
            if (source.Site.Locate(token.Start) is { } place)
            {
                literal.Fields.Add((token.Text, place));
            }
        }

        var fields = new Dictionary<string, IReadOnlyList<Shape>>(StringComparer.Ordinal);
        foreach (var (name, value) in record.Properties)
        {
            var values = Infer(value, source);
            if (values.Any(v => v.HoldsRecord))
            {
                source.Site.Report(ValueRule.VariableType, $"The field '{name}' holds a record, but a record can't hold another record.");
                values = Reported;
            }

            fields[name] = values;
        }

        return [new Shape.Record(fields, null, literal)];
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>What a value can be when it's one of two.</summary>
    public static IReadOnlyList<Shape> Union(IReadOnlyList<Shape> first, IReadOnlyList<Shape> second) =>
        first.Count == 0 ? second : [.. first.Concat(second).Distinct()];

    // New text made of others: it can be any word, but is still theirs.
    private static Shape.Text Joined(IEnumerable<Shape.Text> parts)
    {
        var all = parts.ToList();
        return new Shape.Text(FromRestext: all.Any(p => p.FromRestext), ShowsChoice: all.Any(p => p.HoldsChoice), TextMap: all.Select(p => p.TextMap).FirstOrDefault(m => m is not null));
    }

    private static Shape.Text Part(Shape.Text text) => Joined([text]);

    // The words that aren't in a declared set. "" is an unset choice, so it's never one of them.
    private static List<string> Outside(IEnumerable<string> words, IReadOnlyList<string> values) =>
        words.Where(w => w.Length > 0 && !values.Contains(w)).ToList();

    private static string Among(VarDef type) => type.TypeName == "string" ? "" : $" Its values are {Shape.WordList(type.Values!)}.";

    private static string Quoted(IReadOnlyCollection<string> words) => Shape.WordList([.. words.Select(w => $"\"{w}\"")]);

    private static string FieldList(IReadOnlyCollection<string> names) =>
        (names.Count == 1 ? "field " : "fields ") + string.Join(", ", names.Select(n => $"'{n}'"));
}

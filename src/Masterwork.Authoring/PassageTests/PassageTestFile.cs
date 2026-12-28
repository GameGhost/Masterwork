using Masterwork.ModuleFormat;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.PassageTests;

/// <summary>
/// Names a link or popup in a step or in <c>offers:</c>, or a text in <c>shows:</c> or <c>hides:</c>. For
/// an action, everything given has to match.
/// </summary>
/// <param name="Key">The restext key of the text, or of the action's label.</param>
/// <param name="Target">The action's <c>target:</c> as its passage writes it.</param>
/// <param name="With">Values of the <c>let</c> or loop variables in scope where it's rendered.</param>
internal sealed record TestReference(string? Key, string? Target, YamlMappingNode? With)
{
    public override string ToString() => string.Join(" ", new[]
    {
        Key,
        Target is null ? null : $"-> {Target}",
        With is null ? null : "with " + string.Join(", ", With.Children.Select(kv => $"{kv.Key}: {kv.Value}")),
    }.OfType<string>());
}

/// <summary>One step of a passage test.</summary>
/// <param name="Line">The 1-based line it starts on.</param>
internal abstract record TestStep(int Line);

/// <summary>Fills inputs, by the variables they set.</summary>
internal sealed record InputStep(YamlMappingNode Values, int Line) : TestStep(Line);

/// <summary>Follows a link.</summary>
internal sealed record FollowStep(TestReference Link, int Line) : TestStep(Line);

/// <summary>Accepts a popup.</summary>
internal sealed record AcceptStep(TestReference Popup, int Line) : TestStep(Line);

/// <summary>Checks what is shown and stored now.</summary>
internal sealed record ExpectStep(
    string? Passage,
    YamlMappingNode? Vars,
    IReadOnlyList<TestReference> Shows,
    IReadOnlyList<TestReference> Hides,
    IReadOnlyList<TestReference> Offers,
    int Line) : TestStep(Line);

/// <summary>One named passage test.</summary>
/// <param name="File">Its file, relative to the module.</param>
/// <param name="Name">Its name, unique in the file.</param>
/// <param name="Start">The passage it starts on.</param>
/// <param name="Vars">The variables it sets before that passage renders.</param>
/// <param name="Draws">The draws it pins, by seed key.</param>
/// <param name="Steps">What it does and checks, in order.</param>
/// <param name="Line">The 1-based line it starts on.</param>
internal sealed record PassageTest(
    string File, string Name, string Start, YamlMappingNode? Vars, YamlMappingNode? Draws, IReadOnlyList<TestStep> Steps, int Line);

/// <summary>
/// Reads passage test files, <c>*.mwtest.yaml</c> anywhere in a module. Specified in
/// <c>docs/passage-tests.md</c>.
/// </summary>
internal static class PassageTestFile
{
    /// <summary>The value of a file's <c>format:</c> field.</summary>
    public const string Format = "mwtest/0.1";

    /// <summary>Every passage test of a module, by file and in the order written.</summary>
    /// <exception cref="InvalidDataException">A file isn't a valid passage test file; the message starts with the file and line.</exception>
    public static IReadOnlyList<PassageTest> ReadAll(ModuleSource module) =>
        module.Files.Values
            .Where(f => f.Path.EndsWith(ModulePackage.PassageTestExtension, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => Read(f.Path, f.Text))
            .ToList();

    private static List<PassageTest> Read(string path, string text)
    {
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException($"{path}:{ex.Start.Line}: isn't valid YAML: {ex.Message}", ex);
        }

        var reader = new Reader(path);
        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            throw new InvalidDataException($"{path}:1: must be a YAML mapping starting with format: '{Format}'.");
        }

        var format = reader.Text(root, "format");
        if (format != Format)
        {
            throw reader.Error(root, format is null ? $"has no format: '{Format}'." : $"has format '{format}'; this version of the tools reads '{Format}'.");
        }

        reader.AllowOnly(root, "a passage test file", "format", "tests");
        var tests = reader.List(root, "tests").Select(reader.Test).ToList();
        if (tests.GroupBy(t => t.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } repeated)
        {
            throw new InvalidDataException($"{path}:{repeated.Last().Line}: another test in this file is named '{repeated.Key}' too.");
        }

        return tests;
    }

    private sealed class Reader(string path)
    {
        public InvalidDataException Error(YamlNode at, string message) => new($"{path}:{at.Start.Line}: {message}");

        public PassageTest Test(YamlNode node)
        {
            var map = Mapping(node, "a test");
            AllowOnly(map, "a test", "name", "start", "vars", "draws", "steps");
            var steps = List(map, "steps").Select(Step).ToList();
            var draws = OptionalMapping(map, "draws");
            foreach (var (key, value) in draws?.Children ?? Enumerable.Empty<KeyValuePair<YamlNode, YamlNode>>())
            {
                if (value is YamlMappingNode or YamlSequenceNode { Children.Count: 0 })
                {
                    throw Error(value, $"the draw '{key}' must be pinned to a number or to the order of a list.");
                }
            }

            return new PassageTest(
                path,
                Text(map, "name") ?? throw Error(map, "a test needs a name:."),
                Text(map, "start") ?? throw Error(map, "a test needs a start: passage."),
                OptionalMapping(map, "vars"),
                draws,
                steps.Count > 0 ? steps : throw Error(map, "a test needs steps:."),
                Line(map));
        }

        private TestStep Step(YamlNode node)
        {
            var map = Mapping(node, "a step");
            if (map.Children.Count != 1)
            {
                throw Error(map, "a step does one thing: input:, follow:, accept: or expect:.");
            }

            var (key, value) = map.Children.First();
            return key.ToString() switch
            {
                "input" => new InputStep(Mapping(value, "input:"), Line(map)),
                "follow" => new FollowStep(Action(value), Line(map)),
                "accept" => new AcceptStep(Action(value), Line(map)),
                "expect" => Expect(Mapping(value, "expect:")),
                var other => throw Error(map, $"'{other}' isn't a step; a step is input:, follow:, accept: or expect:."),
            };
        }

        private ExpectStep Expect(YamlMappingNode map)
        {
            AllowOnly(map, "expect:", "passage", "vars", "shows", "hides", "offers");
            var expect = new ExpectStep(
                Text(map, "passage"),
                OptionalMapping(map, "vars"),
                List(map, "shows").Select(TextReference).ToList(),
                List(map, "hides").Select(TextReference).ToList(),
                List(map, "offers").Select(Action).ToList(),
                Line(map));
            return expect.Passage is null && expect.Vars is not { Children.Count: > 0 } && expect.Shows.Count + expect.Hides.Count + expect.Offers.Count == 0
                ? throw Error(map, "expect: checks nothing.")
                : expect;
        }

        private TestReference Action(YamlNode node)
        {
            if (node is YamlScalarNode { Value: { Length: > 0 } key })
            {
                return new TestReference(key, null, null);
            }

            var map = Mapping(node, "a link or popup");
            AllowOnly(map, "a link or popup", "key", "target", "with");
            var reference = new TestReference(Text(map, "key"), Text(map, "target"), OptionalMapping(map, "with"));
            return reference is { Key: null, Target: null }
                ? throw Error(map, "a link or popup is named by the key: of its label, its target:, or both.")
                : reference;
        }

        private TestReference TextReference(YamlNode node)
        {
            if (node is YamlScalarNode { Value: { Length: > 0 } key })
            {
                return new TestReference(key, null, null);
            }

            var map = Mapping(node, "a text");
            AllowOnly(map, "a text", "key", "with");
            return new TestReference(Text(map, "key") ?? throw Error(map, "a text is named by its key:."), null, OptionalMapping(map, "with"));
        }

        public void AllowOnly(YamlMappingNode map, string what, params string[] fields)
        {
            if (map.Children.Keys.FirstOrDefault(k => !fields.Contains(k.ToString())) is { } unknown)
            {
                throw Error(unknown, $"{what} has no field '{unknown}'; its fields are {string.Join(", ", fields)}.");
            }
        }

        public string? Text(YamlMappingNode map, string field) => Child(map, field) switch
        {
            null => null,
            YamlScalarNode { Value: { Length: > 0 } value } => value,
            var other => throw Error(other, $"{field}: must be a text."),
        };

        public IEnumerable<YamlNode> List(YamlMappingNode map, string field) => Child(map, field) switch
        {
            null => [],
            YamlSequenceNode list => list.Children,
            var other => throw Error(other, $"{field}: must be a list."),
        };

        private YamlMappingNode? OptionalMapping(YamlMappingNode map, string field) =>
            Child(map, field) is { } value ? Mapping(value, $"{field}:") : null;

        private YamlMappingNode Mapping(YamlNode node, string what) =>
            node as YamlMappingNode ?? throw Error(node, $"{what} must be a mapping.");

        private static YamlNode? Child(YamlMappingNode map, string field) => 
            map.Children.TryGetValue(new YamlScalarNode(field), out var value) ? value : null;

        private static int Line(YamlNode node) => (int)node.Start.Line;
    }
}

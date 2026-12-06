using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// One line of a trace file: JSON Lines, one entry per line, in the order they were recorded.
/// <see cref="Kind"/> says which fields are set.
/// </summary>
internal sealed record TraceEntry
{
    /// <summary>The first line: <see cref="Version"/>, <see cref="Module"/>, <see cref="Walks"/>, <see cref="MaxSteps"/>.</summary>
    public const string Header = "trace";

    /// <summary>Starts a locale's walks: <see cref="Locale"/>.</summary>
    public const string LocaleStart = "locale";

    /// <summary>Starts a walk: <see cref="Seed"/>, and <see cref="Error"/> if the session couldn't start.</summary>
    public const string WalkStart = "walk";

    /// <summary>What was shown and stored at this point of the walk: <see cref="Output"/> and <see cref="State"/>.</summary>
    public const string Step = "step";

    /// <summary>The choice taken: <see cref="Action"/>, and <see cref="Error"/> if taking it threw.</summary>
    public const string Choice = "choose";

    /// <summary>A passage rendered alone from the initial state: <see cref="PassageId"/>, and <see cref="Output"/> and <see cref="State"/>, or <see cref="Error"/>.</summary>
    public const string Passage = "passage";

    public required string Kind { get; init; }
    public int? Version { get; init; }
    public string? Module { get; init; }
    public int? Walks { get; init; }
    public int? MaxSteps { get; init; }
    public string? Locale { get; init; }
    public int? Seed { get; init; }
    public string? PassageId { get; init; }
    public string? Action { get; init; }
    public string? Output { get; init; }
    public string? State { get; init; }
    public string? Error { get; init; }
}

/// <summary>Reads and writes <see cref="TraceEntry"/> lines.</summary>
internal static class TraceFile
{
    /// <summary>The trace format this code writes and reads.</summary>
    public const int Version = 1;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Write(TextWriter writer, TraceEntry entry) => writer.WriteLine(JsonSerializer.Serialize(entry, Json));

    /// <exception cref="InvalidDataException">A line isn't a trace entry.</exception>
    public static IEnumerable<TraceEntry> Read(TextReader reader)
    {
        var number = 0;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (line.Length == 0)
            {
                continue;
            }

            TraceEntry? entry;
            try
            {
                entry = JsonSerializer.Deserialize<TraceEntry>(line, Json);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Trace line {number} isn't a trace entry: {ex.Message}", ex);
            }

            yield return entry ?? throw new InvalidDataException($"Trace line {number} is empty.");
        }
    }
}

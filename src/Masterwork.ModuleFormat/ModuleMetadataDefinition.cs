using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <summary>
/// One entry of a module manifest's <c>save_metadata:</c> list: a value the app evaluates and
/// freezes on every save of the module, shown with the save in the saves list.
/// </summary>
public sealed record ModuleMetadataDefinition
{
    /// <summary>
    /// Identifies the value; the app gives its display the class <c>mws-save-meta-{key}</c>. Letters,
    /// digits, <c>-</c> and <c>_</c> only.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>The label shown before the value, in every locale given; empty when the manifest gives none. Interpolated like <see cref="Value"/>.</summary>
    public LocalizedText Label { get; init; } = LocalizedText.None;

    /// <summary>The value, in every locale given, as passage text: <c>{…}</c> placeholders are expressions evaluated when the save is written.</summary>
    public required LocalizedText Value { get; init; }

    /// <summary>The keys the app records for every module itself, which a module's own keys shouldn't reuse.</summary>
    public static readonly IReadOnlyList<string> WellKnownKeys = ["name", "date", "passage", "module", "language"];
}

/// <summary>Reads a module manifest's <c>save_metadata:</c> list.</summary>
internal static partial class SaveMetadataBlock
{
    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex ValidKey();

    /// <summary>Parses <c>save_metadata:</c> from <paramref name="root"/>, keeping manifest order. Empty when absent.</summary>
    public static IReadOnlyList<ModuleMetadataDefinition> Parse(YamlMappingNode root, YamlParseContext ctx)
    {
        if (root.GetSequence("save_metadata", ctx) is not { } seq)
        {
            return [];
        }

        var fields = new List<ModuleMetadataDefinition>();
        foreach (var child in seq.Children)
        {
            if (child is not YamlMappingNode map)
            {
                ctx.Warn("wrong_field_type", $"save_metadata entry: expected a mapping but found a {YamlNodeExtensions.DescribeKind(child)}; skipping it");
                continue;
            }

            map.WarnUnmatchedFields(ctx, "save_metadata entry", "key", "label", "value");

            var key = map.GetString("key", ctx);
            if (string.IsNullOrEmpty(key))
            {
                ctx.Warn("missing_field", "save_metadata entry: missing required field 'key'; skipping it");
                continue;
            }

            if (!ValidKey().IsMatch(key))
            {
                ctx.Warn("invalid_save_metadata_key", $"save_metadata key '{key}' may hold only letters, digits, '-' and '_'; skipping it");
                continue;
            }

            var value = LocalizedText.ReadOptional(map, "value", ctx);
            if (value.IsEmpty)
            {
                ctx.Warn("missing_field", $"save_metadata '{key}': missing required field 'value'; skipping it");
                continue;
            }

            if (ModuleMetadataDefinition.WellKnownKeys.Contains(key))
            {
                ctx.Warn("well_known_save_metadata_key", $"save_metadata key '{key}' is also a key the app records for every save; use another key");
            }

            fields.Add(new ModuleMetadataDefinition { Key = key, Label = LocalizedText.ReadOptional(map, "label", ctx), Value = value });
        }

        return fields;
    }
}

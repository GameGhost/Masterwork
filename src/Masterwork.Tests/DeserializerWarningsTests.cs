using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

// Covers the deserializer's error/warning policy: missing vs. malformed vs. unrecognized fields.
// See PassageYamlParser / YamlNodeExtensions doc comments for the policy this pins down.
public class DeserializerWarningsTests
{
    private static (MwsPassageDoc passage, ModuleWarnings warnings) LoadOne(
        string yaml, string? variablesYaml = null)
    {
        var module = new ModuleLoader().LoadFromSources([yaml], variablesYaml);
        return (module.Passages.Values.Single(), module.Warnings);
    }

    // ── Missing required fields ─────────────────────────────────────────────

    [Fact]
    public void MissingPassageId_Throws()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.3'
            layout: 'narration'
            nodes: []
            """,
        ]));
        Assert.Contains("passage_id", ex.Message);
    }

    [Fact]
    public void MissingLayout_Throws()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.3'
            passage_id: 'P1'
            nodes: []
            """,
        ]));
        Assert.Contains("layout", ex.Message);
    }

    [Fact]
    public void MissingNodeType_Throws()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - value: 'hi'
            """,
        ]));
        Assert.Contains("type", ex.Message);
    }

    [Fact]
    public void MissingRequiredNodeField_Throws()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
            """,
        ]));
        Assert.Contains("value", ex.Message);
    }

    // ── Wrong-shaped required field ──────────────────────────────────────────

    [Fact]
    public void RequiredField_WrongShape_ThrowsWithClearMessage()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
              value:
                nested: 'oops'
            """,
        ]));
        Assert.Contains("value", ex.Message);
        Assert.Contains("mapping", ex.Message);
    }

    // ── Wrong-shaped optional field: warning + fallback ──────────────────────

    [Fact]
    public void WrongTypeOptionalStringField_LogsWarningAndFallsBackToNull()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            title:
              nested: 'oops'
            nodes: []
            """);

        Assert.Null(passage.Title);
        Assert.Contains(warnings.Items, w => w.Kind == "wrong_field_type" && w.Message.Contains("title"));
    }

    [Fact]
    public void WrongTypeTagsField_LogsWarningAndFallsBackToEmpty()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            tags: 'HUB'
            nodes: []
            """);

        Assert.Empty(passage.Tags);
        Assert.Contains(warnings.Items, w => w.Kind == "wrong_field_type" && w.Message.Contains("tags"));
    }

    [Fact]
    public void NonScalarListElement_LogsWarningAndSkipsElement()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            tags:
            - 'HUB'
            - {nested: 'oops'}
            nodes: []
            """);

        Assert.Equal(["HUB"], passage.Tags);
        Assert.Contains(warnings.Items, w => w.Kind == "wrong_field_type" && w.Message.Contains("tags"));
    }

    [Fact]
    public void NonMappingNodeListElement_LogsWarningAndSkipsElement()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
              value: 'hi'
            - 'just a string'
            """);

        var text = Assert.IsType<TextNode>(Assert.Single(passage.Nodes));
        Assert.Equal("hi", text.Value);
        Assert.Contains(warnings.Items, w => w.Kind == "wrong_field_type" && w.Message.Contains("node mapping"));
    }

    // ── Unmatched / unknown fields ───────────────────────────────────────────

    [Fact]
    public void UnmatchedPassageHeaderField_LogsWarning()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            extra_field: 'oops'
            nodes: []
            """);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }

    [Fact]
    public void SuppressHeaderField_IsKnown_SoItLogsNoWarning()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.6'
            passage_id: 'P1'
            suppress:
            - undeclared-variable
            layout: 'narration'
            nodes: []
            """);

        Assert.DoesNotContain(warnings.Items, w => w.Kind == "unmatched_field");
    }

    [Fact]
    public void UnmatchedNodeField_LogsWarning()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
              value: 'hi'
              extra_field: 'oops'
            """);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }

    [Fact]
    public void UnmatchedLocationField_LogsWarning()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'hub'
            location:
              name: 'The Hospital'
              extra_field: 'oops'
            nodes: []
            """);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }

    [Fact]
    public void UnknownNodeType_LogsWarningAndProducesUnknownNode()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'mystery_node'
              foo: 'bar'
            """);

        var node = Assert.IsType<UnknownNode>(Assert.Single(passage.Nodes));
        Assert.Equal("mystery_node", node.Type);
        Assert.Contains(warnings.Items, w => w.Kind == "unknown_node_type" && w.Message.Contains("mystery_node"));
    }

    // ── Malformed bool: friendly error ───────────────────────────────────────

    [Fact]
    public void MalformedBoolField_ThrowsFriendlyError()
    {
        // link/popup's own 'snapshot' field is deliberately NOT strict-bool-only anymore (see
        // GetBoolOrLabel) — 'collapsed' is still a plain strict-bool field, so it's used here to
        // keep covering the "malformed bool throws a friendly error" contract.
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'section'
              collapsed: 'yes'
              content: []
            """,
        ]));
        Assert.Contains("collapsed", ex.Message);
        Assert.Contains("yes", ex.Message);
    }

    // ── Format version drift ─────────────────────────────────────────────────

    [Fact]
    public void UnexpectedFormatVersion_LogsWarning()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.2'
            passage_id: 'P1'
            layout: 'narration'
            nodes: []
            """);

        Assert.Contains(warnings.Items, w => w.Kind == "unexpected_format_version" && w.Message.Contains("mws/0.2"));
    }

    // ── Alignment enum ───────────────────────────────────────────────────────

    [Fact]
    public void ValidAlign_ParsesToEnum()
    {
        var (passage, _) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
              value: 'hi'
              align: 'center'
            """);

        var text = Assert.IsType<TextNode>(Assert.Single(passage.Nodes));
        Assert.Equal(Alignment.Center, text.Align);
    }

    [Fact]
    public void MissingAlign_IsNull()
    {
        var (passage, _) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
              value: 'hi'
            """);

        var text = Assert.IsType<TextNode>(Assert.Single(passage.Nodes));
        Assert.Null(text.Align);
    }

    [Fact]
    public void InvalidAlign_LogsWarningAndFallsBackToNull()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.3'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'text'
              value: 'hi'
              align: 'centre'
            """);

        var text = Assert.IsType<TextNode>(Assert.Single(passage.Nodes));
        Assert.Null(text.Align);
        Assert.Contains(warnings.Items, w => w.Kind == "invalid_enum_value" && w.Message.Contains("centre"));
    }

    // ── VariableManifest ─────────────────────────────────────────────────────

    [Fact]
    public void UnmatchedVariablesYamlField_LogsWarning()
    {
        var module = new ModuleLoader().LoadFromSources([], variablesYaml: """
            standard_variables: []
            variables: {}
            extra_top_level: 'oops'
            """);

        Assert.Contains(module.Warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_top_level"));
    }

    [Fact]
    public void WrongShapedVariableDef_LogsWarningAndSkips()
    {
        var module = new ModuleLoader().LoadFromSources([], variablesYaml: """
            standard_variables: []
            variables:
              round: 'not a mapping'
            """);

        Assert.DoesNotContain("round", module.Variables.Keys);
        Assert.Contains(module.Warnings.Items, w => w.Kind == "wrong_field_type" && w.Message.Contains("round"));
    }

    [Fact]
    public void UnmatchedVariableDefField_LogsWarning()
    {
        var module = new ModuleLoader().LoadFromSources([], variablesYaml: """
            standard_variables: []
            variables:
              round:
                type: 'int'
                default: 0
                extra_field: 'oops'
            """);

        Assert.Contains(module.Warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }

    // ── Audio ─────────────────────────────────────────────────────────────────

    [Fact]
    public void PopupAudio_WrongShape_WarnsAndFallsBackToNull()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'popup'
              content: []
              audio: 'not a mapping'
            """);

        var popup = Assert.IsType<PopupNode>(Assert.Single(passage.Nodes));
        Assert.Null(popup.Audio);
        Assert.Contains(warnings.Items, w => w.Kind == "wrong_field_type" && w.Message.Contains("audio"));
    }

    [Fact]
    public void UnmatchedPassageAudioField_LogsWarning()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            audio:
              music: 'audio://bgm/theme'
              extra_field: 'oops'
            nodes: []
            """);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }

    [Fact]
    public void AudioTrackNode_MissingAsset_Throws()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'audio_track'
            """,
        ]));
        Assert.Contains("asset", ex.Message);
    }

    [Fact]
    public void AudioTrackNode_UnmatchedField_Warns()
    {
        var (_, warnings) = LoadOne("""
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'audio_track'
              asset: 'audio://vo/greeting'
              extra_field: 'oops'
            """);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }

    [Fact]
    public void AudioTrackNode_MalformedAutoplay_ThrowsFriendlyError()
    {
        var ex = Assert.Throws<MwsParseException>(() => new ModuleLoader().LoadFromSources([
            """
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'audio_track'
              asset: 'audio://vo/greeting'
              autoplay: 'soonish'
            """,
        ]));
        Assert.Contains("autoplay", ex.Message);
        Assert.Contains("soonish", ex.Message);
    }

    [Fact]
    public void AudioTrackNode_InvalidBgmBehavior_WarnsAndFallsBackToPause()
    {
        var (passage, warnings) = LoadOne("""
            format: 'mws/0.4'
            passage_id: 'P1'
            layout: 'narration'
            nodes:
            - type: 'audio_track'
              asset: 'audio://vo/greeting'
              bgm_behavior: 'mute'
            """);

        var track = Assert.IsType<AudioTrackNode>(Assert.Single(passage.Nodes));
        Assert.Equal("pause", track.BgmBehavior);
        Assert.Contains(warnings.Items, w => w.Kind == "invalid_enum_value" && w.Message.Contains("mute"));
    }
}

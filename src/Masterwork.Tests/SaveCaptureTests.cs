using Masterwork.App.Shared.Services;
using Masterwork.Engine;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;

namespace Masterwork.Tests;

public class SaveCaptureTests
{
    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private const string Passage = """
        format: 'mws/0.6'
        passage_id: 'Town'
        tags:
        - 'Begins-Here'
        layout: 'narration'
        nodes:
        - type: 'assign'
          var: 'townName'
          expr: '"Haven"'
        - type: 'assign'
          var: 'generation'
          expr: '2'
        - type: 'assign'
          var: 'motto'
          expr: '""'
        - type: 'text'
          value: 'Welcome'
        """;

    private static async Task<GameSessionState> StartedAsync(string saveMetadataYaml, string? language = "en-US")
    {
        var module = new ModuleLoader().LoadFromSources([Passage]);
        var content = await LoadedModuleContent.BuildAsync(module, $"""
            id: 'm'
            title: 'M'
            version: '1.0.0'
            {saveMetadataYaml}
            """, EmptyModuleAssetSource.Instance);
        var state = new GameSessionState();
        state.Start("m", "1.2.3", language, content, new GameSession(content.Module, masterSeed: 1), new SessionVoice("en-US", "reader"));
        return state;
    }

    private const string TownAndGeneration = """
        save_metadata:
        - key: 'town'
          value: '{townName}'
        - key: 'generation'
          label: [{ en-US: 'Generation' }, { fr: 'Génération' }]
          value: [{ en-US: '{generation}' }, { fr: '{generation}e' }]
        """;

    [Fact]
    public async Task TheAutosave_FreezesModuleMetadataAndWellKnownMetadata()
    {
        var state = await StartedAsync(TownAndGeneration);
        var playedUtc = new DateTimeOffset(2026, 12, 6, 20, 0, 0, TimeSpan.Zero);

        var entry = SaveCapture.Entry(state, SaveIds.Autosave("m"), isAutosave: true, name: null, playedUtc, new CapturingLogger());

        Assert.Equal(
            [new ModuleMetadataItem("town", null, "Haven"), new ModuleMetadataItem("generation", "Generation", "2")],
            entry.ModuleMetadata);
        Assert.Equal(SaveIds.Autosave("m"), entry.Id);
        Assert.True(entry.IsAutosave);
        Assert.Null(entry.DisplayName);
        Assert.Equal("m", entry.ModuleId);
        Assert.Equal("1.2.3", entry.ModuleVersion);
        Assert.Equal("Town", entry.LastStateLabel);
        Assert.Equal(playedUtc, entry.LastPlayedUtc);
        Assert.Equal("en-US", entry.Language);
        Assert.Equal(new SessionVoice("en-US", "reader"), entry.Voice);
        Assert.Equal(AppVersion.Display, entry.AppVersion);
    }

    [Fact]
    public async Task SaveAndQuit_FreezesModuleMetadataWithTheName()
    {
        var state = await StartedAsync(TownAndGeneration);

        var entry = SaveCapture.Entry(state, "named", isAutosave: false, name: "Before the flood", DateTimeOffset.UnixEpoch, new CapturingLogger());

        Assert.False(entry.IsAutosave);
        Assert.Equal("Before the flood", entry.DisplayName);
        Assert.Equal(["Haven", "2"], entry.ModuleMetadata!.Select(m => m.Value));
    }

    [Fact]
    public async Task LabelAndValue_AreInThePlaythroughsTextLanguage()
    {
        var state = await StartedAsync(TownAndGeneration, language: "fr-CA");

        var generation = SaveCapture.ModuleMetadata(state, new CapturingLogger())[1];

        Assert.Equal(new ModuleMetadataItem("generation", "Génération", "2e"), generation);
    }

    [Fact]
    public async Task ABlankValue_IsLeftOut_AndABlankLabelIsNone()
    {
        var state = await StartedAsync("""
            save_metadata:
            - key: 'motto'
              value: '{motto}'
            - key: 'spaces'
              value: '  '
            - key: 'town'
              label: '{motto}'
              value: '{townName}'
            """);

        Assert.Equal([new ModuleMetadataItem("town", null, "Haven")], SaveCapture.ModuleMetadata(state, new CapturingLogger()));
    }

    [Fact]
    public async Task AValueThatFailsToEvaluate_IsLeftOutAndLogged()
    {
        var state = await StartedAsync("""
            save_metadata:
            - key: 'harvest'
              value: '{harvest}'
            - key: 'broken'
              value: '{townName +}'
            - key: 'ratio'
              value: '{generation / 0}'
            - key: 'town'
              value: '{townName}'
            """);
        var logger = new CapturingLogger();

        var metadata = SaveCapture.ModuleMetadata(state, logger);

        Assert.Equal(["town"], metadata.Select(m => m.Key));
        Assert.Equal(3, logger.Entries.Count(e => e.Level == LogLevel.Warning));
        Assert.Contains(logger.Entries, e => e.Message.Contains("harvest"));
        Assert.Contains(logger.Entries, e => e.Message.Contains("broken"));
    }

    [Fact]
    public async Task ALabelThatFailsToEvaluate_IsLoggedAndTheValueKeptWithoutIt()
    {
        var state = await StartedAsync("""
            save_metadata:
            - key: 'town'
              label: '{nope}'
              value: '{townName}'
            """);
        var logger = new CapturingLogger();

        Assert.Equal([new ModuleMetadataItem("town", null, "Haven")], SaveCapture.ModuleMetadata(state, logger));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("town"));
    }

    [Fact]
    public async Task AModuleWithoutSaveMetadata_HasNone() =>
        Assert.Empty(SaveCapture.ModuleMetadata(await StartedAsync(""), new CapturingLogger()));
}

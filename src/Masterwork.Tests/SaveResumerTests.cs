using System.Text.Json;
using Masterwork.App.Shared.Services;
using Masterwork.Engine;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Masterwork.Tests;

public class SaveResumerTests
{
    private const string Town = """
        format: 'mws/0.6'
        passage_id: 'Town'
        tags: ['Begins-Here']
        layout: 'narration'
        nodes:
        - type: 'assign'
          var: 'townName'
          expr: '"Haven"'
        - type: 'text'
          value: 'Welcome'
        """;

    // As a v1.0.0 app stored them: the index entry has no voice, module metadata or app version.
    private const string V100Entry = """{"Id":"old","ModuleId":"m","ModuleVersion":"0.7.0","IsAutosave":false,"DisplayName":"Old","LastStateLabel":"Town","LastPlayedUtc":"2026-11-20T00:00:00+00:00","Language":"en-US"}""";

    private static string V100Session(string passageId) =>
        $$$"""{"MasterSeed":1,"Timeline":[{"PassageId":"{{{passageId}}}","Kind":"GameStart","Variables":{"round":{"$type":"int","Value":2}},"SeedOccurrences":{},"DisplayLabel":null,"DiagnosticLabel":null}],"HistoryIndex":0,"ActiveState":null}""";

    private sealed class MemorySaveStore : ISaveStore
    {
        public Dictionary<string, string> Data { get; } = [];

        public Task<string?> LoadAsync(string id) => Task.FromResult(Data.GetValueOrDefault(id));
        public Task<IReadOnlyList<SaveEntry>> ListAsync() => throw new NotSupportedException();
        public Task SaveAsync(SaveEntry entry, string json) => throw new NotSupportedException();
        public Task DeleteAsync(string id) => throw new NotSupportedException();
        public Task ExportAsync(string id, string fileName, string json) => throw new NotSupportedException();
    }

    private sealed class OneModuleStore : IModuleStore
    {
        public async Task<LoadedModuleContent> LoadAsync(string moduleId, string? locale = null) =>
            await LoadedModuleContent.BuildAsync(
                new ModuleLoader().LoadFromSources([Town]), "id: 'm'\ntitle: 'M'\nversion: '1.0.0'\n", EmptyModuleAssetSource.Instance);

        public Task<IReadOnlyList<InstalledModule>> ListAsync() => throw new NotSupportedException();
        public Task<InstalledModule> InstallAsync(byte[] mwmBytes, string sha256, IProgress<(int Done, int Total)>? progress = null) => throw new NotSupportedException();
        public Task DeleteAsync(string moduleId) => throw new NotSupportedException();
    }

    private sealed class NoStyles : IModuleStyleInjector
    {
        public Task ApplyAsync(string? css) => Task.CompletedTask;
    }

    private sealed class ErrorLog : ILogger<SaveResumer>
    {
        public List<Exception?> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                Errors.Add(exception);
            }
        }
    }

    private readonly MemorySaveStore _saves = new();
    private readonly GameSessionState _state = new();
    private readonly ErrorLog _log = new();

    // No JS runtime: only the previous session's preloaded assets need one, and there's no such session here.
    private SaveResumer Resumer() =>
        new(_saves, new OneModuleStore(), _state, new NoStyles(), new FakeAudioPlayer(), js: null!, NullLogger<GameSession>.Instance, _log);

    private static SaveEntry OldEntry => JsonSerializer.Deserialize<SaveEntry>(V100Entry)!;

    [Fact]
    public async Task ASaveFromAV100App_ResumesWhereItLeftOff()
    {
        _saves.Data["old"] = V100Session("Town");

        var error = await Resumer().ResumeAsync(OldEntry);

        Assert.Null(error);
        Assert.Equal("Town", _state.Session!.CurrentRender.PassageId);
        Assert.Equal(StoryValue.Of(2), _state.Session.Variables["round"]);
        Assert.Empty(_log.Errors);
    }

    // Its earlier passages were still played on the old version, so a later floor must see that one.
    [Fact]
    public async Task AResumedSave_KeepsTheModuleVersionItWasStartedOn()
    {
        _saves.Data["old"] = V100Session("Town");

        await Resumer().ResumeAsync(OldEntry);

        Assert.Equal("0.7.0", _state.ModuleVersion);
    }

    [Fact]
    public async Task ASaveWhosePassageNoLongerExists_GivesAnError_LogsIt_AndStartsNothing()
    {
        _saves.Data["old"] = V100Session("Renamed");

        var error = await Resumer().ResumeAsync(OldEntry);

        Assert.StartsWith("Couldn't resume", error);
        Assert.Null(_state.Session);
        Assert.NotNull(Assert.Single(_log.Errors));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData(null)]
    public async Task ASaveThatIsUnreadableOrGone_GivesAnError_AndLogsIt(string? json)
    {
        if (json is not null)
        {
            _saves.Data["old"] = json;
        }

        Assert.NotNull(await Resumer().ResumeAsync(OldEntry));
        Assert.NotNull(Assert.Single(_log.Errors));
    }
}

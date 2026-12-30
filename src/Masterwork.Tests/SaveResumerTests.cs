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

    private sealed class OneModuleStore(IModuleAssetSource assets) : IModuleStore
    {
        public async Task<LoadedModuleContent> LoadAsync(string moduleId, string? locale = null) =>
            await LoadedModuleContent.BuildAsync(
                new ModuleLoader().LoadFromSources([Town]), "id: 'm'\ntitle: 'M'\nversion: '1.0.0'\n", assets);

        public Task<IReadOnlyList<InstalledModule>> ListAsync() => throw new NotSupportedException();
        public Task<InstalledModule> InstallAsync(byte[] mwmBytes, string sha256, IProgress<(int Done, int Total)>? progress = null) => throw new NotSupportedException();
        public Task DeleteAsync(string moduleId) => throw new NotSupportedException();
    }

    private sealed class NoStyles : IModuleStyleInjector
    {
        public Exception? Failure { get; set; }

        public int Removals { get; private set; }

        public Task ApplyAsync(string? css)
        {
            Removals += css is null ? 1 : 0;
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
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
    private readonly NoStyles _styles = new();
    private readonly FakeBlobUrls _urls = new();
    private readonly FakeAudioPlayer _audio = new();

    private SaveResumer Resumer() =>
        new(_saves, new OneModuleStore(_urls.Source("assets/images/a.png")), _state, _styles, _audio, _urls, NullLogger<GameSession>.Instance, _log);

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

    [Fact]
    public async Task AFailureOnceTheSaveIsRestored_LeavesNoSessionActive()
    {
        _saves.Data["old"] = V100Session("Town");
        _styles.Failure = new InvalidOperationException("no page");

        Assert.NotNull(await Resumer().ResumeAsync(OldEntry));
        Assert.Null(_state.Session);
    }

    [Fact]
    public async Task ResumingOverAnActiveGame_ReleasesThePreviousOnesAssets()
    {
        _saves.Data["old"] = V100Session("Town");
        await Resumer().ResumeAsync(OldEntry);
        var previous = Assert.Single(_urls.Live);

        await Resumer().ResumeAsync(OldEntry);

        Assert.NotEqual(previous, Assert.Single(_urls.Live));
        Assert.Equal(_urls.Live.Single(), await _state.Assets.GetAssetUrlAsync("assets/images/a.png", "image/png"));
    }

    [Fact]
    public async Task AResumeThatFails_LeavesTheActiveGamesAssetsUsable()
    {
        _saves.Data["old"] = V100Session("Town");
        await Resumer().ResumeAsync(OldEntry);
        var active = Assert.Single(_urls.Live);

        _saves.Data["old"] = V100Session("Renamed");
        Assert.NotNull(await Resumer().ResumeAsync(OldEntry));

        Assert.Equal(active, Assert.Single(_urls.Live));
        Assert.Equal(active, await _state.Assets.GetAssetUrlAsync("assets/images/a.png", "image/png"));
    }

    [Fact]
    public async Task AFailureOnceTheSaveIsRestored_ReleasesItsAssets()
    {
        _saves.Data["old"] = V100Session("Town");
        _styles.Failure = new InvalidOperationException("no page");

        await Resumer().ResumeAsync(OldEntry);

        Assert.Empty(_urls.Live);
    }

    // Its styles use URLs that are released with its assets.
    [Fact]
    public async Task AFailureOnceTheStylesAreApplied_RemovesThem()
    {
        _saves.Data["old"] = V100Session("Town");
        _audio.StopBgmResult = Task.FromException(new InvalidOperationException("no audio"));
        var removals = _styles.Removals;

        Assert.NotNull(await Resumer().ResumeAsync(OldEntry));

        Assert.Equal(removals + 2, _styles.Removals); // the module has none of its own, so applying them counts as well
        Assert.Empty(_urls.Live);
    }

    [Fact]
    public async Task AReleaseThatFails_StillResumes_AndIsTriedAgain()
    {
        _saves.Data["old"] = V100Session("Town");
        await Resumer().ResumeAsync(OldEntry);
        var previous = Assert.Single(_urls.Live);

        _urls.ReleaseFailure = new InvalidOperationException("no page");
        Assert.Null(await Resumer().ResumeAsync(OldEntry));
        Assert.NotNull(_state.Session);
        Assert.Contains(previous, _urls.Live);

        _urls.ReleaseFailure = null;
        await _state.ReleaseEndedAssetsAsync(_urls);
        Assert.NotEqual(previous, Assert.Single(_urls.Live));
    }

    private sealed class OnePack : IInstalledVoicePacks
    {
        public Task<IReadOnlyList<InstalledVoicePack>> ListAsync() => throw new NotSupportedException();

        public Task<IReadOnlyList<InstalledVoicePack>> ListForModuleAsync(string moduleId) =>
            Task.FromResult<IReadOnlyList<InstalledVoicePack>>([new InstalledVoicePack(new VoicePackManifestParser().Parse("""
                type: 'voices'
                id: 'm.voices'
                title: 'Voices'
                version: '1.0.0'
                for:
                  id: 'm'
                  min_version: '1.0.0'
                voices:
                  en-US:
                  - id: 'reader'
                    name: 'Reader'
                """), EmptyModuleAssetSource.Instance)]);
    }

    private sealed class DefaultSettings : IAppSettingsStore
    {
        public Task<AppSettings> LoadAsync() => Task.FromResult(AppSettings.Default);
        public Task SaveAsync(AppSettings settings) => throw new NotSupportedException();
    }

    // The save started on 0.7.0, but the pack plays with the installed 1.0.0.
    [Fact]
    public async Task AVoicePackThatFitsTheInstalledModule_NarratesASaveFromAnOlderOne()
    {
        _saves.Data["old"] = V100Session("Town");
        await Resumer().ResumeAsync(OldEntry);

        await new NarrationService(_state, new OnePack(), new DefaultSettings()).ActivateAsync();

        Assert.Equal("reader", Assert.Single(_state.Voices).Track.Id);
    }
}

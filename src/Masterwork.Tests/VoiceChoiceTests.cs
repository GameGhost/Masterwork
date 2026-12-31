using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Masterwork.App.Shared.Chrome;
using Masterwork.App.Shared.Pages;
using Masterwork.App.Shared.Services;
using Masterwork.Engine;
using Masterwork.ModuleFormat;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

// The static renderer is in a namespace Blazor marks as internal.
#pragma warning disable BL0006

namespace Masterwork.Tests;

/// <summary>Choosing a game's voice: New Game's pickers and voice step, and changing the voice language in game.</summary>
public class VoiceChoiceTests
{
    private const string Module = "m";

    // A prompt left open would otherwise be waited on forever.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private const string TwoEnglishOneCzech = """
        voices:
          en-US:
          - { id: 'male', name: 'A gentleman' }
          - { id: 'female', name: 'A lady' }
          cs-CZ:
          - { id: 'reader', name: 'Reader' }
        """;

    private const string SharedTrackIds = """
        voices:
          en-US:
          - { id: 'male' }
          - { id: 'female' }
          fr:
          - { id: 'male' }
          - { id: 'female' }
          cs-CZ:
          - { id: 'first' }
          - { id: 'second' }
        """;

    // ── Pickers ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Pickers_ShowShortLanguageNames()
    {
        await using var app = new TestApp(TwoEnglishOneCzech) { TextLanguages = ["en-US", "fr"] };

        await app.OpenNewGameAsync();

        Assert.Equal(["English", "Français"], app.Page.Elements("select")[0].Options);
        Assert.Equal(["None", "Čeština", "English"], app.VoicePicker!.Options);
    }

    [Fact]
    public async Task TheTextPicker_IsHiddenForAModuleWithOneTextLanguage()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);

        await app.OpenNewGameAsync();

        Assert.True(Assert.Single(app.Page.Elements("select")).HasClass("mws-module-voice"));
    }

    [Fact]
    public async Task TheVoicePicker_IsHiddenWithoutNarration()
    {
        await using var app = new TestApp("") { TextLanguages = ["en-US", "fr"] };

        await app.OpenNewGameAsync();

        Assert.Null(app.VoicePicker);
        Assert.Single(app.Page.Elements("select"));
    }

    // ── Options hints ───────────────────────────────────────────────────────

    [Fact]
    public async Task AHint_OpensAndCloses_OneAtATime()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenOptionsOnTheMainMenuAsync();
        Assert.Empty(app.OpenHints);

        await app.PressHintAsync(2);
        Assert.StartsWith("Preselects the narration", Assert.Single(app.OpenHints));
        Assert.Equal(["false", "false", "true"], app.Page.Elements("button", "mws-options-hint").Select(b => b["aria-expanded"]));

        await app.PressHintAsync(0);
        Assert.Equal("The language the menus and help appear in.", Assert.Single(app.OpenHints));

        await app.PressHintAsync(0);
        Assert.Empty(app.OpenHints);
    }

    [Fact]
    public void Sizes_KeepTheNumberAndItsUnitOnOneLine() =>
        Assert.Equal("0.5\u00A0MB", VoicePackService.FormatSize(512 * 1024));

    // ── When the step appears ───────────────────────────────────────────────

    [Fact]
    public async Task SeveralTracks_AsksBeforeAnySessionExists()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenNewGameAsync();

        await app.PlayAsync();

        Assert.Equal(["A gentleman", "A lady"], app.StepTracks);
        Assert.Equal("True", app.Page.Elements("div", "mws-start-new-game").Single()["hidden"]);
        Assert.Null(app.State.Session);
        Assert.Equal("new-game", app.Location);
    }

    [Theory]
    [InlineData("cs-CZ")]
    [InlineData(VoiceSelection.None)]
    public async Task OneTrackOrNone_StartsWithoutAsking(string voice)
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenNewGameAsync();
        await app.Page.ChangeAsync(app.VoicePicker!, voice);

        await app.PlayAsync();

        Assert.Equal("play", app.Location);
        Assert.Equal(new SessionVoice(voice == VoiceSelection.None ? null : voice), app.State.VoiceChoice);
    }

    [Fact]
    public async Task UnreadablePacks_StartWithoutAsking()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenNewGameAsync();
        app.Packs.Failure = new IOException("no disk");

        await app.PlayAsync();

        Assert.Equal("play", app.Location);
        Assert.Equal(new SessionVoice("en-US"), app.State.VoiceChoice);
    }

    [Fact]
    public async Task ResumingASave_StartsWithoutAsking()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.AutosaveAsync(new SessionVoice("en-US", "female"));
        await app.OpenNewGameAsync();
        await app.PlayAsync();

        await app.Page.ClickAsync("Resume");

        Assert.Equal("play", app.Location);
        Assert.Equal(new SessionVoice("en-US", "female"), app.State.VoiceChoice);
    }

    [Fact]
    public async Task Restarting_Asks()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.AutosaveAsync(new SessionVoice("en-US", "female"));
        await app.OpenNewGameAsync();
        await app.PlayAsync();
        Assert.Empty(app.StepTracks);

        await app.Page.ClickAsync("Restart");

        Assert.Equal(["A gentleman", "A lady"], app.StepTracks);
    }

    // ── A voice pack downloaded during Play ─────────────────────────────────

    [Fact]
    public async Task APackDownloadedDuringPlay_OffersItsTracks_AndStaysInstalledAfterBack()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        app.PublishFrenchPack();
        await app.OpenNewGameAsync();
        await app.Page.ChangeAsync(app.VoicePicker!, "fr");

        var play = app.PlayAsync();
        Assert.Empty(app.StepTracks);
        await app.Page.ClickAsync("Download");
        await play.WaitAsync(Limit);

        Assert.Equal(["Lecteur", "Lectrice"], app.StepTracks);

        await app.BackAsync();
        Assert.Equal("fr", app.VoicePicker!["value"]);
        Assert.Single(app.Packs.Installed);

        await app.PlayAsync();
        await app.PickAsync("lectrice");
        await app.Page.ClickAsync("Continue");
        Assert.Equal(new SessionVoice("fr", "lectrice"), app.State.VoiceChoice);
    }

    [Fact]
    public async Task PlayWithoutNarration_StartsWithoutAsking()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        app.PublishFrenchPack();
        await app.OpenNewGameAsync();
        await app.Page.ChangeAsync(app.VoicePicker!, "fr");

        var play = app.PlayAsync();
        await app.Page.ClickAsync("Play without narration");
        await play.WaitAsync(Limit);

        Assert.Equal("play", app.Location);
        Assert.Equal(SessionVoice.Off, app.State.VoiceChoice);
    }

    // ── Preselection and Continue ───────────────────────────────────────────

    [Theory]
    [InlineData(null, "male")]
    [InlineData("female", "female")]
    [InlineData("gone", "male")]
    public async Task TheRememberedTrack_IsPreselected_ElseTheFirst(string? remembered, string expected)
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        if (remembered is not null)
        {
            app.Settings.Current = VoiceSelection.WithTrackPreference(AppSettings.Default, Module, "en-US", remembered);
        }

        await app.OpenNewGameAsync();
        await app.PlayAsync();

        Assert.Equal(expected, app.StepSelection);
    }

    [Fact]
    public async Task Continue_StartsWithTheTrack_KeepsItWithTheSaves_AndRemembersIt()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenNewGameAsync();
        await app.PlayAsync();
        await app.PickAsync("female");

        await app.Page.ClickAsync("Continue");

        var chosen = new SessionVoice("en-US", "female");
        Assert.Equal("play", app.Location);
        Assert.Equal(chosen, app.State.VoiceChoice);
        Assert.Equal(chosen, SaveCapture.Entry(app.State, "save", false, null, DateTimeOffset.UtcNow, NullLogger.Instance).Voice);
        Assert.Equal("female", VoiceSelection.PreferredTrackId(app.Settings.Current, Module, "en-US"));

        await app.Get<NarrationService>().ActivateAsync();
        Assert.Equal("female", app.State.Voice?.Track.Id);
    }

    [Fact]
    public async Task ATrackThatCantBeRemembered_StillPlays()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenNewGameAsync();
        await app.PlayAsync();
        app.Settings.SaveFailure = new IOException("storage full");

        await app.Page.ClickAsync("Continue");

        Assert.Equal(new SessionVoice("en-US", "male"), app.State.VoiceChoice);
    }

    // ── Back ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Back_ReturnsToNewGameAsItWas_WithNoSessionAndTheAutosaveUnchanged()
    {
        await using var app = new TestApp(TwoEnglishOneCzech) { TextLanguages = ["en-US", "fr"] };
        await app.AutosaveAsync(new SessionVoice("cs-CZ", "reader"));
        var saved = Assert.Single(app.Saves.Entries);
        await app.OpenNewGameAsync();
        await app.Page.ChangeAsync(app.Page.Elements("select")[0], "fr");
        await app.Page.ChangeAsync(app.VoicePicker!, "en-US");
        await app.PlayAsync();
        await app.Page.ClickAsync("Restart");
        await app.PickAsync("female");

        await app.BackAsync();

        Assert.Empty(app.StepTracks);
        Assert.Equal("new-game", app.Location);
        Assert.Equal(["fr", "en-US"], app.Page.Elements("select").Select(s => s["value"]));
        Assert.Null(app.State.Session);
        Assert.Equal(saved, Assert.Single(app.Saves.Entries));
        Assert.Equal(0, app.Saves.Writes);
        Assert.Null(VoiceSelection.PreferredTrackId(app.Settings.Current, Module, "en-US"));

        await app.BackAsync();
        Assert.Equal("", app.Location);
    }

    [Fact]
    public async Task TheSystemsBackButton_ReturnsToNewGameToo_ThenLeavesIt()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenNewGameAsync();
        await app.PlayAsync();

        await app.SystemBackAsync();

        Assert.Empty(app.StepTracks);
        Assert.Equal("new-game", app.Location);
        Assert.NotNull(app.VoicePicker);
        Assert.True(app.Get<AppNavigationHistory>().TryGoBack(out var next));
        Assert.Equal("", next);

        await app.SystemBackAsync();
        Assert.Equal("", app.Location);
    }

    // ── Changing the voice language in game ─────────────────────────────────

    [Theory]
    [InlineData("fr", "female")]
    [InlineData("cs-CZ", "first")]
    public async Task ChangingLanguageInGame_KeepsTheTrackId_ElseTakesTheFirst(string language, string expected)
    {
        await using var app = new TestApp(SharedTrackIds);
        // Neither remembered track is used.
        app.Settings.Current = VoiceSelection.WithTrackPreference(
            VoiceSelection.WithTrackPreference(AppSettings.Default, Module, "fr", "male"), Module, "cs-CZ", "second");
        await app.OpenOptionsInGameAsync(new SessionVoice("en-US", "female"));

        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-language").Single(), language);
        Assert.Equal(expected, app.Page.Elements("select", "mws-voice-track").Single()["value"]);
        await app.Page.ClickAsync("Apply");

        Assert.Equal(new SessionVoice(language, expected), app.State.VoiceChoice);
        Assert.Equal(expected, app.State.Voice?.Track.Id);
    }

    [Fact]
    public async Task TurningNarrationOnInGame_TakesTheFirstTrack()
    {
        await using var app = new TestApp(SharedTrackIds);
        app.Settings.Current = VoiceSelection.WithTrackPreference(AppSettings.Default, Module, "fr", "female");
        await app.OpenOptionsInGameAsync(SessionVoice.Off);

        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-language").Single(), "fr");
        await app.Page.ClickAsync("Apply");

        Assert.Equal(new SessionVoice("fr", "male"), app.State.VoiceChoice);
    }

    [Theory]
    [InlineData("lectrice", "lectrice")]
    [InlineData("male", "lecteur")]
    public async Task ChangingToALanguageDownloadedInGame_FollowsTheSameRule(string playing, string expected)
    {
        await using var app = new TestApp("""
            voices:
              en-US:
              - { id: 'male' }
              - { id: 'lectrice' }
            """);
        app.PublishFrenchPack();
        app.Settings.Current = VoiceSelection.WithTrackPreference(
            app.Settings.Current, Module, "fr", expected == "lecteur" ? "lectrice" : "lecteur");
        await app.Get<CatalogService>().FetchAsync(TestApp.Source);
        await app.OpenOptionsInGameAsync(new SessionVoice("en-US", playing));
        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-language").Single(), "fr");

        var apply = app.Page.ClickAsync("Apply");
        await app.Page.ClickAsync("Download");
        await apply.WaitAsync(Limit);

        Assert.Equal(new SessionVoice("fr", expected), app.State.VoiceChoice);
        Assert.Equal(expected, app.State.Voice?.Track.Id);
    }

    // Resumed with "Play without narration": the game still has its own voice, which isn't installed.
    [Fact]
    public async Task AStoredVoiceThatIsntPlaying_KeepsItsTrackWhenItsPackIsDownloaded()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        app.PublishFrenchPack();
        await app.Get<CatalogService>().FetchAsync(TestApp.Source);
        await app.OpenOptionsInGameAsync(new SessionVoice("fr", "lectrice"));
        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-language").Single(), "fr");

        var apply = app.Page.ClickAsync("Apply");
        await app.Page.ClickAsync("Download");
        await apply.WaitAsync(Limit);

        Assert.Equal("lectrice", app.State.Voice?.Track.Id);
    }

    [Fact]
    public async Task AStoredVoiceThatIsntPlaying_SurvivesAnApplyThatLeavesNarrationOff()
    {
        await using var app = new TestApp(TwoEnglishOneCzech);
        await app.OpenOptionsInGameAsync(new SessionVoice("fr", "lectrice"));
        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-language").Single(), "en-US");
        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-track").Single(), "female");
        await app.Page.ChangeAsync(app.Page.Elements("select", "mws-voice-language").Single(), VoiceSelection.None);

        await app.Page.ClickAsync("Apply");

        Assert.Equal(new SessionVoice("fr", "lectrice"), app.State.VoiceChoice);
    }

    /// <summary>The app's own services around one installed module, with a page open on them.</summary>
    private sealed class TestApp : IAsyncDisposable
    {
        public static ContentSource Source { get; } = new("https://example.com/catalog.json", "https://example.com/dl");

        private readonly ServiceProvider _services;
        private readonly Navigation _navigation = new();
        private readonly ModuleStore _modules;
        private readonly Downloader _downloader = new();

        public TestApp(string voices)
        {
            _modules = new ModuleStore($"id: '{Module}'\ntitle: 'M'\nversion: '1.0.0'\n{voices}");
            var js = new Browser();
            _services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IJSRuntime>(js)
                .AddSingleton(new BrowserCrypto(js))
                .AddSingleton<NavigationManager>(_navigation)
                .AddSingleton<AppNavigationHistory>()
                .AddSingleton<IErrorBoundaryLogger, ThrowingErrorLogger>()
                .AddSingleton(TestWhiteLabel.Config)
                .AddSingleton(Source)
                .AddSingleton<IContentDownloader>(_downloader)
                .AddSingleton<IModuleStore>(_modules)
                .AddSingleton<IAssetPackStore, NoAssetPacks>()
                .AddSingleton<IVoicePackStore>(Packs)
                .AddSingleton<IInstalledVoicePacks>(Packs)
                .AddSingleton<ISaveStore>(Saves)
                .AddSingleton<IAppSettingsStore>(Settings)
                .AddSingleton<IAudioPlayer, FakeAudioPlayer>()
                .AddSingleton<IMainMenuTheme>(new MainMenuTheme(typeof(object)))
                .AddSingleton<IAssetResolver, AssetResolver>()
                .AddSingleton<IModuleStyleInjector, JsModuleStyleInjector>()
                .AddSingleton<AudioCoordinator>()
                .AddSingleton<AudioSettingsState>()
                .AddSingleton<GameSessionState>()
                .AddSingleton<SaveResumer>()
                .AddSingleton<SignatureVerifier>()
                .AddSingleton<CatalogService>()
                .AddSingleton<CatalogInstallService>()
                .AddSingleton<ModuleLibrary>()
                .AddSingleton<ThumbnailCache>()
                .AddSingleton<VoicePackService>()
                .AddSingleton<KnownLanguagesService>()
                .AddSingleton<NarrationService>()
                .BuildServiceProvider();
            Page = new PageRenderer(_services, _services.GetRequiredService<ILoggerFactory>());
        }

        public IReadOnlyList<string> TextLanguages { init => _modules.TextLanguages = value; }

        public VoicePackStore Packs { get; } = new();

        public SaveStore Saves { get; } = new();

        public SettingsStore Settings { get; } = new();

        public PageRenderer Page { get; }

        public GameSessionState State => Get<GameSessionState>();

        public string Location => _navigation.ToBaseRelativePath(_navigation.Uri);

        public PageRenderer.Element? VoicePicker => Page.Elements("select", "mws-module-voice").SingleOrDefault();

        /// <summary>The names the voice step offers, or none when it isn't on screen.</summary>
        public IReadOnlyList<string> StepTracks =>
            Page.Elements("div", "mws-voice-step").Count == 0 ? [] : [.. Page.Elements("label").Where(l => l["class"] is null).Select(l => l.Text)];

        /// <summary>The text of every Options hint on screen.</summary>
        public IReadOnlyList<string> OpenHints => [.. Page.Elements("p", "mws-options-hint-text").Select(p => p.Text)];

        public Task PressHintAsync(int index) => Page.ClickAsync(Page.Elements("button", "mws-options-hint")[index]);

        public string? StepSelection => Page.Elements("input").Single(i => i["checked"] == "True")["value"];

        public T Get<T>() where T : notnull => _services.GetRequiredService<T>();

        /// <summary>Opens New Game with the module selected.</summary>
        public async Task OpenNewGameAsync()
        {
            await Page.OpenAsync<StartNewGame>();
            await Page.ClickAsync(Page.Elements("div", "mws-module-tile").Single());
        }

        public Task PlayAsync() => Page.ClickAsync(Page.Elements("button", "mws-scenario-play-button").Single());

        public Task BackAsync() => Page.ClickAsync(Page.Elements("button", "mws-scenario-back-button").Single());

        /// <summary>The browser's or the device's back button, with the main menu behind New Game.</summary>
        public Task SystemBackAsync() => Page.Dispatcher.InvokeAsync(() => _navigation.NavigateAsync("/"));

        public Task PickAsync(string trackId) =>
            Page.ChangeAsync(Page.Elements("input").Single(i => i["value"] == trackId), trackId);

        /// <summary>Leaves an autosave of a game narrated in <paramref name="voice"/>.</summary>
        public async Task AutosaveAsync(SessionVoice voice)
        {
            await StartAsync(voice);
            var entry = SaveCapture.Entry(State, SaveIds.Autosave(Module), true, null, DateTimeOffset.UtcNow, NullLogger.Instance);
            Saves.Add(entry, System.Text.Json.JsonSerializer.Serialize(State.Session!.Serialize()));
            State.Clear();
        }

        public Task OpenOptionsOnTheMainMenuAsync() => Page.OpenAsync<OptionsDialog>(new Dictionary<string, object?>
        {
            ["DialogContext"] = OptionsDialogContext.MainMenu,
            ["OnClose"] = EventCallback.Empty,
        });

        public async Task OpenOptionsInGameAsync(SessionVoice voice)
        {
            await StartAsync(voice);
            await Get<NarrationService>().ActivateAsync();
            await Page.OpenAsync<OptionsDialog>(new Dictionary<string, object?>
            {
                ["DialogContext"] = OptionsDialogContext.InGame,
                ["OnClose"] = EventCallback.Empty,
            });
        }

        private async Task StartAsync(SessionVoice voice)
        {
            var content = await _modules.LoadAsync(Module);
            State.Start(Module, "1.0.0", "en-US", content, new GameSession(content.Module, masterSeed: 1), voice);
        }

        /// <summary>Lists a French voice pack with two tracks in a catalog the player trusts.</summary>
        public void PublishFrenchPack()
        {
            var pack = Zip($"""
                type: 'voices'
                id: 'm.voices.fr'
                title: 'French'
                version: '1.0.0'
                for:
                  id: '{Module}'
                  min_version: '1.0.0'
                voices:
                  fr:
                  - id: 'lecteur'
                    name: 'Lecteur'
                  - id: 'lectrice'
                    name: 'Lectrice'
                """);
            var catalog = CatalogParser.Write(new CatalogDocument
            {
                Format = CatalogFormatVersion.Current,
                Title = "Test",
                Entries =
                [
                    new CatalogEntry
                    {
                        Type = "voices",
                        Id = "m.voices.fr",
                        Title = "French",
                        Version = "1.0.0",
                        Path = "fr.mwvoices",
                        Sha256 = Convert.ToHexString(SHA256.HashData(pack)).ToLowerInvariant(),
                        Size = pack.LongLength,
                        Languages = ["fr"],
                        For = new VoicePackTarget { ModuleId = Module, MinVersion = "1.0.0" },
                    },
                ],
            });
            var signer = SelfSignedCertificateGenerator.Create("Test Signer");
            _downloader.Files[Source.CatalogUrl] = catalog;
            _downloader.Files[Source.SignatureUrl] = DetachedSignature.Sign(catalog, signer);
            _downloader.Files[Source.PackageBaseUrl + "/fr.mwvoices"] = pack;
            Settings.Current = Settings.Current with { TrustedPublisherThumbprints = [signer.GetCertHashString(HashAlgorithmName.SHA256)] };
        }

        private static byte[] Zip(string manifest)
        {
            using var buffer = new MemoryStream();
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var stream = archive.CreateEntry("manifest.yaml").Open();
                stream.Write(Encoding.UTF8.GetBytes(manifest));
            }

            return buffer.ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            await Page.DisposeAsync();
            await _services.DisposeAsync();
        }
    }

    private sealed class Navigation : NavigationManager
    {
        public Navigation() => Initialize("https://app/", "https://app/new-game");

        protected override void NavigateToCore(string uri, NavigationOptions options) => _ = NavigateAsync(uri);

        /// <summary>Goes to <paramref name="uri"/> unless a page prevents it.</summary>
        public async Task NavigateAsync(string uri)
        {
            if (await NotifyLocationChangingAsync(uri, null, isNavigationIntercepted: false))
            {
                Uri = ToAbsoluteUri(uri).ToString();
            }
        }

        protected override void SetNavigationLockState(bool value)
        {
        }
    }

    private sealed class ThrowingErrorLogger : IErrorBoundaryLogger
    {
        public ValueTask LogErrorAsync(Exception exception) => ValueTask.FromException(exception);
    }

    /// <summary>Local storage, with blob URLs for the rest.</summary>
    private sealed class Browser : IJSRuntime
    {
        private readonly Dictionary<string, string> _storage = [];
        private readonly FakeBlobUrls _urls = new();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            switch (identifier)
            {
                // Without the browser's own, hashing falls back to the managed one.
                case "import" when args![0]!.ToString()!.Contains("crypto", StringComparison.OrdinalIgnoreCase):
                    throw new JSException("no crypto");
                case "localStorage.getItem":
                    return ValueTask.FromResult((TValue)(object?)_storage.GetValueOrDefault((string)args![0]!)!);
                case "localStorage.setItem":
                    _storage[(string)args![0]!] = (string)args[1]!;
                    return ValueTask.FromResult<TValue>(default!);
                default:
                    return _urls.InvokeAsync<TValue>(identifier, args);
            }
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    private sealed class Downloader : IContentDownloader
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public Task<byte[]> GetAsync(string url, IProgress<(long Done, long? Total)>? progress = null, CancellationToken cancellationToken = default) =>
            Files.TryGetValue(url, out var bytes) ? Task.FromResult(bytes) : throw new ContentDownloadException($"404: {url}");
    }

    private sealed class ModuleStore(string manifestYaml) : IModuleStore
    {
        public IReadOnlyList<string> TextLanguages { get; set; } = ["en-US"];

        public Task<IReadOnlyList<InstalledModule>> ListAsync()
        {
            var manifest = new ManifestParser().Parse(manifestYaml);
            return Task.FromResult<IReadOnlyList<InstalledModule>>(
            [
                new InstalledModule(manifest.Id, manifest.Version, TextLanguages, "hash", Dependencies: [],
                    VoiceLanguages: [.. manifest.Voices.Select(v => v.Language).Distinct()]) { Metadata = manifest.Metadata },
            ]);
        }

        public Task<LoadedModuleContent> LoadAsync(string moduleId, string? locale = null) =>
            LoadedModuleContent.BuildAsync(new ModuleLoader().LoadFromSources(
            [
                """
                format: 'mws/0.6'
                passage_id: 'Town'
                tags: ['Begins-Here']
                layout: 'narration'
                nodes:
                - type: 'text'
                  value: 'Welcome'
                """,
            ]), manifestYaml, EmptyModuleAssetSource.Instance);

        public Task<InstalledModule> InstallAsync(byte[] mwmBytes, string sha256, IProgress<(int Done, int Total)>? progress = null) => throw new NotSupportedException();
        public Task DeleteAsync(string moduleId) => throw new NotSupportedException();
    }

    private sealed class VoicePackStore : IVoicePackStore
    {
        public List<InstalledVoicePack> Installed { get; } = [];

        /// <summary>Thrown instead of reading any pack.</summary>
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<InstalledVoicePack>> ListAsync() =>
            Failure is null ? Task.FromResult<IReadOnlyList<InstalledVoicePack>>([.. Installed]) : throw Failure;

        public Task<IReadOnlyList<InstalledVoicePack>> ListForModuleAsync(string moduleId) => ListAsync();

        public Task<InstalledVoicePack> InstallAsync(byte[] packageBytes, IProgress<(int Done, int Total)>? progress = null)
        {
            var pack = new InstalledVoicePack(VoicePackStores.ReadManifest(packageBytes).Manifest, EmptyModuleAssetSource.Instance);
            Installed.Add(pack);
            return Task.FromResult(pack);
        }

        public Task DeleteAsync(string packId) => throw new NotSupportedException();
    }

    private sealed class NoAssetPacks : IAssetPackStore
    {
        public Task<IReadOnlyList<InstalledAssetPack>> ListAsync() => Task.FromResult<IReadOnlyList<InstalledAssetPack>>([]);
        public Task<InstalledAssetPack> InstallAsync(byte[] bytes, string sha256, AssetPackInstallSource source, IProgress<(int Done, int Total)>? progress = null) => throw new NotSupportedException();
        public Task<AssetPackPackageContents?> LoadContentAsync(string assetPackId, string version) => throw new NotSupportedException();
        public Task DeleteAsync(string assetPackId, string version) => throw new NotSupportedException();
        public Task<IModuleAssetSource> GetAssetSourceAsync(string assetPackId, string version) => throw new NotSupportedException();
    }

    private sealed class SettingsStore : IAppSettingsStore
    {
        public AppSettings Current { get; set; } = AppSettings.Default;

        /// <summary>Thrown instead of saving.</summary>
        public Exception? SaveFailure { get; set; }

        public Task<AppSettings> LoadAsync() => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings)
        {
            Current = SaveFailure is null ? settings : throw SaveFailure;
            return Task.CompletedTask;
        }
    }

    private sealed class SaveStore : ISaveStore
    {
        private readonly Dictionary<string, (SaveEntry Entry, string Json)> _saves = [];

        public IEnumerable<SaveEntry> Entries => _saves.Values.Select(s => s.Entry);

        /// <summary>How many saves the app wrote or deleted.</summary>
        public int Writes { get; private set; }

        public void Add(SaveEntry entry, string json) => _saves[entry.Id] = (entry, json);

        public Task<IReadOnlyList<SaveEntry>> ListAsync() => Task.FromResult<IReadOnlyList<SaveEntry>>([.. Entries]);

        public Task<string?> LoadAsync(string id) => Task.FromResult<string?>(_saves[id].Json);

        public Task SaveAsync(SaveEntry entry, string json)
        {
            Writes++;
            Add(entry, json);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id)
        {
            Writes++;
            _saves.Remove(id);
            return Task.CompletedTask;
        }

        public Task ExportAsync(string id, string fileName, string json) => throw new NotSupportedException();
    }
}

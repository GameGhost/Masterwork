using Masterwork.ModuleFormat;

namespace Masterwork.Tests;

public class ManifestParserTests
{
    [Fact]
    public void ParsesRequiredFields()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'original.cost_of_disease'
            title: 'The Cost of Disease'
            version: '1.0.0'
            """);

        Assert.Equal("original.cost_of_disease", manifest.Id);
        Assert.Equal("The Cost of Disease", manifest.Title);
        Assert.Equal("1.0.0", manifest.Version);
        Assert.Equal("module", manifest.ModuleType);
        Assert.Null(manifest.Format);
        Assert.Null(manifest.Description);
        Assert.Empty(manifest.Dependencies);
    }

    [Fact]
    public void ParsesTypeAndDescription()
    {
        var manifest = new ManifestParser().Parse("""
            type: 'assets'
            id: 'MFW_Common_Assets'
            title: 'MFW Common Assets'
            version: '1.0.0'
            description: 'Shared icons, audio, and onboarding flow for MFW-family modules.'
            """);

        Assert.Equal("assets", manifest.ModuleType);
        Assert.Equal("Shared icons, audio, and onboarding flow for MFW-family modules.", manifest.Description);
    }

    [Fact]
    public void ParsesFormat_MatchingCurrentVersion_NoWarning()
    {
        var warnings = new ModuleWarnings();
        var manifest = new ManifestParser().Parse($"""
            type: 'module'
            format: '{MwsFormatVersion.Current}'
            id: 'test.module'
            title: 'Test Module'
            version: '1.0.0'
            """, warnings);

        Assert.Equal(MwsFormatVersion.Current, manifest.Format);
        Assert.Empty(warnings.Items);
    }

    [Fact]
    public void ParsesFormat_StaleVersion_Warns()
    {
        var warnings = new ModuleWarnings();
        var manifest = new ManifestParser().Parse("""
            type: 'module'
            format: 'mws/0.3'
            id: 'test.module'
            title: 'Test Module'
            version: '1.0.0'
            """, warnings);

        Assert.Equal("mws/0.3", manifest.Format);
        Assert.Contains(warnings.Items, w => w.Kind == "unexpected_format_version");
    }

    [Fact]
    public void ParsesDependencies()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'original.cost_of_disease'
            title: 'The Cost of Disease'
            version: '1.0.0'
            dependencies:
            - id: 'MFW_Common_Assets'
              version: '>=1.0.0'
            """);

        var dep = Assert.Single(manifest.Dependencies);
        Assert.Equal("MFW_Common_Assets", dep.Id);
        Assert.Equal(">=1.0.0", dep.Version);
    }

    [Fact]
    public void MissingRequiredField_Throws()
    {
        Assert.Throws<MwsParseException>(() => new ManifestParser().Parse("""
            title: 'Missing an id'
            version: '1.0.0'
            """));
    }

    [Fact]
    public void UnmatchedField_Warns()
    {
        var warnings = new ModuleWarnings();
        new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            unexpected_field: 'oops'
            """, warnings);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field");
    }

    // ── localized title/description, thumbnail, info, entry, passages paths ─

    private const string LocalizedManifestYaml = """
        id: 'renegade.cost_of_disease'
        version: '0.1.0'
        languages:
          - 'en-US'
          - 'es'
        title:
          - en-US: 'The Cost of Disease'
          - es: 'El Costo de la Enfermedad'
        description:
          - en-US: 'A village beset by fever.'
        thumbnail:
          image: 'image://MFW_Scenario_1'
          border-inactive: 'image://MFW_Scenario_Unelected_Border'
          border-active: 'image://MFW_Scenario_Selected_Border'
        info:
          players-min: 2
          players-max: 4
          playtime:
          - en-US: '180 minutes'
          - es: '180 minutos'
        entry: 'Setup_01_PlayerCountSelect'
        passages: 'passages'
        passages_override: 'passages-override'
        style: 'assets/style.css'
        dependencies: []
        """;

    [Fact]
    public void LocalizedTitle_ResolvesToDefaultLocale_WhenNoPreferenceGiven()
    {
        var manifest = new ManifestParser().Parse(LocalizedManifestYaml);

        Assert.Equal("The Cost of Disease", manifest.Title);
        Assert.Equal("A village beset by fever.", manifest.Description);
    }

    [Fact]
    public void LocalizedTitle_ResolvesToPreferredLocale_WhenAvailable()
    {
        var manifest = new ManifestParser().Parse(LocalizedManifestYaml, preferredLocale: "es");

        Assert.Equal("El Costo de la Enfermedad", manifest.Title);
    }

    [Fact]
    public void LocalizedTitle_FallsBackToDefault_WhenPreferredLocaleMissing()
    {
        // "description" only has an en-US entry; requesting "es" should still resolve via the
        // ModuleLocales.Default fallback rather than coming back null.
        var manifest = new ManifestParser().Parse(LocalizedManifestYaml, preferredLocale: "es");

        Assert.Equal("A village beset by fever.", manifest.Description);
    }

    [Fact]
    public void Metadata_ResolvesEachFieldInTheLocaleAskedFor_AfterOneParse()
    {
        var metadata = new ManifestParser().Parse(LocalizedManifestYaml).Metadata;

        Assert.Equal("El Costo de la Enfermedad", metadata.TitleIn("es"));
        Assert.Equal("180 minutos", metadata.PlaytimeIn("es"));
        Assert.Equal("The Cost of Disease", metadata.TitleIn("en-US"));
        Assert.Equal("180 minutes", metadata.PlaytimeIn("en-us"));
    }

    [Fact]
    public void Metadata_FallsBackPerField_ToTheDefaultLocaleThenTheFirstEntry()
    {
        var metadata = new ManifestParser().Parse("""
            id: 'x'
            title:
              - es: 'El Título'
              - fr-FR: 'Le Titre'
            description:
              - es: 'Descripción'
            version: '1.0.0'
            default_locale: 'fr-FR'
            """).Metadata;

        Assert.Equal("Le Titre", metadata.TitleIn("de-DE"));
        Assert.Equal("Descripción", metadata.DescriptionIn("de-DE"));
        Assert.Null(metadata.PlaytimeIn("de-DE"));
    }

    [Fact]
    public void Metadata_WithNoExactLocale_MatchesTheLanguage_AndAnExactMatchWins()
    {
        var metadata = new ManifestParser().Parse("""
            id: 'x'
            title:
              - en-US: 'A Time of War'
              - fr-CA: 'Temps de guerre (Canada)'
              - fr: 'Temps de guerre'
            description:
              - en-US: 'The war comes.'
              - fr-CA: 'La guerre arrive.'
            version: '1.0.0'
            """).Metadata;

        Assert.Equal("Temps de guerre", metadata.TitleIn("fr"));
        Assert.Equal("Temps de guerre (Canada)", metadata.TitleIn("fr-CA"));
        Assert.Equal("Temps de guerre", metadata.TitleIn("fr-BE"));
        Assert.Equal("La guerre arrive.", metadata.DescriptionIn("fr"));
        Assert.Equal("The war comes.", metadata.DescriptionIn("de"));
    }

    [Fact]
    public void Metadata_PlainScalars_ResolveTheSameInEveryLocale()
    {
        var metadata = new ManifestParser().Parse("""
            id: 'x'
            title: 'Plain Title'
            version: '1.0.0'
            description: 'Plain description'
            """).Metadata;

        Assert.Equal("Plain Title", metadata.TitleIn("fr-CA"));
        Assert.Equal("Plain description", metadata.DescriptionIn(null));
        Assert.Empty(metadata.Locales);
    }

    [Fact]
    public void Metadata_Locales_ListsEveryLocaleAnyFieldDeclares_InFirstSeenOrder()
    {
        var metadata = new ManifestParser().Parse(LocalizedManifestYaml).Metadata;

        Assert.Equal(["en-US", "es"], metadata.Locales);
    }

    // ── default_locale: ──────────────────────────────────────────────────────

    [Fact]
    public void DefaultLocale_NotDeclared_FallsBackToModuleLocalesDefault()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            """);

        Assert.Equal(ModuleLocales.Default, manifest.DefaultLocale);
    }

    [Fact]
    public void DefaultLocale_Declared_IsParsed()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            default_locale: 'fr-FR'
            """);

        Assert.Equal("fr-FR", manifest.DefaultLocale);
    }

    [Fact]
    public void DefaultLocale_Declared_IsLocalizedFieldFallbackTarget()
    {
        // Neither preferredLocale ("de-DE") nor ModuleLocales.Default ("en-US") has an entry — only
        // the manifest's own declared default_locale ("fr-FR") does. Confirms the fallback chain
        // actually consults the manifest's own default, not the hardcoded engine-wide one.
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title:
              - fr-FR: 'Le Titre'
              - es: 'El Título'
            version: '1.0.0'
            default_locale: 'fr-FR'
            """, preferredLocale: "de-DE");

        Assert.Equal("Le Titre", manifest.Title);
    }

    [Fact]
    public void ParsesThumbnailInfoEntryAndPassagePaths()
    {
        var manifest = new ManifestParser().Parse(LocalizedManifestYaml);

        Assert.Equal(["en-US", "es"], manifest.Languages);
        Assert.NotNull(manifest.Thumbnail);
        Assert.Equal("image://MFW_Scenario_1", manifest.Thumbnail!.Image);
        Assert.Equal("image://MFW_Scenario_Unelected_Border", manifest.Thumbnail.BorderInactive);
        Assert.Equal("image://MFW_Scenario_Selected_Border", manifest.Thumbnail.BorderActive);

        Assert.NotNull(manifest.Info);
        Assert.Equal(2, manifest.Info!.PlayersMin);
        Assert.Equal(4, manifest.Info.PlayersMax);
        Assert.Equal("180 minutes", manifest.Info.Playtime);

        Assert.Equal("Setup_01_PlayerCountSelect", manifest.Entry);
        Assert.Equal("passages", manifest.PassagesPath);
        Assert.Equal("passages-override", manifest.PassagesOverridePath);
        Assert.Equal("assets/style.css", manifest.StylePath);
    }

    [Fact]
    public void PassagesPaths_DefaultWhenNotDeclared()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            """);

        Assert.Equal("passages", manifest.PassagesPath);
        Assert.Equal("passages-override", manifest.PassagesOverridePath);
        Assert.Equal("assets/style.css", manifest.StylePath);
        Assert.Null(manifest.Thumbnail);
        Assert.Null(manifest.Info);
        Assert.Null(manifest.Entry);
        Assert.Empty(manifest.Languages);
    }

    [Fact]
    public void PlainScalarTitle_StillWorks_AlongsideLocalizedFields()
    {
        // Backward compat: a module that hasn't adopted localized title/description at all.
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'Plain Title'
            version: '1.0.0'
            description: 'Plain description'
            """);

        Assert.Equal("Plain Title", manifest.Title);
        Assert.Equal("Plain description", manifest.Description);
    }

    // ── audio: section ────────────────────────────────────────────────────────

    [Fact]
    public void ParsesAudioSection_DefaultTracksAndOrder()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            audio:
              music:
                default_tracks:
                - 'audio://bgm/theme_a'
                - 'audio://bgm/theme_b'
                order: 'shuffle'
            """);

        Assert.NotNull(manifest.Audio);
        Assert.NotNull(manifest.Audio!.Music);
        Assert.Equal(["audio://bgm/theme_a", "audio://bgm/theme_b"], manifest.Audio.Music!.DefaultTracks);
        Assert.Equal("shuffle", manifest.Audio.Music.Order);
    }

    [Fact]
    public void MusicOrder_DefaultsToSequence_WhenNotDeclared()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            audio:
              music:
                default_tracks: []
            """);

        Assert.Equal("sequence", manifest.Audio!.Music!.Order);
    }

    [Fact]
    public void ParsesAudioSfxBuckets()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            audio:
              sfx:
                transition:
                - 'audio://sfx/page_turn_1'
                popup_open:
                - 'audio://sfx/popup_open'
                popup_close:
                - 'audio://sfx/popup_close'
                click:
                - 'audio://sfx/ui_click'
            """);

        Assert.NotNull(manifest.Audio!.Sfx);
        Assert.Equal(["audio://sfx/page_turn_1"], manifest.Audio.Sfx!.Transition);
        Assert.Equal(["audio://sfx/popup_open"], manifest.Audio.Sfx.PopupOpen);
        Assert.Equal(["audio://sfx/popup_close"], manifest.Audio.Sfx.PopupClose);
        Assert.Equal(["audio://sfx/ui_click"], manifest.Audio.Sfx.Click);
    }

    [Fact]
    public void AudioSection_AbsentByDefault()
    {
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            """);

        Assert.Null(manifest.Audio);
    }

    [Fact]
    public void AudioMusicOrder_InvalidValue_WarnsAndFallsBackToSequence()
    {
        var warnings = new ModuleWarnings();
        var manifest = new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            audio:
              music:
                default_tracks: []
                order: 'random'
            """, warnings);

        Assert.Equal("sequence", manifest.Audio!.Music!.Order);
        Assert.Contains(warnings.Items, w => w.Kind == "invalid_enum_value" && w.Message.Contains("random"));
    }

    [Fact]
    public void UnmatchedAudioField_Warns()
    {
        var warnings = new ModuleWarnings();
        new ManifestParser().Parse("""
            id: 'x'
            title: 'X'
            version: '1.0.0'
            audio:
              extra_field: 'oops'
            """, warnings);

        Assert.Contains(warnings.Items, w => w.Kind == "unmatched_field" && w.Message.Contains("extra_field"));
    }
}

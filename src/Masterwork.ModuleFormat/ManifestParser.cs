using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using YamlDotNet.RepresentationModel;

namespace Masterwork.ModuleFormat;

/// <inheritdoc cref="IManifestParser"/>
public sealed class ManifestParser : IManifestParser
{
    private readonly ILogger<ManifestParser> _logger;

    /// <summary>Creates a parser that discards log output.</summary>
    public ManifestParser() : this(NullLogger<ManifestParser>.Instance)
    {
    }

    /// <summary>Creates a parser that logs through <paramref name="logger"/>.</summary>
    public ManifestParser(ILogger<ManifestParser> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    public ModuleManifest Parse(string yamlText, ModuleWarnings? warnings = null, string? preferredLocale = null)
    {
        var ctx = new YamlParseContext(warnings, "manifest.yaml", _logger);

        var stream = new YamlStream();
        stream.Load(new StringReader(yamlText));
        var root = (YamlMappingNode)stream.Documents[0].RootNode;

        // Read before any localized field below, so a module's own custom default_locale (rather
        // than the hardcoded ModuleLocales.Default) is what title/description/playtime fall back to
        // when preferredLocale doesn't have an entry.
        var defaultLocale = root.GetString("default_locale", ctx) ?? ModuleLocales.Default;

        var dependencies = new List<ModuleDependency>();
        if (root.GetSequence("dependencies", ctx) is { } seq)
        {
            foreach (var child in seq.Children)
            {
                if (child is not YamlMappingNode depMap)
                {
                    ctx.Warn("wrong_field_type", $"dependencies entry: expected a mapping but found a {YamlNodeExtensions.DescribeKind(child)}; skipping it");
                    continue;
                }

                dependencies.Add(new ModuleDependency
                {
                    Id = depMap.GetRequiredString("id", ctx),
                    Version = depMap.GetString("version", ctx),
                });
                depMap.WarnUnmatchedFields(ctx, "dependencies entry", "id", "version");
            }
        }

        ModuleThumbnail? thumbnail = null;
        if (root.GetMapping("thumbnail", ctx) is { } thumbMap)
        {
            thumbnail = new ModuleThumbnail
            {
                Image = thumbMap.GetString("image", ctx),
                BorderInactive = thumbMap.GetString("border-inactive", ctx),
                BorderActive = thumbMap.GetString("border-active", ctx),
            };
            thumbMap.WarnUnmatchedFields(ctx, "thumbnail", "image", "border-inactive", "border-active");
        }

        var playtime = LocalizedText.None;
        ModuleInfo? info = null;
        if (root.GetMapping("info", ctx) is { } infoMap)
        {
            playtime = LocalizedText.ReadOptional(infoMap, "playtime", ctx);
            info = new ModuleInfo
            {
                PlayersMin = infoMap.GetInt("players-min", ctx),
                PlayersMax = infoMap.GetInt("players-max", ctx),
                Playtime = playtime.Resolve(preferredLocale, defaultLocale),
            };
            infoMap.WarnUnmatchedFields(ctx, "info", "players-min", "players-max", "playtime");
        }

        ModuleAudioManifest? audio = null;
        if (root.GetMapping("audio", ctx) is { } audioMap)
        {
            ModuleMusicManifest? music = null;
            if (audioMap.GetMapping("music", ctx) is { } musicMap)
            {
                var order = musicMap.GetString("order", ctx) ?? "sequence";
                if (order is not ("sequence" or "shuffle"))
                {
                    ctx.Warn("invalid_enum_value", $"audio.music.order has unrecognized value '{order}'; falling back to 'sequence'");
                    order = "sequence";
                }

                music = new ModuleMusicManifest
                {
                    DefaultTracks = musicMap.GetStringList("default_tracks", ctx),
                    Order = order,
                };
                musicMap.WarnUnmatchedFields(ctx, "audio.music", "default_tracks", "order");
            }

            ModuleSfxManifest? sfx = null;
            if (audioMap.GetMapping("sfx", ctx) is { } sfxMap)
            {
                sfx = new ModuleSfxManifest
                {
                    Transition = sfxMap.GetStringList("transition", ctx),
                    PopupOpen = sfxMap.GetStringList("popup_open", ctx),
                    PopupClose = sfxMap.GetStringList("popup_close", ctx),
                    Click = sfxMap.GetStringList("click", ctx),
                };
                sfxMap.WarnUnmatchedFields(ctx, "audio.sfx", "transition", "popup_open", "popup_close", "click");
            }

            audio = new ModuleAudioManifest { Music = music, Sfx = sfx };
            audioMap.WarnUnmatchedFields(ctx, "audio", "music", "sfx");
        }

        var format = root.GetString("format", ctx);
        if (format is not null && format != MwsFormatVersion.Current)
        {
            ctx.Warn("unexpected_format_version", $"manifest declares format '{format}', expected '{MwsFormatVersion.Current}' — may be stale output from an older extractor/hand-authored file");
        }

        var title = LocalizedText.ReadRequired(root, "title", ctx);
        var description = LocalizedText.ReadOptional(root, "description", ctx);

        var version = root.GetRequiredString("version", ctx);

        var manifest = new ModuleManifest
        {
            Id = root.GetRequiredString("id", ctx),
            Title = title.Resolve(preferredLocale, defaultLocale)!,
            Version = version,
            ModuleType = root.GetString("type", ctx) ?? "module",
            Format = format,
            Description = description.Resolve(preferredLocale, defaultLocale),
            Metadata = new PackageMetadata(title, description, playtime, defaultLocale),
            Dependencies = dependencies,
            Languages = root.GetStringList("languages", ctx),
            Thumbnail = thumbnail,
            Info = info,
            Audio = audio,
            Voices = VoicesBlock.Parse(root, ctx),
            SaveMetadata = SaveMetadataBlock.Parse(root, ctx),
            SavesMinVersion = SavesBlock.ParseMinVersion(root, version, ctx),
            AppMinVersion = MinVersionBlock.Parse(root, "app", ctx),
            Entry = root.GetString("entry", ctx),
            PassagesPath = root.GetString("passages", ctx) ?? "passages",
            PassagesOverridePath = root.GetString("passages_override", ctx) ?? "passages-override",
            StylePath = root.GetString("style", ctx) ?? "assets/style.css",
            DefaultLocale = defaultLocale,
        };

        root.WarnUnmatchedFields(ctx, "manifest.yaml",
            "type", "format", "id", "title", "version", "description", "dependencies",
            "languages", "thumbnail", "info", "audio", "voices", "entry", "passages", "passages_override", "style",
            "default_locale", "save_metadata", "saves", "app");

        _logger.LogDebug("Parsed manifest '{Id}' v{Version} ({DependencyCount} dependencies)", manifest.Id, manifest.Version, dependencies.Count);
        return manifest;
    }
}

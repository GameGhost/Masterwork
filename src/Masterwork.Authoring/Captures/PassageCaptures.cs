using Masterwork.Authoring.Names;
using Masterwork.Authoring.PassageTests;
using Masterwork.Authoring.Traces;
using Masterwork.Engine;
using Masterwork.Engine.Rendering;
using Masterwork.Engine.Session;
using Masterwork.ModuleFormat;
using YamlDotNet.RepresentationModel;

namespace Masterwork.Authoring.Captures;

/// <summary>The button that opens a popup.</summary>
/// <param name="Label">Its label as shown.</param>
/// <param name="Index">Its place, from 0, among the passage's popup buttons with that label.</param>
public sealed record PopupTrigger(string Label, int Index);

/// <summary>One passage to capture in one locale, with the save that opens it.</summary>
/// <param name="Name">The capture's name, from the module's list.</param>
/// <param name="Start">The passage.</param>
/// <param name="Locale">The locale.</param>
/// <param name="Save">A playthrough that has just opened the passage, or <see langword="null"/> when it can't be opened.</param>
/// <param name="ShowsPopup">Whether it's captured with a popup open, whichever way the popup opens.</param>
/// <param name="PopupToOpen">The popup to open first, or <see langword="null"/> when there's none or it displays by itself.</param>
/// <param name="Error">Why it can't be opened, or <see langword="null"/>.</param>
public sealed record PassageCapture(string Name, string Start, string Locale, SessionSave? Save, bool ShowsPopup, PopupTrigger? PopupToOpen, string? Error);

/// <summary>
/// The passages a module lists for screen captures, in its <c>*.mwcaptures.yaml</c> files. The format is
/// specified in <c>docs/passage-captures.md</c>.
/// </summary>
public static class PassageCaptures
{
    /// <summary>The value of a file's <c>format:</c> field.</summary>
    public const string Format = "mwcaptures/0.1";

    // A save holds no pinned draws, so its seed settles them: the same in every run and locale.
    private const long MasterSeed = 1;

    private sealed record Listed(string Name, string Start, YamlMappingNode? Vars, ListedPopup? Popup, int Line);

    private sealed record ListedPopup(string Key, string? Layout);

    /// <summary>Every capture of <paramref name="module"/>, in the order listed and in each locale it ships.</summary>
    /// <param name="module">The module.</param>
    /// <param name="assetPacks">The asset packs it depends on.</param>
    /// <exception cref="InvalidDataException">A list isn't valid, or the module depends on an asset pack that isn't among <paramref name="assetPacks"/>.</exception>
    public static IReadOnlyList<PassageCapture> Of(ModuleSource module, IReadOnlyList<ModuleSource> assetPacks)
    {
        var listed = module.Files.Values
            .Where(f => f.Path.EndsWith(ModulePackage.CaptureListExtension, StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => Read(f.Path, f.Text))
            .ToList();
        if (listed.Count == 0)
        {
            return [];
        }

        var playable = PlayableModule.FromSource(module, assetPacks);
        var loaded = playable.Locales.Select(l => (Locale: l, Module: playable.Load(l))).ToList();
        return listed.SelectMany(capture => loaded.Select(l => Open(capture, l.Locale, l.Module))).ToList();
    }

    // A module's own error can be of any type, as when a passage divides by zero.
    private static PassageCapture Open(Listed capture, string locale, LoadedModule module)
    {
        try
        {
            var session = new GameSession(module, MasterSeed, new TestValues(module).Given(capture.Vars), capture.Start);
            if (session.CurrentRender.PassageId is var shown && shown != capture.Start)
            {
                throw new TestValueException($"it goes on to {shown} from this state");
            }

            var popups = session.CurrentRender.Actions.OfType<RenderedPopup>().ToList();
            var covered = popups.Any(p => p.AutoDisplay);
            var trigger = capture.Popup is { } popup ? Trigger(popup, popups, covered) : null;
            return new PassageCapture(capture.Name, capture.Start, locale, session.Serialize(), covered || trigger is not null, trigger, Error: null);
        }
        catch (Exception ex)
        {
            return new PassageCapture(capture.Name, capture.Start, locale, Save: null, ShowsPopup: false, PopupToOpen: null, ex.Message);
        }
    }

    private static PopupTrigger Trigger(ListedPopup named, List<RenderedPopup> popups, bool covered)
    {
        var matches = popups.Where(p => p.Source is PopupNode { LabelSource: { } label } &&
            ModuleScanner.RestextReference().Matches(label).Any(m => m.Groups[1].Value == named.Key) &&
            (named.Layout is null || named.Layout == p.Layout)).ToList();
        if (matches.Count != 1)
        {
            var what = $"labelled {named.Key}{(named.Layout is null ? "" : $" with the layout '{named.Layout}'")}";
            throw new TestValueException(matches.Count == 0 ? $"it has no popup {what}" : $"it has {matches.Count} popups {what}; tell them apart with layout:");
        }

        return covered
            ? throw new TestValueException($"the popup labelled {named.Key} can't be opened, because one that displays by itself covers it")
            : new PopupTrigger(matches[0].Label!, popups.Where(p => p.Label == matches[0].Label).ToList().IndexOf(matches[0]));
    }

    private static List<Listed> Read(string path, string text)
    {
        var reader = new ListFileReader(path);
        var captures = reader.Items(text, "a capture list", Format, "captures").Select(node =>
        {
            var map = reader.Mapping(node, "a capture");
            reader.AllowOnly(map, "a capture", "name", "start", "vars", "popup");
            return new Listed(
                reader.Text(map, "name") ?? throw reader.Error(map, "a capture needs a name:."),
                reader.Text(map, "start") ?? throw reader.Error(map, "a capture needs a start: passage."),
                reader.OptionalMapping(map, "vars"),
                Popup(reader, map),
                ListFileReader.Line(map));
        }).ToList();
        reader.RequireUniqueNames("capture", captures.Select(c => (c.Name, c.Line)));
        return captures;
    }

    private static ListedPopup? Popup(ListFileReader reader, YamlMappingNode capture)
    {
        switch (ListFileReader.Child(capture, "popup"))
        {
            case null:
                return null;
            case YamlScalarNode { Value: { Length: > 0 } key }:
                return new ListedPopup(key, null);
            case var node:
                var map = reader.Mapping(node, "a popup");
                reader.AllowOnly(map, "a popup", "key", "layout");
                return new ListedPopup(reader.Text(map, "key") ?? throw reader.Error(map, "a popup needs the key: of its label."), reader.Text(map, "layout"));
        }
    }
}

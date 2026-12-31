using Masterwork.Engine.Rendering;

namespace Masterwork.Authoring.PassageTests;

/// <summary>The texts a render puts on the page, a popup's included whether or not it's open.</summary>
internal static class ShownTexts
{
    /// <param name="render">The render.</param>
    /// <param name="closedPopups">The ids of popups that are gone, though the render still holds them.</param>
    public static List<string> Of(PassageRenderResult render, IReadOnlySet<string> closedPopups)
    {
        return new[] { render.Title, render.Subtitle, render.LocationName }
            .Concat(render.Nodes.SelectMany(InNode))
            .Concat(InChrome(render.Chrome))
            .OfType<string>()
            .Where(text => text.Length > 0)
            .ToList();

        IEnumerable<string?> InChrome(RenderedLayoutChrome chrome) =>
            new[] { chrome.Header, chrome.BeforeContent, chrome.AfterContent, chrome.Footer }.SelectMany(region => region.SelectMany(InNode));

        IEnumerable<string?> InNode(RenderedNode node) => node switch
        {
            RenderedText text => [text.Value],
            RenderedSection section => [section.Title, .. section.Content.SelectMany(InNode)],
            RenderedImage image => [image.Title],
            RenderedAudioTrack track => [track.Title],
            RenderedLink link => [link.Label],
            RenderedInput input => [input.Label, .. (input.Options ?? []).Select(o => o.Label)],
            RenderedPopup popup when closedPopups.Contains(popup.Id) => [],
            RenderedPopup popup =>
                [popup.Label, popup.Okay, popup.Cancel, .. popup.Header.SelectMany(InNode), .. popup.Content.SelectMany(InNode), .. InChrome(popup.Chrome)],
            _ => [],
        };
    }
}

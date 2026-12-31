using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.Logging;

// Finding the element or child component that raises an event means reading render tree frames, which
// Blazor marks as internal.
#pragma warning disable BL0006

namespace Masterwork.Tests;

/// <summary>Static HTML rendering of a page, plus finding what's on it and raising events as a player would.</summary>
internal sealed class PageRenderer(IServiceProvider services, ILoggerFactory loggerFactory) : StaticHtmlRenderer(services, loggerFactory)
{
    private HtmlRootComponent _root;

    /// <summary>An element on the page: its attributes, the text of everything inside it, and a select's options.</summary>
    public sealed record Element(
        IReadOnlyDictionary<string, object> Attributes, IReadOnlyDictionary<string, ulong> Handlers, string Text, IReadOnlyList<string> Options)
    {
        public string? this[string attribute] => Attributes.GetValueOrDefault(attribute)?.ToString();

        public bool HasClass(string name) => this["class"]?.Split(' ').Contains(name) == true;
    }

    // The pages load nothing until they're interactive.
    protected override RendererInfo RendererInfo { get; } = new("Test", isInteractive: true);

    public Task OpenAsync<T>(IDictionary<string, object?>? parameters = null) where T : IComponent =>
        Dispatcher.InvokeAsync(() =>
        {
            _root = BeginRenderingComponent(typeof(T), parameters is null ? ParameterView.Empty : ParameterView.FromDictionary(parameters));
            return _root.QuiescenceTask;
        });

    /// <summary>The one <typeparamref name="T"/> on the page.</summary>
    public T Find<T>() where T : IComponent => ComponentsIn<T>(componentId: 0).Single();

    /// <summary>Every <paramref name="name"/> element on the page with class <paramref name="cssClass"/>, or with any when it's null.</summary>
    public IReadOnlyList<Element> Elements(string name, string? cssClass = null) =>
        [.. ElementsIn(Frames(componentId: 0), name).Where(e => cssClass is null || e.HasClass(cssClass))];

    /// <summary>Clicks a button. The task ends when everything the click started has.</summary>
    public Task ClickAsync(Element button) =>
        Dispatcher.InvokeAsync(() => DispatchEventAsync(button.Handlers["onclick"], null, new MouseEventArgs()));

    /// <summary>Clicks the one button whose text is <paramref name="text"/>.</summary>
    public Task ClickAsync(string text) => ClickAsync(Elements("button").Single(b => b.Text == text));

    /// <summary>Picks <paramref name="value"/> in a select, or picks a radio button.</summary>
    public Task ChangeAsync(Element input, string value) =>
        Dispatcher.InvokeAsync(() => DispatchEventAsync(input.Handlers["onchange"], null, new ChangeEventArgs { Value = value }));

    private IEnumerable<T> ComponentsIn<T>(int componentId) where T : IComponent
    {
        foreach (var frame in Frames(componentId).Where(f => f.FrameType == RenderTreeFrameType.Component))
        {
            if (frame.Component is T found)
            {
                yield return found;
            }

            foreach (var inner in ComponentsIn<T>(frame.ComponentId))
            {
                yield return inner;
            }
        }
    }

    private IEnumerable<Element> ElementsIn(RenderTreeFrame[] frames, string name)
    {
        for (var i = 0; i < frames.Length; i++)
        {
            if (frames[i].FrameType == RenderTreeFrameType.Component)
            {
                foreach (var inner in ElementsIn(Frames(frames[i].ComponentId), name))
                {
                    yield return inner;
                }
            }
            else if (frames[i].FrameType == RenderTreeFrameType.Element && frames[i].ElementName == name)
            {
                var content = frames[(i + 1)..(i + frames[i].ElementSubtreeLength)];
                var attributes = frames.Skip(i + 1).TakeWhile(f => f.FrameType == RenderTreeFrameType.Attribute).ToList();
                yield return new Element(
                    attributes.Where(a => a.AttributeEventHandlerId == 0).ToDictionary(a => a.AttributeName, a => a.AttributeValue),
                    attributes.Where(a => a.AttributeEventHandlerId != 0).ToDictionary(a => a.AttributeName, a => a.AttributeEventHandlerId),
                    string.Concat(TextIn(content)).Trim(),
                    name == "select" ? [.. ElementsIn(content, "option").Select(o => o.Text)] : []);
            }
        }
    }

    private IEnumerable<string> TextIn(RenderTreeFrame[] frames) => frames.SelectMany(f => f.FrameType switch
    {
        RenderTreeFrameType.Text => [f.TextContent],
        RenderTreeFrameType.Markup => [System.Text.RegularExpressions.Regex.Replace(f.MarkupContent, "<[^>]*>", "")],
        RenderTreeFrameType.Component => TextIn(Frames(f.ComponentId)),
        _ => (IEnumerable<string>)[],
    });

    private RenderTreeFrame[] Frames(int componentId)
    {
        var range = GetCurrentRenderTreeFrames(componentId);
        return range.Array[..range.Count];
    }
}

using Masterwork.ModuleFormat;

namespace Masterwork.Engine.Rendering;

/// <summary>
/// Base type for interactive rendered nodes. These are both a <see cref="RenderedNode"/>
/// (rendered inline at their tree position) and collected into
/// <see cref="PassageRenderResult.Actions"/> (a flat list for the App to bind without walking the
/// tree). Each gets an <see cref="Id"/> that's stable and unique within a single passage render.
/// </summary>
public abstract record RenderedAction : RenderedNode
{
    /// <summary>Stable identifier for this action within the current passage render (e.g. <c>"nav_0"</c>).</summary>
    public required string Id { get; init; }

    /// <summary>The node this was rendered from.</summary>
    public required Node Source { get; init; }

    /// <summary>
    /// The <c>let</c> and loop variables in scope when this was rendered, those around its popup
    /// included. A <c>foreach</c> renders its nodes once per item, so they tell its actions apart, and a
    /// link's <c>onclick</c>, target and label run with them.
    /// </summary>
    public required IReadOnlyDictionary<string, StoryValue> Lets { get; init; }
}

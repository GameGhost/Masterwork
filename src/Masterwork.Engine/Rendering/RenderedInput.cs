using Masterwork.ModuleFormat;

namespace Masterwork.Engine.Rendering;

/// <summary>
/// A rendered player-fillable field, shown inline. Implicitly required — see
/// <see cref="GameSession.IsInputValid"/>/<see cref="GameSession.AreCurrentInputsValid"/>.
/// </summary>
public sealed record RenderedInput : RenderedAction
{
    /// <summary>Formatted label shown inline with the field.</summary>
    public required string Label { get; init; }

    /// <summary>What receives the value. Its indexes were evaluated when the input was rendered, so an input in a loop keeps its own turn's.</summary>
    public required VariablePath Path { get; init; }

    /// <summary><see cref="Path"/> as text; for a whole variable, its name.</summary>
    public string Var => Path.ToString();

    /// <summary>The kind of value collected — derived from the declared type of what <see cref="Path"/> names, not parsed from the node.</summary>
    public required InputValueType InputType { get; init; }

    /// <summary>Minimum accepted value. Only meaningful when <see cref="InputType"/> is <see cref="InputValueType.Number"/>.</summary>
    public long? Min { get; init; }

    /// <summary>Maximum accepted value. Only meaningful when <see cref="InputType"/> is <see cref="InputValueType.Number"/>.</summary>
    public long? Max { get; init; }

    /// <summary>
    /// Renders as a radio-button group instead of <see cref="InputType"/>'s usual text/number/checkbox
    /// control when present and non-empty — see <see cref="Masterwork.ModuleFormat.InputNode.Options"/>.
    /// Orthogonal to <see cref="InputType"/>, which still governs how the selected option's
    /// <see cref="RenderedInputOption.Value"/> is converted on commit (see <see cref="GameSession.CommitInputs"/>).
    /// </summary>
    public IReadOnlyList<RenderedInputOption>? Options { get; init; }
}

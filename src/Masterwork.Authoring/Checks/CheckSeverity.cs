namespace Masterwork.Authoring.Checks;

/// <summary>
/// How much a module check's findings matter. There's no "info": in packing it would behave exactly
/// like <see cref="Warning"/>.
/// </summary>
public enum CheckSeverity
{
    /// <summary>The check doesn't run.</summary>
    Off,

    /// <summary>Findings are reported, and packing goes ahead.</summary>
    Warning,

    /// <summary>Findings are reported, and packing stops.</summary>
    Error,
}

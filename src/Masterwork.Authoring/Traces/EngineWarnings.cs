using Masterwork.Engine;
using Masterwork.Engine.Expressions;
using Masterwork.Engine.Rendering;
using Masterwork.Engine.Session;
using Masterwork.ModuleFormat;
using Microsoft.Extensions.Logging;

namespace Masterwork.Authoring.Traces;

/// <summary>
/// Keeps the warnings the engine logs while a session plays, such as a map read with an unset key: what a game
/// carries on past, but a module shouldn't do. Everything else it logs is dropped.
/// </summary>
internal sealed class EngineWarnings : ILogger<GameSession>, ILogger<PassageRenderer>
{
    private readonly List<string> _warnings = [];

    /// <summary>Starts a session whose every part logs here.</summary>
    public GameSession Start(LoadedModule module, long seed, IReadOnlyDictionary<string, StoryValue>? variables = null,
        string? startPassageId = null, IDrawSource? draws = null)
    {
        var evaluator = new ExpressionEvaluator(new ExpressionParser(), this);
        return new GameSession(module, seed, variables, startPassageId, new PassageRenderer(evaluator, this), evaluator, this, draws);
    }

    /// <summary>The different warnings logged since the last call.</summary>
    public List<string> TakeAll()
    {
        var warnings = _warnings.Distinct(StringComparer.Ordinal).ToList();
        _warnings.Clear();
        return warnings;
    }

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            _warnings.Add(formatter(state, exception));
        }
    }
}

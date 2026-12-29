namespace Masterwork.Tests;

/// <summary>
/// Records each report as it's made. <see cref="Progress{T}"/> posts reports to another thread, so a
/// test using it can assert before the last one arrives, or see them out of order.
/// </summary>
internal sealed class RecordingProgress<T> : IProgress<T>
{
    public List<T> Reports { get; } = [];

    public void Report(T value) => Reports.Add(value);
}

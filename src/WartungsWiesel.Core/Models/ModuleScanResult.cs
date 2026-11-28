namespace WartungsWiesel.Core.Models;

/// <summary>
/// Represents the aggregated result of one diagnostic module execution.
/// </summary>
public sealed record ModuleScanResult
{
    public required DiagnosticCategory Category { get; init; }
    public required string DisplayName { get; init; }
    public required string Description { get; init; }
    public required CheckSeverity OverallSeverity { get; init; }
    public required IReadOnlyList<DiagnosticItem> Items { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;
    public bool HasOnDemandCheck { get; init; }
    public string? OnDemandActionLabel { get; init; }
    public IReadOnlyList<CollectedLogSummary> CollectedLogs { get; init; } = Array.Empty<CollectedLogSummary>();

    /// <summary>
    /// Computes the overall traffic-light severity from a collection of items.
    /// Worst severity wins: Critical > Error > Warning > RequiresAdmin > Running > Ok > Info > Pending.
    /// Optional on-demand checks in Pending state do not override completed Ok/Info checks.
    /// </summary>
    public static CheckSeverity ComputeOverallSeverity(IEnumerable<DiagnosticItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var list = items as ICollection<DiagnosticItem> ?? items.ToList();
        if (list.Count == 0)
        {
            return CheckSeverity.Info;
        }

        if (list.Any(i => i.Severity == CheckSeverity.Critical))
            return CheckSeverity.Critical;

        if (list.Any(i => i.Severity == CheckSeverity.Error))
            return CheckSeverity.Error;

        if (list.Any(i => i.Severity == CheckSeverity.Warning))
            return CheckSeverity.Warning;

        if (list.Any(i => i.Severity == CheckSeverity.RequiresAdmin))
            return CheckSeverity.RequiresAdmin;

        if (list.Any(i => i.Severity == CheckSeverity.Running))
            return CheckSeverity.Running;

        if (list.Any(i => i.Severity == CheckSeverity.Ok))
            return CheckSeverity.Ok;

        if (list.Any(i => i.Severity == CheckSeverity.Info))
            return CheckSeverity.Info;

        if (list.Any(i => i.Severity == CheckSeverity.Pending))
            return CheckSeverity.Pending;

        return CheckSeverity.Info;
    }
}

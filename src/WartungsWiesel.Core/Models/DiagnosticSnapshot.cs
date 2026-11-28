namespace WartungsWiesel.Core.Models;

/// <summary>
/// Immutable point-in-time snapshot of all diagnostic results used for exports and reports.
/// </summary>
public sealed record DiagnosticSnapshot
{
    public required DateTimeOffset CreatedAt { get; init; }
    public required string AppVersion { get; init; }
    public required bool IsElevated { get; init; }
    public required string MachineName { get; init; }
    public required string UserName { get; init; }
    public required string OsDescription { get; init; }
    public required IReadOnlyList<ModuleScanResult> Modules { get; init; }
    public IReadOnlyList<CollectedLogSummary> CollectedLogs { get; init; } = Array.Empty<CollectedLogSummary>();
}

namespace WartungsWiesel.Core.Models;

/// <summary>
/// Represents a single evaluated diagnostic check result.
/// </summary>
public sealed record DiagnosticItem
{
    public required string Id { get; init; }
    public required DiagnosticCategory Category { get; init; }
    public required string Title { get; init; }
    public required string Value { get; init; }
    public string Details { get; init; } = string.Empty;
    public string Recommendation { get; init; } = string.Empty;
    public CheckSeverity Severity { get; init; } = CheckSeverity.Info;
    public bool RequiresAdmin { get; init; }
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.Now;
    public string? JumpActionId { get; init; }
}

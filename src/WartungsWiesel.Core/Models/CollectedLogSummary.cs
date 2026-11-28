namespace WartungsWiesel.Core.Models;

/// <summary>
/// Holds metadata and a safe excerpt of an application log file collected during diagnostics.
/// </summary>
public sealed record CollectedLogSummary
{
    public required string SourceName { get; init; }
    public required string FilePath { get; init; }
    public long FileSizeBytes { get; init; }
    public DateTimeOffset LastModified { get; init; }
    public int ErrorLineCount { get; init; }
    public IReadOnlyList<string> RecentErrorLines { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> TailPreview { get; init; } = Array.Empty<string>();
}

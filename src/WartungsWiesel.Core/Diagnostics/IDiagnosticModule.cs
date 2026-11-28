using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Contract for a modular support diagnostic category.
/// </summary>
public interface IDiagnosticModule
{
    DiagnosticCategory Category { get; }
    bool HasOnDemandCheck { get; }
    string? OnDemandActionLabel { get; }

    Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes an optional slow or bandwidth-intensive check on explicit user request.
    /// </summary>
    Task<ModuleScanResult> RunOnDemandAsync(CancellationToken cancellationToken = default) =>
        RunAsync(cancellationToken);
}

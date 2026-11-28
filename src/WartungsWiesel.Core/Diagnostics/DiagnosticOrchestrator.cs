using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Coordinates parallel execution of all diagnostic modules and collects snapshots.
/// </summary>
public sealed class DiagnosticOrchestrator
{
    private readonly IReadOnlyList<IDiagnosticModule> _modules;

    public DiagnosticOrchestrator()
        : this(CreateDefaultModules())
    {
    }

    public DiagnosticOrchestrator(IReadOnlyList<IDiagnosticModule> modules)
    {
        _modules = modules ?? throw new ArgumentNullException(nameof(modules));
    }

    public IReadOnlyList<IDiagnosticModule> Modules => _modules;

    /// <summary>
    /// Creates the default ordered list of all seven diagnostic modules.
    /// </summary>
    public static IReadOnlyList<IDiagnosticModule> CreateDefaultModules() =>
    [
        new SystemResourcesModule(),
        new StorageFilesystemModule(),
        new UpdatesDriversModule(),
        new HelperAppsConfigModule(),
        new NetworkConnectivityModule(),
        new EventLogSecurityModule(),
        new GraphicsRuntimesLogsModule()
    ];

    /// <summary>
    /// Runs all modules concurrently and invokes <paramref name="onModuleCompleted"/> as each finishes.
    /// </summary>
    public async Task<IReadOnlyList<ModuleScanResult>> RunAllAsync(
        Action<ModuleScanResult>? onModuleCompleted = null,
        CancellationToken cancellationToken = default)
    {
        var results = new ModuleScanResult[_modules.Count];

        var tasks = _modules.Select(async (module, index) =>
        {
            ModuleScanResult result;
            try
            {
                result = await module.RunAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = CreateCancelledResult(module);
            }
            catch (Exception ex)
            {
                result = CreateErrorResult(module, ex);
            }

            results[index] = result;
            onModuleCompleted?.Invoke(result);
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    /// <summary>
    /// Runs a single module by category.
    /// </summary>
    public async Task<ModuleScanResult> RunSingleAsync(
        DiagnosticCategory category,
        bool onDemand = false,
        CancellationToken cancellationToken = default)
    {
        var module = _modules.FirstOrDefault(m => m.Category == category)
            ?? throw new InvalidOperationException($"Modul '{category}' nicht registriert.");

        try
        {
            return onDemand
                ? await module.RunOnDemandAsync(cancellationToken).ConfigureAwait(false)
                : await module.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return CreateCancelledResult(module);
        }
        catch (Exception ex)
        {
            return CreateErrorResult(module, ex);
        }
    }

    /// <summary>
    /// Creates a point-in-time snapshot from current module results.
    /// </summary>
    public static DiagnosticSnapshot BuildSnapshot(IEnumerable<ModuleScanResult> modules, string appVersion)
    {
        var moduleList = modules.OrderBy(m => (int)m.Category).ToList();
        var logs = moduleList.SelectMany(m => m.CollectedLogs).ToList();

        return new DiagnosticSnapshot
        {
            CreatedAt = DateTimeOffset.Now,
            AppVersion = appVersion,
            IsElevated = ElevationService.IsAdministrator(),
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            OsDescription = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            Modules = moduleList,
            CollectedLogs = logs
        };
    }

    private static ModuleScanResult CreateCancelledResult(IDiagnosticModule module)
    {
        var items = new List<DiagnosticItem>
        {
            new()
            {
                Id = $"{module.Category}-cancelled",
                Category = module.Category,
                Title = "Prüfung abgebrochen",
                Value = "Abgebrochen",
                Severity = CheckSeverity.Info
            }
        };

        return new ModuleScanResult
        {
            Category = module.Category,
            DisplayName = module.Category.GetDisplayName(),
            Description = module.Category.GetDescription(),
            OverallSeverity = CheckSeverity.Info,
            Items = items,
            HasOnDemandCheck = module.HasOnDemandCheck,
            OnDemandActionLabel = module.OnDemandActionLabel
        };
    }

    private static ModuleScanResult CreateErrorResult(IDiagnosticModule module, Exception ex)
    {
        var items = new List<DiagnosticItem>
        {
            new()
            {
                Id = $"{module.Category}-fatal",
                Category = module.Category,
                Title = "Modul-Ausführungsfehler",
                Value = ex.GetType().Name,
                Details = ex.Message,
                Severity = CheckSeverity.Error
            }
        };

        return new ModuleScanResult
        {
            Category = module.Category,
            DisplayName = module.Category.GetDisplayName(),
            Description = module.Category.GetDescription(),
            OverallSeverity = CheckSeverity.Error,
            Items = items,
            HasOnDemandCheck = module.HasOnDemandCheck,
            OnDemandActionLabel = module.OnDemandActionLabel
        };
    }
}

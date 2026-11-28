using System.Collections.ObjectModel;
using System.Windows;
using WartungsWiesel.App.Infrastructure;
using WartungsWiesel.Core.Diagnostics;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.App.ViewModels;

/// <summary>
/// Presentation state for one diagnostic category module.
/// </summary>
public sealed class CategoryViewModel : ObservableObject
{
    private CheckSeverity _overallSeverity = CheckSeverity.Running;
    private bool _isRunning = true;
    private string _durationText = "Läuft…";
    private DateTimeOffset? _completedAt;
    private ModuleScanResult? _lastResult;

    public CategoryViewModel(IDiagnosticModule module)
    {
        Category = module.Category;
        DisplayName = module.Category.GetDisplayName();
        Description = module.Category.GetDescription();
        HasOnDemandCheck = module.HasOnDemandCheck;
        OnDemandActionLabel = module.OnDemandActionLabel;
        IconKey = GetIconKey(module.Category);
    }

    public DiagnosticCategory Category { get; }
    public string DisplayName { get; }
    public string Description { get; }
    public bool HasOnDemandCheck { get; }
    public string? OnDemandActionLabel { get; }
    public string IconKey { get; }

    public ObservableCollection<DiagnosticItem> Items { get; } = new();
    public ObservableCollection<CollectedLogSummary> CollectedLogs { get; } = new();

    public CheckSeverity OverallSeverity
    {
        get => _overallSeverity;
        private set => SetProperty(ref _overallSeverity, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetProperty(ref _isRunning, value) && value)
            {
                OverallSeverity = CheckSeverity.Running;
                DurationText = "Läuft…";
            }
        }
    }

    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    public DateTimeOffset? CompletedAt
    {
        get => _completedAt;
        private set => SetProperty(ref _completedAt, value);
    }

    public bool HasLogs => CollectedLogs.Count > 0;

    public Visibility LogsSectionVisibility =>
        Category == DiagnosticCategory.GraphicsRuntimesLogs ? Visibility.Visible : Visibility.Collapsed;

    public ModuleScanResult? LastResult => _lastResult;

    public void ApplyResult(ModuleScanResult result)
    {
        _lastResult = result;
        IsRunning = false;
        OverallSeverity = result.OverallSeverity;
        CompletedAt = result.CompletedAt;
        DurationText = $"{result.Duration.TotalMilliseconds:F0} ms";

        Items.Clear();
        foreach (var item in result.Items)
            Items.Add(item);

        CollectedLogs.Clear();
        foreach (var log in result.CollectedLogs)
            CollectedLogs.Add(log);

        OnPropertyChanged(nameof(HasLogs));
    }

    private static string GetIconKey(DiagnosticCategory category) => category switch
    {
        DiagnosticCategory.SystemResources => "IconCpu",
        DiagnosticCategory.StorageFilesystem => "IconStorage",
        DiagnosticCategory.UpdatesDrivers => "IconUpdates",
        DiagnosticCategory.HelperAppsConfig => "IconConfig",
        DiagnosticCategory.NetworkConnectivity => "IconNetwork",
        DiagnosticCategory.EventLogSecurity => "IconShield",
        DiagnosticCategory.GraphicsRuntimesLogs => "IconMonitor",
        _ => "IconDashboard"
    };
}

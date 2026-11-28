using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using WartungsWiesel.App.Infrastructure;
using WartungsWiesel.Core.Diagnostics;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Reporting;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.App.ViewModels;

public enum ActiveSection
{
    Overview,
    Category,
    LiveMonitor
}

/// <summary>
/// Root ViewModel coordinating startup scan, navigation, theming, fullscreen state, privacy mode, and exports.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly DiagnosticOrchestrator _orchestrator = new();
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private CancellationTokenSource? _scanCts;

    private ActiveSection _activeSection = ActiveSection.Overview;
    private CategoryViewModel? _selectedCategory;
    private bool _isScanning;
    private bool _isPrivacyMode;
    private bool _isDarkTheme;
    private bool _isFullscreen;
    private string _statusMessage = "Starte automatische Systemprüfung…";
    private DateTimeOffset? _lastScanTime;

    public MainViewModel()
    {
        AppVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        IsAdministrator = ElevationService.IsAdministrator();
        LiveMonitor = new LiveMonitorViewModel();

        foreach (var module in _orchestrator.Modules)
            Categories.Add(new CategoryViewModel(module));

        SelectOverviewCommand = new RelayCommand(() => ActiveSection = ActiveSection.Overview);
        SelectLiveMonitorCommand = new RelayCommand(() => ActiveSection = ActiveSection.LiveMonitor);
        SelectCategoryCommand = new RelayCommand(param =>
        {
            if (param is CategoryViewModel cat)
            {
                SelectedCategory = cat;
                ActiveSection = ActiveSection.Category;
            }
            else if (param is DiagnosticCategory diagCat)
            {
                var found = Categories.FirstOrDefault(c => c.Category == diagCat);
                if (found is not null)
                {
                    SelectedCategory = found;
                    ActiveSection = ActiveSection.Category;
                }
            }
        });

        RunAllCommand = new AsyncRelayCommand(RunAllScansAsync, () => !IsScanning, ex => StatusMessage = ex.Message);
        RefreshCategoryCommand = new AsyncRelayCommand(
            p => RefreshSingleCategoryAsync(p as CategoryViewModel ?? SelectedCategory, onDemand: false),
            _ => !IsScanning,
            ex => StatusMessage = ex.Message);
        RunOnDemandCommand = new AsyncRelayCommand(
            p => RefreshSingleCategoryAsync(p as CategoryViewModel ?? SelectedCategory, onDemand: true),
            p => (p as CategoryViewModel ?? SelectedCategory)?.IsRunning == false,
            ex => StatusMessage = ex.Message);

        RestartAsAdminCommand = new RelayCommand(RestartAsAdmin, () => !IsAdministrator);
        OpenJumpActionCommand = new RelayCommand(param => OpenJumpAction(param as string));
        CopyMarkdownCommand = new RelayCommand(CopyMarkdownReport);
        ExportHtmlCommand = new RelayCommand(ExportHtmlReport);
        ExportZipCommand = new RelayCommand(ExportZipBundle);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ToggleFullscreenCommand = new RelayCommand(() => FullscreenRequested?.Invoke(this, EventArgs.Empty));
    }

    public event EventHandler? FullscreenRequested;

    public string AppVersion { get; }
    public bool IsAdministrator { get; }
    public string ElevationBadgeText => IsAdministrator ? "Administrator" : "Standardbenutzer";
    public ObservableCollection<CategoryViewModel> Categories { get; } = new();
    public ObservableCollection<DiagnosticItem> HighlightedFindings { get; } = new();
    public LiveMonitorViewModel LiveMonitor { get; }

    public RelayCommand SelectOverviewCommand { get; }
    public RelayCommand SelectLiveMonitorCommand { get; }
    public RelayCommand SelectCategoryCommand { get; }
    public AsyncRelayCommand RunAllCommand { get; }
    public AsyncRelayCommand RefreshCategoryCommand { get; }
    public AsyncRelayCommand RunOnDemandCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
    public RelayCommand OpenJumpActionCommand { get; }
    public RelayCommand CopyMarkdownCommand { get; }
    public RelayCommand ExportHtmlCommand { get; }
    public RelayCommand ExportZipCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand ToggleFullscreenCommand { get; }

    public ActiveSection ActiveSection
    {
        get => _activeSection;
        private set
        {
            if (SetProperty(ref _activeSection, value))
            {
                OnPropertyChanged(nameof(IsOverviewActive));
                OnPropertyChanged(nameof(IsCategoryActive));
                OnPropertyChanged(nameof(IsLiveMonitorActive));
            }
        }
    }

    public bool IsOverviewActive => ActiveSection == ActiveSection.Overview;
    public bool IsCategoryActive => ActiveSection == ActiveSection.Category;
    public bool IsLiveMonitorActive => ActiveSection == ActiveSection.LiveMonitor;

    public CategoryViewModel? SelectedCategory
    {
        get => _selectedCategory;
        private set => SetProperty(ref _selectedCategory, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
                RelayCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsPrivacyMode
    {
        get => _isPrivacyMode;
        set
        {
            if (SetProperty(ref _isPrivacyMode, value))
            {
                OnPropertyChanged(nameof(DisplayedMachineName));
                OnPropertyChanged(nameof(DisplayedUserName));
                StatusMessage = value
                    ? "Datenschutz-Modus aktiviert (Rechnername, Benutzer & IPs werden in Berichten maskiert)."
                    : "Datenschutz-Modus deaktiviert.";
            }
        }
    }

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        private set
        {
            if (SetProperty(ref _isDarkTheme, value))
                OnPropertyChanged(nameof(ThemeButtonLabel));
        }
    }

    public string ThemeButtonLabel => IsDarkTheme ? "Helles Design" : "Dunkles Design";

    public bool IsFullscreen
    {
        get => _isFullscreen;
        set
        {
            if (SetProperty(ref _isFullscreen, value))
                OnPropertyChanged(nameof(FullscreenButtonLabel));
        }
    }

    public string FullscreenButtonLabel => IsFullscreen ? "Fenstermodus (F11)" : "Vollbild (F11)";

    public string DisplayedMachineName => IsPrivacyMode ? "[RECHNER]" : Environment.MachineName;
    public string DisplayedUserName => IsPrivacyMode ? "[BENUTZER]" : Environment.UserName;

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string LastScanSummary => _lastScanTime.HasValue
        ? $"Letzter Scan: {_lastScanTime:HH:mm:ss}"
        : "Scan läuft…";

    public int CriticalCount { get; private set; }
    public int WarningCount { get; private set; }
    public int OkCount { get; private set; }
    public int AdminRequiredCount { get; private set; }

    public async Task StartInitialScanAsync()
    {
        await RunAllScansAsync();
    }

    private async Task RunAllScansAsync()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var token = _scanCts.Token;

        IsScanning = true;
        StatusMessage = "Führe schnelle Systemprüfungen parallel aus…";

        foreach (var cat in Categories)
            cat.IsRunning = true;

        try
        {
            await _orchestrator.RunAllAsync(result =>
            {
                _dispatcher.Invoke(() =>
                {
                    var vm = Categories.FirstOrDefault(c => c.Category == result.Category);
                    vm?.ApplyResult(result);
                    RecomputeSummaryMetrics();
                });
            }, token);

            _lastScanTime = DateTimeOffset.Now;
            OnPropertyChanged(nameof(LastScanSummary));
            StatusMessage = $"Diagnose abgeschlossen: {CriticalCount} kritisch, {WarningCount} Warnung(en).";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Scan wurde abgebrochen.";
        }
        finally
        {
            IsScanning = false;
        }
    }

    private async Task RefreshSingleCategoryAsync(CategoryViewModel? target, bool onDemand)
    {
        if (target is null)
            return;

        target.IsRunning = true;
        StatusMessage = onDemand
            ? $"Führe erweiterte Prüfung aus: {target.OnDemandActionLabel}…"
            : $"Prüfe Kategorie „{target.DisplayName}“ erneut…";

        try
        {
            var result = await _orchestrator.RunSingleAsync(target.Category, onDemand);
            target.ApplyResult(result);
            RecomputeSummaryMetrics();
            _lastScanTime = DateTimeOffset.Now;
            OnPropertyChanged(nameof(LastScanSummary));
            StatusMessage = $"Kategorie „{target.DisplayName}“ aktualisiert ({result.OverallSeverity.GetDisplayLabel()}).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Fehler beim Prüfen von {target.DisplayName}: {ex.Message}";
        }
    }

    private void RecomputeSummaryMetrics()
    {
        var allItems = Categories.SelectMany(c => c.Items).ToList();

        CriticalCount = allItems.Count(i => i.Severity is CheckSeverity.Critical or CheckSeverity.Error);
        WarningCount = allItems.Count(i => i.Severity == CheckSeverity.Warning);
        OkCount = allItems.Count(i => i.Severity == CheckSeverity.Ok);
        AdminRequiredCount = allItems.Count(i => i.Severity == CheckSeverity.RequiresAdmin);

        OnPropertyChanged(nameof(CriticalCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(OkCount));
        OnPropertyChanged(nameof(AdminRequiredCount));

        HighlightedFindings.Clear();
        var findings = allItems
            .Where(i => i.Severity is CheckSeverity.Critical or CheckSeverity.Error or CheckSeverity.Warning or CheckSeverity.RequiresAdmin)
            .OrderBy(i => i.Severity.GetSortPriority())
            .ToList();

        foreach (var item in findings)
            HighlightedFindings.Add(item);
    }

    private DiagnosticSnapshot BuildCurrentSnapshot()
    {
        var completedModules = Categories
            .Select(c => c.LastResult)
            .Where(r => r is not null)
            .Cast<ModuleScanResult>()
            .ToList();

        return DiagnosticOrchestrator.BuildSnapshot(completedModules, AppVersion);
    }

    private void CopyMarkdownReport()
    {
        try
        {
            var snapshot = BuildCurrentSnapshot();
            string markdown = MarkdownReportBuilder.Build(snapshot, IsPrivacyMode);
            Clipboard.SetText(markdown);
            StatusMessage = IsPrivacyMode
                ? "Ticket-Zusammenfassung (maskiert) in die Zwischenablage kopiert."
                : "Ticket-Zusammenfassung in die Zwischenablage kopiert.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Kopieren fehlgeschlagen: {ex.Message}";
        }
    }

    private void ExportHtmlReport()
    {
        var dlg = new SaveFileDialog
        {
            Title = "HTML-Diagnosebericht speichern",
            Filter = "HTML-Bericht (*.html)|*.html",
            FileName = $"WartungsWiesel_Bericht_{DateTime.Now:yyyyMMdd_HHmm}.html"
        };

        if (dlg.ShowDialog() != true)
            return;

        try
        {
            var snapshot = BuildCurrentSnapshot();
            string html = HtmlReportBuilder.Build(snapshot, IsPrivacyMode);
            File.WriteAllText(dlg.FileName, html);
            StatusMessage = $"HTML-Bericht gespeichert: {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"HTML-Export fehlgeschlagen: {ex.Message}";
        }
    }

    private void ExportZipBundle()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Diagnose-ZIP speichern",
            Filter = "ZIP-Archiv (*.zip)|*.zip",
            FileName = $"WartungsWiesel_Diagnose_{DateTime.Now:yyyyMMdd_HHmm}.zip"
        };

        if (dlg.ShowDialog() != true)
            return;

        try
        {
            var snapshot = BuildCurrentSnapshot();
            ZipBundleExporter.Export(dlg.FileName, snapshot, IsPrivacyMode);
            StatusMessage = $"Diagnose-ZIP erstellt: {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"ZIP-Export fehlgeschlagen: {ex.Message}";
        }
    }

    private void RestartAsAdmin()
    {
        if (ElevationService.TryRestartElevated(out var error))
        {
            Application.Current.Shutdown();
        }
        else if (!string.IsNullOrWhiteSpace(error))
        {
            StatusMessage = error;
        }
    }

    private void OpenJumpAction(string? jumpActionId)
    {
        if (SystemJumpService.TryOpen(jumpActionId, out var error))
        {
            StatusMessage = $"{SystemJumpService.GetActionLabel(jumpActionId)} gestartet.";
        }
        else if (!string.IsNullOrWhiteSpace(error))
        {
            StatusMessage = error;
        }
    }

    private void ToggleTheme()
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var nextUri = new Uri(
            IsDarkTheme ? "Resources/LightTheme.xaml" : "Resources/DarkTheme.xaml",
            UriKind.Relative);

        if (dictionaries.Count > 0)
        {
            dictionaries[0] = new ResourceDictionary { Source = nextUri };
        }
        else
        {
            dictionaries.Add(new ResourceDictionary { Source = nextUri });
        }

        IsDarkTheme = !IsDarkTheme;
    }

    public void Dispose()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        LiveMonitor.Dispose();
    }
}

using System.Diagnostics;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Inspects drive capacities, temp folder footprint, strictly read-only NTFS write permissions, and cloud sync paths.
/// </summary>
public sealed class StorageFilesystemModule : IDiagnosticModule
{
    public DiagnosticCategory Category => DiagnosticCategory.StorageFilesystem;
    public bool HasOnDemandCheck => false;
    public string? OnDemandActionLabel => null;

    public async Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>();
        var thresholds = CompanyDiagnosticProfile.Thresholds;

        await Task.Run(() =>
        {
            // 1. Drives
            InspectDrives(items, thresholds);

            // 2. Temp folder size (bounded)
            cancellationToken.ThrowIfCancellationRequested();
            items.Add(InspectTempFolder(thresholds, cancellationToken));

            // 3. Configured directories (read-only ACL & OneDrive/Cloud-Sync check)
            foreach (var dirRule in CompanyDiagnosticProfile.Directories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items.Add(InspectDirectoryRule(dirRule));
            }
        }, cancellationToken).ConfigureAwait(false);

        sw.Stop();
        return new ModuleScanResult
        {
            Category = Category,
            DisplayName = Category.GetDisplayName(),
            Description = Category.GetDescription(),
            OverallSeverity = ModuleScanResult.ComputeOverallSeverity(items),
            Items = items,
            Duration = sw.Elapsed,
            CompletedAt = DateTimeOffset.Now
        };
    }

    private void InspectDrives(List<DiagnosticItem> items, DiagnosticThresholds thresholds)
    {
        const double bytesPerGb = 1024d * 1024d * 1024d;
        var drives = DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Network);

        foreach (var drive in drives)
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize <= 0)
                {
                    items.Add(new DiagnosticItem
                    {
                        Id = $"disk-{drive.Name.TrimEnd('\\', ':')}",
                        Category = Category,
                        Title = $"Laufwerk {drive.Name}",
                        Value = "Nicht bereit",
                        Details = $"Typ: {drive.DriveType}",
                        Severity = drive.DriveType == DriveType.Network ? CheckSeverity.Warning : CheckSeverity.Info
                    });
                    continue;
                }

                double totalGb = drive.TotalSize / bytesPerGb;
                double freeGb = drive.AvailableFreeSpace / bytesPerGb;
                double freePercent = drive.AvailableFreeSpace / (double)drive.TotalSize * 100.0;

                var severity = (freePercent <= thresholds.DiskFreeCriticalPercent || freeGb <= thresholds.DiskFreeCriticalGb)
                    ? CheckSeverity.Critical
                    : (freePercent <= thresholds.DiskFreeWarningPercent || freeGb <= thresholds.DiskFreeWarningGb)
                        ? CheckSeverity.Warning
                        : CheckSeverity.Ok;

                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.DriveType.ToString() : drive.VolumeLabel;
                items.Add(new DiagnosticItem
                {
                    Id = $"disk-{drive.Name.TrimEnd('\\', ':')}",
                    Category = Category,
                    Title = $"Laufwerk {drive.Name} ({label})",
                    Value = $"{freeGb:F1} GB frei ({freePercent:F1} %)",
                    Details = $"Gesamt: {totalGb:F1} GB | Dateisystem: {drive.DriveFormat}",
                    Recommendation = severity >= CheckSeverity.Warning
                        ? "Wenig freier Speicherplatz kann Updates, Downloads und temporäre Dateien blockieren. Speicher bereinigen."
                        : string.Empty,
                    Severity = severity,
                    JumpActionId = severity >= CheckSeverity.Warning ? "storage-settings" : null
                });
            }
            catch (Exception ex)
            {
                items.Add(new DiagnosticItem
                {
                    Id = $"disk-{drive.Name.TrimEnd('\\', ':')}",
                    Category = Category,
                    Title = $"Laufwerk {drive.Name}",
                    Value = "Fehler beim Auslesen",
                    Details = ex.Message,
                    Severity = CheckSeverity.Error
                });
            }
        }
    }

    private DiagnosticItem InspectTempFolder(DiagnosticThresholds thresholds, CancellationToken cancellationToken)
    {
        string tempPath = Path.GetTempPath();
        long totalBytes = 0;
        int fileCount = 0;
        bool truncated = false;
        const int maxFilesToScan = 25_000;

        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            foreach (var file in new DirectoryInfo(tempPath).EnumerateFiles("*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                totalBytes += file.Length;
                fileCount++;
                if (fileCount >= maxFilesToScan)
                {
                    truncated = true;
                    break;
                }
            }

            double gb = totalBytes / (1024d * 1024d * 1024d);
            var severity = gb >= thresholds.TempFolderCriticalGb
                ? CheckSeverity.Critical
                : gb >= thresholds.TempFolderWarningGb
                    ? CheckSeverity.Warning
                    : CheckSeverity.Ok;

            string approxPrefix = truncated ? "mind. " : string.Empty;
            return new DiagnosticItem
            {
                Id = "storage-temp",
                Category = Category,
                Title = "Benutzer-Temp-Ordner (%TEMP%)",
                Value = $"{approxPrefix}{gb:F2} GB ({fileCount:N0} Dateien)",
                Details = $"Pfad: {tempPath}" + (truncated ? $" (Scan nach {maxFilesToScan:N0} Dateien begrenzt)" : string.Empty),
                Recommendation = severity >= CheckSeverity.Warning
                    ? "Temp-Ordner enthält ungewöhnlich viele Daten. Bereinigung über Windows-Speicheroptimierung empfohlen."
                    : string.Empty,
                Severity = severity,
                JumpActionId = severity >= CheckSeverity.Warning ? "storage-settings" : null
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "storage-temp",
                Category = Category,
                Title = "Benutzer-Temp-Ordner (%TEMP%)",
                Value = "Nicht vollständig lesbar",
                Details = ex.Message,
                Severity = CheckSeverity.Info
            };
        }
    }

    private DiagnosticItem InspectDirectoryRule(DirectoryCheckRule rule)
    {
        var eval = DirectoryAclEvaluator.Evaluate(rule.PathWithEnvVars);

        if (!eval.Exists)
        {
            return new DiagnosticItem
            {
                Id = $"dir-{rule.DisplayName.GetHashCode():X}",
                Category = Category,
                Title = rule.DisplayName,
                Value = rule.IsExamplePlaceholder ? "Beispielpfad nicht vorhanden" : "Ordner existiert nicht",
                Details = $"Pfad: {eval.ExpandedPath}",
                Recommendation = rule.IsExamplePlaceholder
                    ? "Beispielregel bei Bedarf in CompanyDiagnosticProfile.cs auf euren Programmpfad anpassen."
                    : "Prüfen, ob das erwartete Verzeichnis angelegt oder korrekt installiert wurde.",
                Severity = rule.IsExamplePlaceholder ? CheckSeverity.Info : CheckSeverity.Warning
            };
        }

        var issues = new List<string>();
        var severity = CheckSeverity.Ok;

        if (rule.CheckWritePermission && !eval.HasWriteAccess)
        {
            severity = CheckSeverity.Warning;
            issues.Add(eval.Details);
        }

        if (rule.CheckCloudSync && eval.IsInCloudSyncFolder == true)
        {
            if (severity < CheckSeverity.Warning)
                severity = CheckSeverity.Warning;
            issues.Add($"Liegt im Cloud-Sync-Ordner ({eval.CloudProviderName}) – Gefahr von gesperrten oder verzögerten Dateien.");
        }

        string value = issues.Count == 0
            ? "Schreibrechte OK, kein Cloud-Sync-Konflikt"
            : string.Join(" | ", issues);

        return new DiagnosticItem
        {
            Id = $"dir-{rule.DisplayName.GetHashCode():X}",
            Category = Category,
            Title = rule.DisplayName,
            Value = value,
            Details = $"Pfad: {eval.ExpandedPath}\nStatus: {eval.Details}",
            Recommendation = severity >= CheckSeverity.Warning
                ? "NTFS-Berechtigungen prüfen bzw. Arbeitsverzeichnisse außerhalb von OneDrive/Dropbox ablegen."
                : string.Empty,
            Severity = severity
        };
    }
}

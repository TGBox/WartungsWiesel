using System.IO.Compression;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Reporting;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class ReportExportersTests : IDisposable
{
    private readonly string _tempDir;

    public ReportExportersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WartungsWiesel_ReportTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void MarkdownAndHtmlBuilders_RenderGermanContentAndEscapeHtmlScripts()
    {
        var snapshot = CreateSampleSnapshot();

        string md = MarkdownReportBuilder.Build(snapshot, privacyMode: true);
        Assert.Contains("# WartungsWiesel Diagnosebericht", md);
        Assert.Contains("[BENUTZER]", md);
        Assert.Contains("[RECHNER]", md);
        Assert.DoesNotContain("10.20.30.40", md);

        string html = HtmlReportBuilder.Build(snapshot, privacyMode: false);
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
    }

    [Fact]
    public void ZipBundleExporter_CreatesValidArchiveWithReportsAndRedactedLogs()
    {
        string logPath = Path.Combine(_tempDir, "app.log");
        File.WriteAllText(logPath, "INFO Start\nERROR Benutzer Alice auf HOST-99 (10.20.30.40) fehlgeschlagen\n");

        var snapshot = CreateSampleSnapshot(logPath);
        string zipPath = Path.Combine(_tempDir, "bundle.zip");

        ZipBundleExporter.Export(zipPath, snapshot, privacyMode: true);

        Assert.True(File.Exists(zipPath));
        using var archive = ZipFile.OpenRead(zipPath);
        var entryNames = archive.Entries.Select(e => e.FullName).ToList();

        Assert.Contains("diagnose-bericht.html", entryNames);
        Assert.Contains("diagnose-bericht.md", entryNames);
        Assert.Contains("diagnose-daten.json", entryNames);
        Assert.Contains("logs/01_app.log", entryNames);

        using var logStream = archive.GetEntry("logs/01_app.log")!.Open();
        using var reader = new StreamReader(logStream);
        string zippedLog = reader.ReadToEnd();

        Assert.DoesNotContain("Alice", zippedLog);
        Assert.DoesNotContain("HOST-99", zippedLog);
        Assert.DoesNotContain("10.20.30.40", zippedLog);
        Assert.Contains("[BENUTZER]", zippedLog);
    }

    private static DiagnosticSnapshot CreateSampleSnapshot(string? logPath = null)
    {
        var item = new DiagnosticItem
        {
            Id = "test-1",
            Category = DiagnosticCategory.SystemResources,
            Title = "Speicher <script>alert(1)</script>",
            Value = "95 %",
            Details = @"Pfad C:\Users\Alice\Test auf HOST-99 mit IP 10.20.30.40",
            Recommendation = "Freigeben",
            Severity = CheckSeverity.Critical
        };

        var logSummary = logPath is null
            ? Array.Empty<CollectedLogSummary>()
            : new[]
            {
                new CollectedLogSummary
                {
                    SourceName = "TestLog",
                    FilePath = logPath,
                    FileSizeBytes = 100,
                    ErrorLineCount = 1,
                    RecentErrorLines = ["ERROR Test"],
                    TailPreview = ["INFO Start", "ERROR Test"]
                }
            };

        return new DiagnosticSnapshot
        {
            CreatedAt = DateTimeOffset.Now,
            AppVersion = "1.0.0",
            IsElevated = false,
            MachineName = "HOST-99",
            UserName = "Alice",
            OsDescription = "Microsoft Windows 11",
            Modules =
            [
                new ModuleScanResult
                {
                    Category = DiagnosticCategory.SystemResources,
                    DisplayName = DiagnosticCategory.SystemResources.GetDisplayName(),
                    Description = DiagnosticCategory.SystemResources.GetDescription(),
                    OverallSeverity = CheckSeverity.Critical,
                    Items = [item],
                    Duration = TimeSpan.FromMilliseconds(42)
                }
            ],
            CollectedLogs = logSummary
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}

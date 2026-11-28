using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class SeverityAndThresholdTests
{
    [Fact]
    public void ComputeOverallSeverity_ReturnsWorstSeverityInPriorityOrder()
    {
        var items = new[]
        {
            CreateItem(CheckSeverity.Ok),
            CreateItem(CheckSeverity.Info),
            CreateItem(CheckSeverity.Warning),
            CreateItem(CheckSeverity.RequiresAdmin),
            CreateItem(CheckSeverity.Critical)
        };

        Assert.Equal(CheckSeverity.Critical, ModuleScanResult.ComputeOverallSeverity(items));
    }

    [Fact]
    public void ComputeOverallSeverity_WarningBeatsRequiresAdminAndOk()
    {
        var items = new[]
        {
            CreateItem(CheckSeverity.Ok),
            CreateItem(CheckSeverity.RequiresAdmin),
            CreateItem(CheckSeverity.Warning)
        };

        Assert.Equal(CheckSeverity.Warning, ModuleScanResult.ComputeOverallSeverity(items));
    }

    [Fact]
    public void ComputeOverallSeverity_PendingOptionalCheckDoesNotOverrideOk()
    {
        var items = new[]
        {
            CreateItem(CheckSeverity.Ok),
            CreateItem(CheckSeverity.Info),
            CreateItem(CheckSeverity.Pending)
        };

        Assert.Equal(CheckSeverity.Ok, ModuleScanResult.ComputeOverallSeverity(items));
    }

    [Fact]
    public void ComputeOverallSeverity_EmptyCollectionReturnsInfo()
    {
        Assert.Equal(CheckSeverity.Info, ModuleScanResult.ComputeOverallSeverity(Array.Empty<DiagnosticItem>()));
    }

    [Fact]
    public void DefaultThresholds_AreOrderedSensibly()
    {
        var t = CompanyDiagnosticProfile.Thresholds;
        Assert.True(t.DiskFreeCriticalPercent < t.DiskFreeWarningPercent);
        Assert.True(t.CpuWarningPercent < t.CpuCriticalPercent);
        Assert.True(t.RamWarningPercent < t.RamCriticalPercent);
        Assert.True(t.UptimeWarningDays < t.UptimeCriticalDays);
    }

    private static DiagnosticItem CreateItem(CheckSeverity severity) => new()
    {
        Id = Guid.NewGuid().ToString(),
        Category = DiagnosticCategory.SystemResources,
        Title = "Test",
        Value = "Wert",
        Severity = severity
    };
}

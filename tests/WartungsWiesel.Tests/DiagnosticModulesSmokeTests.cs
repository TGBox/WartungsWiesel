using WartungsWiesel.Core.Diagnostics;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class DiagnosticModulesSmokeTests
{
    [Fact]
    public async Task Orchestrator_RunAllAsync_ExecutesAllSevenModulesCleanly()
    {
        var orchestrator = new DiagnosticOrchestrator();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));

        var results = await orchestrator.RunAllAsync(cancellationToken: cts.Token);

        Assert.Equal(7, results.Count);
        foreach (var result in results)
        {
            Assert.False(string.IsNullOrWhiteSpace(result.DisplayName));
            Assert.NotEmpty(result.Items);
            Assert.All(result.Items, item =>
            {
                Assert.False(string.IsNullOrWhiteSpace(item.Title));
                Assert.False(string.IsNullOrWhiteSpace(item.Value));
            });
        }
    }
}

using WartungsWiesel.Core.Services;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class DirectoryAclAndLogCollectorTests : IDisposable
{
    private readonly string _tempDir;

    public DirectoryAclAndLogCollectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WartungsWiesel_AclLogTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void DirectoryAclEvaluator_DetectsWritePermissionWithoutCreatingFiles()
    {
        var result = DirectoryAclEvaluator.Evaluate(_tempDir);

        Assert.True(result.Exists);
        Assert.True(result.HasWriteAccess);
        Assert.Empty(Directory.GetFiles(_tempDir));
    }

    [Fact]
    public void DirectoryAclEvaluator_DetectsCloudSyncPaths()
    {
        var (isCloud, provider) = DirectoryAclEvaluator.DetectCloudSyncFolder(@"C:\Users\Test\OneDrive\Dokumente");
        Assert.True(isCloud);
        Assert.Equal("OneDrive", provider);
    }

    [Fact]
    public void LogCollectorService_ReadsLockedOpenLogFileAndCountsErrors()
    {
        string logPath = Path.Combine(_tempDir, "service.log");
        using (var writerStream = new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        using (var writer = new StreamWriter(writerStream) { AutoFlush = true })
        {
            writer.WriteLine("2026-11-28 INFO Gestartet");
            writer.WriteLine("2026-11-28 ERROR Verbindung fehlgeschlagen");
            writer.WriteLine("2026-11-28 FATAL Absturz");

            var summary = LogCollectorService.InspectFile("TestQuelle", new FileInfo(logPath), maxTailLines: 10);
            Assert.NotNull(summary);
            Assert.Equal(2, summary.ErrorLineCount);
            Assert.Equal(3, summary.TailPreview.Count);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}

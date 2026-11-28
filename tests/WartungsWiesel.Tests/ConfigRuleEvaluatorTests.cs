using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;
using WartungsWiesel.Core.Services;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class ConfigRuleEvaluatorTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigRuleEvaluatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WartungsWiesel_CfgTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Evaluate_JsonNestedPath_MatchesExpectedValue()
    {
        string path = Path.Combine(_tempDir, "appsettings.json");
        File.WriteAllText(path, """{ "Server": { "UseTls": true, "Host": "api.test.local" } }""");

        var rule = new ConfigCheckRule(
            "json-tls",
            "TLS aktiv",
            ConfigFormat.Json,
            path,
            "Server.UseTls",
            "true",
            ConfigComparisonMode.Equals);

        var result = ConfigRuleEvaluator.Evaluate(rule);
        Assert.Equal(CheckSeverity.Ok, result.Severity);
        Assert.Equal("true", result.Value);
    }

    [Fact]
    public void Evaluate_IniSectionAndKey_IgnoresCommentsAndMatchesContains()
    {
        string path = Path.Combine(_tempDir, "config.ini");
        File.WriteAllText(path, """
            ; Kommentar
            # Noch ein Kommentar
            [General]
            LogLevel = Information
            """);

        var rule = new ConfigCheckRule(
            "ini-lvl",
            "LogLevel",
            ConfigFormat.Ini,
            path,
            "General.LogLevel",
            "Info",
            ConfigComparisonMode.Contains);

        var result = ConfigRuleEvaluator.Evaluate(rule);
        Assert.Equal(CheckSeverity.Ok, result.Severity);
        Assert.Equal("Information", result.Value);
    }

    [Fact]
    public void Evaluate_XmlXPath_ReadsAttributeValueAndDetectsMismatch()
    {
        string path = Path.Combine(_tempDir, "client.config");
        File.WriteAllText(path, """
            <configuration>
              <appSettings>
                <add key="ApiUrl" value="http://insecure.local" />
              </appSettings>
            </configuration>
            """);

        var rule = new ConfigCheckRule(
            "xml-api",
            "API URL",
            ConfigFormat.Xml,
            path,
            "string(/configuration/appSettings/add[@key='ApiUrl']/@value)",
            "https://",
            ConfigComparisonMode.Contains,
            FailureRecommendation: "Auf HTTPS umstellen.");

        var result = ConfigRuleEvaluator.Evaluate(rule);
        Assert.Equal(CheckSeverity.Warning, result.Severity);
        Assert.Equal("Auf HTTPS umstellen.", result.Recommendation);
    }

    [Fact]
    public void Evaluate_MissingExamplePlaceholder_ReturnsInfo()
    {
        var rule = new ConfigCheckRule(
            "missing-example",
            "Beispiel",
            ConfigFormat.Json,
            Path.Combine(_tempDir, "does-not-exist.json"),
            "Key",
            "1",
            ConfigComparisonMode.Exists,
            IsExamplePlaceholder: true);

        var result = ConfigRuleEvaluator.Evaluate(rule);
        Assert.Equal(CheckSeverity.Info, result.Severity);
    }

    [Fact]
    public void CompareValues_NotEqualsAndExistsWorkAsExpected()
    {
        Assert.True(ConfigRuleEvaluator.CompareValues("1", "0", ConfigComparisonMode.NotEquals));
        Assert.False(ConfigRuleEvaluator.CompareValues("0", "0", ConfigComparisonMode.NotEquals));
        Assert.True(ConfigRuleEvaluator.CompareValues("anything", "", ConfigComparisonMode.Exists));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}

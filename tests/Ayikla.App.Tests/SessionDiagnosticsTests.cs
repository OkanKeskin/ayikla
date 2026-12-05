using Ayikla.App.Services;
using Ayikla.Core;
using Ayikla.Infrastructure.Analysis;

namespace Ayikla.App.Tests;

public class SessionDiagnosticsTests
{
    [Fact]
    public void Export_contains_metrics_but_not_paths_logs_or_exception_messages()
    {
        var report = new SessionDiagnostics(NullAppLog.Instance);
        report.Info(@"C:\Private\Wedding\bride.jpg");
        report.Warn("customer name", new IOException(@"C:\Private\secret.CR3"));
        for (var i = 0; i < 30; i++) report.Record(new AnalysisRunMetrics(10, 10, 0, 5, 100, 2, 4, false));
        var json = report.CreateReport();
        Assert.DoesNotContain("Private", json);
        Assert.DoesNotContain("customer", json);
        using var parsed = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(20, parsed.RootElement.GetProperty("AnalysisRuns").GetArrayLength());
        Assert.Equal(1, parsed.RootElement.GetProperty("ErrorTypes").GetProperty("IOException").GetInt32());
    }
}

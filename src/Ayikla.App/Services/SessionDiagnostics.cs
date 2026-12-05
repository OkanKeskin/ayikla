using System.Runtime.InteropServices;
using System.Text.Json;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Infrastructure.Analysis;

namespace Ayikla.App.Services;

/// <summary>Ham günlükleri dışa aktarmaz: yalnız sayımlar, hata türleri ve adsız performans ölçümleri.</summary>
public sealed class SessionDiagnostics(IAppLog inner) : IAppLog
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _errors = [];
    private readonly Queue<AnalysisRunMetrics> _runs = new();
    private int _warnings;
    public bool LocalModels { get; set; }

    public void Info(string message) => inner.Info(message);
    public void Warn(string message, Exception? exception = null)
    {
        lock (_gate)
        {
            _warnings++;
            if (exception is not null)
            {
                var type = exception.GetType().Name;
                _errors[type] = _errors.GetValueOrDefault(type) + 1;
            }
        }
        inner.Warn(message, exception);
    }

    public void Record(AnalysisRunMetrics run)
    {
        lock (_gate)
        {
            _runs.Enqueue(run);
            while (_runs.Count > 20) _runs.Dequeue();
        }
    }

    public string CreateReport()
    {
        lock (_gate)
        {
            return JsonSerializer.Serialize(new
            {
                AppVersion = typeof(SessionDiagnostics).Assembly.GetName().Version?.ToString(),
                Runtime = RuntimeInformation.FrameworkDescription,
                OS = RuntimeInformation.OSDescription,
                Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                ProcessorCount = Environment.ProcessorCount,
                AnalysisVersion = AnalysisVersion.Current,
                LocalModels,
                WarningCount = _warnings,
                ErrorTypes = new Dictionary<string, int>(_errors),
                AnalysisRuns = _runs.ToArray(),
            }, new JsonSerializerOptions { WriteIndented = true });
        }
    }
}

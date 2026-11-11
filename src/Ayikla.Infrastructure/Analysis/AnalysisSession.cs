using Ayikla.Core.Files;

namespace Ayikla.Infrastructure.Analysis;

public interface IAnalysisPipeline
{
    Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct);
}

public enum AnalysisRunOutcome
{
    Completed,

    /// <summary>Kullanıcı durdurdu.</summary>
    Cancelled,

    /// <summary>Yeni bir çalıştırma (yeni klasör) bunun yerini aldı.</summary>
    Superseded,
}

/// <summary>
/// Uygulama boyunca tek bir analiz çalıştırmasını yönetir: yeni çalıştırma öncekini iptal eder, durdurma yalnızca
/// çalışanı etkiler. İptal kaynağının yaşam döngüsü tek kilit altındadır; biten çalıştırmanın kapatılmış kaynağı
/// asla yeniden iptal edilmez (aksi halde ikinci klasör sessizce analiz edilmiyordu).
/// </summary>
public sealed class AnalysisSession(IAnalysisPipeline pipeline)
{
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private CancellationTokenSource? _stoppedByUser;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _current is not null;
            }
        }
    }

    public async Task<AnalysisRunOutcome> RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch)
    {
        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            _current?.Cancel(); // önceki çalıştırmanın yerini alıyoruz
            _current = cts;
        }

        try
        {
            await pipeline.RunAsync(items, onBatch, cts.Token).ConfigureAwait(false);
            return AnalysisRunOutcome.Completed;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            lock (_gate)
            {
                return ReferenceEquals(_stoppedByUser, cts) ? AnalysisRunOutcome.Cancelled : AnalysisRunOutcome.Superseded;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_current, cts))
                {
                    _current = null;
                }

                if (ReferenceEquals(_stoppedByUser, cts))
                {
                    _stoppedByUser = null;
                }

                cts.Dispose();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_current is { } running)
            {
                _stoppedByUser = running;
                running.Cancel();
            }
        }
    }
}

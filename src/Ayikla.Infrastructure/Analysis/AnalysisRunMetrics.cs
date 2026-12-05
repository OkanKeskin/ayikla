namespace Ayikla.Infrastructure.Analysis;

/// <summary>Fotoğraf adı, yolu veya görüntüsü içermeyen oturum ölçümü.</summary>
public sealed record AnalysisRunMetrics(int Total, int Completed, int Failed, int CacheHits,
    double ElapsedMilliseconds, int ExtractWorkers, int AnalyzeWorkers, bool Cancelled);

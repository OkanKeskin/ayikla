using Ayikla.Core.Analysis;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Infrastructure.Analysis;

/// <summary>Bir fotoğrafın analiz sonucu. <see cref="Error"/> doluysa <see cref="Analysis"/> null'dır.</summary>
public sealed record PhotoAnalysisResult(PhotoItem Item, PhotoAnalysis? Analysis, PhotoMetadata Metadata, string? Error);

/// <summary>Arayüze toplu bildirim (Bölüm 7.2: en çok 250 ms'de bir).</summary>
/// <param name="Results">Bir önceki bildirimden bu yana biten fotoğraflar.</param>
/// <param name="IsFinal">Hat bitti; bundan sonra bildirim gelmez.</param>
public sealed record AnalysisBatch(IReadOnlyList<PhotoAnalysisResult> Results, AnalysisProgress Progress, bool IsFinal);

/// <param name="ExtractParallelism">Önizleme çıkarma (G/Ç ağırlıklı) işçi sayısı.</param>
/// <param name="AnalyzeParallelism">Analiz (CPU ağırlıklı) işçi sayısı; 0 → işlemci sayısı − 2, en az 1 / en çok 4.</param>
/// <param name="ChannelCapacity">Aşamalar arası kanal kapasitesi: bellekte bekleyen önizleme sınırı.</param>
/// <param name="BatchInterval">Toplu bildirim aralığı; null → 250 ms.</param>
public sealed record AnalysisPipelineOptions(
    int ExtractParallelism = 4,
    int AnalyzeParallelism = 0,
    int ChannelCapacity = 16,
    TimeSpan? BatchInterval = null)
{
    /// <summary>Arayüz ve küçük resimler için işlemci payı bırak; tam çözme zaten dört yuva ile sınırlı.</summary>
    public static int DefaultAnalyzeWorkers(int processors) => Math.Clamp(processors - 2, 1, 4);
}

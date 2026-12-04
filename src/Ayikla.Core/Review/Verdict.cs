using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>Eleme sebebi.</summary>
public enum CullReason
{
    Blurry,
    Dark,
    Bright,

    /// <summary>Göz kapalı (olası): asla tek başına otomatik eleme sebebi değildir (Bölüm 5.5).</summary>
    ClosedEyes,

    /// <summary>Seri çekimde önerilen olmayan kare (Bölüm 5.6).</summary>
    Similar,
}

public enum Confidence
{
    Low,
    Medium,
    High,
}

/// <summary>Bir karenin tek bir sebepten aday olması.</summary>
/// <param name="RawScore">Keskinlikte ham skor, parlaklıkta ortalama luminans.</param>
/// <param name="ZScore">Segmente göre robust z-skoru (keskinlikte log uzayında).</param>
/// <param name="Severity">Segmentteki diğer karelerden bu kareden "daha iyi" olanların oranı (0–1).</param>
/// <param name="IsAbsolute">Mutlak uç değer kuralıyla işaretlendi (Bölüm 5.3).</param>
/// <param name="BlurKind">Yalnızca bulanıklıkta: hareket / odak dışı.</param>
/// <param name="Explanation">Kullanıcıya gösterilen açıklama ("Keskinlik bu segmentin %94'ünden düşük").</param>
public sealed record Finding(
    CullReason Reason,
    double RawScore,
    double ZScore,
    double Severity,
    Confidence Confidence,
    bool IsAbsolute,
    BlurKind? BlurKind,
    string Explanation);

/// <param name="Segment">Karenin değerlendirildiği segmentin sırası.</param>
/// <param name="Findings">Sebepler; sırası Blurry, Dark, Bright, ClosedEyes, Similar.</param>
public sealed record Verdict(string Path, int Segment, IReadOnlyList<Finding> Findings);

/// <param name="Bursts">Seri çekim grupları (girdi dizinleriyle).</param>
/// <param name="RecommendedPaths">Her grubun önerilen karesi (⭐ Önerilen).</param>
/// <param name="Scenes">Sahneler (Aşama 31; tek kareliler dahil, her kare bir kez): "her andan en iyisi".</param>
public sealed record ThresholdResult(
    IReadOnlyList<Verdict> Verdicts,
    IReadOnlyList<BurstGroup> Bursts,
    IReadOnlyList<string> RecommendedPaths,
    IReadOnlyList<BurstGroup> Scenes);

/// <summary>Göreceli eşik motoru (Bölüm 6). Yalnızca önbellekteki metriklerle çalışır, yeniden analiz yapmaz.</summary>
public interface IThresholdEngine
{
    /// <summary>Yalnızca en az bir sebebi olan kareler döner.</summary>
    IReadOnlyList<Verdict> Evaluate(IReadOnlyList<PhotoMetrics> batch, CullSettings s);

    /// <summary>Kararlar ile seri grupları ve önerilen kareler.</summary>
    ThresholdResult Run(IReadOnlyList<PhotoMetrics> batch, CullSettings s);
}

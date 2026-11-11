using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using OpenCvSharp;

namespace Ayikla.Core.Analysis;

/// <summary>Keskinlik (Bölüm 5.2). Gri, analiz çözünürlüğünde kare alır.</summary>
public interface ISharpnessAnalyzer
{
    SharpnessResult Analyze(Mat gray, IReadOnlyList<Rect>? faces);
}

/// <summary>Pozlama (Bölüm 5.3). BGR kare alır.</summary>
public interface IExposureAnalyzer
{
    ExposureResult Analyze(Mat bgr);
}

/// <summary>Benzer kare parmak izi (Bölüm 5.6).</summary>
public interface ISimilarityHasher
{
    ulong ComputeDHash(Mat gray);
}

/// <summary>Önizlemeyi bir kez çözüp tüm metrikleri ve küçük resmi üretir.</summary>
public interface IFrameAnalyzer
{
    /// <exception cref="PreviewExtractionException">Önizleme çözülemezse.</exception>
    AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation);
}

public interface IAnalysisCache
{
    /// <summary>Damga eşleşiyor ve analiz sürümü güncelse sonucu döner.</summary>
    Task<PhotoAnalysis?> TryGetAnalysisAsync(FileStamp stamp, CancellationToken ct);

    Task UpsertAnalysisAsync(PhotoAnalysis analysis, CancellationToken ct);
}

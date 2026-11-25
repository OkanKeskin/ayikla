using Ayikla.Core.Caching;
using Ayikla.Core.Imaging;
using OpenCvSharp;

namespace Ayikla.Core.Analysis;

/// <summary>Keskinlik (Bölüm 5.2). Gri, analiz çözünürlüğünde kare alır.</summary>
public interface ISharpnessAnalyzer
{
    SharpnessResult Analyze(Mat gray, IReadOnlyList<Rect>? faces);

    /// <summary>
    /// Yüz bölgesinin ölçek normalize keskinliği (Aşama 7.1): <paramref name="faceInFull"/> tam çözünürlüklü BGR
    /// önizlemeden kırpılıp sabit genişliğe ölçeklenir; farklı boyuttaki yüzler karşılaştırılabilir. Yüz ayrıntı için
    /// çok darsa null.
    /// </summary>
    double? FaceSharpness(Mat fullBgr, Rect faceInFull);

    /// <summary>
    /// Pencerede ayrıntı oranı (Aşama 24): ince ölçek Laplacian enerjisi / kaba ölçek (σ 2) Laplacian enerjisi. Kontrasttan ve
    /// parlaklıktan bağımsızdır, bulanıklıkla düşer. Pencere düz (ayrıntı yok) ya da çok küçükse null.
    /// </summary>
    double? FocusDetail(Mat bgr, Rect window);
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

/// <summary>Kural tabanlı yüz bölgesi bulma (Bölüm 5.4). Eğitilmiş model kullanılmaz.</summary>
public interface IFaceRegionFinder
{
    IReadOnlyList<FaceCandidate> Find(Mat bgr);
}

/// <summary>
/// Göz açıklık skoru (Bölüm 5.5). <paramref name="face"/> koordinatları <paramref name="bgr"/>'ye göredir. Göz bulunamazsa ya
/// da ölçü için çok küçükse null: yanlış yeri ölçmektense sonuç yoktur.
/// </summary>
public interface IEyeStateAnalyzer
{
    EyeResult? Analyze(Mat bgr, FaceCandidate face);
}

/// <summary>Önizlemeyi bir kez çözüp tüm metrikleri ve küçük resmi üretir.</summary>
public interface IFrameAnalyzer
{
    /// <param name="focus">Kameranın odak noktası (saklanan görüntüye göre, Aşama 23); varsa oradaki keskinlik ölçülür.</param>
    /// <exception cref="PreviewExtractionException">Önizleme çözülemezse.</exception>
    AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation, FocusPoint? focus = null);
}

public interface IAnalysisCache
{
    /// <summary>Damga eşleşiyor ve analiz sürümü güncelse sonucu döner.</summary>
    Task<PhotoAnalysis?> TryGetAnalysisAsync(FileStamp stamp, CancellationToken ct);

    Task UpsertAnalysisAsync(PhotoAnalysis analysis, CancellationToken ct);
}

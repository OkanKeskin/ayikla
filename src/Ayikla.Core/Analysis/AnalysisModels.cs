using System.Numerics;
using Ayikla.Core.Caching;

namespace Ayikla.Core.Analysis;

/// <summary>
/// Bulanıklık türü; yalnızca keskinlik düşük olarak değerlendirildiğinde anlam taşır (Bölüm 5.2). Bilgi amaçlıdır:
/// gerçek fotoğraflarda hareket vakalarının yaklaşık %95'i ve güçlü odak dışının tamamı doğru etiketlenir; hafif odak
/// dışı (σ 1–2) yapılı sahnelerde "Motion" okunabilir (bkz. SharpnessAnalyzerTests.Motion_label_accuracy_floor_on_real_photos).
/// </summary>
public enum BlurKind
{
    /// <summary>Odak dışı: gradyanlar her yönde benzer şekilde zayıflamış.</summary>
    Defocus,

    /// <summary>Hareket bulanıklığı: gradyanlar tek bir yönde baskın.</summary>
    Motion,
}

/// <param name="Score">Kare skoru: en keskin 3 hücrenin Laplacian varyansı ortalaması (yüz varsa ağırlıklı).</param>
/// <param name="FaceScore">
/// En büyük yüzün ölçek normalize keskinliği (tam çözünürlükten 256 px genişliğe, Aşama 7.1); yüz yoksa ya da tam
/// çözünürlükte 128 px'ten darsa null.
/// </param>
/// <param name="CellScores">6×6 ızgaranın satır öncelikli hücre skorları (odak haritası).</param>
/// <param name="Directionality">Yön başına ince/kaba ölçek enerji oranının yöne göre değişimi: 1 − min/max (0–1).</param>
/// <param name="MotionAngleDegrees">Tahmini hareket yönü (0–180°, y aşağı). Bilgi amaçlı: gerçek fotoğrafta ±25° sapabilir.</param>
public sealed record SharpnessResult(
    double Score,
    IReadOnlyList<double> CellScores,
    int GridSize,
    double? FaceScore,
    double Directionality,
    double MotionAngleDegrees,
    BlurKind Kind);

public enum ExposureFlag
{
    None,
    Overexposed,
    Underexposed,
}

/// <param name="ClippedRatio">Y ≥ 250 piksel oranı.</param>
/// <param name="DarkRatio">Y ≤ 5 piksel oranı.</param>
/// <param name="Histogram">256 kutulu Y histogramı.</param>
/// <param name="Flag">Mutlak uç değer bayrağı (Bölüm 5.3); göreceli kurallar eşik motorundadır.</param>
public sealed record ExposureResult(
    double MeanLuma,
    double ClippedRatio,
    double DarkRatio,
    double ClippedRed,
    double ClippedGreen,
    double ClippedBlue,
    IReadOnlyList<int> Histogram,
    ExposureFlag Flag);

/// <summary>
/// Kameranın odak noktasındaki keskinlik (Aşama 23). Konum yön düzeltilmiş karede 0–1; pencere kare, kenarı uzun kenarın
/// <paramref name="Size"/> katı.
/// </summary>
/// <param name="Approximate">Konum kameranın nokta ızgarasından tahmin (Nikon DSLR): pencere büyük.</param>
/// <param name="Score">
/// Ayrıntı oranı (Aşama 24: ince / kaba ölçek Laplacian enerjisi, kontrasttan bağımsız); pencere düz ya da önizleme ölçü için
/// çok küçükse null.
/// </param>
public sealed record FocusAnalysis(double X, double Y, double Size, bool Approximate, double? Score);

/// <summary>Analiz çözünürlüğündeki (uzun kenar 1024) bir karenin tüm metrikleri.</summary>
/// <param name="Faces">Kural tabanlı bulunan yüzler (Bölüm 5.4); boş liste = yüz yok.</param>
/// <param name="Focus">Kameranın odak noktası ve oradaki keskinlik (Aşama 23); kamera yazmadıysa null.</param>
/// <param name="Horizon">
/// Baskın yatay çizginin (ufuk) açısı, derece (Aşama 32; y aşağı, pozitif = sağa doğru alçalıyor); yoksa ya da eski
/// önbellek satırıysa null.
/// </param>
public sealed record FrameAnalysis(
    SharpnessResult Sharpness,
    ExposureResult Exposure,
    ulong DHash,
    int Width,
    int Height,
    IReadOnlyList<FaceAnalysis> Faces,
    FocusAnalysis? Focus = null,
    double? Horizon = null);

/// <summary>Önbellekte saklanan analiz sonucu.</summary>
public sealed record PhotoAnalysis(FileStamp Stamp, FrameAnalysis Frame);

/// <summary>Kare analizörünün çıktısı: metrikler ve aynı kareden üretilen küçük resim.</summary>
public sealed record AnalyzedFrame(FrameAnalysis Analysis, byte[] ThumbnailJpeg);

public static class AnalysisVersion
{
    /// <summary>Analiz algoritması değişince artırılır; eski sonuçlar yeniden hesaplanır.</summary>
    /// <remarks>
    /// 2: yüz bulma, yüz ağırlıklı keskinlik ve göz açıklığı (Aşama 5).
    /// 3: gerçek çekimlerde yüz bulma (iki geçiş, gözlük köprüsü, dekor reddi) ve yüz keskinliği (Aşama 7.1).
    /// 4: göz çifti önce yüz bulma, boyun / arka plan ile birleşen yüzler (Aşama 8).
    /// 5: göz yeniden bulma, çekirdek biçimi ve göz akı payıyla açıklık (Aşama 9).
    /// 6: düğün setinde göz çifti eşikleri, göz çizgisine hizalı simetri, gözü ölçülemeyen göz çifti yüzü düşer (Aşama 10).
    /// 7: mutlak patlakta gökyüzü sayılmaz, yüzler patlak değilse giysi patlağı tek başına işaretlemez (Aşama 12).
    /// 8: aydınlık konulu karanlık fon mutlak "aşırı karanlık" sayılmaz (Aşama 13).
    /// 9: yüz görünüm imzası (kişi eşleme, Aşama 15).
    /// 10: imzada parlaklık yüzün tenine göre ölçeklenir, kullanıcının ten maskesi (Aşama 16).
    /// 11: kameranın odak noktasındaki keskinlik (Aşama 23).
    /// 12: odak noktasında kontrasttan bağımsız ayrıntı oranı (Aşama 24).
    /// 13: yerel yüz / göz modelleri (Aşama 26, YuNet + Face Mesh V2).
    /// 14: Nikon AFInfo2 bayt sırası, kalabalıkta kural yüzünün en yakın model yüzüne verilmesi (Aşama 27).
    /// </remarks>
    public const int Current = 14;

    /// <summary>
    /// Önbellek anahtarı: algoritma sürümü ve yüz bulma eşiklerinin parmak izi. Ten maskesi ayardan değişince eski yüz /
    /// göz sonuçları kullanılmaz (yeniden analiz); değişmeyince tam isabet.
    /// </summary>
    public static int Key(FaceDetectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var text = string.Join(
            ';',
            options.CrMin, options.CrMax, options.CbMin, options.CbMax, options.YMin,
            options.MinAreaRatio.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.MinAspect.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.MaxAspect.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.MinFill.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.MinEyeGap.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.MaxEyeGap.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.MinEyeAnalysisWidth,
            options.MaxWidthRatio.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            options.SkinCrMedianMargin,
            options.LocalModels ? "model" : "kural");

        var hash = 2166136261u; // FNV-1a: süreçler arası kararlı (string.GetHashCode değil)
        foreach (var c in text)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return (Current * 100000) + (int)(hash % 100000);
    }
}

public static class DHash
{
    /// <summary>Hamming mesafesi: farklı bit sayısı (Bölüm 5.6).</summary>
    public static int Distance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);
}

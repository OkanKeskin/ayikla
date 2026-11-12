using OpenCvSharp;

namespace Ayikla.Core.Analysis;

/// <summary>
/// Kural tabanlı yüz bulma eşikleri (Bölüm 5.4). Ten maskesi değerleri ayarlanabilir olmalı; arayüzden değiştirme
/// Aşama 7'de (kalıcı ayarlar) gelecek, değişiklik yeniden analiz gerektirir.
/// </summary>
/// <param name="MinAreaRatio">Aday alanı görüntünün bu oranından büyük olmalı.</param>
/// <param name="MinFill">Elips doluluk oranı: bileşen alanı / (π/4 · genişlik · yükseklik).</param>
/// <param name="MinEyeGap">Göz boşluğu merkezleri arası mesafe / yüz genişliği alt sınırı.</param>
/// <param name="MinEyeAnalysisWidth">Analiz çözünürlüğünde bundan dar yüzde göz analizi yapılmaz.</param>
/// <param name="YMin">
/// Parlaklık tabanı (spec'e ek): çok koyu piksellerin renk bilgisi güvenilmez; koyu kahve iris, kirpik ve kaş Cr/Cb'de ten
/// aralığına düşüp göz boşluklarını siler. Gölgede kalan koyu ten bu sınırın altında kalabilir (bilinen sınırlama).
/// </param>
public sealed record FaceDetectionOptions(
    int CrMin = 133,
    int CrMax = 173,
    int CbMin = 77,
    int CbMax = 127,
    int YMin = 50,
    double MinAreaRatio = 0.005,
    double MinAspect = 1.0,
    double MaxAspect = 1.8,
    double MinFill = 0.5,
    double MinEyeGap = 0.25,
    double MaxEyeGap = 0.55,
    int MinEyeAnalysisWidth = 60);

/// <summary>Yüz adayı; koordinatlar onu üreten karenin pikselleridir, <see cref="Scale"/> ile başka çözünürlüğe taşınır.</summary>
/// <param name="LeftEye">Görüntüde soldaki göz boşluğunun sınır kutusu.</param>
/// <param name="Fill">Elips doluluk oranı.</param>
public sealed record FaceCandidate(Rect Bounds, Rect LeftEye, Rect RightEye, double Fill)
{
    public FaceCandidate Scale(double factor) => this with
    {
        Bounds = ScaleRect(Bounds, factor),
        LeftEye = ScaleRect(LeftEye, factor),
        RightEye = ScaleRect(RightEye, factor),
    };

    private static Rect ScaleRect(Rect r, double f) => new(
        (int)Math.Round(r.X * f),
        (int)Math.Round(r.Y * f),
        (int)Math.Round(r.Width * f),
        (int)Math.Round(r.Height * f));
}

/// <summary>Tek gözün ölçüleri (Bölüm 5.5.2).</summary>
/// <param name="ScleraRatio">HSV'de S &lt; 50 ve V &gt; 160 piksel oranı (göz akı).</param>
/// <param name="BlobAspect">En koyu kompakt bölgenin yükseklik / genişlik oranı.</param>
/// <param name="IrisCircle">HoughCircles dairesel iris buldu.</param>
/// <param name="DarkBandRatio">Dikey profilde koyu bandın bölge yüksekliğine oranı.</param>
/// <param name="Openness">Ağırlıklı açıklık skoru (0–1).</param>
public sealed record EyeMeasure(double ScleraRatio, double BlobAspect, bool IrisCircle, double DarkBandRatio, double Openness);

/// <summary>Bir yüzün göz sonucu; <see cref="Openness"/> gözlerin ortalaması (0–1). Sonuç her zaman "olası"dır.</summary>
public sealed record EyeResult(double Openness, IReadOnlyList<EyeMeasure> Eyes);

/// <summary>Analiz çözünürlüğünde (1024) bulunan yüz; <see cref="Eyes"/> null ise yüz göz analizi için çok küçüktü.</summary>
public sealed record FaceAnalysis(Rect Bounds, EyeResult? Eyes);

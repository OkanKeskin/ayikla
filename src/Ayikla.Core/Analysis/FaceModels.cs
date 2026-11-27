using OpenCvSharp;

namespace Ayikla.Core.Analysis;

/// <summary>
/// Kural tabanlı yüz bulma eşikleri (Bölüm 5.4). Ten maskesi değerleri ayarlanabilir olmalı; arayüzden değiştirme
/// Aşama 7'de (kalıcı ayarlar) gelecek, değişiklik yeniden analiz gerektirir.
/// </summary>
/// <param name="MinAreaRatio">
/// Aday alanı görüntünün bu oranından büyük olmalı. Spec %0,5 diyor; boy çekimde yüz 1024 px'te ~%0,3 olduğu için
/// %0,2 (Aşama 7.1, etiketli gerçek çekim).
/// </param>
/// <param name="MinAspect">Yükseklik / genişlik alt sınırı. Spec 1,0; sakal ve gözlük ten bölgesini kısalttığı için 0,8 (Aşama 7.1).</param>
/// <param name="MinFill">
/// Elips doluluk oranı: bileşen alanı / (π/4 · genişlik · yükseklik). Spec 0,5; gerçek çekimde baş bileşenleri ≥ 0,69,
/// ten renkli çiçek / dekor ≤ 0,62 olduğu için 0,65 (Aşama 7.1).
/// </param>
/// <param name="MinEyeGap">Göz boşluğu merkezleri arası mesafe / yüz genişliği alt sınırı.</param>
/// <param name="MinEyeAnalysisWidth">Analiz çözünürlüğünde bundan dar yüzde göz analizi yapılmaz.</param>
/// <param name="MaxWidthRatio">Kare genişliğinin bu oranından geniş bileşen yüz sayılmaz (ten renkli zemin / duvar).</param>
/// <param name="SkinCrMedianMargin">
/// Bileşenin ten piksellerinin Cr ortancası en az <c>CrMin</c> + bu pay olmalı (spec'e ek, Aşama 7.1). Krem / şeftali
/// dekor ten kutusunun alt kenarına düşer (varsayılan kutuda Cr 134–139); aynı ışıkta insan teni daha kırmızıdır (143–150,
/// etiketli gerçek çekim). Kullanıcı soğuk ışık için "Cr alt"ı indirirse eşik de iner. Parlak ışıkta çok açık ten kutunun
/// kenarına yaklaşır (bilinen sınır; parlak bileşende pay 3 azalır).
/// </param>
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
    double MinAreaRatio = 0.002,
    double MinAspect = 0.8,
    double MaxAspect = 1.8,
    double MinFill = 0.65,
    double MinEyeGap = 0.25,
    double MaxEyeGap = 0.55,
    int MinEyeAnalysisWidth = 60,
    double MaxWidthRatio = 0.6,
    int SkinCrMedianMargin = 7)
{
    /// <summary>
    /// Yerel yüz / göz modelleri (Aşama 26) bu çalıştırmada yüklendi mi. Ayar değil, uygulamanın açılışta bulduğu durumdur;
    /// önbellek anahtarına girer: modelle ve modelsiz yapılan analizler karışmaz.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LocalModels { get; init; }
}

/// <summary>Yüz adayı; koordinatlar onu üreten karenin pikselleridir, <see cref="Scale"/> ile başka çözünürlüğe taşınır.</summary>
/// <param name="LeftEye">Görüntüde soldaki göz boşluğunun sınır kutusu.</param>
/// <param name="Fill">Elips doluluk oranı (göz çifti geçişinde kutudaki ten oranı).</param>
/// <param name="ByEyePair">
/// Göz çifti geçişinden (Aşama 8): kutu ten bileşeninden değil göz aralığından kurulur; yarı profil yüzde yanak / kulağa
/// kayabilir. Göz analizinde kullanılır, yüz keskinliğinde (özne keskinliği, Bölüm 5.2.4) kullanılmaz.
/// </param>
/// <param name="ByModel">
/// Yerel YuNet modelinden (Aşama 26, Kural 1 istisnası): göz kutuları modelin göz noktalarında ortalı, göz açıklığı Face Mesh
/// göz kapağı noktalarından ölçülür.
/// </param>
public sealed record FaceCandidate(Rect Bounds, Rect LeftEye, Rect RightEye, double Fill, bool ByEyePair = false, bool ByModel = false)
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

/// <summary>
/// Yüzün görünüm imzası (Aşama 15): kişiyi karelerde tanımak için kıyafet ve saç bölgesinin HSV histogramı (L1 normalize)
/// ve ten rengi (Cr, Cb / 255). Eğitilmiş model değildir; eşleşme "olası"dır. Bölge kadrajın dışındaysa dizi boştur.
/// </summary>
public sealed record FaceAppearance(float[] Clothing, float[] Hair, float[] Skin);

/// <summary>Analiz çözünürlüğünde (1024) bulunan yüz; <see cref="Eyes"/> null ise yüz göz analizi için çok küçüktü.</summary>
/// <param name="Appearance">Görünüm imzası; eski önbellek kayıtlarında null.</param>
/// <param name="ByModel">Yüz ve göz yerel modelden (Aşama 26): <see cref="Eyes"/> göz kapağı noktalarından ölçüldü.</param>
/// <param name="RuleOpenness">Model yüzünde kural tabanlı göz ölçüsü de yapılabildiyse onun açıklığı; yoksa null.</param>
public sealed record FaceAnalysis(Rect Bounds, EyeResult? Eyes, FaceAppearance? Appearance = null, bool ByModel = false, double? RuleOpenness = null);

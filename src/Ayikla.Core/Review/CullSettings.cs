namespace Ayikla.Core.Review;

/// <summary>Hassasiyet kaydırıcısı (Bölüm 6.5).</summary>
public enum Sensitivity
{
    Low,
    Medium,
    High,
}

public sealed record CategorySettings(bool Enabled, Sensitivity Sensitivity);

/// <param name="SegmentGap">Çekim zamanları arasında bundan uzun boşluk yeni segment başlatır (Bölüm 6.1).</param>
public sealed record CullSettings(CategorySettings Blurry, CategorySettings Dark, CategorySettings Bright, TimeSpan SegmentGap)
{
    /// <summary>Göz kapalı (olası): kaydırıcı göreceli oranı ve tekil eşiği belirler (Bölüm 5.5).</summary>
    public CategorySettings ClosedEyes { get; init; } = new(true, Sensitivity.Medium);

    /// <summary>Benzer kare (Bölüm 5.6): fotoğrafçı seriden birden fazla kare tutmak isteyebilir; varsayılan kapalı.</summary>
    public bool SimilarEnabled { get; init; }

    /// <summary>
    /// Önemli kişiler (Aşama 15): boş değilse göz kapalı kuralları ve serideki önerilen kare yalnız bunlarla eşleşen yüzlere
    /// bakar. Boş = bugünkü davranış.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] // çekime özel: ayar dosyasına yazılmaz
    public IReadOnlyList<ImportantPerson> Focus { get; init; } = [];

    public static CullSettings Default { get; } = new(
        new CategorySettings(true, Sensitivity.Medium),
        new CategorySettings(true, Sensitivity.Medium),
        new CategorySettings(true, Sensitivity.Medium),
        TimeSpan.FromMinutes(15));
}

public static class SensitivityExtensions
{
    /// <summary>Robust z eşiği k: Düşük 3,5 · Orta 2,5 · Yüksek 1,8 (Bölüm 6.5).</summary>
    public static double K(this Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => 3.5,
        Sensitivity.Medium => 2.5,
        Sensitivity.High => 1.8,
        _ => throw new ArgumentOutOfRangeException(nameof(sensitivity)),
    };
}

namespace Ayikla.Core.Review;

/// <summary>Renk etiketi (Aşama 29); adlar Lightroom'un varsayılan etiket kümesiyle aynıdır (XMP'ye bu adla yazılır).</summary>
public enum ColorLabel
{
    None,
    Red,
    Yellow,
    Green,
    Blue,
    Purple,
}

/// <summary>
/// Kullanıcının seçki işareti (Aşama 29): 0–5 yıldız ve renk etiketi. Kararlar gibi bellekte tutulur; dosyaya yalnız
/// "Uygula" onayıyla XMP olarak yazılır (Bölüm 2.5).
/// </summary>
/// <param name="Rating">0 (puan yok) – 5.</param>
public sealed record PhotoMark(int Rating, ColorLabel Label)
{
    public static PhotoMark None { get; } = new(0, ColorLabel.None);

    public bool IsEmpty => Rating == 0 && Label == ColorLabel.None;
}

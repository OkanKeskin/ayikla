namespace Ayikla.Core.Imaging;

public enum PreviewSource
{
    /// <summary>RAW içindeki kamera tarafından üretilmiş JPEG (LibRaw).</summary>
    EmbeddedJpeg,

    /// <summary>Gömülü önizleme çok küçük olduğu için RAW yarım boyutta çözüldü.</summary>
    RawHalfSize,

    /// <summary>LibRaw başarısız oldu, önizleme ExifTool ile alındı.</summary>
    ExifTool,

    /// <summary>Kaynak dosyanın kendisi JPEG.</summary>
    JpegFile,

    /// <summary>Kaynak dosyanın kendisi (PNG); baytlar JPEG değil, OpenCV çözer.</summary>
    ImageFile,

    /// <summary>HEIF (.heic, .heif, .hif) çözülüp JPEG'e dönüştürüldü; yön zaten uygulandı.</summary>
    HeifDecoded,
}

/// <summary>Analiz ve küçük resim için kullanılan kodlanmış önizleme (çoğunlukla JPEG; PNG kaynakta PNG).</summary>
/// <param name="JpegData">Kodlanmış görüntü baytları (JPEG ya da PNG; OpenCV ikisini de çözer).</param>
/// <param name="Width">Döndürülmemiş genişlik.</param>
/// <param name="Height">Döndürülmemiş yükseklik.</param>
/// <param name="Source">Önizlemenin nereden alındığı.</param>
/// <param name="IsOriented">Pikseller zaten doğru yönde (HEIF): çözücü EXIF yönünü uygulamaz.</param>
public sealed record PreviewImage(byte[] JpegData, int Width, int Height, PreviewSource Source, bool IsOriented = false)
{
    public int LongEdge => Math.Max(Width, Height);
}

/// <summary>Bir dosyadan önizleme alınamadığında fırlatılır.</summary>
/// <param name="isTransient">
/// Geçici hata (dosya kilitli, kart çıkarıldı, ağ koptu, ExifTool başlatılamadı/zaman aşımı): önbelleğe
/// yazılmaz, sonra yeniden denenir. Kalıcı hata (boş, bozuk, desteklenmeyen dosya) dosya değişene kadar
/// yeniden denenmez.
/// </param>
public sealed class PreviewExtractionException(string message, Exception? inner = null, bool isTransient = false)
    : Exception(message, inner)
{
    public bool IsTransient { get; } = isTransient;
}

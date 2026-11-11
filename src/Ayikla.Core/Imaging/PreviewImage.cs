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
}

/// <summary>Analiz ve küçük resim için kullanılan kodlanmış JPEG önizleme.</summary>
/// <param name="JpegData">JPEG baytları.</param>
/// <param name="Width">Döndürülmemiş JPEG genişliği.</param>
/// <param name="Height">Döndürülmemiş JPEG yüksekliği.</param>
/// <param name="Source">Önizlemenin nereden alındığı.</param>
public sealed record PreviewImage(byte[] JpegData, int Width, int Height, PreviewSource Source)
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

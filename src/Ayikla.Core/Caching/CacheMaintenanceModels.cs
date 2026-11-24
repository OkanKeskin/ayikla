namespace Ayikla.Core.Caching;

/// <summary>Önbelleğin diskte kapladığı yer (Aşama 21).</summary>
public sealed record CacheUsage(long ThumbnailBytes, int ThumbnailCount, long DatabaseBytes)
{
    public long TotalBytes => ThumbnailBytes + DatabaseBytes;
}

/// <param name="ThumbnailBytesTrashed">Çöp kutusuna gönderilen küçük resimlerin boyutu.</param>
/// <param name="RecordsRemoved">Veritabanından çıkarılan, diskte artık bulunmayan fotoğraf sayısı.</param>
/// <param name="Warning">Küçük resimler gönderilemediyse kullanıcıya gösterilecek sebep; sorun yoksa null.</param>
public sealed record CacheCleanResult(long ThumbnailBytesTrashed, int RecordsRemoved, string? Warning);

/// <summary>
/// Elle önbellek temizliği (Aşama 21, kullanıcı kararı): küçük resim klasörü tek parça çöp kutusuna gider, veritabanından
/// diskte artık bulunmayan fotoğrafların kayıtları çıkarılır. Kalıcı dosya silme yok (Bölüm 2.3).
/// </summary>
public interface ICacheMaintenance
{
    Task<CacheUsage> MeasureAsync(CancellationToken ct);

    /// <param name="keepPhotos">Açık klasörün fotoğrafları: küçük resimleri korunur (ızgara yeniden üretmesin).</param>
    Task<CacheCleanResult> CleanAsync(IReadOnlyCollection<string> keepPhotos, CancellationToken ct);
}

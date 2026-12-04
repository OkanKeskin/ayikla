using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Core.Caching;

/// <summary>Önbellek anahtarı: tam yol + boyut + değiştirilme zamanı (Bölüm 7.3).</summary>
public sealed record FileStamp(string Path, long Size, long LastWriteUtcTicks)
{
    public static FileStamp FromFile(string path)
    {
        var info = new FileInfo(path);
        return new FileStamp(info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
    }
}

/// <summary>Bir fotoğraf için önbellekte tutulan sonuç.</summary>
/// <param name="Error">Doluysa önizleme alınamadı; dosya değişene kadar yeniden denenmez.</param>
/// <param name="MetadataStale">
/// Meta veri daha eski bir sürümle okundu (Aşama 30: gövde seri numarası yok); yalnız EXIF yeniden okunur, önizleme ve
/// analiz önbellekten kullanılır.
/// </param>
public sealed record CachedPhoto(
    FileStamp Stamp,
    PhotoMetadata Metadata,
    int PreviewWidth,
    int PreviewHeight,
    PreviewSource? PreviewSource,
    string? Error,
    bool MetadataStale = false);

public interface IPhotoCache
{
    /// <summary>Damga (yol, boyut, tarih) birebir eşleşirse kaydı döner; dosya değişmişse null.</summary>
    Task<CachedPhoto?> TryGetAsync(FileStamp stamp, CancellationToken ct);

    Task UpsertAsync(CachedPhoto photo, CancellationToken ct);
}

/// <summary>Küçük resim JPEG'lerinin disk deposu. Dosyalar silinmez; aynı ada yeniden yazılır.</summary>
public interface IThumbnailStore
{
    string GetPath(string photoPath);

    Task WriteAsync(string photoPath, byte[] jpeg, CancellationToken ct);
}

/// <param name="ThumbnailPath">Diskteki küçük resim; hata varsa null.</param>
public sealed record ThumbnailResult(string? ThumbnailPath, PhotoMetadata Metadata, string? Error);

public interface IThumbnailService
{
    Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct);
}

using System.Globalization;
using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Caching;
using Ayikla.Infrastructure.Files;

namespace Ayikla.Infrastructure.Caching;

/// <summary>
/// Elle önbellek temizliği (Aşama 21; kullanıcı kararı: "elle, çöp kutusuna"). Küçük resim klasörü önce
/// <c>thumbs-temizlik-zaman</c> adına alınır, yerine boş bir klasör açılır, açık klasörün küçük resimleri geri taşınır,
/// eskisi tek parça çöp kutusuna gider. Veritabanından diskte artık bulunmayan fotoğrafların kayıtları çıkarılır.
/// Hiçbir dosya kalıcı silinmez (Bölüm 2.3); çöp kutusu reddederse klasör yerinde kalır ve sonraki temizlikte yeniden denenir.
/// </summary>
/// <param name="refuseForRoom">Çöp kutusunda yer yoksa sebep (dolarsa Windows eski öğeleri kalıcı siler); null: kontrol yok.</param>
/// <param name="rootAvailable">Sürücü / paylaşım şu an erişilebilir mi; değilse o yolların kayıtları korunur.</param>
public sealed class CacheMaintenance(
    string thumbnailDirectory,
    IThumbnailStore store,
    SqlitePhotoCache cache,
    ITrashService trash,
    IAppLog log,
    Func<string, long, string?>? refuseForRoom = null,
    Func<string, bool>? rootAvailable = null) : ICacheMaintenance
{
    private const string SetAsideInfix = "-temizlik-";
    private const int RenameAttempts = 4;

    private readonly string _thumbnails = Path.TrimEndingDirectorySeparator(Path.GetFullPath(thumbnailDirectory));
    private readonly Func<string, bool> _rootAvailable = rootAvailable ?? Directory.Exists;

    public Task<CacheUsage> MeasureAsync(CancellationToken ct) => Task.Run(
        () =>
        {
            var (bytes, count) = (0L, 0);
            if (Directory.Exists(_thumbnails))
            {
                foreach (var file in new DirectoryInfo(_thumbnails).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    bytes += file.Length;
                    count++;
                }
            }

            var database = new[] { cache.DatabasePath, cache.DatabasePath + "-wal" }
                .Where(File.Exists)
                .Sum(f => new FileInfo(f).Length);
            return new CacheUsage(bytes, count, database);
        },
        ct);

    public async Task<CacheCleanResult> CleanAsync(IReadOnlyCollection<string> keepPhotos, CancellationToken ct)
    {
        var (trashed, warning) = await Task.Run(() => CleanThumbnailsAsync(keepPhotos, ct), ct).ConfigureAwait(false);
        var removed = await cache.PruneMissingAsync(_rootAvailable, ct).ConfigureAwait(false);
        log.Info($"Önbellek temizlendi: {trashed / 1048576.0:F1} MB küçük resim çöp kutusuna, {removed} kayıt çıkarıldı"
            + (warning is null ? string.Empty : $"; uyarı: {warning}"));
        return new CacheCleanResult(trashed, removed, warning);
    }

    private async Task<(long Trashed, string? Warning)> CleanThumbnailsAsync(IReadOnlyCollection<string> keepPhotos, CancellationToken ct)
    {
        var parent = Path.GetDirectoryName(_thumbnails)!;
        var name = Path.GetFileName(_thumbnails);

        // Önceki temizlikte çöpe gidemeyen klasörler de denenir.
        var batch = Directory.Exists(parent)
            ? Directory.GetDirectories(parent, name + SetAsideInfix + "*").ToList()
            : [];
        var exists = Directory.Exists(_thumbnails);
        if (!exists && batch.Count == 0)
        {
            return (0, null);
        }

        var size = batch.Sum(FolderSize.Of) + (exists ? FolderSize.Of(_thumbnails) : 0);
        if (refuseForRoom?.Invoke(_thumbnails, size) is { } refusal)
        {
            return (0, refusal);
        }

        if (exists)
        {
            var setAside = await SetAsideAsync(ct).ConfigureAwait(false);
            if (setAside is null)
            {
                return (0, "Küçük resimler şu an kullanımda; önbellek kayıtları temizlendi, küçük resimler için birazdan yeniden deneyin.");
            }

            KeepOpenFolder(setAside, keepPhotos);
            batch.Add(setAside);
        }

        long trashed = 0;
        string? warning = null;
        foreach (var folder in batch)
        {
            var length = FolderSize.Of(folder);
            try
            {
                trash.MoveToTrash(folder);
                trashed += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                log.Warn($"{folder}: eski küçük resimler çöp kutusuna gönderilemedi.", ex);
                warning = $"Eski küçük resimler çöp kutusuna gönderilemedi ({ex.Message}). {folder} klasörü elle kaldırılabilir; sonraki temizlikte yeniden denenir.";
            }
        }

        return (trashed, warning);
    }

    /// <summary>Klasörü yeni ada alır (içinde açık dosya varsa Windows izin vermez: kısa aralıklarla yeniden dener).</summary>
    private async Task<string?> SetAsideAsync(CancellationToken ct)
    {
        var target = $"{_thumbnails}{SetAsideInfix}{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        for (var n = 2; Directory.Exists(target) || File.Exists(target); n++)
        {
            target = $"{_thumbnails}{SetAsideInfix}{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{n}";
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(_thumbnails, target);
                return target;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= RenameAttempts)
                {
                    log.Warn($"{_thumbnails}: küçük resim klasörü kullanımda, temizlenmedi.", ex);
                    return null;
                }

                await Task.Delay(100 * attempt, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Açık klasörün küçük resimleri yeni klasöre geri taşınır; taşınamayan yeniden üretilir.</summary>
    private void KeepOpenFolder(string setAside, IReadOnlyCollection<string> keepPhotos)
    {
        Directory.CreateDirectory(_thumbnails);
        foreach (var photo in keepPhotos)
        {
            var file = Path.GetFileName(store.GetPath(photo));
            var source = Path.Combine(setAside, file);
            var target = Path.Combine(_thumbnails, file);
            try
            {
                if (File.Exists(source) && !File.Exists(target))
                {
                    File.Move(source, target);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warn($"{file}: küçük resim korunamadı, yeniden üretilecek.", ex);
            }
        }
    }
}

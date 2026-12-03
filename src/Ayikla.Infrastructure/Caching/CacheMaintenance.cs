using Ayikla.Core.Localization;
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
            // Önceki temizlikten kalan klasörler de çöpe gidecek: ölçüme dahil (Aşama 22).
            var (bytes, count) = (0L, 0);
            foreach (var folder in ThumbnailFolders())
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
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
        var removed = 0;
        try
        {
            removed = await cache.PruneMissingAsync(_rootAvailable, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Küçük resimler zaten çöpe gitti: temizlik "başarısız" sayılmaz, kayıt hatası uyarı olur (Aşama 22).
            log.Warn("Önbellek kayıtları temizlenemedi.", ex);
            var recordWarning = L.T($"Analiz kayıtları temizlenemedi: {ex.Message}", $"Could not clear analysis records: {ex.Message}");
            warning = warning is null ? recordWarning : $"{warning} {recordWarning}";
        }

        log.Info($"Önbellek temizlendi: {trashed / 1048576.0:F1} MB küçük resim çöp kutusuna, {removed} kayıt çıkarıldı"
            + (warning is null ? string.Empty : $"; uyarı: {warning}"));
        return new CacheCleanResult(trashed, removed, warning);
    }

    private async Task<(long Trashed, string? Warning)> CleanThumbnailsAsync(IReadOnlyCollection<string> keepPhotos, CancellationToken ct)
    {
        // Önceki temizlikte çöpe gidemeyen klasörler de denenir.
        var batch = ThumbnailFolders().Where(f => !string.Equals(f, _thumbnails, StringComparison.OrdinalIgnoreCase)).ToList();
        var exists = Directory.Exists(_thumbnails);
        if (!exists && batch.Count == 0)
        {
            return (0, null);
        }

        long size;
        try
        {
            size = batch.Sum(FolderSize.Of) + (exists ? FolderSize.Of(_thumbnails) : 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn("Küçük resim önbelleğinin boyutu okunamadı.", ex);
            return (0, L.T($"Küçük resim önbelleğinin boyutu okunamadı ({ex.Message}); küçük resimler gönderilmedi.", $"Could not read the thumbnail cache size ({ex.Message}); thumbnails were not sent."));
        }

        if (refuseForRoom?.Invoke(_thumbnails, size) is { } refusal)
        {
            return (0, refusal);
        }

        if (exists)
        {
            var setAside = await SetAsideAsync(ct).ConfigureAwait(false);
            if (setAside is null)
            {
                return (0, L.T("Küçük resimler şu an kullanımda; birazdan yeniden deneyin.", "Thumbnails are in use right now; try again in a moment."));
            }

            KeepOpenFolder(setAside, keepPhotos);
            batch.Add(setAside);
        }

        long trashed = 0;
        string? warning = null;
        foreach (var folder in batch)
        {
            try
            {
                var length = FolderSize.Of(folder);
                trash.MoveToTrash(folder);
                trashed += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                log.Warn($"{folder}: eski küçük resimler çöp kutusuna gönderilemedi.", ex);
                warning = L.T($"Eski küçük resimler çöp kutusuna gönderilemedi ({ex.Message}). {folder} klasörü elle kaldırılabilir; sonraki temizlikte yeniden denenir.", $"Old thumbnails could not be sent to the Recycle Bin ({ex.Message}). The {folder} folder can be removed by hand; it will be retried on the next cleanup.");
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
            try
            {
                var file = Path.GetFileName(store.GetPath(photo));
                var source = Path.Combine(setAside, file);
                var target = Path.Combine(_thumbnails, file);
                if (File.Exists(source) && !File.Exists(target))
                {
                    File.Move(source, target);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Geçersiz yol (Aşama 22) temizliğin kalanını durdurmasın; küçük resim gerekirse yeniden üretilir.
                log.Warn($"{photo}: küçük resim korunamadı, yeniden üretilecek.", ex);
            }
        }
    }

    /// <summary>Küçük resim klasörü ve önceki temizliklerden kalan <c>thumbs-temizlik-*</c> klasörleri (var olanlar).</summary>
    private IEnumerable<string> ThumbnailFolders()
    {
        if (Directory.Exists(_thumbnails))
        {
            yield return _thumbnails;
        }

        var parent = Path.GetDirectoryName(_thumbnails)!;
        if (Directory.Exists(parent))
        {
            foreach (var leftover in Directory.GetDirectories(parent, Path.GetFileName(_thumbnails) + SetAsideInfix + "*"))
            {
                yield return leftover;
            }
        }
    }
}

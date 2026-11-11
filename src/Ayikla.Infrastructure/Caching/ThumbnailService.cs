using Ayikla.Core;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Infrastructure.Caching;

/// <summary>
/// Küçük resim isteklerini önbellekten karşılar, yoksa üretir (Bölüm 7.3, 7.4).
/// <list type="bullet">
/// <item>Bekleyen işler LIFO sırasıyla işlenir: kullanıcının en son kaydırdığı, yani şu an görünen hücreler önce gelir.</item>
/// <item>Bir işi bekleyen herkes vazgeçerse iş kuyruktan çıkar; çalışıyorsa iptal edilir.</item>
/// <item>Aynı fotoğrafa gelen eşzamanlı istekler tek bir işi paylaşır.</item>
/// <item>Önizleme alınamayan dosyalar önbelleğe hata olarak yazılır, dosya değişene kadar yeniden denenmez.</item>
/// </list>
/// </summary>
public sealed class ThumbnailService(
    IPreviewExtractor extractor,
    IMetadataReader metadataReader,
    IThumbnailRenderer renderer,
    IPhotoCache cache,
    IThumbnailStore store,
    IAppLog log,
    int maxParallel = 4,
    int longEdge = 320) : IThumbnailService
{
    public const string PreviewFailedMessage = "Önizleme alınamadı";
    public const string FileMissingMessage = "Dosya okunamadı";

    private readonly object _gate = new();
    private readonly List<Job> _pending = [];
    private readonly Dictionary<string, Job> _active = new(StringComparer.OrdinalIgnoreCase);
    private int _running;

    public async Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);

        FileStamp stamp;
        try
        {
            stamp = FileStamp.FromFile(item.PrimaryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ThumbnailResult(null, PhotoMetadata.Empty, FileMissingMessage);
        }

        var cached = await cache.TryGetAsync(stamp, ct).ConfigureAwait(false);
        if (cached is not null)
        {
            if (cached.Error is not null)
            {
                return new ThumbnailResult(null, cached.Metadata, cached.Error);
            }

            var thumbnailPath = store.GetPath(stamp.Path);
            if (File.Exists(thumbnailPath))
            {
                return new ThumbnailResult(thumbnailPath, cached.Metadata, null);
            }
        }

        var job = Enqueue(stamp);
        try
        {
            return await job.Completion.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Abandon(job);
            throw;
        }
    }

    private Job Enqueue(FileStamp stamp)
    {
        lock (_gate)
        {
            // İptal edilmekte olan işe bağlanılmaz: iptalle birlikte yeni istek de sonuçsuz kalırdı.
            if (_active.TryGetValue(stamp.Path, out var existing) && existing.Stamp == stamp
                && !existing.Cancellation.IsCancellationRequested)
            {
                existing.Waiters++;
                return existing;
            }

            var job = new Job(stamp);
            _active[stamp.Path] = job;
            _pending.Add(job);
            PumpLocked();
            return job;
        }
    }

    private void Abandon(Job job)
    {
        lock (_gate)
        {
            if (--job.Waiters > 0 || job.Finished)
            {
                return; // başka bekleyen var ya da iş zaten bitti (iptal kaynağı kapatılmış olabilir)
            }

            if (_pending.Remove(job))
            {
                Finish(job);
                job.Completion.TrySetCanceled();
            }
            else
            {
                job.Cancellation.Cancel(); // çalışıyor: kimse beklemiyorsa boşuna bitirme
            }
        }
    }

    private void PumpLocked()
    {
        while (_running < maxParallel && _pending.Count > 0)
        {
            var job = _pending[^1]; // LIFO: en son istenen önce
            _pending.RemoveAt(_pending.Count - 1);
            _running++;
            _ = Task.Run(() => RunAsync(job));
        }
    }

    private async Task RunAsync(Job job)
    {
        try
        {
            job.Completion.TrySetResult(await ProduceAsync(job.Stamp, job.Cancellation.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            job.Completion.TrySetCanceled();
        }
        catch (Exception ex)
        {
            // Geçici olabilecek hata (ör. disk dolu): önbelleğe yazılmaz, bir sonraki istekte yeniden denenir.
            log.Warn($"{Path.GetFileName(job.Stamp.Path)}: küçük resim üretilemedi", ex);
            job.Completion.TrySetResult(new ThumbnailResult(null, PhotoMetadata.Empty, PreviewFailedMessage));
        }
        finally
        {
            lock (_gate)
            {
                Finish(job);
                _running--;
                PumpLocked();
            }
        }
    }

    private async Task<ThumbnailResult> ProduceAsync(FileStamp stamp, CancellationToken ct)
    {
        var metadata = metadataReader.Read(stamp.Path);
        ct.ThrowIfCancellationRequested();

        PreviewImage preview;
        byte[] thumbnail;
        try
        {
            preview = await extractor.ExtractAsync(stamp.Path, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            thumbnail = renderer.Render(preview, metadata.Orientation, longEdge);
        }
        catch (PreviewExtractionException ex)
        {
            log.Warn($"{Path.GetFileName(stamp.Path)}: {ex.Message}", ex);
            await cache.UpsertAsync(new CachedPhoto(stamp, metadata, 0, 0, null, PreviewFailedMessage), CancellationToken.None).ConfigureAwait(false);
            return new ThumbnailResult(null, metadata, PreviewFailedMessage);
        }

        await store.WriteAsync(stamp.Path, thumbnail, CancellationToken.None).ConfigureAwait(false);
        await cache.UpsertAsync(new CachedPhoto(stamp, metadata, preview.Width, preview.Height, preview.Source, null), CancellationToken.None).ConfigureAwait(false);
        return new ThumbnailResult(store.GetPath(stamp.Path), metadata, null);
    }

    private void Finish(Job job)
    {
        if (_active.TryGetValue(job.Stamp.Path, out var current) && ReferenceEquals(current, job))
        {
            _active.Remove(job.Stamp.Path);
        }

        job.Finished = true;
        job.Cancellation.Dispose();
    }

    private sealed class Job(FileStamp stamp)
    {
        public FileStamp Stamp { get; } = stamp;

        public int Waiters { get; set; } = 1;

        public bool Finished { get; set; }

        public CancellationTokenSource Cancellation { get; } = new();

        public TaskCompletionSource<ThumbnailResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

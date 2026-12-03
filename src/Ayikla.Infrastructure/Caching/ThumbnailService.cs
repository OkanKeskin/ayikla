using Ayikla.Core.Localization;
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
    public static string PreviewFailedMessage => L.T("Önizleme alınamadı", "Preview could not be read");
    public static string FileMissingMessage => L.T("Dosya okunamadı", "File could not be read");

    private readonly object _gate = new();
    private readonly List<Job> _pending = [];
    private readonly Dictionary<string, Job> _active = new(StringComparer.OrdinalIgnoreCase);
    private int _running;
    private long _sequence;

    /// <summary>Kuyrukta bekleyen (henüz başlamamış) iş sayısı; testlerin kuyruğun dolmasını beklemesi için.</summary>
    internal int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count;
            }
        }
    }

    /// <summary>
    /// Arayüz iş parçacığından çağrılabilir: dosya damgası, önbellek sorgusu (Microsoft.Data.Sqlite
    /// senkron çalışır) ve dosya kontrolü iş parçacığı havuzunda yapılır, çağıran hiç bekletilmez (Bölüm 7.2).
    /// Öncelik (sıra numarası) çağrı anında verilir; havuzdaki varış sırası önemli değildir.
    /// </summary>
    public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        var order = Interlocked.Increment(ref _sequence);
        return Task.Run(() => GetCoreAsync(item, order, ct), ct);
    }

    private async Task<ThumbnailResult> GetCoreAsync(PhotoItem item, long order, CancellationToken ct)
    {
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

        var job = Enqueue(stamp, order);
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

    private Job Enqueue(FileStamp stamp, long order)
    {
        lock (_gate)
        {
            // İptal edilmekte olan işe bağlanılmaz: iptalle birlikte yeni istek de sonuçsuz kalırdı.
            if (_active.TryGetValue(stamp.Path, out var existing) && existing.Stamp == stamp
                && !existing.Cancellation.IsCancellationRequested)
            {
                existing.Waiters++;
                existing.Order = Math.Max(existing.Order, order); // yeniden istendi: önceliği tazelenir
                return existing;
            }

            var job = new Job(stamp) { Order = order };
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
            // LIFO: en son istenen (en büyük sıra numarası) önce. Kuyruk ekrandaki hücre sayısı kadardır, tarama ucuz.
            var newest = 0;
            for (var i = 1; i < _pending.Count; i++)
            {
                if (_pending[i].Order > _pending[newest].Order)
                {
                    newest = i;
                }
            }

            var job = _pending[newest];
            _pending.RemoveAt(newest);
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
        // null: dosya o an okunamadı. Küçük resim yine üretilir ama satır önbelleğe yazılmaz, boş meta veri
        // (çekim zamanı, yön) kalıcı olmasın; bir sonraki istekte yeniden okunur.
        var readMetadata = metadataReader.Read(stamp.Path);
        var metadata = readMetadata ?? PhotoMetadata.Empty;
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
            log.Warn($"{Path.GetFileName(stamp.Path)}: {ex.Message}{(ex.IsTransient ? " (geçici, sonra yeniden denenecek)" : string.Empty)}", ex);
            if (!ex.IsTransient && readMetadata is not null)
            {
                await cache.UpsertAsync(new CachedPhoto(stamp, metadata, 0, 0, null, PreviewFailedMessage), CancellationToken.None).ConfigureAwait(false);
            }

            return new ThumbnailResult(null, metadata, PreviewFailedMessage);
        }

        await store.WriteAsync(stamp.Path, thumbnail, CancellationToken.None).ConfigureAwait(false);
        if (readMetadata is not null)
        {
            await cache.UpsertAsync(new CachedPhoto(stamp, metadata, preview.Width, preview.Height, preview.Source, null), CancellationToken.None).ConfigureAwait(false);
        }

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

        public long Order { get; set; }

        public CancellationTokenSource Cancellation { get; } = new();

        public TaskCompletionSource<ThumbnailResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

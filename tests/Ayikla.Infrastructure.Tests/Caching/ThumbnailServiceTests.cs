using System.Collections.Concurrent;
using Ayikla.Core;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Caching;

namespace Ayikla.Infrastructure.Tests.Caching;

public sealed class ThumbnailServiceTests : CacheTestBase
{
    private readonly FakeExtractor _extractor = new();
    private readonly SqlitePhotoCache _cache;
    private readonly FileThumbnailStore _store;

    public ThumbnailServiceTests()
    {
        _cache = new SqlitePhotoCache(Path.Combine(Root, "cache.db"));
        _store = new FileThumbnailStore(Path.Combine(Root, "thumbs"));
    }

    public override void Dispose()
    {
        _cache.Dispose();
        base.Dispose();
    }

    private ThumbnailService Service(int maxParallel = 4) =>
        new(_extractor, new FakeMetadataReader(), new FakeRenderer(), _cache, _store, NullAppLog.Instance, maxParallel);

    private PhotoItem Photo(string name)
    {
        var path = Path.Combine(Root, "foto", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, [1, 2, 3]);
        }

        return new PhotoItem(path, null);
    }

    [Fact]
    public async Task Generates_thumbnail_and_caches_it()
    {
        var service = Service();
        var photo = Photo("A.CR2");

        var first = await service.GetAsync(photo, CancellationToken.None);
        var second = await service.GetAsync(photo, CancellationToken.None);

        Assert.Equal(1, _extractor.CallCount(photo));
        Assert.Null(first.Error);
        Assert.True(File.Exists(first.ThumbnailPath));
        Assert.Equal(first.ThumbnailPath, second.ThumbnailPath);
        Assert.Equal("Test Kamera", second.Metadata.CameraModel);
    }

    [Fact]
    public async Task Regenerates_when_file_changes()
    {
        var service = Service();
        var photo = Photo("A.CR2");
        await service.GetAsync(photo, CancellationToken.None);

        await File.AppendAllTextAsync(photo.PrimaryPath, "değişti");
        await service.GetAsync(photo, CancellationToken.None);

        Assert.Equal(2, _extractor.CallCount(photo));
    }

    [Fact]
    public async Task Regenerates_when_thumbnail_file_is_missing()
    {
        var service = Service();
        var photo = Photo("A.CR2");
        var result = await service.GetAsync(photo, CancellationToken.None);

        File.Delete(result.ThumbnailPath!); // kullanıcı önbellek klasörünü elle temizlemiş (yalnızca test)
        await service.GetAsync(photo, CancellationToken.None);

        Assert.Equal(2, _extractor.CallCount(photo));
    }

    [Fact]
    public async Task Caches_extraction_failures()
    {
        var service = Service();
        var photo = Photo("bozuk.CR2");
        _extractor.FailFor.Add(photo.PrimaryPath);

        var first = await service.GetAsync(photo, CancellationToken.None);
        var second = await service.GetAsync(photo, CancellationToken.None);

        Assert.Equal("Önizleme alınamadı", first.Error);
        Assert.Null(first.ThumbnailPath);
        Assert.Equal("Önizleme alınamadı", second.Error);
        Assert.Equal(1, _extractor.CallCount(photo));
    }

    [Fact]
    public async Task Does_not_cache_transient_failures()
    {
        var service = Service();
        var photo = Photo("kilitli.CR2");
        _extractor.TransientFailFor.Add(photo.PrimaryPath);

        var first = await service.GetAsync(photo, CancellationToken.None);
        var second = await service.GetAsync(photo, CancellationToken.None);

        Assert.NotNull(first.Error);
        Assert.NotNull(second.Error);
        Assert.Equal(2, _extractor.CallCount(photo));
    }

    [Fact]
    public async Task Does_not_cache_row_when_metadata_could_not_be_read()
    {
        // Meta veri geçici olarak okunamadı: küçük resim gösterilir ama boş meta veri kalıcı olmamalı
        // (çekim zamanı Aşama 4-5'te segmentleme ve seri gruplama için gerekiyor).
        var reader = new FakeMetadataReader { Unreadable = true };
        var service = new ThumbnailService(_extractor, reader, new FakeRenderer(), _cache, _store, NullAppLog.Instance);
        var photo = Photo("A.CR2");

        var first = await service.GetAsync(photo, CancellationToken.None);
        reader.Unreadable = false;
        var second = await service.GetAsync(photo, CancellationToken.None);

        Assert.True(File.Exists(first.ThumbnailPath));
        Assert.Equal(PhotoMetadata.Empty, first.Metadata);
        Assert.Equal("Test Kamera", second.Metadata.CameraModel);
        Assert.Equal(2, _extractor.CallCount(photo));
    }

    [Fact]
    public async Task Processes_most_recent_request_first()
    {
        var service = Service(maxParallel: 1);
        var blocker = Photo("X.CR2");
        var gate = _extractor.Block(blocker);
        var running = service.GetAsync(blocker, CancellationToken.None);
        await _extractor.WaitUntilStarted(blocker);

        var queued = new[] { Photo("A.CR2"), Photo("B.CR2"), Photo("C.CR2") }
            .Select(p => service.GetAsync(p, CancellationToken.None))
            .ToList();

        // İstekler havuzda kuyruğa farklı sırayla varabilir; öncelik çağrı sırasına göre olmalı.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (service.PendingCount < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        gate.SetResult();
        await Task.WhenAll([running, .. queued]);

        Assert.Equal(["X.CR2", "C.CR2", "B.CR2", "A.CR2"], _extractor.Order.Select(Path.GetFileName));
    }

    [Fact]
    public async Task Cancelled_queued_request_never_runs()
    {
        var service = Service(maxParallel: 1);
        var blocker = Photo("X.CR2");
        var gate = _extractor.Block(blocker);
        var running = service.GetAsync(blocker, CancellationToken.None);
        await _extractor.WaitUntilStarted(blocker);

        using var cts = new CancellationTokenSource();
        var cancelled = Photo("B.CR2");
        var request = service.GetAsync(cancelled, cts.Token);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        gate.SetResult();
        await running;
        await service.GetAsync(Photo("C.CR2"), CancellationToken.None); // kuyruk boşalana kadar bekle

        Assert.Equal(0, _extractor.CallCount(cancelled));
    }

    [Fact]
    public async Task Concurrent_requests_for_same_item_share_work()
    {
        var service = Service();
        var photo = Photo("A.CR2");
        var gate = _extractor.Block(photo);

        var requests = Enumerable.Range(0, 3).Select(_ => service.GetAsync(photo, CancellationToken.None)).ToList();
        await _extractor.WaitUntilStarted(photo);
        gate.SetResult();
        var results = await Task.WhenAll(requests);

        Assert.Equal(1, _extractor.CallCount(photo));
        Assert.All(results, r => Assert.Equal(results[0].ThumbnailPath, r.ThumbnailPath));
    }

    [Fact]
    public async Task New_request_does_not_join_a_job_that_is_being_cancelled()
    {
        // Izgara hücreyi kaldırıp hemen geri getirdiğinde: ilk istek vazgeçti, çalışan iş iptal ediliyor.
        // İkinci istek o işe bağlanırsa iptalle birlikte sonuçsuz kalır (hücre boş görünür).
        var service = Service();
        var photo = Photo("A.CR2");
        var gate = _extractor.Block(photo, ignoreCancellation: true);

        using var first = new CancellationTokenSource();
        var abandoned = service.GetAsync(photo, first.Token);
        await _extractor.WaitUntilStarted(photo);
        first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);

        var second = service.GetAsync(photo, CancellationToken.None);
        gate.SetResult();
        var result = await second.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(result.Error);
        Assert.True(File.Exists(result.ThumbnailPath));
    }

    [Fact]
    public async Task GetAsync_returns_to_caller_before_touching_disk_or_database()
    {
        // Arayüz iş parçacığı GetAsync'i çağırır (Bölüm 7.2): yavaş bir diskte (SD kart, NAS) önbellek
        // sorgusu ve dosya damgası okunurken çağıran asla beklememeli.
        using var release = new ManualResetEventSlim();
        var service = new ThumbnailService(_extractor, new FakeMetadataReader(), new FakeRenderer(),
            new BlockingCache(release), _store, NullAppLog.Instance);
        var photo = Photo("A.CR2");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pending = service.GetAsync(photo, CancellationToken.None);
        watch.Stop();

        Assert.True(watch.ElapsedMilliseconds < 500, $"GetAsync çağıranı {watch.ElapsedMilliseconds} ms bekletti");
        Assert.False(pending.IsCompleted);
        release.Set();
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>Senkron çalışan (Microsoft.Data.Sqlite gibi) ve yavaş bir diskteki önbellek.</summary>
    private sealed class BlockingCache(ManualResetEventSlim release) : Ayikla.Core.Caching.IPhotoCache
    {
        public Task<Ayikla.Core.Caching.CachedPhoto?> TryGetAsync(Ayikla.Core.Caching.FileStamp stamp, CancellationToken ct)
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return Task.FromResult<Ayikla.Core.Caching.CachedPhoto?>(null);
        }

        public Task UpsertAsync(Ayikla.Core.Caching.CachedPhoto photo, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public async Task Missing_file_returns_error_without_throwing()
    {
        var result = await Service().GetAsync(new PhotoItem(Path.Combine(Root, "yok.CR2"), null), CancellationToken.None);

        Assert.NotNull(result.Error);
        Assert.Null(result.ThumbnailPath);
    }

    private sealed class FakeExtractor : IPreviewExtractor
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _gates = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _started = new(StringComparer.OrdinalIgnoreCase);

        public ConcurrentQueue<string> Order { get; } = new();

        public HashSet<string> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> TransientFailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int CallCount(PhotoItem photo) => Order.Count(p => string.Equals(p, photo.PrimaryPath, StringComparison.OrdinalIgnoreCase));

        private readonly HashSet<string> _ignoresCancellation = new(StringComparer.OrdinalIgnoreCase);

        /// <param name="ignoreCancellation">Gerçek LibRaw gibi: iptal istense de kapı açılana kadar sürer.</param>
        public TaskCompletionSource Block(PhotoItem photo, bool ignoreCancellation = false)
        {
            if (ignoreCancellation)
            {
                _ignoresCancellation.Add(photo.PrimaryPath);
            }

            return _gates.GetOrAdd(photo.PrimaryPath, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        }

        public Task WaitUntilStarted(PhotoItem photo) => Started(photo.PrimaryPath).Task.WaitAsync(TimeSpan.FromSeconds(10));

        public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
        {
            Order.Enqueue(path);
            Started(path).TrySetResult();
            if (_gates.TryGetValue(path, out var gate))
            {
                await (_ignoresCancellation.Contains(path) ? gate.Task : gate.Task.WaitAsync(ct));
            }

            if (TransientFailFor.Contains(path))
            {
                throw new PreviewExtractionException("sahte geçici hata", isTransient: true);
            }

            return FailFor.Contains(path)
                ? throw new PreviewExtractionException("sahte hata")
                : new PreviewImage([0xFF, 0xD8, 0xFF, 0xD9], 4000, 3000, PreviewSource.EmbeddedJpeg);
        }

        private TaskCompletionSource Started(string path) =>
            _started.GetOrAdd(path, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private sealed class FakeMetadataReader : IMetadataReader
    {
        public bool Unreadable { get; set; }

        public PhotoMetadata? Read(string path) => Unreadable ? null : PhotoMetadata.Empty with { CameraModel = "Test Kamera" };
    }

    private sealed class FakeRenderer : IThumbnailRenderer
    {
        public byte[] Render(PreviewImage preview, ExifOrientation orientation, int longEdge) => [0xFF, 0xD8, 0x01, 0xFF, 0xD9];
    }
}

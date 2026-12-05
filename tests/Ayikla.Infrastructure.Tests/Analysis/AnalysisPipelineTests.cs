using System.Collections.Concurrent;
using System.Diagnostics;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Caching;
using Ayikla.Infrastructure.Tests.Caching;

namespace Ayikla.Infrastructure.Tests.Analysis;

public sealed class AnalysisPipelineTests : CacheTestBase
{
    private readonly FakeExtractor _extractor = new();
    private readonly FakeFrameAnalyzer _analyzer = new();
    private readonly SqlitePhotoCache _cache;
    private readonly FileThumbnailStore _store;

    public AnalysisPipelineTests()
    {
        _cache = new SqlitePhotoCache(Path.Combine(Root, "cache.db"));
        _store = new FileThumbnailStore(Path.Combine(Root, "thumbs"));
    }

    public override void Dispose()
    {
        _cache.Dispose();
        base.Dispose();
    }

    private AnalysisPipeline Pipeline(AnalysisPipelineOptions? options = null, Action<AnalysisRunMetrics>? measured = null) =>
        new(_extractor, new FakeMetadataReader(), _analyzer, _cache, _cache, _store, NullAppLog.Instance,
            options ?? new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(20)), measured);

    private List<PhotoItem> Photos(int count)
    {
        var folder = Path.Combine(Root, "foto");
        Directory.CreateDirectory(folder);
        return Enumerable.Range(0, count).Select(i =>
        {
            var path = Path.Combine(folder, $"IMG_{i:0000}.CR2");
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, [1, 2, 3]);
            }

            return new PhotoItem(path, null);
        }).ToList();
    }

    private static async Task<List<AnalysisBatch>> Run(AnalysisPipeline pipeline, IReadOnlyList<PhotoItem> items, CancellationToken ct = default)
    {
        var batches = new ConcurrentQueue<AnalysisBatch>();
        await pipeline.RunAsync(items, batches.Enqueue, ct);
        return [.. batches];
    }

    [Fact]
    public async Task Metrics_include_cached_errors_and_do_not_expose_file_names()
    {
        var items = Photos(5);
        _extractor.FailFor.Add(items[0].PrimaryPath);
        var metrics = new List<AnalysisRunMetrics>();
        var pipeline = Pipeline(measured: metrics.Add);
        await Run(pipeline, items);
        await Run(pipeline, items);
        Assert.Equal(2, metrics.Count);
        Assert.Equal((5, 5, 1, 0), (metrics[0].Total, metrics[0].Completed, metrics[0].Failed, metrics[0].CacheHits));
        Assert.Equal(5, metrics[1].CacheHits);
        Assert.InRange(metrics[1].AnalyzeWorkers, 1, 4);
        Assert.True(metrics[0].ElapsedMilliseconds > 0);
        Assert.False(metrics[0].Cancelled);
    }

    [Fact]
    public async Task Broken_metrics_consumer_does_not_break_analysis()
    {
        var batches = await Run(Pipeline(measured: _ => throw new IOException("report unavailable")), Photos(4));
        Assert.Equal(4, batches.Sum(b => b.Results.Count));
        Assert.True(batches[^1].IsFinal);
    }

    [Fact]
    public async Task Broken_batch_consumer_stops_workers_before_run_returns()
    {
        _extractor.Delay = TimeSpan.FromMilliseconds(10);
        var observed = new List<AnalysisRunMetrics>();
        var pipeline = Pipeline(new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(10)), observed.Add);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pipeline.RunAsync(Photos(200), _ => throw new InvalidOperationException("UI unavailable"), CancellationToken.None));
        var calls = _extractor.Calls.Count;
        await Task.Delay(100);
        Assert.Equal(calls, _extractor.Calls.Count);
        Assert.Single(observed);
        Assert.True(calls < 200);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    [InlineData(8, 4)]
    [InlineData(64, 4)]
    public void Default_workers_leave_room_for_UI_and_bound_large_decodes(int cores, int expected) =>
        Assert.Equal(expected, AnalysisPipelineOptions.DefaultAnalyzeWorkers(cores));

    [Fact]
    public async Task Analyzes_every_item_once()
    {
        var items = Photos(20);

        var batches = await Run(Pipeline(), items);

        var results = batches.SelectMany(b => b.Results).ToList();
        Assert.Equal(20, results.Count);
        Assert.Equal(items.Select(i => i.PrimaryPath).Order(), results.Select(r => r.Item.PrimaryPath).Order());
        Assert.All(results, r => Assert.NotNull(r.Analysis));
        Assert.Equal(20, _extractor.Calls.Count);
        var last = batches[^1];
        Assert.True(last.IsFinal);
        Assert.Equal((20, 20, 0), (last.Progress.Completed, last.Progress.Total, last.Progress.Failed));
        Assert.All(results, r => Assert.True(File.Exists(_store.GetPath(r.Item.PrimaryPath))));
    }

    [Fact]
    public async Task Stale_metadata_is_read_again_without_reanalysis()
    {
        // Aşama 30 incelemesi: şema 6 öncesi satırlarda seri numarası yok; yalnız EXIF okunur, önizleme / analiz yeniden yapılmaz.
        var items = Photos(5);
        await Run(Pipeline(), items);
        _extractor.Calls.Clear();
        var analyzedBefore = _analyzer.Calls;
        foreach (var item in items)
        {
            var stamp = Ayikla.Core.Caching.FileStamp.FromFile(item.PrimaryPath);
            var row = await _cache.TryGetAsync(stamp, CancellationToken.None);
            await _cache.UpsertAsync(row! with { Metadata = row.Metadata with { CameraModel = "Eski" }, MetadataStale = true }, CancellationToken.None);
        }

        var results = (await Run(Pipeline(), items)).SelectMany(b => b.Results).ToList();

        Assert.Empty(_extractor.Calls);
        Assert.Equal(analyzedBefore, _analyzer.Calls);
        Assert.All(results, r => Assert.Equal("Test Kamera", r.Metadata.CameraModel));
        var reread = await _cache.TryGetAsync(Ayikla.Core.Caching.FileStamp.FromFile(items[0].PrimaryPath), CancellationToken.None);
        Assert.False(reread!.MetadataStale);
        Assert.Equal("Test Kamera", reread.Metadata.CameraModel);
    }

    [Fact]
    public async Task Camera_focus_point_reaches_the_analyzer()
    {
        // Aşama 23: odak noktası meta veriden okunur ve analizöre saklanan görüntü koordinatında, yönle birlikte gider.
        await Run(Pipeline(), Photos(3));

        Assert.Equal(3, _analyzer.Received.Count);
        Assert.All(_analyzer.Received, r => Assert.Equal((ExifOrientation.Rotate270, new FocusPoint(0.3, 0.6)), r));
    }

    [Fact]
    public async Task Reopening_uses_cache_without_decoding()
    {
        var items = Photos(20);
        await Run(Pipeline(), items);
        _extractor.Calls.Clear();
        var analyzedBefore = _analyzer.Calls;

        var batches = await Run(Pipeline(), items);

        Assert.Empty(_extractor.Calls);
        Assert.Equal(analyzedBefore, _analyzer.Calls);
        var results = batches.SelectMany(b => b.Results).ToList();
        Assert.Equal(20, results.Count);
        Assert.All(results, r => Assert.Equal(FakeFrameAnalyzer.Score, r.Analysis!.Frame.Sharpness.Score));
        Assert.All(results, r => Assert.Equal("Test Kamera", r.Metadata.CameraModel));
    }

    [Fact]
    public async Task Failures_do_not_stop_the_pipeline()
    {
        var items = Photos(20);
        foreach (var item in items.Take(3))
        {
            _extractor.FailFor.Add(item.PrimaryPath);
        }

        _extractor.TransientFailFor.Add(items[3].PrimaryPath);

        var batches = await Run(Pipeline(), items);

        Assert.Equal(20, batches.SelectMany(b => b.Results).Count());
        Assert.Equal(4, batches[^1].Progress.Failed);
        Assert.Equal(4, batches.SelectMany(b => b.Results).Count(r => r.Error is not null));

        _extractor.Calls.Clear();
        await Run(Pipeline(), items);
        Assert.Equal([items[3].PrimaryPath], _extractor.Calls); // yalnızca geçici hata yeniden denenir
    }

    [Fact]
    public async Task Unexpected_analyzer_exception_fails_only_that_item()
    {
        // Ör. OpenCV 6 px'ten küçük karede istisna fırlatıyordu; tüm hat duruyor, klasör hiç bitmiyordu.
        var items = Photos(40);
        _analyzer.ThrowFor.Add(items[7].PrimaryPath);

        var batches = await Run(Pipeline(), items);

        var results = batches.SelectMany(b => b.Results).ToList();
        Assert.Equal(40, results.Count);
        Assert.Equal(1, batches[^1].Progress.Failed);
        Assert.NotNull(results.Single(r => r.Item.PrimaryPath == items[7].PrimaryPath).Error);

        _extractor.Calls.Clear();
        await Run(Pipeline(), items);
        Assert.Empty(_extractor.Calls); // bozuk kare kalıcı hata olarak önbellekte, diğerleri de önbellekte
    }

    [Fact]
    public async Task Unexpected_extractor_exception_fails_only_that_item()
    {
        var items = Photos(20);
        _extractor.ThrowUnexpectedFor.Add(items[3].PrimaryPath);

        var batches = await Run(Pipeline(), items);

        Assert.Equal(20, batches.SelectMany(b => b.Results).Count());
        Assert.Equal(1, batches[^1].Progress.Failed);
    }

    [Fact]
    public async Task Analysis_is_cached_even_when_thumbnail_write_fails()
    {
        var items = Photos(10);
        var failingStore = new FailingStore();
        var pipeline = new AnalysisPipeline(_extractor, new FakeMetadataReader(), _analyzer, _cache, _cache, failingStore, NullAppLog.Instance,
            new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(20)));

        var first = await Run(pipeline, items);
        Assert.All(first.SelectMany(b => b.Results), r => Assert.NotNull(r.Analysis));

        _extractor.Calls.Clear();
        await Run(pipeline, items);
        Assert.Empty(_extractor.Calls); // analiz önbellekte; küçük resmi gerekince ThumbnailService üretir
    }

    [Fact]
    public async Task Does_not_rewrite_thumbnail_already_made_for_the_same_file()
    {
        // ThumbnailService görünen hücre için küçük resmi az önce yazdı; ızgara onu okuyor olabilir.
        var items = Photos(5);
        var thumbnails = new ThumbnailService(_extractor, new FakeMetadataReader(), new FakeRenderer(), _cache, _store, NullAppLog.Instance);
        foreach (var item in items)
        {
            await thumbnails.GetAsync(item, CancellationToken.None);
        }

        var counting = new CountingStore(_store);
        var pipeline = new AnalysisPipeline(_extractor, new FakeMetadataReader(), _analyzer, _cache, _cache, counting, NullAppLog.Instance,
            new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(20)));

        await Run(pipeline, items);

        Assert.Equal(0, counting.Writes);
    }

    private sealed class FailingStore : Ayikla.Core.Caching.IThumbnailStore
    {
        public string GetPath(string photoPath) => Path.Combine(Path.GetTempPath(), "ayikla-yok", Path.GetFileName(photoPath) + ".jpg");

        public Task WriteAsync(string photoPath, byte[] jpeg, CancellationToken ct) =>
            Task.FromException(new UnauthorizedAccessException("ızgara okuyor"));
    }

    private sealed class CountingStore(Ayikla.Core.Caching.IThumbnailStore inner) : Ayikla.Core.Caching.IThumbnailStore
    {
        public int Writes { get; private set; }

        public string GetPath(string photoPath) => inner.GetPath(photoPath);

        public Task WriteAsync(string photoPath, byte[] jpeg, CancellationToken ct)
        {
            Writes++;
            return inner.WriteAsync(photoPath, jpeg, ct);
        }
    }

    private sealed class FakeRenderer : IThumbnailRenderer
    {
        public byte[] Render(PreviewImage preview, ExifOrientation orientation, int longEdge) => [0xFF, 0xD8, 0x01, 0xFF, 0xD9];
    }

    [Fact]
    public async Task Respects_extract_parallelism()
    {
        _extractor.Delay = TimeSpan.FromMilliseconds(20);

        await Run(Pipeline(new AnalysisPipelineOptions(ExtractParallelism: 4, AnalyzeParallelism: 8)), Photos(40));

        Assert.InRange(_extractor.MaxConcurrent, 2, 4);
    }

    [Fact]
    public async Task Bounds_pending_previews()
    {
        // Analiz takılırsa çıkarıcı sınırsız önizleme biriktirmemeli (bellek; Review Focus 5).
        _analyzer.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new AnalysisPipelineOptions(ExtractParallelism: 2, AnalyzeParallelism: 1, ChannelCapacity: 4);
        var run = Run(Pipeline(options), Photos(50));

        await Task.Delay(500);
        var extractedWhileBlocked = _extractor.Calls.Count;
        _analyzer.Gate.SetResult();
        await run;

        // kanal kapasitesi + yazmayı bekleyen çıkarma işçileri + elinde iş olan analiz işçisi
        Assert.InRange(extractedWhileBlocked, 1, 4 + 2 + 1);
    }

    [Fact]
    public async Task Cancellation_stops_quickly_and_keeps_written_results()
    {
        _extractor.Delay = TimeSpan.FromMilliseconds(5);
        var items = Photos(200);
        using var cts = new CancellationTokenSource();
        var completed = 0;
        var pipeline = Pipeline(new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(10)));

        var watch = new Stopwatch();
        var run = pipeline.RunAsync(items, batch =>
        {
            if (Interlocked.Add(ref completed, batch.Results.Count) >= 50 && !cts.IsCancellationRequested)
            {
                watch.Start();
                cts.Cancel();
            }
        }, cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"iptal {watch.ElapsedMilliseconds} ms sürdü");

        _extractor.Calls.Clear();
        var batches = await Run(Pipeline(), items);
        Assert.Equal(200, batches.SelectMany(b => b.Results).Count());
        Assert.True(_extractor.Calls.Count <= 200 - completed, $"yeniden çıkarılan {_extractor.Calls.Count}, önceden biten {completed}");
    }

    [Fact]
    public async Task Batches_are_throttled()
    {
        _extractor.Delay = TimeSpan.FromMilliseconds(3);
        var stamps = new ConcurrentQueue<(DateTime At, AnalysisBatch Batch)>();

        await Pipeline(new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(250)))
            .RunAsync(Photos(200), b => stamps.Enqueue((DateTime.UtcNow, b)), CancellationToken.None);

        var list = stamps.ToList();
        Assert.Equal(200, list.Sum(s => s.Batch.Results.Count));
        Assert.True(list[^1].Batch.IsFinal);
        for (var i = 1; i < list.Count - 1; i++)
        {
            Assert.True(list[i].At - list[i - 1].At >= TimeSpan.FromMilliseconds(200), $"{i}. bildirim {(list[i].At - list[i - 1].At).TotalMilliseconds:F0} ms sonra");
        }
    }

    [Fact]
    public async Task Slow_batch_handler_still_gets_a_full_interval_before_the_next_batch()
    {
        // Aşama 18: sabit saatli zamanlayıcıda yavaş bir arayüz güncellemesinden (ya da yük altında geciken tıktan) sonra
        // sıradaki toplu güncelleme hemen geliyordu; aralık her bildirimden sonra yeniden başlar.
        var photos = Photos(3);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _extractor.BeforeExtract = (path, ct) => path == photos[1].PrimaryPath
            ? second.Task.WaitAsync(ct)
            : path == photos[2].PrimaryPath ? third.Task.WaitAsync(ct) : Task.CompletedTask;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var calls = new List<(DateTime Enter, DateTime Exit)>();

        await Pipeline(new AnalysisPipelineOptions(BatchInterval: TimeSpan.FromMilliseconds(250)))
            .RunAsync(photos, b =>
            {
                var enter = DateTime.UtcNow;
                if (calls.Count == 0)
                {
                    Thread.Sleep(400); // yavaş arayüz güncellemesi
                }

                calls.Add((enter, DateTime.UtcNow));
                // İşçiler ilk bildirim sırasında tüm işi bitirmesin: ikinci ara bildirim garanti edilir.
                if (calls.Count == 1)
                {
                    second.TrySetResult();
                }
                else
                {
                    third.TrySetResult();
                }
            }, timeout.Token);

        Assert.True(calls.Count >= 3, $"{calls.Count} bildirim");
        for (var i = 1; i < calls.Count - 1; i++)
        {
            var gap = calls[i].Enter - calls[i - 1].Exit;
            Assert.True(gap >= TimeSpan.FromMilliseconds(200), $"{i}. bildirim öncekinin bitişinden {gap.TotalMilliseconds:F0} ms sonra");
        }
    }

    private sealed class FakeExtractor : IPreviewExtractor
    {
        private int _concurrent;

        public ConcurrentQueue<string> Calls { get; } = new();

        public HashSet<string> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> TransientFailFor { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> ThrowUnexpectedFor { get; } = new(StringComparer.OrdinalIgnoreCase);

        public TimeSpan Delay { get; set; }

        public Func<string, CancellationToken, Task>? BeforeExtract { get; set; }

        public int MaxConcurrent { get; private set; }

        public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
        {
            Calls.Enqueue(path);
            var now = Interlocked.Increment(ref _concurrent);
            lock (Calls)
            {
                MaxConcurrent = Math.Max(MaxConcurrent, now);
            }

            try
            {
                if (BeforeExtract is { } beforeExtract)
                {
                    await beforeExtract(path, ct);
                }

                if (Delay > TimeSpan.Zero)
                {
                    await Task.Delay(Delay, ct);
                }

                if (ThrowUnexpectedFor.Contains(path))
                {
                    throw new InvalidOperationException("beklenmeyen");
                }

                if (TransientFailFor.Contains(path))
                {
                    throw new PreviewExtractionException("geçici", isTransient: true);
                }

                return FailFor.Contains(path)
                    ? throw new PreviewExtractionException("bozuk")
                    : new PreviewImage([0xFF, 0xD8, .. System.Text.Encoding.UTF8.GetBytes(path)], 4000, 3000, PreviewSource.EmbeddedJpeg); // yol, sahte analizör için
            }
            finally
            {
                Interlocked.Decrement(ref _concurrent);
            }
        }
    }

    private sealed class FakeFrameAnalyzer : IFrameAnalyzer
    {
        public const double Score = 123.5;
        private int _calls;

        public int Calls => _calls;

        public TaskCompletionSource? Gate { get; set; }

        public HashSet<string> ThrowFor { get; } = new(StringComparer.OrdinalIgnoreCase);


        public ConcurrentBag<(ExifOrientation Orientation, FocusPoint? Focus)> Received { get; } = [];

        public AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation, FocusPoint? focus = null)
        {
            Interlocked.Increment(ref _calls);
            Received.Add((orientation, focus));
            Gate?.Task.Wait();
            if (ThrowFor.Contains(System.Text.Encoding.UTF8.GetString(preview.JpegData, 2, preview.JpegData.Length - 2)))
            {
                throw new InvalidOperationException("!_src.empty()"); // OpenCV benzeri beklenmeyen hata
            }

            var frame = new FrameAnalysis(
                new SharpnessResult(Score, new double[36], 6, null, 0.1, 0, BlurKind.Defocus),
                new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
                42,
                1024,
                768,
                []);
            return new AnalyzedFrame(frame, [0xFF, 0xD8, 0x01, 0xFF, 0xD9]);
        }
    }

    private sealed class FakeMetadataReader : IMetadataReader
    {
        public PhotoMetadata? Read(string path) =>
            PhotoMetadata.Empty with { CameraModel = "Test Kamera", Orientation = ExifOrientation.Rotate270, Focus = new FocusPoint(0.3, 0.6) };
    }
}

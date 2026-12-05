using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Infrastructure.Caching;

namespace Ayikla.Infrastructure.Analysis;

/// <summary>
/// Aşamalı analiz hattı (Bölüm 7.2), aşamalar sınırlı kanallarla bağlı:
/// <code>
/// önbellek kontrolü → önizleme çıkarma (4 paralel, G/Ç) → analiz (1–4 paralel, CPU) → tek yazıcı → toplu bildirim (250 ms)
/// </code>
/// Önbellekte geçerli sonucu olan fotoğraf hiç çözülmez. Kalıcı hatalar önbelleğe yazılır, geçiciler yazılmaz
/// (<see cref="ThumbnailService"/> ile aynı kural). Her şey iptal edilebilir; yazılmış sonuçlar geçerli kalır.
/// </summary>
public sealed class AnalysisPipeline(
    IPreviewExtractor extractor,
    IMetadataReader metadataReader,
    IFrameAnalyzer frameAnalyzer,
    IPhotoCache photoCache,
    IAnalysisCache analysisCache,
    IThumbnailStore thumbnails,
    IAppLog log,
    AnalysisPipelineOptions? options = null,
    Action<AnalysisRunMetrics>? measured = null) : IAnalysisPipeline
{
    private static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(5);

    private readonly AnalysisPipelineOptions _options = options ?? new AnalysisPipelineOptions();

    public async Task RunAsync(IReadOnlyList<PhotoItem> items, Action<AnalysisBatch> onBatch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(onBatch);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        var progress = new ProgressTracker(items.Count);

        var bounded = new BoundedChannelOptions(Math.Max(1, _options.ChannelCapacity)) { FullMode = BoundedChannelFullMode.Wait };
        var toExtract = Channel.CreateBounded<Work>(bounded);
        var toAnalyze = Channel.CreateBounded<Extracted>(bounded);
        var toWrite = Channel.CreateBounded<Outcome>(bounded);

        var extractWorkers = Math.Max(1, _options.ExtractParallelism);
        var analyzeWorkers = _options.AnalyzeParallelism > 0 ? _options.AnalyzeParallelism : AnalysisPipelineOptions.DefaultAnalyzeWorkers(Environment.ProcessorCount);

        // Bir aşamada beklenmeyen hata: diğerlerini durdur, yoksa dolu kanalda sonsuza dek beklerler.
        Task Guard(Func<Task> stage) => Task.Run(async () =>
        {
            try
            {
                await stage().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
        });

        var checkStage = Guard(async () =>
        {
            try
            {
                foreach (var item in items)
                {
                    token.ThrowIfCancellationRequested();
                    await CheckCacheAsync(item, toExtract.Writer, progress, token).ConfigureAwait(false);
                }
            }
            finally
            {
                toExtract.Writer.TryComplete();
            }
        });

        var extractStage = Guard(async () =>
        {
            try
            {
                await Task.WhenAll(Enumerable.Range(0, extractWorkers).Select(_ => Task.Run(async () =>
                {
                    await foreach (var work in toExtract.Reader.ReadAllAsync(token).ConfigureAwait(false))
                    {
                        await ExtractAsync(work, toAnalyze.Writer, toWrite.Writer, token).ConfigureAwait(false);
                    }
                }))).ConfigureAwait(false);
            }
            finally
            {
                toAnalyze.Writer.TryComplete();
            }
        });

        var analyzeStage = Guard(async () =>
        {
            try
            {
                await Task.WhenAll(Enumerable.Range(0, analyzeWorkers).Select(_ => Task.Run(async () =>
                {
                    await foreach (var extracted in toAnalyze.Reader.ReadAllAsync(token).ConfigureAwait(false))
                    {
                        await toWrite.Writer.WriteAsync(Analyze(extracted), token).ConfigureAwait(false);
                    }
                }))).ConfigureAwait(false);
            }
            finally
            {
                // Çıkarma aşaması hata sonuçlarını doğrudan yazıcıya gönderir; o da bitmeden kapatılmaz.
                await extractStage.ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
                toWrite.Writer.TryComplete();
            }
        });

        var writeStage = Guard(async () =>
        {
            await foreach (var outcome in toWrite.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                await WriteAsync(outcome, progress, token).ConfigureAwait(false);
            }
        });

        var stages = Task.WhenAll(checkStage, extractStage, analyzeStage, writeStage);
        var interval = _options.BatchInterval ?? TimeSpan.FromMilliseconds(250);
        // Aralık her bildirimden sonra yeniden başlar (Aşama 18): sabit saatli zamanlayıcıda yavaş bir arayüz güncellemesinden
        // ya da yük altında geciken tıktan sonra sıradaki bildirim hemen geliyordu.
        try
        {
            while (!stages.IsCompleted)
            {
                var wait = Task.Delay(interval, token);
                await Task.WhenAny(wait, stages).ConfigureAwait(false);
                if (stages.IsCompleted || token.IsCancellationRequested)
                {
                    break;
                }

                var batch = progress.TakeBatch(isFinal: false);
                if (batch.Results.Count > 0)
                {
                    onBatch(batch);
                }
            }

            await stages.ConfigureAwait(false); // iptal ya da hata burada yükselir
            ct.ThrowIfCancellationRequested();
            onBatch(progress.TakeBatch(isFinal: true));
        }
        catch
        {
            // Arayüz bildiriminde hata varsa da arka plan işçilerini bekle; önbellek erken kapatılmasın.
            await stop.CancelAsync().ConfigureAwait(false);
            try { await stages.ConfigureAwait(false); }
            catch (Exception) { /* İlk hata korunur. */ }
            throw;
        }
        finally
        {
            // Ölçüm / raporlama hatası fotoğraf analizini bozmasın.
            try { measured?.Invoke(progress.Measure(extractWorkers, analyzeWorkers, ct.IsCancellationRequested)); }
            catch (Exception ex) { log.Warn("Analysis telemetry failed.", ex); }
        }
    }

    private async Task CheckCacheAsync(PhotoItem item, ChannelWriter<Work> next, ProgressTracker progress, CancellationToken ct)
    {
        FileStamp stamp;
        try
        {
            stamp = FileStamp.FromFile(item.PrimaryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            progress.Add(new PhotoAnalysisResult(item, null, PhotoMetadata.Empty, ThumbnailService.FileMissingMessage));
            return;
        }

        var photo = await photoCache.TryGetAsync(stamp, ct).ConfigureAwait(false);
        if (photo?.Error is { } error)
        {
            progress.Add(new PhotoAnalysisResult(item, null, photo.Metadata, error), cached: true); // kalıcı hata: dosya değişene kadar denenmez
            return;
        }

        // Küçük resim dosyası şart değil: eksikse görünür olunca ThumbnailService üretir; analiz yeniden yapılmaz.
        if (photo is not null && await analysisCache.TryGetAnalysisAsync(stamp, ct).ConfigureAwait(false) is { } cached)
        {
            if (photo.MetadataStale && metadataReader.Read(stamp.Path) is { } fresh)
            {
                // Aşama 30: eski sürümün satırı (seri numarası yok): yalnız EXIF okunur, analiz önbellekten kalır.
                photo = photo with { Metadata = fresh, MetadataStale = false };
                await photoCache.UpsertAsync(photo, ct).ConfigureAwait(false);
            }

            progress.Add(new PhotoAnalysisResult(item, cached, photo.Metadata, null), cached: true);
            return;
        }

        await next.WriteAsync(new Work(item, stamp), ct).ConfigureAwait(false);
    }

    private async Task ExtractAsync(Work work, ChannelWriter<Extracted> next, ChannelWriter<Outcome> failures, CancellationToken ct)
    {
        var metadata = metadataReader.Read(work.Stamp.Path);
        PreviewImage preview;
        try
        {
            preview = await extractor.ExtractAsync(work.Stamp.Path, ct).ConfigureAwait(false);
        }
        catch (PreviewExtractionException ex)
        {
            await failures.WriteAsync(new Outcome(work, metadata, null, null, ex), ct).ConfigureAwait(false);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Tek bir dosya hattı durdurmaz. Nedeni bilinmediği için geçici sayılır: önbelleğe yazılmaz, sonra yeniden denenir.
            var error = new PreviewExtractionException($"Beklenmeyen hata: {ex.Message}", ex, isTransient: true);
            await failures.WriteAsync(new Outcome(work, metadata, null, null, error), ct).ConfigureAwait(false);
            return;
        }

        await next.WriteAsync(new Extracted(work, metadata, preview), ct).ConfigureAwait(false);
    }

    private Outcome Analyze(Extracted extracted)
    {
        var metadata = extracted.Metadata ?? PhotoMetadata.Empty;
        try
        {
            var frame = frameAnalyzer.Analyze(extracted.Preview, metadata.Orientation, metadata.Focus);
            return new Outcome(extracted.Work, extracted.Metadata, extracted.Preview, frame, null);
        }
        catch (PreviewExtractionException ex)
        {
            return new Outcome(extracted.Work, extracted.Metadata, extracted.Preview, null, ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ör. OpenCV çok küçük karede hata verir. Tek kare hattı durdurmamalı; aynı önizleme her seferinde aynı
            // hatayı vereceği için kalıcı sayılır (dosya değişene kadar yeniden denenmez).
            var error = new PreviewExtractionException($"Analiz başarısız: {ex.Message}", ex);
            return new Outcome(extracted.Work, extracted.Metadata, extracted.Preview, null, error);
        }
    }

    private async Task WriteAsync(Outcome outcome, ProgressTracker progress, CancellationToken ct)
    {
        var (work, metadata) = (outcome.Work, outcome.Metadata);
        var shownMetadata = metadata ?? PhotoMetadata.Empty;

        if (outcome.Frame is not { } frame)
        {
            var error = outcome.Error!;
            log.Warn($"{Path.GetFileName(work.Stamp.Path)}: {error.Message}{(error.IsTransient ? " (geçici)" : string.Empty)}", error);
            if (!error.IsTransient && metadata is not null)
            {
                await photoCache.UpsertAsync(new CachedPhoto(work.Stamp, metadata, 0, 0, null, ThumbnailService.PreviewFailedMessage), ct).ConfigureAwait(false);
            }

            progress.Add(new PhotoAnalysisResult(work.Item, null, shownMetadata, ThumbnailService.PreviewFailedMessage));
            return;
        }

        var analysis = new PhotoAnalysis(work.Stamp, frame.Analysis);
        try
        {
            // ThumbnailService bu dosya için küçük resmi zaten yazdıysa üzerine yazılmaz: ızgara onu o an
            // okuyor olabilir ve iki yazıcı aynı dosyada çakışır.
            var existing = await photoCache.TryGetAsync(work.Stamp, ct).ConfigureAwait(false);
            if (existing is not { Error: null } || !File.Exists(thumbnails.GetPath(work.Stamp.Path)))
            {
                await thumbnails.WriteAsync(work.Stamp.Path, frame.ThumbnailJpeg, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Küçük resim yazılamadı: analiz yine önbelleğe yazılır, küçük resmi gerekince ThumbnailService üretir.
            log.Warn($"{Path.GetFileName(work.Stamp.Path)}: küçük resim yazılamadı", ex);
        }

        if (metadata is not null) // meta veri o an okunamadıysa satır yazılmaz, sonra yeniden analiz edilir
        {
            var preview = outcome.Preview!;
            await photoCache.UpsertAsync(new CachedPhoto(work.Stamp, metadata, preview.Width, preview.Height, preview.Source, null), ct).ConfigureAwait(false);
            await analysisCache.UpsertAnalysisAsync(analysis, ct).ConfigureAwait(false);
        }

        progress.Add(new PhotoAnalysisResult(work.Item, analysis, shownMetadata, null));
    }

    private sealed record Work(PhotoItem Item, FileStamp Stamp);

    private sealed record Extracted(Work Work, PhotoMetadata? Metadata, PreviewImage Preview);

    private sealed record Outcome(Work Work, PhotoMetadata? Metadata, PreviewImage? Preview, AnalyzedFrame? Frame, PreviewExtractionException? Error)
    {
        // Önizleme baytları yazıcıya taşınmaz (bellek): yalnızca boyut ve kaynak gerekir.
        public PreviewImage? Preview { get; } = Preview is null ? null : Preview with { JpegData = [] };
    }

    /// <summary>Biten sonuçları biriktirir; ilerleme ve hız (son 5 sn'lik pencere) hesaplar.</summary>
    private sealed class ProgressTracker(int total)
    {
        private readonly ConcurrentQueue<PhotoAnalysisResult> _pending = new();
        private readonly Queue<long> _recent = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private int _completed;
        private int _failed;
        private int _cacheHits;

        public AnalysisRunMetrics Measure(int extract, int analyze, bool cancelled) =>
            new(total, _completed, _failed, _cacheHits, _clock.Elapsed.TotalMilliseconds, extract, analyze, cancelled);

        public void Add(PhotoAnalysisResult result, bool cached = false)
        {
            if (cached) Interlocked.Increment(ref _cacheHits);
            _pending.Enqueue(result);
            Interlocked.Increment(ref _completed);
            if (result.Error is not null)
            {
                Interlocked.Increment(ref _failed);
            }

            lock (_recent)
            {
                _recent.Enqueue(_clock.ElapsedTicks);
            }
        }

        public AnalysisBatch TakeBatch(bool isFinal)
        {
            var results = new List<PhotoAnalysisResult>();
            while (_pending.TryDequeue(out var result))
            {
                results.Add(result);
            }

            double rate;
            lock (_recent)
            {
                var now = _clock.ElapsedTicks;
                var windowTicks = (long)(RateWindow.TotalSeconds * Stopwatch.Frequency);
                while (_recent.Count > 0 && now - _recent.Peek() > windowTicks)
                {
                    _recent.Dequeue();
                }

                var seconds = Math.Min(RateWindow.TotalSeconds, Math.Max(_clock.Elapsed.TotalSeconds, 0.001));
                rate = _recent.Count / seconds;
            }

            var completed = Volatile.Read(ref _completed);
            var remaining = rate > 0 && completed < total ? TimeSpan.FromSeconds((total - completed) / rate) : (TimeSpan?)null;
            return new AnalysisBatch(results, new AnalysisProgress(completed, total, Volatile.Read(ref _failed), rate, remaining), isFinal);
        }
    }
}

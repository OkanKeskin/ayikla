// Aşama 3 benchmark'ı (Bölüm 7.5): 1.000 RAW, SSD, 8 çekirdek → 60 sn'nin altında.
// Kullanım: dotnet run -c Release --project src/Ayikla.Benchmark -- <klasör> [--extract N] [--analyze N] [--memory]
// --memory (Aşama 7.2 uzun çalışma): her 500 karede yönetilen bellek ve süreç özel belleği; sonda 1000. kareden
// sona özel bellek artışı (eşik 150 MB). Sızıntı (OpenCV Mat, yerel önizleme) kare sayısıyla doğrusal büyür.
// Her çalıştırma yeni bir geçici önbellek klasörü kullanır (önbellek isabeti olmasın). Klasör silinmez
// (projede silme yok); yolu çıktıda yazar.
using System.Diagnostics;
using System.Globalization;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using Ayikla.Infrastructure.Analysis;
using Ayikla.Infrastructure.Caching;
using Ayikla.Infrastructure.Files;
using OpenCvSharp;

var culture = CultureInfo.GetCultureInfo("tr-TR");
if (args.Length == 0)
{
    Console.WriteLine("Kullanım: Ayikla.Benchmark <klasör> [--extract N] [--analyze N] [--memory]");
    return 2;
}

int Option(string name, int fallback)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out var value) ? value : fallback;
}

var folder = args[0];
var extractParallelism = Option("--extract", 4);
var analyzeParallelism = Option("--analyze", Math.Max(1, Environment.ProcessorCount - 1));
Cv2.SetNumThreads(1); // paralellik hattın işçilerinden gelir; OpenCV'nin iç iş parçacıkları aşırı abonelik yaratır

var discovery = await new FileDiscoveryService().DiscoverAsync([folder], CancellationToken.None);
var items = discovery.Items;
Console.WriteLine($"Klasör: {folder}");
Console.WriteLine($"Fotoğraf: {items.Count:N0} · işlemci: {Environment.ProcessorCount} · çıkarma: {extractParallelism} · analiz: {analyzeParallelism}");

var cacheRoot = Path.Combine(Path.GetTempPath(), "ayikla-bench", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
var paths = new AppDataPaths(cacheRoot);
using var cache = new SqlitePhotoCache(paths.CacheDatabase);
var log = NullAppLog.Instance;
var extractor = new TimedExtractor(new CompositePreviewExtractor(new JpegFilePreviewExtractor(), new LibRawPreviewExtractor(log), null, log));
var models = args.Contains("--no-models") ? null : LocalFaceModels.TryLoad(LocalFaceModels.DefaultDirectory);
Console.WriteLine(models is null ? "Yerel yüz / göz modelleri: yok (kural tabanlı)" : "Yerel yüz / göz modelleri: var");
var analyzer = new TimedAnalyzer(FrameAnalyzer.CreateDefault(new FaceDetectionOptions { LocalModels = models is not null }, models));
var pipeline = new AnalysisPipeline(extractor, new MetadataReader(), analyzer, cache, cache, new FileThumbnailStore(paths.ThumbnailDirectory), log,
    new AnalysisPipelineOptions(extractParallelism, analyzeParallelism));

const int MemoryStep = 500;
const long MemoryGrowthLimitMb = 150;
var trackMemory = args.Contains("--memory");
var memory = new List<(int Frames, long PrivateMb)>();
var nextSample = MemoryStep;

void SampleMemory(int frames)
{
    var managedMb = GC.GetTotalMemory(forceFullCollection: true) / (1024 * 1024);
    using var process = Process.GetCurrentProcess();
    var privateMb = process.PrivateMemorySize64 / (1024 * 1024);
    memory.Add((frames, privateMb));
    Console.WriteLine($"  bellek @ {frames:N0} kare: yönetilen {managedMb:N0} MB · özel {privateMb:N0} MB");
}

var lastPrint = Stopwatch.StartNew();
var total = Stopwatch.StartNew();
AnalysisProgress? final = null;
await pipeline.RunAsync(items, batch =>
{
    while (trackMemory && batch.Progress.Completed >= nextSample)
    {
        SampleMemory(nextSample);
        nextSample += MemoryStep;
    }

    if (batch.IsFinal)
    {
        final = batch.Progress;
    }
    else if (lastPrint.Elapsed > TimeSpan.FromSeconds(2))
    {
        Console.WriteLine($"  {AnalysisProgressFormatter.Format(batch.Progress)}");
        lastPrint.Restart();
    }
}, CancellationToken.None);
total.Stop();

var seconds = total.Elapsed.TotalSeconds;
var perThousand = items.Count > 0 ? seconds / items.Count * 1000 : 0;
Console.WriteLine();
Console.WriteLine($"Toplam süre:        {seconds.ToString("F1", culture)} sn");
Console.WriteLine($"Hız:                {(items.Count / seconds).ToString("F1", culture)} kare/sn");
Console.WriteLine($"Hata:               {final?.Failed ?? 0}");
Console.WriteLine($"Çıkarma (ortalama): {extractor.AverageMs.ToString("F1", culture)} ms/dosya ({extractor.Count} çağrı)");
Console.WriteLine($"Analiz (ortalama):  {analyzer.AverageMs.ToString("F1", culture)} ms/kare ({analyzer.Count} çağrı)");
Console.WriteLine($"1.000 dosya için:   {perThousand.ToString("F1", culture)} sn (hedef < 60 sn) → {(perThousand < 60 ? "KARŞILANDI" : "KARŞILANMADI")}");
if (trackMemory)
{
    var completed = final?.Completed ?? items.Count;
    if (memory.Count == 0 || memory[^1].Frames != completed)
    {
        SampleMemory(completed);
    }
    var baseline = memory.FirstOrDefault(m => m.Frames >= 1000);
    if (baseline.Frames == 0)
    {
        Console.WriteLine("Bellek artışı:      ölçülemedi (1.000 kareden az)");
    }
    else
    {
        var growth = memory[^1].PrivateMb - baseline.PrivateMb;
        Console.WriteLine($"Bellek artışı (1000→son): {growth:N0} MB (eşik {MemoryGrowthLimitMb} MB) → {(growth <= MemoryGrowthLimitMb ? "KARŞILANDI" : "KARŞILANMADI")}");
    }
}

Console.WriteLine($"Geçici önbellek:    {cacheRoot}");
return 0;

internal sealed class TimedExtractor(IPreviewExtractor inner) : IPreviewExtractor
{
    private long _ticks;
    private int _count;

    public int Count => _count;

    public double AverageMs => _count == 0 ? 0 : TimeSpan.FromTicks(_ticks / _count).TotalMilliseconds;

    public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            return await inner.ExtractAsync(path, ct);
        }
        finally
        {
            Interlocked.Add(ref _ticks, watch.Elapsed.Ticks);
            Interlocked.Increment(ref _count);
        }
    }
}

internal sealed class TimedAnalyzer(IFrameAnalyzer inner) : IFrameAnalyzer
{
    private long _ticks;
    private int _count;

    public int Count => _count;

    public double AverageMs => _count == 0 ? 0 : TimeSpan.FromTicks(_ticks / _count).TotalMilliseconds;

    public AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation, FocusPoint? focus = null)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            return inner.Analyze(preview, orientation, focus);
        }
        finally
        {
            Interlocked.Add(ref _ticks, watch.Elapsed.Ticks);
            Interlocked.Increment(ref _count);
        }
    }
}

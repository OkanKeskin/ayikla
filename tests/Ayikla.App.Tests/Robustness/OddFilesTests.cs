using System.Diagnostics;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Analysis;

namespace Ayikla.App.Tests.Robustness;

/// <summary>
/// Garip dosyalar gerçek çıkarıcı + analizör + önbellekten geçer (Aşama 7.2, Task 1): hiçbiri hattı durdurmaz, her biri ya
/// analiz edilir ya "önizleme alınamadı" olur, kaynak dosyalara dokunulmaz.
/// </summary>
public sealed class OddFilesTests : IDisposable
{
    private static readonly string[] RawExtensions = [".CR2", ".CR3", ".NEF", ".ARW", ".RAF", ".ORF", ".RW2", ".DNG", ".PEF"];

    private readonly string _root = Directory.CreateTempSubdirectory("ayikla-odd").FullName;

    private string Folder => Path.Combine(_root, "çekim");

    private string CacheRoot => Path.Combine(_root, "önbellek");

    public void Dispose()
    {
        // Yalnızca testin geçici klasörü; salt okunur / gizli öznitelikler önce kaldırılır.
        foreach (var file in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private static Dictionary<string, PhotoAnalysisResult> ByPath(IReadOnlyList<PhotoAnalysisResult> results) =>
        results.ToDictionary(r => r.Item.PrimaryPath, StringComparer.OrdinalIgnoreCase);

    private static void AssertAnalyzed(Dictionary<string, PhotoAnalysisResult> results, string path)
    {
        Assert.True(results.TryGetValue(path, out var result), $"{Path.GetFileName(path)}: sonuç yok");
        Assert.True(result.Analysis is not null, $"{Path.GetFileName(path)}: analiz edilmedi ({result.Error})");
    }

    private static void AssertFailedSoftly(Dictionary<string, PhotoAnalysisResult> results, string path)
    {
        Assert.True(results.TryGetValue(path, out var result), $"{Path.GetFileName(path)}: sonuç yok");
        Assert.True(result.Analysis is null && !string.IsNullOrEmpty(result.Error), $"{Path.GetFileName(path)}: hata bekleniyordu");
    }

    private List<string> WriteOddCorpus()
    {
        Directory.CreateDirectory(Folder);
        return
        [
            OddFiles.ZeroByte(Folder),
            OddFiles.TruncatedJpeg(Folder),
            OddFiles.RandomBytes(Folder, ".jpg"),
            OddFiles.RandomBytes(Folder, ".png", seed: 8),
            OddFiles.RandomBytes(Folder, ".heic", seed: 9),
            OddFiles.GrayscaleJpeg(Folder),
            OddFiles.CmykJpeg(Folder),
            OddFiles.ProgressiveJpeg(Folder),
            OddFiles.Png16Bit(Folder),
            OddFiles.PngWithAlpha(Folder),
            OddFiles.PalettePng(Folder),
            OddFiles.OnePixelJpeg(Folder),
            OddFiles.PanoramaJpeg(Folder),
            OddFiles.JpegWithBrokenExif(Folder),
        ];
    }

    [Fact]
    public async Task Every_odd_file_ends_with_a_result_or_an_error()
    {
        var files = WriteOddCorpus();

        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));

        Assert.Equal(files.Count, results.Count);
        foreach (var name in new[] { "sifir.jpg", "yarim.jpg", "rastgele.jpg", "rastgele.png", "rastgele.heic" })
        {
            AssertFailedSoftly(results, Path.Combine(Folder, name));
        }

        foreach (var name in new[] { "gri.jpg", "cmyk.jpg", "asamali.jpg", "derin16.png", "saydam.png", "palet.png", "bir-piksel.jpg", "panorama.jpg", "bozuk-exif.jpg" })
        {
            AssertAnalyzed(results, Path.Combine(Folder, name));
        }
    }

    [Fact]
    public async Task Corrupt_raw_files_fail_softly()
    {
        Directory.CreateDirectory(Folder);
        var files = RawExtensions.Select((e, i) => OddFiles.RandomBytes(Folder, e, seed: 100 + i)).ToList();
        var samples = new[] { "canon_5d4.CR2", "canon_r6.CR3", "nikon_z6.NEF", "sony_a7m3.ARW", "fuji_xt3.RAF", "olympus_em1m2.ORF", "panasonic_g9.RW2", "pentax_k1.DNG", "pentax_k1.PEF" };
        files.AddRange(samples.Select(s => OddFiles.TruncatedRaw(Folder, s)).OfType<string>());

        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));

        Assert.Equal(files.Count, results.Count);
        foreach (var path in files.Where(f => Path.GetFileName(f).StartsWith("rastgele", StringComparison.Ordinal)))
        {
            AssertFailedSoftly(results, path);
        }

        // Kesik RAW: gömülü önizleme dosyanın başındaysa analiz edilebilir; edilemiyorsa yumuşak hata olmalı.
        Assert.All(results.Values, r => Assert.True(r.Analysis is not null || !string.IsNullOrEmpty(r.Error)));
    }

    [Theory]
    [InlineData(".NEF")]
    [InlineData(".CR2")]
    [InlineData(".png")]
    public async Task Jpeg_renamed_as_another_format_is_analyzed_or_reported(string extension)
    {
        Directory.CreateDirectory(Folder);
        var path = OddFiles.JpegRenamedAs(Folder, extension);

        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));

        var result = Assert.Single(results).Value;
        Assert.Equal(path, result.Item.PrimaryPath, StringComparer.OrdinalIgnoreCase);
        Assert.True(result.Analysis is not null || !string.IsNullOrEmpty(result.Error));
    }

    [Fact]
    public async Task Orientation_is_applied_for_all_eight_values()
    {
        Directory.CreateDirectory(Folder);
        var files = Enumerable.Range(1, 8).ToDictionary(o => o, o => OddFiles.JpegWithOrientation(Folder, o));

        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));

        foreach (var (orientation, path) in files)
        {
            AssertAnalyzed(results, path);
            var frame = results[path].Analysis!.Frame;
            var expected = orientation <= 4 ? (1024, 768) : (768, 1024);
            Assert.True(expected == (frame.Width, frame.Height), $"yön {orientation}: {frame.Width}×{frame.Height}, okunan {results[path].Metadata.Orientation}");
        }
    }

    [Fact]
    public async Task Broken_exif_does_not_block_analysis()
    {
        Directory.CreateDirectory(Folder);
        var path = OddFiles.JpegWithBrokenExif(Folder);

        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));

        AssertAnalyzed(results, path);
        Assert.Null(results[path].Metadata.CaptureTime);
    }

    private static IEnumerable<double> Numbers(FrameAnalysis frame)
    {
        var s = frame.Sharpness;
        var e = frame.Exposure;
        IEnumerable<double> values = [s.Score, s.Directionality, s.MotionAngleDegrees, .. s.CellScores, e.MeanLuma, e.ClippedRatio, e.DarkRatio, e.ClippedRed, e.ClippedGreen, e.ClippedBlue];
        if (s.FaceScore is { } face)
        {
            values = values.Append(face);
        }

        return values.Concat(frame.Faces.Where(f => f.Eyes is not null).Select(f => f.Eyes!.Openness));
    }

    [Fact]
    public async Task Constant_frames_give_finite_metrics()
    {
        Directory.CreateDirectory(Folder);
        for (var i = 0; i < 27; i++)
        {
            using var scene = OddFiles.Scene(1600, 1200, seed: 200 + i);
            File.WriteAllBytes(Path.Combine(Folder, $"sahne-{i:00}.jpg"), OddFiles.Jpeg(scene));
        }

        var constants = new[] { (byte)0, (byte)128, (byte)255 }.Select(g => OddFiles.ConstantJpeg(Folder, g)).ToList();

        var first = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));
        var second = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot)); // önbellekten

        foreach (var path in constants)
        {
            AssertAnalyzed(first, path);
            AssertAnalyzed(second, path);
            Assert.All(Numbers(first[path].Analysis!.Frame), v => Assert.True(double.IsFinite(v), $"{Path.GetFileName(path)}: {v}"));
            Assert.Equal(Numbers(first[path].Analysis!.Frame), Numbers(second[path].Analysis!.Frame));
        }

        var metrics = second.Values.Select(r => PhotoMetrics.From(r.Item.PrimaryPath, r.Analysis!.Frame, null)).ToList();
        var all = CullSettings.Default with
        {
            Blurry = new CategorySettings(true, Sensitivity.High),
            Dark = new CategorySettings(true, Sensitivity.High),
            Bright = new CategorySettings(true, Sensitivity.High),
            ClosedEyes = new CategorySettings(true, Sensitivity.High),
        };
        var texts = new ThresholdEngine().Evaluate(metrics, all).SelectMany(v => v.Findings).Select(f => f.Explanation).ToList();
        Assert.All(texts, t => Assert.DoesNotContain("NaN", t, StringComparison.Ordinal));
        Assert.All(texts, t => Assert.DoesNotContain("∞", t, StringComparison.Ordinal));
        Assert.All(texts, t => Assert.DoesNotContain("Infinity", t, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Huge_png_is_analyzed_within_memory()
    {
        Directory.CreateDirectory(Folder);
        var path = OddFiles.HugePng(Folder);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var baseline = process.PrivateMemorySize64;
        var peak = baseline;
        using var stop = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                process.Refresh();
                peak = Math.Max(peak, process.PrivateMemorySize64);
                await Task.Delay(100);
            }
        });

        var watch = Stopwatch.StartNew();
        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));
        watch.Stop();
        await stop.CancelAsync();
        await sampler;

        var result = results[path];
        Assert.True(result.Analysis is not null || !string.IsNullOrEmpty(result.Error));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"süre {watch.Elapsed.TotalSeconds:F1} sn");
        var growthMb = (peak - baseline) / (1024.0 * 1024.0);
        Assert.True(growthMb < 1536, $"bellek artışı {growthMb:F0} MB");
    }

    [Fact]
    public async Task Sources_are_untouched_after_analysis()
    {
        WriteOddCorpus();
        var readOnly = OddFiles.JpegWithOrientation(Folder, 6);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var hidden = OddFiles.ProgressiveJpeg(Path.Combine(Folder, "gizli"));
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var before = EndToEnd.Fingerprint(Folder);

        await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot);
        var afterFirst = EndToEnd.Fingerprint(Folder);
        await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot);
        var afterSecond = EndToEnd.Fingerprint(Folder);

        Assert.Equal(before, afterFirst);
        Assert.Equal(before, afterSecond);
    }

    [Fact]
    public async Task Unicode_and_long_paths_are_analyzed()
    {
        var turkish = OddFiles.ProgressiveJpeg(Path.Combine(Folder, "Düğün ğüşiöçİı", "Çekim 1"));
        var deep = Folder;
        while (deep.Length < 300)
        {
            deep = Path.Combine(deep, "çok-uzun-bir-klasör-adı-ğüş");
        }

        var longPath = OddFiles.GrayscaleJpeg(deep);
        Assert.True(longPath.Length > 260);

        var results = ByPath(await EndToEnd.AnalyzeFolderAsync(Folder, CacheRoot));

        AssertAnalyzed(results, turkish);
        AssertAnalyzed(results, longPath);
    }
}

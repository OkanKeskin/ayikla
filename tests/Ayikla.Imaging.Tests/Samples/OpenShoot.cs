using System.Text.Json;
using System.Text.Json.Serialization;
using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>Manifestteki bir açık lisanslı fotoğraf (Wikimedia Commons) ve elle verilmiş etiketleri.</summary>
/// <param name="Faces">
/// Dedektörün bulması beklenen her yüzün (aşağı yukarı önden, iki göz görünür, ≥ 50 px, ağız burun açık) burun kökü,
/// analiz çözünürlüğünde (uzun kenar 1024, yön düzeltilmiş); boş = böyle yüz yok.
/// </param>
/// <param name="OtherFaces">Kapsam dışı gerçek yüzler (profil, maskeli, küçük, afiş): bunlara denk gelen tespit sahte sayılmaz.</param>
public sealed record OpenPhoto(
    string Set,
    string File,
    string Page,
    string Url,
    string Author,
    string License,
    string Sha1,
    IReadOnlyList<CullReason> Expect,
    IReadOnlyList<CullReason> MustNot,
    IReadOnlyList<int[]> Faces,
    bool ClosedEyes = false,
    IReadOnlyList<int[]>? OtherFaces = null);

public sealed record OpenManifest(IReadOnlyList<OpenPhoto> Photos);

/// <summary>
/// Açık lisanslı fotoğraflarla ölçüm (Aşama 7.2, Task 3). Fotoğraflar git dışında (<c>tests/samples/acik/&lt;set&gt;/</c>,
/// <c>tests/get-open-photos.ps1</c> indirir); manifest (<c>tests/open-photos.json</c>) atıf ve etiketleri taşır.
/// </summary>
public static class OpenShoot
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
    };

    private static readonly Lazy<IReadOnlyList<Analyzed>> Analyses = new(AnalyzeAll);

    public static string Directory { get; } = Path.Combine(SampleFiles.Directory, "acik");

    public static string ManifestPath { get; } = Path.Combine(SampleFiles.Directory, "..", "open-photos.json");

    public static OpenManifest Manifest => JsonSerializer.Deserialize<OpenManifest>(File.ReadAllText(ManifestPath), Json)!;

    public static string PathOf(OpenPhoto p) => Path.Combine(Directory, p.Set, p.File);

    public static bool Available => File.Exists(ManifestPath) && System.IO.Directory.Exists(Directory) && Manifest.Photos.All(p => File.Exists(PathOf(p)));

    public static IReadOnlyList<Analyzed> All => Analyses.Value;

    public static IEnumerable<Analyzed> In(params string[] sets) => All.Where(a => sets.Contains(a.Photo.Set, StringComparer.Ordinal));

    /// <summary>Verilen kareler tek segment olarak (çekim zamanları yok sayılır) değerlendirilir.</summary>
    public static LabeledShootReport Evaluate(IReadOnlyList<Analyzed> frames, CullSettings settings)
    {
        var metrics = frames.Select(a => a.Metrics with { CaptureTime = null }).ToList();
        var verdicts = new ThresholdEngine().Run(metrics, settings).Verdicts.ToDictionary(v => v.Path);
        return new LabeledShootReport(settings, frames.Select(a => Row(a, verdicts.TryGetValue(a.Metrics.Path, out var v) ? v.Findings : [])).ToList());
    }

    /// <summary>
    /// Kusurlu kare tek başına bir referans setine (iyi kareler) eklenir; yalnız onun bulguları döner. Tamamı kusurlu bir
    /// set kendi içinde göreceli değerlendirilemez (hepsi aynı ölçüde bozuk).
    /// </summary>
    public static IReadOnlyList<Finding> FindingsAgainst(Analyzed frame, IReadOnlyList<Analyzed> reference, CullSettings settings)
    {
        var metrics = reference.Select(a => a.Metrics with { CaptureTime = null }).Append(frame.Metrics with { CaptureTime = null }).ToList();
        return new ThresholdEngine().Evaluate(metrics, settings).SingleOrDefault(v => v.Path == frame.Metrics.Path)?.Findings ?? [];
    }

    public static LabeledRow Row(Analyzed a, IReadOnlyList<Finding> findings)
    {
        var frame = a.Frame;
        var centers = a.Photo.Faces.Select(c => new OpenCvSharp.Point(c[0], c[1])).ToList();
        var others = (a.Photo.OtherFaces ?? []).Select(c => new OpenCvSharp.Point(c[0], c[1])).ToList();
        var trueFaces = frame.Faces.Count(f => centers.Any(c => f.Bounds.Contains(c)));
        var otherHits = frame.Faces.Count(f => !centers.Any(c => f.Bounds.Contains(c)) && others.Any(c => f.Bounds.Contains(c)));
        var largest = frame.Faces.OrderByDescending(f => f.Bounds.Width).FirstOrDefault();
        var label = new ShootLabel(
            $"{a.Photo.Set}/{a.Photo.File}",
            a.Photo.Expect.ToHashSet(),
            new HashSet<CullReason>(),
            a.Photo.MustNot.ToHashSet(),
            centers.Count > 0);
        return new LabeledRow(
            label,
            findings,
            frame.Faces.Count,
            frame.Faces.Count(f => LabeledShoot.Plausible(f, frame)),
            trueFaces > 0,
            frame.Faces.Count - trueFaces - otherHits,
            largest is null ? null : largest.Bounds.Width / (double)frame.Width,
            largest?.Eyes?.Openness,
            a.Metrics.FaceSharpness,
            a.Metrics.Sharpness,
            a.Metrics.FocusSharpness,
            a.Metrics.MeanLuma);
    }

    private static List<Analyzed> AnalyzeAll()
    {
        var photos = Manifest.Photos;
        var extractor = new JpegFilePreviewExtractor();
        var reader = new MetadataReader();
        var analyzer = FrameAnalyzer.CreateDefault();
        var results = new Analyzed[photos.Count];
        Parallel.For(0, photos.Count, i =>
        {
            var path = PathOf(photos[i]);
            var meta = reader.Read(path) ?? PhotoMetadata.Empty;
            var preview = extractor.ExtractAsync(path, CancellationToken.None).GetAwaiter().GetResult();
            var frame = analyzer.Analyze(preview, meta.Orientation, meta.Focus).Analysis;
            results[i] = new Analyzed(photos[i], frame, PhotoMetrics.From(path, frame, meta.CaptureTime));
        });
        return [.. results];
    }

    public sealed record Analyzed(OpenPhoto Photo, FrameAnalysis Frame, PhotoMetrics Metrics);
}

/// <summary>Açık fotoğraf seti indirilmemişse atlanan test.</summary>
public sealed class OpenShootFactAttribute : FactAttribute
{
    public OpenShootFactAttribute()
    {
        if (!OpenShoot.Available)
        {
            Skip = "Açık fotoğraf seti yok: powershell -File tests/get-open-photos.ps1";
        }
    }
}

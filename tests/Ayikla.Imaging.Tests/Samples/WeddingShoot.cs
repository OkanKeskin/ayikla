using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>Elle işaretlenmiş göz durumu; <see cref="Unsure"/> (aşağı bakan, kısık) yalnız bulma hedefine girer.</summary>
public enum EyeMark
{
    Open,
    Closed,
    Unsure,
}

/// <summary>İşaretli yüz: göz merkezleri, EXIF yönüyle düzeltilmiş karenin genişlik / yükseklik oranı (0–1).</summary>
public sealed record MarkedFace(Point2d LeftEye, Point2d RightEye, EyeMark Eyes);

public sealed record WeddingFaceRow(string File, MarkedFace Face, bool Found, double? Openness, IReadOnlyList<CullReason> Reasons);

/// <param name="UnmatchedCandidates">Hiçbir işaretli gözü içermeyen yüz adayları (sahte ya da işaretlenmemiş küçük / profil yüz).</param>
public sealed record WeddingReport(int Marked, int Found, int UnmatchedCandidates, IReadOnlyList<WeddingFaceRow> Rows);

/// <summary>
/// Kullanıcının işaretsiz sorunlu düğün kareleri (Aşama 10; git'e eklenmez). Analiz karesinde yaklaşık 60 px'ten geniş, iki
/// gözü görünen yüzlerin gözleri elle işaretlendi; küçük (09451–09459 serisi), tam profil, arkası dönük ve çok karanlık
/// yüzler işaretsizdir.
/// </summary>
public static class WeddingShoot
{
    private static readonly Lazy<IReadOnlyList<Analyzed>> Analyses = new(AnalyzeAll);

    public static string Directory { get; } = Path.Combine(SampleFiles.RepositoryRoot, "foto ayıklama uyulaması için fotoğraflar");

    /// <summary>Kullanıcı seti uygulamada ayıklayınca kareler buraya taşınır; set yine tamdır.</summary>
    private static string CulledDirectory => Path.Combine(Directory, "_Elenenler");

    public static bool Available => Faces.Keys.All(f => File.Exists(Path.Combine(Directory, f)) || File.Exists(Path.Combine(CulledDirectory, f)));

    public static IReadOnlyDictionary<string, MarkedFace[]> Faces { get; } = new Dictionary<string, MarkedFace[]>(StringComparer.Ordinal)
    {
        ["DSC01435.JPG"] = [new(new(0.369, 0.323), new(0.403, 0.323), EyeMark.Open), new(new(0.548, 0.381), new(0.582, 0.381), EyeMark.Open)],
        ["DSC01509.JPG"] = [new(new(0.379, 0.440), new(0.435, 0.440), EyeMark.Unsure), new(new(0.584, 0.490), new(0.638, 0.490), EyeMark.Open)],
        ["DSC02319.JPG"] = [new(new(0.315, 0.476), new(0.353, 0.473), EyeMark.Open)],
        ["DSC02336.JPG"] = [new(new(0.720, 0.352), new(0.751, 0.352), EyeMark.Closed)],
        ["DSC02343.JPG"] = [new(new(0.362, 0.383), new(0.392, 0.383), EyeMark.Unsure)],
        ["DSC02694.JPG"] = [new(new(0.463, 0.353), new(0.518, 0.355), EyeMark.Open)],
        ["DSC03268.JPG"] = [new(new(0.392, 0.358), new(0.455, 0.353), EyeMark.Unsure)],
        ["DSC03269.JPG"] = [new(new(0.411, 0.335), new(0.483, 0.327), EyeMark.Open)],
        ["DSC03301.JPG"] = [new(new(0.375, 0.364), new(0.438, 0.364), EyeMark.Closed)],
        ["DSC03305.JPG"] = [new(new(0.566, 0.405), new(0.632, 0.404), EyeMark.Open)],
        ["DSC03315.JPG"] = [new(new(0.423, 0.500), new(0.470, 0.505), EyeMark.Open)],
        ["DSC03358.JPG"] = [new(new(0.452, 0.292), new(0.508, 0.297), EyeMark.Open)],
        ["DSC07340.JPG"] = [new(new(0.237, 0.538), new(0.281, 0.538), EyeMark.Open), new(new(0.512, 0.560), new(0.563, 0.560), EyeMark.Closed)],
        ["DSC08682.JPG"] = [new(new(0.335, 0.459), new(0.405, 0.455), EyeMark.Open), new(new(0.553, 0.379), new(0.611, 0.376), EyeMark.Open)],
        ["DSC08708.JPG"] = [new(new(0.325, 0.376), new(0.381, 0.375), EyeMark.Open), new(new(0.587, 0.372), new(0.663, 0.370), EyeMark.Unsure)],
        ["DSC08710.JPG"] = [new(new(0.309, 0.371), new(0.371, 0.370), EyeMark.Open), new(new(0.580, 0.361), new(0.655, 0.360), EyeMark.Open)],
        ["DSC08716.JPG"] = [new(new(0.373, 0.377), new(0.436, 0.385), EyeMark.Open), new(new(0.568, 0.371), new(0.643, 0.371), EyeMark.Open)],
        ["DSC08881.JPG"] = [new(new(0.497, 0.272), new(0.558, 0.272), EyeMark.Closed)],
        ["DSC08962.JPG"] = [new(new(0.488, 0.495), new(0.541, 0.497), EyeMark.Unsure)],
        ["DSC08963.JPG"] = [new(new(0.518, 0.476), new(0.563, 0.476), EyeMark.Closed)],
        ["DSC09165.JPG"] = [new(new(0.487, 0.309), new(0.519, 0.303), EyeMark.Open)],
        ["DSC_4618.JPG"] = [new(new(0.070, 0.388), new(0.126, 0.390), EyeMark.Unsure)],
    };

    /// <summary>Elle seçilmiş net kareler (Aşama 11): bulanık karelerin gerçek çekimdeki gibi değerlendirildiği referans.</summary>
    public static IReadOnlyList<string> SharpFiles { get; } =
    [
        "DSC01435.JPG", "DSC01509.JPG", "DSC01532.JPG", "DSC02319.JPG", "DSC02694.JPG", "DSC03268.JPG", "DSC03269.JPG",
        "DSC03301.JPG", "DSC03305.JPG", "DSC03315.JPG", "DSC03358.JPG", "DSC07340.JPG", "DSC08682.JPG", "DSC08708.JPG",
        "DSC08881.JPG", "DSC08888.JPG", "DSC08889.JPG", "DSC08934.JPG", "DSC08935.JPG", "DSC08962.JPG", "DSC08963.JPG",
        "DSC09165.JPG", "DSC09451.JPG", "DSC09453.JPG", "DSC09455.JPG", "DSC09457.JPG", "DSC09459.JPG",
    ];

    /// <summary>Açıkça bulanık kareler (odak kaçmış ya da hareket); arka plan odaklı / bilinçli hareketli kareler dahil değil.</summary>
    public static IReadOnlyList<string> BlurryFiles { get; } = ["DSC02340.JPG", "DSC02800.JPG", "DSC08710.JPG", "DSC09224.JPG", "DSC09657.JPG"];

    /// <summary>Kare, kendisi hariç net kareler referansına eklenip değerlendirilir; yalnız onun bulguları döner.</summary>
    public static IReadOnlyList<Finding> FindingsAgainstSharp(string file, CullSettings settings)
    {
        var analyses = Analyses.Value;
        var frame = analyses.Single(a => Path.GetFileName(a.Path) == file);
        var metrics = analyses
            .Where(a => SharpFiles.Contains(Path.GetFileName(a.Path)) && a.Path != frame.Path)
            .Append(frame)
            .Select(a => a.Metrics with { CaptureTime = null })
            .ToList();
        return new ThresholdEngine().Run(metrics, settings).Verdicts.SingleOrDefault(v => v.Path == frame.Path)?.Findings ?? [];
    }

    /// <summary>Kameranın odak noktasındaki skor (Aşama 23–24), dosya adına göre; kesin nokta yoksa null.</summary>
    public static IReadOnlyDictionary<string, double?> FocusScores() =>
        Analyses.Value.ToDictionary(a => Path.GetFileName(a.Path), a => a.Metrics.FocusSharpness);

    /// <summary>Klasör tek başına değerlendirildiğinde her karenin bulgu sebepleri (dosya adına göre).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<CullReason>> Findings(CullSettings settings)
    {
        var analyses = Analyses.Value;
        var verdicts = new ThresholdEngine().Run(analyses.Select(a => a.Metrics).ToList(), settings).Verdicts.ToDictionary(v => v.Path);
        return analyses.ToDictionary(
            a => Path.GetFileName(a.Path),
            a => (IReadOnlyList<CullReason>)(verdicts.TryGetValue(a.Path, out var v) ? v.Findings.Select(f => f.Reason).ToList() : []));
    }

    public static WeddingReport Evaluate(CullSettings settings)
    {
        var analyses = Analyses.Value;
        var result = new ThresholdEngine().Run(analyses.Select(a => a.Metrics).ToList(), settings);
        var verdicts = result.Verdicts.ToDictionary(v => v.Path);

        var rows = new List<WeddingFaceRow>();
        var unmatched = 0;
        foreach (var a in analyses)
        {
            var file = Path.GetFileName(a.Path);
            var marked = Faces.TryGetValue(file, out var faces) ? faces : [];
            var reasons = verdicts.TryGetValue(a.Path, out var v) ? v.Findings.Select(f => f.Reason).ToList() : [];
            Point Pixel(Point2d p) => new((int)(p.X * a.Frame.Width), (int)(p.Y * a.Frame.Height));

            unmatched += a.Frame.Faces.Count(c => !marked.Any(m => c.Bounds.Contains(Pixel(m.LeftEye)) || c.Bounds.Contains(Pixel(m.RightEye))));
            foreach (var face in marked)
            {
                var hit = a.Frame.Faces.FirstOrDefault(c => c.Bounds.Contains(Pixel(face.LeftEye)) && c.Bounds.Contains(Pixel(face.RightEye)));
                rows.Add(new WeddingFaceRow(file, face, hit is not null, hit?.Eyes?.Openness, reasons));
            }
        }

        return new WeddingReport(rows.Count, rows.Count(r => r.Found), unmatched, rows);
    }

    private static List<Analyzed> AnalyzeAll()
    {
        var files = new[] { Directory, CulledDirectory }
            .Where(System.IO.Directory.Exists)
            .SelectMany(d => System.IO.Directory.EnumerateFiles(d, "*.jpg", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .ToList();
        var extractor = new JpegFilePreviewExtractor();
        var reader = new MetadataReader();
        var analyzer = ProductAnalyzer.Create();
        var results = new Analyzed[files.Count];
        Parallel.For(0, files.Count, i =>
        {
            var path = files[i];
            var meta = reader.Read(path) ?? PhotoMetadata.Empty;
            var preview = extractor.ExtractAsync(path, CancellationToken.None).GetAwaiter().GetResult();
            var frame = analyzer.Analyze(preview, meta.Orientation, meta.Focus).Analysis;
            results[i] = new Analyzed(path, frame, PhotoMetrics.From(path, frame, meta.CaptureTime));
        });

        return [.. results];
    }

    private sealed record Analyzed(string Path, FrameAnalysis Frame, PhotoMetrics Metrics);
}

/// <summary>Düğün seti yoksa atlanan test.</summary>
public sealed class WeddingShootFactAttribute : FactAttribute
{
    public WeddingShootFactAttribute()
    {
        if (!WeddingShoot.Available)
        {
            Skip = "Düğün seti yok: fotoğrafları \"foto ayıklama uyulaması için fotoğraflar\" klasörüne koyun.";
        }
    }
}

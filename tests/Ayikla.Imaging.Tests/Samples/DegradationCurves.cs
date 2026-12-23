using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Metadata;
using Ayikla.Imaging.Preview;
using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>Bir bozma: tür, şiddet, (hareket için) açı.</summary>
public sealed record Variant(string Kind, double Level, double Angle = 0)
{
    public const string Gaussian = "gauss";
    public const string Motion = "hareket";
    public const string Exposure = "pozlama";
    public const string Noise = "gürültü";
    public const string NoiseThenBlur = "gürültü+gauss2";
    public const string Recompress = "jpeg";

    /// <summary>σ 2 bulanıklık, ardından <see cref="Level"/> EV karartma (Aşama 38).</summary>
    public const string BlurThenDarken = "gauss2+pozlama";

    /// <summary>Bu bozmanın beklenen sebebi (yoksa null: hiçbir bulgu beklenmez).</summary>
    public CullReason? Expected => Kind switch
    {
        Gaussian or Motion or NoiseThenBlur or BlurThenDarken => CullReason.Blurry,
        Exposure => Level < 0 ? CullReason.Dark : CullReason.Bright,
        _ => null,
    };

    public override string ToString() => Kind == Motion
        ? string.Create(CultureInfo.InvariantCulture, $"{Kind} {Level} px {Angle}°")
        : string.Create(CultureInfo.InvariantCulture, $"{Kind} {Level}");
}

/// <summary>Bozulmuş bir kopyanın üç hassasiyetteki bulguları.</summary>
public sealed record CurvePoint(string File, Variant Variant, IReadOnlyDictionary<Sensitivity, IReadOnlyList<Finding>> Findings)
{
    public bool Flagged(Sensitivity s, CullReason reason) => Findings[s].Any(f => f.Reason == reason);

    public BlurKind? BlurKind(Sensitivity s) => Findings[s].FirstOrDefault(f => f.Reason == CullReason.Blurry)?.BlurKind;
}

/// <summary>
/// Kullanıcının temiz karelerinden (etiketi hiçbir sebep beklemeyen) yapay çekim: temiz karelerin tamamı + bir karenin
/// bozulmuş kopyası aynı segmentte eşik motorundan geçer (Aşama 7.2, Task 2). Hız ve tutarlılık için her kare önce uzun
/// kenarı 2048'e küçültülür; temel analiz de bozmalar da bu kopyadan yapılır.
/// </summary>
public static class DegradationCurves
{
    public const int BaseLongEdge = 2048;

    public static readonly Sensitivity[] Sensitivities = [Sensitivity.Low, Sensitivity.Medium, Sensitivity.High];

    private static readonly Lazy<IReadOnlyList<Base>> Bases = new(LoadBases);

    private static readonly ConcurrentDictionary<Variant, IReadOnlyList<PhotoMetrics>> Degraded = new();

    private static readonly FrameAnalyzer Analyzer = ProductAnalyzer.Create();

    public static int CleanCount => Bases.Value.Count;

    public static CullSettings At(Sensitivity s) => CullSettings.Default with
    {
        Blurry = new CategorySettings(true, s),
        Dark = new CategorySettings(true, s),
        Bright = new CategorySettings(true, s),
        ClosedEyes = new CategorySettings(false, s),
        SimilarEnabled = false,
    };

    public static IReadOnlyList<CurvePoint> Measure(Variant variant)
    {
        var bases = Bases.Value;
        var degraded = Degraded.GetOrAdd(variant, AnalyzeVariant);
        var engine = new ThresholdEngine();
        var points = new List<CurvePoint>();
        for (var i = 0; i < bases.Count; i++)
        {
            var set = bases.Select(b => b.Metrics).Append(degraded[i]).ToList();
            var findings = Sensitivities.ToDictionary(
                s => s,
                s => (IReadOnlyList<Finding>)(engine.Evaluate(set, At(s)).SingleOrDefault(v => v.Path == degraded[i].Path)?.Findings ?? []));
            points.Add(new CurvePoint(bases[i].File, variant, findings));
        }

        return points;
    }

    public static string ToMarkdown(IEnumerable<Variant> variants)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(inv, $"# Yapay bozma eğrileri ({CleanCount} temiz kare, taban {BaseLongEdge} px)");
        sb.AppendLine();
        sb.AppendLine("Her hücre: bozulmuş kopyası beklenen sebeple işaretlenen kare oranı (beklenen yoksa: herhangi bir bulgu oranı).");
        sb.AppendLine();
        sb.AppendLine("| bozma | beklenen | Düşük | Orta | Yüksek | hareket etiketi (Orta) |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var variant in variants)
        {
            var points = Measure(variant);
            string Rate(Sensitivity s) => (points.Count(p => variant.Expected is { } r ? p.Flagged(s, r) : p.Findings[s].Count > 0) / (double)points.Count).ToString("P0", inv);
            var flagged = points.Where(p => p.Flagged(Sensitivity.Medium, CullReason.Blurry)).ToList();
            var motion = variant.Expected == CullReason.Blurry && flagged.Count > 0
                ? $"{flagged.Count(p => p.BlurKind(Sensitivity.Medium) == BlurKind.Motion)}/{flagged.Count}"
                : "";
            sb.AppendLine(inv, $"| {variant} | {variant.Expected?.ToString() ?? "–"} | {Rate(Sensitivity.Low)} | {Rate(Sensitivity.Medium)} | {Rate(Sensitivity.High)} | {motion} |");
        }

        return sb.ToString();
    }

    private static Mat DecodeBase(byte[] jpeg) => Cv2.ImDecode(jpeg, ImreadModes.Color | ImreadModes.IgnoreOrientation);

    private static PhotoMetrics AnalyzeMat(Mat bgr, Base source, string path)
    {
        Cv2.ImEncode(".jpg", bgr, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, 95));
        var frame = Analyzer.Analyze(new PreviewImage(jpeg, bgr.Width, bgr.Height, PreviewSource.JpegFile), source.Orientation).Analysis;
        return PhotoMetrics.From(path, frame, source.CaptureTime);
    }

    private static IReadOnlyList<PhotoMetrics> AnalyzeVariant(Variant variant)
    {
        var bases = Bases.Value;
        var results = new PhotoMetrics[bases.Count];
        Parallel.For(0, bases.Count, i =>
        {
            using var image = DecodeBase(bases[i].Jpeg);
            using var degraded = Apply(variant, image, seed: i + 1);
            results[i] = AnalyzeMat(degraded, bases[i], $"{bases[i].File}~{variant}");
        });
        return results;
    }

    private static Mat Apply(Variant v, Mat image, int seed)
    {
        switch (v.Kind)
        {
            case Variant.Gaussian:
                return Degradation.Gaussian(image, v.Level);
            case Variant.Motion:
                return Degradation.Motion(image, (int)v.Level, v.Angle);
            case Variant.Exposure:
                return Degradation.Exposure(image, v.Level);
            case Variant.Noise:
                return Degradation.Noise(image, v.Level, seed);
            case Variant.NoiseThenBlur:
                using (var blurred = Degradation.Gaussian(image, 2))
                {
                    return Degradation.Noise(blurred, v.Level, seed);
                }

            case Variant.BlurThenDarken:
                using (var blurred = Degradation.Gaussian(image, 2))
                {
                    return Degradation.Exposure(blurred, v.Level);
                }

            case Variant.Recompress:
                return Degradation.Recompress(image, (int)v.Level);
            default:
                throw new ArgumentOutOfRangeException(nameof(v));
        }
    }

    private static List<Base> LoadBases()
    {
        var files = Directory
            .EnumerateFiles(LabeledShoot.Directory, "*.jpg", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
            .Where(f => LabeledShoot.Parse(f) is { MediumExpected.Count: 0, HighOnly.Count: 0 })
            .Order(StringComparer.Ordinal)
            .ToList();
        var reader = new MetadataReader();
        var results = new Base[files.Count];
        Parallel.For(0, files.Count, i =>
        {
            var meta = reader.Read(files[i]) ?? PhotoMetadata.Empty;
            using var full = Cv2.ImDecode(File.ReadAllBytes(files[i]), ImreadModes.Color | ImreadModes.IgnoreOrientation);
            using var small = FrameDecoder.Resize(full, BaseLongEdge);
            Cv2.ImEncode(".jpg", small, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, 95));
            var source = new Base(Path.GetFileName(files[i]), jpeg, meta.Orientation, meta.CaptureTime, null!);
            using var decoded = DecodeBase(jpeg); // bozulmuş kopyalarla aynı sıkıştırma kuşağı
            results[i] = source with { Metrics = AnalyzeMat(decoded, source, source.File) };
        });
        return [.. results];
    }

    private sealed record Base(string File, byte[] Jpeg, ExifOrientation Orientation, DateTime? CaptureTime, PhotoMetrics Metrics);
}

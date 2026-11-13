using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Preview;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Önizlemeyi bir kez analiz çözünürlüğüne (uzun kenar 1024, yön düzeltilmiş; Bölüm 5.1) çözer; keskinlik, pozlama,
/// dHash, yüzler ve küçük resim aynı kareden üretilir. Yüzler keskinliği ağırlıklandırır (Bölüm 5.2.4). Göz analizi
/// için yeterince büyük yüz varsa önizleme tam çözünürlükte bir kez daha çözülür ve gözler oradan kırpılır (Bölüm 5.5.1);
/// yüzsüz karelerde bu ikinci çözme yapılmaz.
/// </summary>
public sealed class FrameAnalyzer(
    ISharpnessAnalyzer sharpness,
    IExposureAnalyzer exposure,
    ISimilarityHasher hasher,
    IFaceRegionFinder faces,
    IEyeStateAnalyzer eyes,
    FaceDetectionOptions? options = null) : IFrameAnalyzer
{
    public const int AnalysisLongEdge = 1024;
    public const int ThumbnailLongEdge = 320;

    private readonly FaceDetectionOptions _options = options ?? new FaceDetectionOptions();
    private int _fullDecodeCount;

    /// <summary>Tam çözünürlükte yapılan ikinci çözme sayısı (testler için).</summary>
    internal int FullDecodeCount => Volatile.Read(ref _fullDecodeCount);

    public static FrameAnalyzer CreateDefault(FaceDetectionOptions? options = null) =>
        new(new SharpnessAnalyzer(), new ExposureAnalyzer(), new DifferenceHasher(), new FaceRegionFinder(options), new EyeStateAnalyzer(options), options);

    public AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation)
    {
        using var frame = FrameDecoder.Decode(preview, orientation, AnalysisLongEdge);
        using var gray = new Mat();
        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);

        var candidates = faces.Find(frame);
        var frameSharpness = sharpness.Analyze(gray, candidates.Count > 0 ? candidates.Select(c => c.Bounds).ToList() : null);
        var (faceResults, faceScore) = AnalyzeFaces(preview, orientation, frame, candidates);
        var analysis = new FrameAnalysis(
            frameSharpness with { FaceScore = faceScore },
            exposure.Analyze(frame),
            hasher.ComputeDHash(gray),
            frame.Width,
            frame.Height,
            faceResults);

        using var thumbnail = FrameDecoder.Resize(frame, ThumbnailLongEdge);
        return new AnalyzedFrame(analysis, FrameDecoder.EncodeJpeg(thumbnail, ThumbnailRenderer.JpegQuality));
    }

    /// <summary>
    /// Gözler ve en büyük yüzün (özne) ölçek normalize keskinliği tam çözünürlükten ölçülür; ikisi aynı ikinci çözmeyi
    /// paylaşır. Önizleme analiz çözünürlüğünden büyük değilse ikinci çözme yapılmaz, analiz karesi kullanılır.
    /// </summary>
    private (List<FaceAnalysis> Faces, double? FaceScore) AnalyzeFaces(
        PreviewImage preview, ExifOrientation orientation, Mat frame, IReadOnlyList<FaceCandidate> candidates)
    {
        var result = candidates.Select(c => new FaceAnalysis(c.Bounds, null)).ToList();
        if (candidates.Count == 0)
        {
            return (result, null);
        }

        var frameLongEdge = Math.Max(frame.Width, frame.Height);
        var longEdge = Math.Max(preview.Width, preview.Height);
        var upscale = longEdge > frameLongEdge;
        var estimatedScale = upscale ? longEdge / (double)frameLongEdge : 1.0;
        var largest = candidates.MaxBy(c => c.Bounds.Width * c.Bounds.Height)!;
        var wantsFaceScore = largest.Bounds.Width * estimatedScale >= SharpnessAnalyzer.MinFaceSharpnessWidth;
        var eligible = Enumerable.Range(0, candidates.Count).Where(i => candidates[i].Bounds.Width >= _options.MinEyeAnalysisWidth).ToList();
        if (eligible.Count == 0 && !wantsFaceScore)
        {
            return (result, null);
        }

        Mat? decoded = null;
        if (upscale)
        {
            Interlocked.Increment(ref _fullDecodeCount);
            decoded = FrameDecoder.Decode(preview, orientation, int.MaxValue);
        }

        try
        {
            var full = decoded ?? frame;
            var scale = full.Width / (double)frame.Width;
            foreach (var i in eligible)
            {
                result[i] = result[i] with { Eyes = eyes.Analyze(full, candidates[i].Scale(scale)) };
            }

            return (result, sharpness.FaceSharpness(full, largest.Scale(scale).Bounds));
        }
        finally
        {
            decoded?.Dispose();
        }
    }
}

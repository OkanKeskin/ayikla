using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Preview;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Önizlemeyi bir kez analiz çözünürlüğüne (uzun kenar 1024, yön düzeltilmiş; Bölüm 5.1) çözer; keskinlik, pozlama,
/// dHash ve küçük resim aynı kareden üretilir (ayrı çözme yok). Yüzler Aşama 5'te eklenecek.
/// </summary>
public sealed class FrameAnalyzer(
    ISharpnessAnalyzer sharpness,
    IExposureAnalyzer exposure,
    ISimilarityHasher hasher) : IFrameAnalyzer
{
    public const int AnalysisLongEdge = 1024;
    public const int ThumbnailLongEdge = 320;

    public static FrameAnalyzer CreateDefault() =>
        new(new SharpnessAnalyzer(), new ExposureAnalyzer(), new DifferenceHasher());

    public AnalyzedFrame Analyze(PreviewImage preview, ExifOrientation orientation)
    {
        using var frame = FrameDecoder.Decode(preview, orientation, AnalysisLongEdge);
        using var gray = new Mat();
        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);

        var analysis = new FrameAnalysis(
            sharpness.Analyze(gray, faces: null),
            exposure.Analyze(frame),
            hasher.ComputeDHash(gray),
            frame.Width,
            frame.Height,
            []);

        using var thumbnail = FrameDecoder.Resize(frame, ThumbnailLongEdge);
        return new AnalyzedFrame(analysis, FrameDecoder.EncodeJpeg(thumbnail, ThumbnailRenderer.JpegQuality));
    }
}

using Ayikla.Core.Analysis;

namespace Ayikla.Core.Review;

/// <summary>Eşik motorunun bir kare için kullandığı, önbellekteki metrikler.</summary>
/// <param name="Path">Fotoğrafın birincil dosya yolu (kimlik).</param>
/// <param name="AbsoluteExposure">Aşama 3'ün mutlak uç değer bayrağı (Bölüm 5.3).</param>
public sealed record PhotoMetrics(
    string Path,
    DateTime? CaptureTime,
    double Sharpness,
    BlurKind BlurKind,
    double MeanLuma,
    double ClippedRatio,
    double DarkRatio,
    ExposureFlag AbsoluteExposure)
{
    public static PhotoMetrics From(string path, FrameAnalysis frame, DateTime? captureTime)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return new PhotoMetrics(
            path,
            captureTime,
            frame.Sharpness.Score,
            frame.Sharpness.Kind,
            frame.Exposure.MeanLuma,
            frame.Exposure.ClippedRatio,
            frame.Exposure.DarkRatio,
            frame.Exposure.Flag);
    }
}

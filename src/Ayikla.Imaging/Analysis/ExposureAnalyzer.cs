using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Pozlama (Bölüm 5.3). Önizleme kamerada işlenmiş JPEG olduğu için doğrudan kullanılır. Luminans (Y) ortalaması,
/// patlak (Y ≥ 250) ve karanlık (Y ≤ 5) oranları, kanal bazında kırpılma ve 256 kutulu histogram.
/// Yalnızca mutlak uç değerler bayraklanır; göreceli (segmente göre z-skoru) kurallar eşik motorundadır.
/// </summary>
public sealed class ExposureAnalyzer : IExposureAnalyzer
{
    public const int ClippedLevel = 250;
    public const int DarkLevel = 5;
    public const double OverexposedClippedRatio = ExposureLimits.OverexposedClippedRatio;
    public const double UnderexposedDarkRatio = ExposureLimits.UnderexposedDarkRatio;
    public const double UnderexposedMeanLuma = ExposureLimits.UnderexposedMeanLuma;

    public ExposureResult Analyze(Mat bgr)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        if (bgr.Type() != MatType.CV_8UC3)
        {
            throw new ArgumentException("BGR (CV_8UC3) kare bekleniyor.", nameof(bgr));
        }

        using var ycrcb = new Mat();
        Cv2.CvtColor(bgr, ycrcb, ColorConversionCodes.BGR2YCrCb);
        using var luma = new Mat();
        Cv2.ExtractChannel(ycrcb, luma, 0);

        var histogram = Histogram(luma);
        double pixels = luma.Rows * luma.Cols;
        var clipped = histogram.Skip(ClippedLevel).Sum() / pixels;
        var dark = histogram.Take(DarkLevel + 1).Sum() / pixels;
        var mean = Cv2.Mean(luma).Val0;

        var channels = Cv2.Split(bgr);
        try
        {
            var flag = clipped > OverexposedClippedRatio ? ExposureFlag.Overexposed
                : dark > UnderexposedDarkRatio || mean < UnderexposedMeanLuma ? ExposureFlag.Underexposed
                : ExposureFlag.None;

            return new ExposureResult(
                mean,
                clipped,
                dark,
                ClippedRed: ClippedFraction(channels[2], pixels),
                ClippedGreen: ClippedFraction(channels[1], pixels),
                ClippedBlue: ClippedFraction(channels[0], pixels),
                histogram,
                flag);
        }
        finally
        {
            foreach (var channel in channels)
            {
                channel.Dispose();
            }
        }
    }

    private static int[] Histogram(Mat luma)
    {
        using var hist = new Mat();
        Cv2.CalcHist([luma], [0], null, hist, 1, [256], [new Rangef(0, 256)]);
        var bins = new int[256];
        for (var i = 0; i < bins.Length; i++)
        {
            bins[i] = (int)Math.Round(hist.At<float>(i));
        }

        return bins;
    }

    private static double ClippedFraction(Mat channel, double pixels)
    {
        using var mask = new Mat();
        Cv2.Threshold(channel, mask, ClippedLevel - 1, 255, ThresholdTypes.Binary);
        return Cv2.CountNonZero(mask) / pixels;
    }
}

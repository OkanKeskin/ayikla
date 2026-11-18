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

    /// <summary>
    /// Gökyüzü (Aşama 12): üst kenara değen ve alt sınırı karenin bu oranından yukarıda kalan patlak bölge mutlak "aşırı
    /// aydınlık" kuralına sayılmaz. Dış çekimde patlak gökyüzü olağandır (düğün seti DSC07340); zemine inen patlak sayılır.
    /// </summary>
    public const double SkyBottom = 0.5;

    /// <summary>
    /// Yüz bölgesinde bundan çok patlak piksel varsa yüz patlak sayılır (Aşama 12). Flaşta alındaki küçük parlama (birkaç
    /// %) yüzü patlak yapmaz.
    /// </summary>
    public const double MaxFaceClipped = 0.1;

    /// <summary>
    /// Gökyüzü dışındaki patlak bundan çoksa yüz kuralı mutlak bayrağı kaldıramaz (Aşama 12 son inceleme): dekordaki tek bir
    /// sahte yüz ağır bir patlamayı gizlemesin. Düğün setinde giysi patlağı ≈ %8.
    /// </summary>
    public const double MaxFaceVetoClipped = 0.25;

    /// <summary>Aydınlık konu (Aşama 13): bu parlaklık ve üstündeki, patlak olmayan (<see cref="ClippedLevel"/> altı) pikseller.</summary>
    public const int LitSubjectLevel = 128;

    /// <summary>
    /// Karanlık oran %45'i aşsa da ortalama parlaklık normal ve karenin en az bu kadarı aydınlıksa karanlık bölge fondur, kare
    /// mutlak "aşırı karanlık" sayılmaz (Aşama 13: düğün setinde gece fonunda gelin, açık sette düşük anahtarlı ürün ve dans
    /// kareleri %6–23; gerçekten karanlık kareler %0–0,2 ya da ortalaması 25'in altında).
    /// </summary>
    public const double LitSubjectShare = 0.05;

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
            var flag = clipped > OverexposedClippedRatio && clipped - SkyRatio(luma) > OverexposedClippedRatio ? ExposureFlag.Overexposed
                : IsUnderexposed(dark, mean, histogram) ? ExposureFlag.Underexposed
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

    /// <summary>
    /// Yüz bilgisiyle mutlak "aşırı aydınlık" (Aşama 12): karede yüz bulunmuş ve hiçbiri patlak değilse patlak giysi / duvar
    /// tek başına kareyi işaretlemez (düğün seti DSC08682: flaşta beyaz gömlek). Göreceli kural eşik motorunda aynen kalır.
    /// Yüz bulunamayan karede bayrak değişmez.
    /// </summary>
    public static ExposureFlag WithFaces(ExposureResult exposure, Mat bgr, IReadOnlyList<Rect> faces)
    {
        ArgumentNullException.ThrowIfNull(exposure);
        ArgumentNullException.ThrowIfNull(bgr);
        ArgumentNullException.ThrowIfNull(faces);
        if (exposure.Flag != ExposureFlag.Overexposed || faces.Count == 0)
        {
            return exposure.Flag;
        }

        using var ycrcb = new Mat();
        Cv2.CvtColor(bgr, ycrcb, ColorConversionCodes.BGR2YCrCb);
        using var luma = new Mat();
        Cv2.ExtractChannel(ycrcb, luma, 0);
        if (exposure.ClippedRatio - SkyRatio(luma) > MaxFaceVetoClipped)
        {
            return ExposureFlag.Overexposed;
        }

        foreach (var face in faces)
        {
            var box = face & new Rect(0, 0, luma.Width, luma.Height);
            if (box.Width < 1 || box.Height < 1)
            {
                continue;
            }

            using var roi = new Mat(luma, box);
            using var clipped = new Mat();
            Cv2.Threshold(roi, clipped, ClippedLevel - 1, 255, ThresholdTypes.Binary);
            if (Cv2.CountNonZero(clipped) > MaxFaceClipped * box.Width * box.Height)
            {
                return ExposureFlag.Overexposed;
            }
        }

        // "Aşırı aydınlık" kalkınca karanlık kontrolü yeniden yapılır (Analyze'da aydınlık önceliklidir).
        return IsUnderexposed(exposure.DarkRatio, exposure.MeanLuma, exposure.Histogram) ? ExposureFlag.Underexposed : ExposureFlag.None;
    }

    /// <summary>Mutlak "aşırı karanlık": ortalama çok düşük ya da karanlık oran yüksek ve aydınlık konu yok (<see cref="LitSubjectShare"/>).</summary>
    private static bool IsUnderexposed(double dark, double mean, IReadOnlyList<int> histogram)
    {
        if (mean < UnderexposedMeanLuma)
        {
            return true;
        }

        if (dark <= UnderexposedDarkRatio)
        {
            return false;
        }

        double total = histogram.Sum();
        var lit = histogram.Skip(LitSubjectLevel).Take(ClippedLevel - LitSubjectLevel).Sum(); // patlak giysi konu sayılmaz
        return total <= 0 || lit / total < LitSubjectShare;
    }

    /// <summary>Gökyüzü sayılan patlak bölgelerin kareye oranı (<see cref="SkyBottom"/>).</summary>
    private static double SkyRatio(Mat luma)
    {
        using var clipped = new Mat();
        Cv2.Threshold(luma, clipped, ClippedLevel - 1, 255, ThresholdTypes.Binary);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(clipped, labels, stats, centroids);
        var sky = 0L;
        for (var i = 1; i < count; i++)
        {
            var top = stats.At<int>(i, (int)ConnectedComponentsTypes.Top);
            var bottom = top + stats.At<int>(i, (int)ConnectedComponentsTypes.Height);
            if (top == 0 && bottom <= SkyBottom * luma.Rows)
            {
                sky += stats.At<int>(i, (int)ConnectedComponentsTypes.Area);
            }
        }

        return sky / (double)(luma.Rows * luma.Cols);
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

using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Göz açıklık skoru (Bölüm 5.5); kural tabanlıdır, sonuç her zaman "olası"dır. Her göz için dört ölçü:
/// <list type="bullet">
/// <item>Sklera: HSV'de düşük doygunluk ve yüksek parlaklık oranı (açık gözde göz akı görünür).</item>
/// <item>Koyu blob: bölgenin en koyu kompakt parçasının yükseklik / genişlik oranı (kapalı gözde ince yatay çizgi).</item>
/// <item>Dikey profil: orta sütunların satır ortalamasında koyu bandın yüksekliği (açık gözde iris, kapalıda tek çizgi).</item>
/// <item>HoughCircles: içi çevresinden koyu dairesel iris (ek kanıt; kapalı gözün kavisli çizgisi yanıltmasın).</item>
/// </list>
/// </summary>
public sealed class EyeStateAnalyzer(FaceDetectionOptions? options = null) : IEyeStateAnalyzer
{
    private readonly FaceDetectionOptions _options = options ?? new FaceDetectionOptions();

    public const int ScleraSaturationMax = 50;
    public const int ScleraValueMin = 160;

    /// <summary>Koyu blob yüksekliği genişliğinin bu oranından büyükse açık göz lehine (Bölüm 5.5.2).</summary>
    public const double OpenBlobAspect = 0.25;

    public const double ScleraWeight = 0.35;
    public const double BlobWeight = 0.30;
    public const double ProfileWeight = 0.20;
    public const double IrisWeight = 0.15;

    /// <summary>Bu sklera oranı ve üstü tam puan.</summary>
    private const double ScleraFull = 0.15;

    /// <summary>Koyu bant bölge yüksekliğinin bu oranı ve üstüyse tam puan.</summary>
    private const double BandFull = 0.40;

    /// <summary>Daire içi ortalaması bölge medyanının bu katından koyu olmalı (iris).</summary>
    private const double IrisDarkness = 0.7;

    public EyeResult Analyze(Mat bgr, FaceCandidate face)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        ArgumentNullException.ThrowIfNull(face);

        var eyes = new[] { face.LeftEye, face.RightEye }
            .Select(eye => Measure(bgr, Region(eye, face.Bounds, bgr)))
            .ToList();

        return new EyeResult(eyes.Average(e => e.Openness), eyes);
    }

    /// <summary>Göz boşluğu genişlikte %50, yükseklikte %100 büyütülür; yüz ve görüntü sınırına kırpılır.</summary>
    private static Rect Region(Rect eye, Rect face, Mat image)
    {
        var grown = new Rect(eye.X - (eye.Width / 4), eye.Y - (eye.Height / 2), eye.Width + (eye.Width / 2), eye.Height * 2);
        return grown & face & new Rect(0, 0, image.Width, image.Height);
    }

    private EyeMeasure Measure(Mat bgr, Rect region)
    {
        if (region.Width < 4 || region.Height < 4)
        {
            return new EyeMeasure(0, 0, false, 0, 0); // ölçülemeyecek kadar küçük
        }

        using var roi = new Mat(bgr, region);
        using var gray = new Mat();
        Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);

        var sclera = ScleraRatio(roi);
        var aspect = DarkBlobAspect(gray);
        var band = DarkBandRatio(gray);
        var iris = HasIris(gray);

        var openness =
            (ScleraWeight * Math.Min(1, sclera / ScleraFull))
            + (BlobWeight * Math.Clamp((aspect - 0.10) / 0.30, 0, 1))
            + (ProfileWeight * Math.Min(1, band / BandFull))
            + (IrisWeight * (iris ? 1 : 0));

        return new EyeMeasure(sclera, aspect, iris, band, Math.Clamp(openness, 0, 1));
    }

    /// <summary>
    /// Göz akı: düşük doygunluk ve yüksek parlaklık; ancak ten maskesine giren pikseller sayılmaz. Parlak ışıkta açık ten
    /// (ör. BGR 200, 220, 240 → S ≈ 42, V = 240) aksi halde göz akı sayılır ve kapalı göz "açık" okunurdu.
    /// </summary>
    private double ScleraRatio(Mat bgr)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(bgr, hsv, ColorConversionCodes.BGR2HSV);
        using var bright = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, ScleraValueMin + 1), new Scalar(180, ScleraSaturationMax - 1, 255), bright);

        using var ycrcb = new Mat();
        Cv2.CvtColor(bgr, ycrcb, ColorConversionCodes.BGR2YCrCb);
        using var skin = new Mat();
        Cv2.InRange(ycrcb, new Scalar(_options.YMin, _options.CrMin, _options.CbMin), new Scalar(255, _options.CrMax, _options.CbMax), skin);

        using var notSkin = new Mat();
        Cv2.BitwiseNot(skin, notSkin);
        using var sclera = new Mat();
        Cv2.BitwiseAnd(bright, notSkin, sclera);
        return Cv2.CountNonZero(sclera) / (double)(bgr.Width * bgr.Height);
    }

    /// <summary>En koyu ile medyan arasının yarısından koyu piksellerin en büyük bileşeninin yükseklik / genişlik oranı.</summary>
    private static double DarkBlobAspect(Mat gray)
    {
        Cv2.MinMaxLoc(gray, out double min, out _);
        var median = Median(gray);
        if (median - min < 10)
        {
            return 0; // düz bölge: koyu yapı yok
        }

        using var dark = new Mat();
        Cv2.Threshold(gray, dark, min + ((median - min) / 2), 255, ThresholdTypes.BinaryInv);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(dark, labels, stats, centroids);

        var best = 0;
        for (var i = 1; i < count; i++)
        {
            if (best == 0 || stats.At<int>(i, (int)ConnectedComponentsTypes.Area) > stats.At<int>(best, (int)ConnectedComponentsTypes.Area))
            {
                best = i;
            }
        }

        return best == 0
            ? 0
            : stats.At<int>(best, (int)ConnectedComponentsTypes.Height) / (double)stats.At<int>(best, (int)ConnectedComponentsTypes.Width);
    }

    /// <summary>Orta üçte bir sütunun satır ortalamaları: medyan ile minimum arasının yarısından koyu satırların oranı.</summary>
    private static double DarkBandRatio(Mat gray)
    {
        var x0 = gray.Width / 3;
        using var middle = new Mat(gray, new Rect(x0, 0, Math.Max(1, gray.Width - (2 * x0)), gray.Height));
        using var profile = new Mat();
        Cv2.Reduce(middle, profile, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_64F);

        var rows = new double[profile.Rows];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = profile.At<double>(i, 0);
        }

        var min = rows.Min();
        var reference = rows.Order().ElementAt(rows.Length / 2);
        if (reference - min < 10)
        {
            return 0;
        }

        var cut = min + ((reference - min) / 2);
        return rows.Count(v => v < cut) / (double)rows.Length;
    }

    /// <summary>Hough dairesi, yalnızca içi bölge medyanından belirgin koyuysa iris sayılır.</summary>
    private static bool HasIris(Mat gray)
    {
        using var smooth = new Mat();
        Cv2.MedianBlur(gray, smooth, 3);
        var circles = Cv2.HoughCircles(
            smooth,
            HoughModes.Gradient,
            dp: 1,
            minDist: gray.Height,
            param1: 100,
            param2: 12,
            minRadius: Math.Max(2, (int)(0.15 * gray.Height)),
            maxRadius: Math.Max(3, (int)(0.5 * gray.Height)));

        var median = Median(gray);
        foreach (var circle in circles)
        {
            using var mask = new Mat(gray.Size(), MatType.CV_8UC1, Scalar.All(0));
            Cv2.Circle(mask, (Point)circle.Center, Math.Max(1, (int)(circle.Radius * 0.8)), Scalar.All(255), -1);
            if (Cv2.Mean(gray, mask).Val0 < IrisDarkness * median)
            {
                return true;
            }
        }

        return false;
    }

    private static double Median(Mat gray)
    {
        using var hist = new Mat();
        Cv2.CalcHist([gray], [0], null, hist, 1, [256], [new Rangef(0, 256)]);
        var half = gray.Width * gray.Height / 2.0;
        var sum = 0.0;
        for (var v = 0; v < 256; v++)
        {
            sum += hist.At<float>(v);
            if (sum >= half)
            {
                return v;
            }
        }

        return 255;
    }
}

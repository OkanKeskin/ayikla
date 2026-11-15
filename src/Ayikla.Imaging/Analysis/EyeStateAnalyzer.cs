using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Göz açıklık skoru (Bölüm 5.5); kural tabanlıdır, sonuç her zaman "olası"dır.
/// <para>
/// Aşama 9: yüz bulucunun göz kutusuna güvenilmez, göz yüzün tam çözünürlüklü kesitinde yeniden bulunur
/// (<see cref="EyeLocator"/>). Her göz için üç ölçü:
/// </para>
/// <list type="bullet">
/// <item>Koyu çekirdek (Bölüm 5.5.2 "koyu iris / göz bebeği bloğu"): yükseklik / genişlik oranı. Açık gözde iris yuvarlaktır,
/// kapalı gözde kirpik çizgisi ince ve uzundur (makyajlı kalın kirpik de ince kalır).</item>
/// <item>Göz akı (Bölüm 5.5.2 "sklera"): göz bileşeninde ten dışı ve çevresindeki tenden açık piksel oranı. Sabit HSV eşiği
/// (S &lt; 50, V &gt; 160) gerçek gözlerde hemen hep 0 veriyordu; göz akı çoğu zaman tenden koyu ya da pembemsidir.</item>
/// <item>Açıklık yüksekliği (Bölüm 5.5.2 dikey profil): göz bileşeninin orta sütunlarındaki yüksekliği / göz genişliği.
/// Koyu üst kirpik çizgisi irisle birleşince çekirdek de ince görünebilir; açıklık yüksekliği bunu dengeler.</item>
/// </list>
/// <para>
/// Göz bulunamazsa ya da kaynakta <see cref="MinEyePixels"/>'ten darsa sonuç yoktur: o çözünürlükte açık göz de kapalı gibi
/// ölçülür (Commons grup fotoğrafları). Hough dairesi bilgi amaçlı saklanır, skora girmez.
/// </para>
/// </summary>
public sealed class EyeStateAnalyzer(FaceDetectionOptions? options = null) : IEyeStateAnalyzer
{
    private readonly FaceDetectionOptions _options = options ?? new FaceDetectionOptions();

    /// <summary>Çekirdek yükseklik / genişlik oranı: bu ve altı kapalı (0 puan).</summary>
    public const double ClosedBlobAspect = 0.25;

    /// <summary>Çekirdek yükseklik / genişlik oranı: bu ve üstü açık (tam puan).</summary>
    public const double OpenBlobAspect = 0.75;

    /// <summary>Bu göz akı oranı ve üstü tam puan.</summary>
    public const double ScleraFull = 0.15;

    /// <summary>Açıklık yüksekliği / göz genişliği (Bölüm 5.5.2 dikey profil): bu ve altı kapalı.</summary>
    public const double ClosedOpening = 0.15;

    /// <summary>Açıklık yüksekliği / göz genişliği: bu ve üstü açık.</summary>
    public const double OpenOpening = 0.35;

    public const double CoreWeight = 0.4;

    public const double ScleraWeight = 0.3;

    public const double OpeningWeight = 0.3;

    /// <summary>Kaynakta göz genişliği alt sınırı (piksel); daha küçük gözde ölçü açık ile kapalıyı ayırmaz.</summary>
    public const int MinEyePixels = 60;

    /// <summary>Daire içi ortalaması bölge medyanının bu katından koyu olmalı (iris).</summary>
    private const double IrisDarkness = 0.7;

    public EyeResult? Analyze(Mat bgr, FaceCandidate face)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        ArgumentNullException.ThrowIfNull(face);

        var bounds = face.Bounds & new Rect(0, 0, bgr.Width, bgr.Height);
        if (bounds.Width < 8 || bounds.Height < 8)
        {
            return null;
        }

        var scale = EyeLocator.NormalizedWidth / (double)bounds.Width;
        var size = new Size(EyeLocator.NormalizedWidth, Math.Max(8, (int)Math.Round(bounds.Height * scale)));
        using var crop = new Mat();
        using (var roi = new Mat(bgr, bounds))
        {
            Cv2.Resize(roi, crop, size, 0, 0, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        }

        if (EyeLocator.Find(crop, _options) is not { } eyes
            || Math.Min(eyes.Left.Bounds.Width, eyes.Right.Bounds.Width) / scale < MinEyePixels)
        {
            return null;
        }

        var measures = new[] { eyes.Left, eyes.Right }.Select(e => Measure(crop, e)).ToList();
        return new EyeResult(measures.Average(m => m.Openness), measures);
    }

    private static EyeMeasure Measure(Mat crop, EyeLocator.Eye eye)
    {
        var core = Math.Clamp((eye.CoreAspect - ClosedBlobAspect) / (OpenBlobAspect - ClosedBlobAspect), 0, 1);
        var sclera = Math.Min(1, eye.Sclera / ScleraFull);
        var opening = Math.Clamp((eye.Opening - ClosedOpening) / (OpenOpening - ClosedOpening), 0, 1);
        var openness = (CoreWeight * core) + (ScleraWeight * sclera) + (OpeningWeight * opening);

        using var roi = new Mat(crop, eye.Bounds);
        using var gray = new Mat();
        Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);
        return new EyeMeasure(eye.Sclera, eye.CoreAspect, HasIris(gray), eye.Opening, Math.Clamp(openness, 0, 1));
    }

    /// <summary>Hough dairesi, yalnızca içi bölge medyanından belirgin koyuysa iris sayılır.</summary>
    private static bool HasIris(Mat gray)
    {
        if (gray.Width < 4 || gray.Height < 4)
        {
            return false;
        }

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

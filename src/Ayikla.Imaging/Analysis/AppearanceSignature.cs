using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Yüz görünüm imzası (Aşama 15): önemli kişiyi karelerde tanımak için kural tabanlı renk betimleyicisi. Eğitilmiş model ve
/// yüz tanıma yoktur (Bölüm 2.1); düğünde gelinlik, takım, saç ve ten rengi kişiyi çoğunlukla ayırır, benzer giyinmiş
/// kişiler karışabilir.
/// <list type="bullet">
/// <item>Kıyafet: yüzün altında 2·genişlik × 1,5·yükseklik bölge.</item>
/// <item>Saç: yüzün üstünde 1,2·genişlik × 0,4·yükseklik bölge.</item>
/// <item>Ten: yüzün orta yarısında ten maskesindeki piksellerin Cr / Cb ortalaması.</item>
/// </list>
/// Histogram ton × doygunluk × parlaklık (6 × 3 × 3): beyaz gelinlik ile siyah takımın ikisi de az doygundur, ayıran
/// parlaklıktır. Parlaklık yüzün ten parlaklığına göre ölçeklenir (Aşama 16): karanlık / aydınlık karede aynı kişi aynı
/// kalır, gelinlik yine yüzden açık, takım yine yüzden koyu.
/// </summary>
public static class AppearanceSignature
{
    public const int HueBins = 6;

    public const int SaturationBins = 3;

    public const int ValueBins = 3;

    public const int Bins = HueBins * SaturationBins * ValueBins;

    /// <summary>Bölgenin bu kadarından azı kadrajdaysa histogram boştur (yakın planda kıyafet yoktur).</summary>
    public const double MinVisible = 0.25;

    /// <summary>Yüz teni bu parlaklığa (Y) getirilecek şekilde kıyafet / saç parlaklığı ölçeklenir.</summary>
    public const double ReferenceSkinLuma = 150;

    /// <summary>Alt sınır; pratikte ten Y en çok 255 olduğundan kazanç ≈ 0,59'un altına inmez.</summary>
    public const double MinGain = 0.4;

    public const double MaxGain = 4;

    /// <param name="options">Ten maskesi (kullanıcının ayarı); verilmezse varsayılan.</param>
    public static FaceAppearance Compute(Mat bgr, Rect face, FaceDetectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        options ??= new FaceDetectionOptions();
        var frame = new Rect(0, 0, bgr.Width, bgr.Height);
        var cx = face.X + (face.Width / 2);
        var clothing = new Rect(cx - face.Width, face.Bottom, face.Width * 2, face.Height * 3 / 2);
        var hair = new Rect(cx - (face.Width * 3 / 5), face.Y - (face.Height * 2 / 5), face.Width * 6 / 5, face.Height * 2 / 5);
        var (skin, skinLuma) = Skin(bgr, face, frame, options);
        var gain = skinLuma > 0 ? Math.Clamp(ReferenceSkinLuma / skinLuma, MinGain, MaxGain) : 1;
        return new FaceAppearance(Histogram(bgr, clothing, frame, gain), Histogram(bgr, hair, frame, gain), skin);
    }

    private static float[] Histogram(Mat bgr, Rect region, Rect frame, double gain)
    {
        var visible = region & frame;
        if (region.Width <= 0 || region.Height <= 0 || visible.Width * visible.Height < MinVisible * region.Width * region.Height)
        {
            return [];
        }

        using var roi = new Mat(bgr, visible);
        using var hsv = new Mat();
        Cv2.CvtColor(roi, hsv, ColorConversionCodes.BGR2HSV);
        if (Math.Abs(gain - 1) > 1e-3)
        {
            var channels = Cv2.Split(hsv);
            try
            {
                channels[2].ConvertTo(channels[2], MatType.CV_8U, gain); // doygun: 255'te kırpılır
                Cv2.Merge(channels, hsv);
            }
            finally
            {
                foreach (var channel in channels)
                {
                    channel.Dispose();
                }
            }
        }

        using var hist = new Mat();
        Cv2.CalcHist([hsv], [0, 1, 2], null, hist, 3, [HueBins, SaturationBins, ValueBins], [new Rangef(0, 180), new Rangef(0, 256), new Rangef(0, 256)]);
        var bins = new float[Bins];
        var i = 0;
        for (var h = 0; h < HueBins; h++)
        {
            for (var s = 0; s < SaturationBins; s++)
            {
                for (var v = 0; v < ValueBins; v++)
                {
                    bins[i++] = hist.At<float>(h, s, v);
                }
            }
        }

        var total = bins.Sum();
        return total <= 0 ? [] : bins.Select(b => b / total).ToArray();
    }

    /// <summary>Ten rengi (Cr, Cb / 255) ve ten parlaklığı (Y); ten yoksa boş ve 0.</summary>
    private static (float[] Skin, double Luma) Skin(Mat bgr, Rect face, Rect frame, FaceDetectionOptions options)
    {
        var center = new Rect(face.X + (face.Width / 4), face.Y + (face.Height / 4), face.Width / 2, face.Height / 2) & frame;
        if (center.Width < 2 || center.Height < 2)
        {
            return ([], 0);
        }

        using var roi = new Mat(bgr, center);
        using var ycrcb = new Mat();
        Cv2.CvtColor(roi, ycrcb, ColorConversionCodes.BGR2YCrCb);
        // Parlaklık tahmini daha düşük tabanla (Aşama 16 son inceleme): çok karanlık karede ten Y tabanın altına iner,
        // düzeltme tam orada gerekir. Ten rengi (Cr / Cb) ayardaki tabanla ölçülür.
        using var lit = new Mat();
        Cv2.InRange(ycrcb, new Scalar(Math.Max(1, options.YMin / 3), options.CrMin, options.CbMin), new Scalar(255, options.CrMax, options.CbMax), lit);
        if (Cv2.CountNonZero(lit) == 0)
        {
            return ([], 0);
        }

        var luma = Cv2.Mean(ycrcb, lit).Val0;
        using var mask = new Mat();
        Cv2.InRange(ycrcb, new Scalar(options.YMin, options.CrMin, options.CbMin), new Scalar(255, options.CrMax, options.CbMax), mask);
        if (Cv2.CountNonZero(mask) == 0)
        {
            return ([], luma);
        }

        var mean = Cv2.Mean(ycrcb, mask);
        return ([(float)(mean.Val1 / 255), (float)(mean.Val2 / 255)], luma);
    }
}

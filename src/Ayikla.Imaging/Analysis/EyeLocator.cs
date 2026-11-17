using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Yüz kesitinde gözü yeniden bulur ve ölçer (Aşama 9); eğitilmiş model yoktur, eşikler açık set ve etiketli çekim
/// ölçümlerinden elle seçilmiştir.
/// <para>
/// Yüz bulucunun göz kutusu gerçek fotoğraflarda çoğu zaman kaşa, saça, kulağa ya da gözlük çerçevesine düşüyordu. Göz
/// burada yüzün üst yarısında, kaşın altındaki, koyu çekirdekli, simetrik bir çift olarak aranır:
/// </para>
/// <list type="number">
/// <item>Kesit <see cref="NormalizedWidth"/> genişliğine ölçeklenir.</item>
/// <item>"Göz malzemesi" = yerel ten parlaklığından koyu ya da ten dışı piksel.</item>
/// <item>Bant içindeki bileşenler göz biçimi, doluluk ve koyu çekirdekle süzülür.</item>
/// <item>Birbirine göre aralığı, eğikliği, genişlik benzerliği, aradaki ten köprüsü ve çevresinin ayna simetrisi tutan
/// çiftlerden en alttaki seçilir. 3×3 açma ince çizgileri (gözlük çerçevesi, kapalı gözün ince kirpik çizgisi) siler:
/// gözlüklü yüzde çerçevenin alt yayı göz sanılmaz; kapalı gözde kaş çifti seçilir ve o da kapalı göz gibi düşük
/// ölçülür.</item>
/// </list>
/// </summary>
internal static class EyeLocator
{
    /// <summary>Yüz kesitinin ölçeklendiği genişlik (piksel); aşağıdaki oranlar bu genişliğe göredir.</summary>
    public const int NormalizedWidth = 240;

    /// <summary>Yerel ten parlaklığı penceresi (kesit pikseli).</summary>
    public const int LocalWindow = 41;

    /// <summary>Göz malzemesi: yerel ten parlaklığının bu oranından koyu piksel (ya da ten dışı).</summary>
    public const double MaterialDarkRatio = 0.75;

    /// <summary>Arama bandı: kesit yüksekliğinin bu oranları arası (yüzün üst yarısı; ağız ve burun bandın altında).</summary>
    public const double BandTop = 0.15;

    public const double BandBottom = 0.5;

    /// <summary>Göz bileşeni genişliği / kesit genişliği aralığı.</summary>
    public const double MinEyeWidth = 0.08;

    public const double MaxEyeWidth = 0.32;

    /// <summary>Bileşen doluluğu (alan / sınır kutusu) alt sınırı: gözlük çerçevesi gibi halkalar elenir.</summary>
    public const double MinFill = 0.25;

    /// <summary>Koyu çekirdek: bileşenin en koyu pikseli yerel ten parlaklığının bu oranından koyu (göz altı gölgesi elenir).</summary>
    public const double CoreDarkness = 0.5;

    /// <summary>Çift: göz merkezleri arası <c>d</c> / kesit genişliği aralığı.</summary>
    public const double MinPairDistance = 0.2;

    public const double MaxPairDistance = 0.6;

    /// <summary>İki göz merkezinin dikey farkı / <c>d</c> üst sınırı.</summary>
    public const double MaxTilt = 0.25;

    /// <summary>İki göz genişliğinin oranı (dar / geniş) alt sınırı.</summary>
    public const double MinWidthSimilarity = 0.5;

    /// <summary>Göz genişliği / <c>d</c> aralığı.</summary>
    public const double MinEyeToDistance = 0.25;

    public const double MaxEyeToDistance = 0.9;

    /// <summary>İki göz arasındaki köprüde (göz yüksekliğinde) ten oranı alt sınırı.</summary>
    public const double MinBridgeSkin = 0.5;

    /// <summary>
    /// Ayna simetrisi alt sınırı (<see cref="EyePairFaceFinder.Symmetry"/>, aynı bölge): yarı profil yüzde gözlük sapı ile
    /// göz çift sanılıyor, profil kare seride önden karelerle karşılaştırılıp "kapalı" işaretleniyordu. Etiketli çekimde
    /// profil 0,24, önden yüzler 0,45–0,85 (Aşama 9). Bölge kesitten taşarsa ret.
    /// </summary>
    public const double MinSymmetry = 0.35;

    /// <summary>
    /// Üstünde geçerli bir çift olan çiftin aralığı, üstteki çiftin aralığının bu oranından dar olmamalı. Kaş ile göz
    /// çiftinin aralığı yakındır (≈ 1); gözlerin altındaki burun delikleri çok daha dar aralıklıdır (gerçek yüzde ≈ 0,45).
    /// Böylece "en alttaki çift" kuralı burun deliklerini seçmez.
    /// </summary>
    public const double MinDistanceUnderPair = 0.75;

    /// <summary>Koyu çekirdek eşiği: en koyu piksel ile yerel ten arasının bu oranı.</summary>
    public const double CoreThreshold = 0.35;

    /// <summary>Göz akı: ten dışı ve yerel ten parlaklığının bu oranından açık piksel.</summary>
    public const double ScleraBrightness = 0.6;

    /// <summary>Bir gözün ölçüleri; <see cref="Bounds"/> kesit koordinatlarında.</summary>
    /// <param name="CoreAspect">Koyu çekirdeğin yükseklik / genişlik oranı (iris yuvarlak, kirpik çizgisi ince).</param>
    /// <param name="Sclera">Göz bileşeninde göz akı (ten dışı, açık) piksel oranı.</param>
    /// <param name="Opening">Bileşenin orta sütunlarındaki yükseklik / göz genişliği.</param>
    internal readonly record struct Eye(Rect Bounds, double CoreAspect, double Sclera, double Opening);

    /// <summary>Kesitteki göz çifti (görüntüde sol, sağ); bulunamazsa null.</summary>
    public static (Eye Left, Eye Right)? Find(Mat crop, FaceDetectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(crop);
        ArgumentNullException.ThrowIfNull(options);
        var width = crop.Width;
        var height = crop.Height;
        var bandTop = (int)(BandTop * height);
        var bandBottom = (int)(BandBottom * height);
        if (width < 16 || bandBottom - bandTop < 4)
        {
            return null;
        }

        using var ycrcb = new Mat();
        Cv2.CvtColor(crop, ycrcb, ColorConversionCodes.BGR2YCrCb);
        using var skin = new Mat();
        Cv2.InRange(ycrcb, new Scalar(options.YMin, options.CrMin, options.CbMin), new Scalar(255, options.CrMax, options.CbMax), skin);
        using var y = new Mat();
        Cv2.ExtractChannel(ycrcb, y, 0);
        using var local = LocalSkinLuma(y, skin);

        using var material = new Mat();
        using (var luma = new Mat())
        using (var threshold = new Mat())
        using (var dark = new Mat())
        using (var nonSkin = new Mat())
        {
            y.ConvertTo(luma, MatType.CV_32F);
            Cv2.Multiply(local, MaterialDarkRatio, threshold);
            Cv2.Compare(luma, threshold, dark, CmpTypes.LT);
            Cv2.BitwiseNot(skin, nonSkin);
            Cv2.BitwiseOr(dark, nonSkin, material);
        }

        using (var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(3, 3)))
        {
            Cv2.MorphologyEx(material, material, MorphTypes.Open, kernel);
        }

        // Bileşenler yalnız bantta etiketlenir: saç ve boyunla bant dışından bağlanmasınlar.
        var band = new Rect(0, bandTop, width, bandBottom - bandTop);
        using var inBand = new Mat(material.Size(), MatType.CV_8UC1, Scalar.All(0));
        using (var source = new Mat(material, band))
        using (var target = new Mat(inBand, band))
        {
            source.CopyTo(target);
        }

        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(inBand, labels, stats, centroids);

        var candidates = new List<Component>();
        for (var i = 1; i < count; i++)
        {
            var r = new Rect(
                stats.At<int>(i, (int)ConnectedComponentsTypes.Left),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Top),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Width),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Height));
            var area = stats.At<int>(i, (int)ConnectedComponentsTypes.Area);
            if (r.Width < MinEyeWidth * width || r.Width > MaxEyeWidth * width || r.Height > r.Width
                || r.Left <= 0 || r.Right >= width || area < MinFill * r.Width * r.Height)
            {
                continue;
            }

            using var mask = ComponentMask(labels, i, r);
            var localMean = MeanOf(local, r);
            using var lumaRoi = new Mat(y, r);
            Cv2.MinMaxLoc(lumaRoi, out double min, out _, out _, out _, mask);
            if (min >= CoreDarkness * localMean)
            {
                continue;
            }

            candidates.Add(new Component(r, i, centroids.At<double>(i, 0), centroids.At<double>(i, 1)));
        }

        var pairs = new List<(Component Left, Component Right, double D)>();
        foreach (var a in candidates)
        {
            foreach (var b in candidates)
            {
                var d = b.X - a.X;
                if (d <= 0 || a.Bounds.Right >= b.Bounds.Left
                    || d < MinPairDistance * width || d > MaxPairDistance * width
                    || Math.Abs(a.Y - b.Y) > MaxTilt * d
                    || Math.Min(a.Bounds.Width, b.Bounds.Width) / (double)Math.Max(a.Bounds.Width, b.Bounds.Width) < MinWidthSimilarity
                    || a.Bounds.Width < MinEyeToDistance * d || b.Bounds.Width < MinEyeToDistance * d
                    || a.Bounds.Width > MaxEyeToDistance * d || b.Bounds.Width > MaxEyeToDistance * d
                    || !Bridged(skin, a, b)
                    || !Symmetric(y, a, b))
                {
                    continue;
                }

                pairs.Add((a, b, d));
            }
        }

        // Gözler kaşların altındadır: geçerli çiftlerden göz çizgisi en altta olan; ancak üstünde çok daha geniş aralıklı bir
        // çift varsa (gözlerin altında burun delikleri) o çift göz değildir.
        var best = pairs
            .Where(p => !pairs.Any(q => q.Left.Y + q.Right.Y < p.Left.Y + p.Right.Y && p.D < MinDistanceUnderPair * q.D))
            .Select(p => ((Component Left, Component Right)?)(p.Left, p.Right))
            .MaxBy(p => p!.Value.Left.Y + p.Value.Right.Y);

        return best is { } pair
            ? (Measure(pair.Left, labels, y, local, skin), Measure(pair.Right, labels, y, local, skin))
            : null;
    }

    /// <summary>Yerel ten parlaklığı (CV_32F): penceredeki ten piksellerinin ortalama Y'si; ten yoksa ≈ 0.</summary>
    private static Mat LocalSkinLuma(Mat y, Mat skin)
    {
        using var luma = new Mat();
        y.ConvertTo(luma, MatType.CV_32F);
        using var weight = new Mat();
        skin.ConvertTo(weight, MatType.CV_32F, 1 / 255.0);
        using var weighted = new Mat();
        Cv2.Multiply(luma, weight, weighted);

        var window = new Size(LocalWindow, LocalWindow);
        Cv2.BoxFilter(weighted, weighted, MatType.CV_32F, window);
        Cv2.BoxFilter(weight, weight, MatType.CV_32F, window);
        Cv2.Max(weight, 1e-3, weight);
        var local = new Mat();
        Cv2.Divide(weighted, weight, local);
        return local;
    }

    private static bool Bridged(Mat skin, Component a, Component b)
    {
        var eyeLine = (int)((a.Y + b.Y) / 2);
        var height = Math.Max(2, Math.Max(a.Bounds.Height, b.Bounds.Height));
        var bridge = new Rect(a.Bounds.Right, eyeLine - (height / 2), Math.Max(1, b.Bounds.Left - a.Bounds.Right), height)
            & new Rect(0, 0, skin.Width, skin.Height);
        if (bridge.Width < 1 || bridge.Height < 1)
        {
            return false;
        }

        using var roi = new Mat(skin, bridge);
        return Cv2.CountNonZero(roi) >= MinBridgeSkin * bridge.Width * bridge.Height;
    }

    /// <summary>
    /// Ayna simetrisi göz çizgisine hizalanarak ölçülür (Aşama 10): eğik başta yatay eksenli bölge simetrik görünmüyordu
    /// (düğün setinde göz çizgisi eğik yüzler −0,06…0,24, hizalanınca 0,50…0,81).
    /// </summary>
    private static bool Symmetric(Mat y, Component a, Component b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var d = Math.Sqrt((dx * dx) + (dy * dy));
        var center = new Point2f((float)((a.X + b.X) / 2), (float)((a.Y + b.Y) / 2));
        var half = (int)(0.9 * d);
        var mirror = new Rect((int)center.X - half, (int)(center.Y - (0.3 * d)), 2 * half, (int)(1.4 * d));
        if ((mirror & new Rect(0, 0, y.Width, y.Height)) != mirror || half < 2)
        {
            return false;
        }

        // Yalnız ayna bölgesi döndürülür: dönüşüm bölgenin köşesine kaydırılır, çıktı bölge boyutundadır.
        using var rotation = Cv2.GetRotationMatrix2D(center, Math.Atan2(dy, dx) * 180 / Math.PI, 1.0);
        rotation.Set(0, 2, rotation.At<double>(0, 2) - mirror.X);
        rotation.Set(1, 2, rotation.At<double>(1, 2) - mirror.Y);
        using var aligned = new Mat();
        Cv2.WarpAffine(y, aligned, rotation, mirror.Size, InterpolationFlags.Linear, BorderTypes.Replicate);
        return EyePairFaceFinder.Symmetry(aligned, new Rect(0, 0, mirror.Width, mirror.Height)) >= MinSymmetry;
    }

    private static Eye Measure(Component c, Mat labels, Mat y, Mat local, Mat skin)
    {
        var r = c.Bounds;
        using var mask = ComponentMask(labels, c.Label, r);
        var area = Math.Max(1, Cv2.CountNonZero(mask));
        var localMean = MeanOf(local, r);
        using var lumaRoi = new Mat(y, r);
        Cv2.MinMaxLoc(lumaRoi, out double min, out _, out _, out _, mask);

        // Koyu çekirdek: iris / göz bebeği ya da kirpik çizgisi.
        double coreAspect = 0;
        using (var core = new Mat())
        {
            Cv2.Threshold(lumaRoi, core, min + (CoreThreshold * (localMean - min)), 255, ThresholdTypes.BinaryInv);
            Cv2.BitwiseAnd(core, mask, core);
            using var coreLabels = new Mat();
            using var coreStats = new Mat();
            using var coreCentroids = new Mat();
            var count = Cv2.ConnectedComponentsWithStats(core, coreLabels, coreStats, coreCentroids);
            var largest = 0;
            for (var i = 1; i < count; i++)
            {
                if (largest == 0 || coreStats.At<int>(i, (int)ConnectedComponentsTypes.Area) > coreStats.At<int>(largest, (int)ConnectedComponentsTypes.Area))
                {
                    largest = i;
                }
            }

            if (largest > 0)
            {
                coreAspect = coreStats.At<int>(largest, (int)ConnectedComponentsTypes.Height)
                    / (double)coreStats.At<int>(largest, (int)ConnectedComponentsTypes.Width);
            }
        }

        // Göz akı: bileşende ten dışı ve açık piksel.
        double sclera;
        using (var bright = new Mat())
        using (var nonSkin = new Mat())
        using (var skinRoi = new Mat(skin, r))
        {
            Cv2.Threshold(lumaRoi, bright, ScleraBrightness * localMean, 255, ThresholdTypes.Binary);
            Cv2.BitwiseNot(skinRoi, nonSkin);
            Cv2.BitwiseAnd(bright, nonSkin, bright);
            Cv2.BitwiseAnd(bright, mask, bright);
            sclera = Cv2.CountNonZero(bright) / (double)area;
        }

        // Açıklık: orta %40 sütunlarda bileşen yüksekliğinin ortancası / göz genişliği.
        var from = r.Width * 3 / 10;
        var to = Math.Max(from + 1, r.Width * 7 / 10);
        var heights = new List<int>(to - from);
        using (var columns = new Mat())
        {
            Cv2.Reduce(mask, columns, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S); // sütun toplamları, 255 / piksel
            for (var x = from; x < to; x++)
            {
                heights.Add(columns.At<int>(0, x) / 255);
            }
        }

        heights.Sort();
        return new Eye(r, coreAspect, sclera, heights[heights.Count / 2] / (double)r.Width);
    }

    private static Mat ComponentMask(Mat labels, int label, Rect r)
    {
        using var roi = new Mat(labels, r);
        var mask = new Mat();
        Cv2.InRange(roi, new Scalar(label), new Scalar(label), mask);
        return mask;
    }

    private static double MeanOf(Mat image, Rect r)
    {
        using var roi = new Mat(image, r);
        return Cv2.Mean(roi).Val0;
    }

    private readonly record struct Component(Rect Bounds, int Label, double X, double Y);
}

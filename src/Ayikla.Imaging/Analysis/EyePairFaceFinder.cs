using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Göz çifti önce yüz bulma (Aşama 8, bulgu F7); eğitilmiş model yoktur, eşikler açık setteki ölçüm dağılımlarından elle
/// seçilmiştir.
/// <para>
/// Ten bölgesi boyun, saç, el ya da ten renkli arka planla tek parça olduğunda bileşen şekil filtreleri (en/boy, doluluk,
/// genişlik) yüzü reddeder; kapalı göz de tende boşluk bırakmaz. Bu geçiş bileşenin şekline bakmaz: doldurulmuş ten
/// içinde çevresindeki tenden belirgin koyu, yatay iki lekeyi (açık göz ya da kapalı gözün kirpik çizgisi) eşler, yüz
/// kutusunu göz aralığından (<c>d</c>) kurar ve yüzün yapısıyla doğrular: gözler arası köprü ten, gözlerin altı ten ve
/// pürüzsüz, gözler yanaklardan koyu, alt yüz ten, ağız hizasında koyu bir bant, kutuda az leke.
/// </para>
/// </summary>
internal sealed class EyePairFaceFinder(FaceDetectionOptions options)
{
    /// <summary>Yerel ten parlaklığı penceresi (piksel): <c>BoxFilter(Y·ten) / BoxFilter(ten)</c>.</summary>
    public const int LocalWindow = 61;

    /// <summary>Göz adayı: doldurulmuş ten içinde yerel ten parlaklığının bu oranından koyu piksel.</summary>
    public const double DarkRatio = 0.72;

    /// <summary>Leke alanı alt sınırı (piksel).</summary>
    public const int MinBlobArea = 5;

    /// <summary>Leke genişliği alt sınırı (piksel).</summary>
    public const int MinBlobWidth = 3;

    /// <summary>Leke genişliği üst sınırı (piksel).</summary>
    public const int MaxBlobWidth = 200;

    /// <summary>Eşleştirmeye giren en çok leke (en büyükler): eşleştirme leke sayısının karesiyle büyür.</summary>
    public const int MaxBlobs = 600;

    /// <summary>Göz merkezleri arası yatay uzaklık <c>d</c> alt sınırı (piksel).</summary>
    public const double MinEyeDistance = 10;

    /// <summary>Göz merkezleri arası yatay uzaklık <c>d</c> üst sınırı (piksel).</summary>
    public const double MaxEyeDistance = 400;

    /// <summary>İki göz merkezinin dikey farkı / <c>d</c> üst sınırı (baş eğikliği).</summary>
    public const double MaxTilt = 0.25;

    /// <summary>İki leke genişliğinin oranı (dar / geniş) alt sınırı.</summary>
    public const double MinWidthSimilarity = 0.7;

    /// <summary>Leke genişliği / <c>d</c> alt sınırı.</summary>
    public const double MinEyeWidth = 0.3;

    /// <summary>Leke genişliği / <c>d</c> üst sınırı.</summary>
    public const double MaxEyeWidth = 0.9;

    /// <summary>İki leke arasındaki köprüde (leke yüksekliğinde) ten oranı alt sınırı.</summary>
    public const double MinBridgeSkin = 0.85;

    /// <summary>Yanak: her lekenin altında, göz çizgisinden <c>0.35·d</c> aşağıda başlayan <c>0.35·d</c> yüksekliğinde bölge.</summary>
    public const double CheekOffset = 0.35;

    public const double CheekHeight = 0.35;

    /// <summary>Yanaklarda ten oranı alt sınırı.</summary>
    public const double MinCheekSkin = 0.6;

    /// <summary>Yanak parlaklığının standart sapma / ortalama üst sınırı: yanak pürüzsüzdür.</summary>
    public const double MaxCheekRoughness = 0.25;

    /// <summary>Lekelerin ortalama parlaklığı / yanak ortalaması üst sınırı.</summary>
    public const double MaxEyeContrast = 0.45;

    /// <summary>Alt yüz (orta ± 0.6·d, göz çizgisinden 0.3·d aşağıdan 1.0·d yüksekliğinde) doldurulmuş ten oranı alt sınırı.</summary>
    public const double MinLowerFaceSkin = 0.9;

    /// <summary>Ağız bandı (orta ± 0.45·d, göz çizgisinden 0.75·d aşağıdan 0.75·d yüksekliğinde) en koyu satır / yanak üst sınırı.</summary>
    public const double MaxMouthDarkness = 0.8;

    /// <summary>
    /// Yüz bölgesinde (orta ± 1.1·d, göz çizgisinden 0.4·d yukarıdan 1.9·d yüksekliğinde) genişliği en az <c>0.15·d</c>
    /// olan en çok leke sayısı: dokulu yüzeyler (ahşap, kalabalık) çok leke üretir.
    /// </summary>
    public const int MaxBlobsInFace = 10;

    public const double DenseBlobWidth = 0.15;

    /// <summary>
    /// Ayna simetrisi alt sınırı: orta ± 0.9·d, göz çizgisinden 0.3·d yukarıdan 1.4·d yüksekliğindeki bölgenin sol yarısı ile
    /// aynalanmış sağ yarısının normalize ilintisi. Rastgele doku lekeleri simetrik değildir; bölge kareden taşarsa ret.
    /// </summary>
    public const double MinSymmetry = 0.1;

    /// <summary>Yüz kutusu genişliği / <c>d</c>; yükseklik genişliğin <see cref="BoxAspect"/> katı.</summary>
    public const double BoxWidth = 2.4;

    public const double BoxAspect = 1.3;

    /// <summary>Kutunun üstü göz çizgisinden kutu yüksekliğinin bu oranı kadar yukarıdadır.</summary>
    public const double BoxTop = 0.42;

    /// <summary>Örtüşen iki aday aynı yüz: kesişim / birleşim bundan büyükse karşıtlığı güçlü olan kalır.</summary>
    public const double DuplicateIoU = 0.3;

    private readonly FaceDetectionOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    public IReadOnlyList<FaceCandidate> Find(Mat bgr)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        if (bgr.Empty())
        {
            return [];
        }

        using var ycrcb = new Mat();
        Cv2.CvtColor(bgr, ycrcb, ColorConversionCodes.BGR2YCrCb);
        return FindInYCrCb(ycrcb);
    }

    /// <summary><see cref="Find"/>; YCrCb dönüşümü çağıranda hazırsa yeniden yapılmaz.</summary>
    internal IReadOnlyList<FaceCandidate> FindInYCrCb(Mat ycrcb)
    {
        using var skin = new Mat();
        Cv2.InRange(ycrcb, new Scalar(_options.YMin, _options.CrMin, _options.CbMin), new Scalar(255, _options.CrMax, _options.CbMax), skin);
        using var small = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(3, 3));
        using var large = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(7, 7));
        using var opened = new Mat();
        Cv2.MorphologyEx(skin, opened, MorphTypes.Open, small);
        using var closed = new Mat();
        Cv2.MorphologyEx(opened, closed, MorphTypes.Close, large);
        using var filled = FillEnclosed(closed);

        using var y = new Mat();
        Cv2.ExtractChannel(ycrcb, y, 0);
        using var dark = DarkerThanLocalSkin(y, opened);
        using var candidates = new Mat();
        Cv2.BitwiseAnd(dark, filled, candidates);

        var frame = new Rect(0, 0, ycrcb.Width, ycrcb.Height);
        var (all, paired) = Blobs(candidates, y, frame);

        var faces = new List<(FaceCandidate Face, double Contrast)>();
        for (var i = 0; i < paired.Count; i++)
        {
            for (var j = i + 1; j < paired.Count; j++)
            {
                var a = paired[i];
                var b = paired[j];
                var d = b.X - a.X;
                if (d < MinEyeDistance)
                {
                    continue;
                }

                if (d > MaxEyeDistance)
                {
                    break; // x'e göre sıralı: sonrakiler daha uzak
                }

                if (Math.Abs(b.Y - a.Y) > MaxTilt * d
                    || Math.Min(a.Bounds.Width, b.Bounds.Width) / (double)Math.Max(a.Bounds.Width, b.Bounds.Width) < MinWidthSimilarity
                    || a.Bounds.Width < MinEyeWidth * d || b.Bounds.Width < MinEyeWidth * d
                    || a.Bounds.Width > MaxEyeWidth * d || b.Bounds.Width > MaxEyeWidth * d
                    || a.Bounds.Right >= b.Bounds.Left)
                {
                    continue;
                }

                if (Verify(a, b, d, opened, filled, y, ycrcb, frame, all) is { } face)
                {
                    faces.Add(face);
                }
            }
        }

        var kept = new List<FaceCandidate>();
        foreach (var (face, _) in faces.OrderBy(f => f.Contrast))
        {
            if (!kept.Any(k => FaceRegionFinder.IoU(k.Bounds, face.Bounds) > DuplicateIoU))
            {
                kept.Add(face);
            }
        }

        return kept;
    }

    /// <summary>Yüz yapısı doğrulaması; geçerse aday ve karşıtlığı (küçük = güçlü) döner.</summary>
    private (FaceCandidate Face, double Contrast)? Verify(Blob a, Blob b, double d, Mat opened, Mat filled, Mat y, Mat ycrcb, Rect frame, List<Blob> all)
    {
        var ey = (a.Y + b.Y) / 2;
        var mx = (a.X + b.X) / 2;

        var eyeHeight = Math.Max(2, Math.Max(a.Bounds.Height, b.Bounds.Height));
        var bridge = new Rect(a.Bounds.Right, (int)(ey - (eyeHeight / 2.0)), Math.Max(1, b.Bounds.Left - a.Bounds.Right), eyeHeight) & frame;
        if (bridge.Width < 1 || bridge.Height < 1 || Fraction(opened, bridge) < MinBridgeSkin)
        {
            return null;
        }

        var cheekTop = (int)(ey + (CheekOffset * d));
        var cheekHeight = Math.Max(2, (int)(CheekHeight * d));
        var leftCheek = new Rect(a.Bounds.X, cheekTop, a.Bounds.Width, cheekHeight) & frame;
        var rightCheek = new Rect(b.Bounds.X, cheekTop, b.Bounds.Width, cheekHeight) & frame;
        if (leftCheek.Width < 2 || leftCheek.Height < 2 || rightCheek.Width < 2 || rightCheek.Height < 2
            || Math.Min(Fraction(opened, leftCheek), Fraction(opened, rightCheek)) < MinCheekSkin)
        {
            return null;
        }

        var (leftMean, leftStd) = MeanStd(y, leftCheek);
        var (rightMean, rightStd) = MeanStd(y, rightCheek);
        var cheekY = Math.Max(1, (leftMean + rightMean) / 2);
        if ((leftStd + rightStd) / 2 / cheekY > MaxCheekRoughness)
        {
            return null;
        }

        var contrast = (a.MeanY + b.MeanY) / 2 / cheekY;
        if (contrast > MaxEyeContrast)
        {
            return null;
        }

        var lower = new Rect((int)(mx - (0.6 * d)), (int)(ey + (0.3 * d)), (int)(1.2 * d), (int)(1.0 * d)) & frame;
        if (lower.Width < 2 || lower.Height < 2 || Fraction(filled, lower) < MinLowerFaceSkin)
        {
            return null;
        }

        var mouth = new Rect((int)(mx - (0.45 * d)), (int)(ey + (0.75 * d)), (int)(0.9 * d), (int)(0.75 * d)) & frame;
        if (mouth.Width < 2 || mouth.Height < 2 || DarkestRow(y, mouth) > MaxMouthDarkness * cheekY)
        {
            return null;
        }

        var half = (int)(0.9 * d);
        var mirror = new Rect((int)mx - half, (int)(ey - (0.3 * d)), 2 * half, (int)(1.4 * d));
        if ((mirror & frame) != mirror || Symmetry(y, mirror) < MinSymmetry)
        {
            return null;
        }

        var zone = new Rect((int)(mx - (1.1 * d)), (int)(ey - (0.4 * d)), (int)(2.2 * d), (int)(1.9 * d));
        var dense = 0;
        foreach (var blob in all)
        {
            if (blob.Bounds.Width >= DenseBlobWidth * d && zone.Contains(new Point((int)blob.X, (int)blob.Y)) && ++dense > MaxBlobsInFace)
            {
                return null;
            }
        }

        var width = BoxWidth * d;
        var height = BoxAspect * width;
        var raw = new Rect((int)(mx - (width / 2)), (int)(ey - (BoxTop * height)), (int)width, (int)height);

        // Bileşen geçişinin kenar kuralları (FaceRegionFinder): yan kenardan taşan kutu kadrajın dışına uzanan arka plan,
        // alt yarıda başlayıp alt kenardan taşan kutu köşedeki dekordur.
        if (raw.Left <= 0 || raw.Right >= frame.Width || (raw.Bottom >= frame.Height && raw.Top >= frame.Height / 2))
        {
            return null;
        }

        var box = raw & frame;
        using var boxSkin = new Mat(opened, box);
        var skinPixels = Cv2.CountNonZero(boxSkin);
        if (skinPixels == 0)
        {
            return null;
        }

        using (var colors = new Mat(ycrcb, box))
        {
            var medianY = FaceRegionFinder.Median(colors, boxSkin, 0, skinPixels);
            var medianCr = FaceRegionFinder.Median(colors, boxSkin, 1, skinPixels);
            var floor = _options.CrMin + _options.SkinCrMedianMargin - (medianY >= FaceRegionFinder.BrightSkinY ? FaceRegionFinder.BrightSkinCrAllowance : 0);
            if (medianCr < floor)
            {
                return null; // dekor: ten kutusunun kenarında, insan teninden az kırmızı
            }
        }

        var fill = skinPixels / (double)(box.Width * box.Height);
        return (new FaceCandidate(box, a.Bounds, b.Bounds, fill), contrast);
    }

    /// <summary>Yerel ten parlaklığının <see cref="DarkRatio"/> katından koyu pikseller (8 bit maske).</summary>
    private static Mat DarkerThanLocalSkin(Mat y, Mat opened)
    {
        using var luma = new Mat();
        y.ConvertTo(luma, MatType.CV_32F);
        using var skin = new Mat();
        opened.ConvertTo(skin, MatType.CV_32F, 1 / 255.0);
        using var skinLuma = new Mat();
        Cv2.Multiply(luma, skin, skinLuma);

        var window = new Size(LocalWindow, LocalWindow);
        using var sum = new Mat();
        Cv2.BoxFilter(skinLuma, sum, MatType.CV_32F, window);
        using var weight = new Mat();
        Cv2.BoxFilter(skin, weight, MatType.CV_32F, window);
        Cv2.Max(weight, 1e-3, weight);
        using var local = new Mat();
        Cv2.Divide(sum, weight, local, DarkRatio);

        var dark = new Mat();
        Cv2.Compare(luma, local, dark, CmpTypes.LT);
        return dark;
    }

    /// <summary>Kapamanın iç boşlukları (dışarıyla bağlantısı olmayan bölge) doldurulur.</summary>
    private static Mat FillEnclosed(Mat closed)
    {
        using var padded = new Mat(closed.Rows + 2, closed.Cols + 2, MatType.CV_8UC1, Scalar.All(0));
        using (var inner = new Mat(padded, new Rect(1, 1, closed.Cols, closed.Rows)))
        {
            closed.CopyTo(inner);
        }

        Cv2.BitwiseNot(padded, padded);
        Cv2.FloodFill(padded, new Point(0, 0), Scalar.All(0));

        var filled = new Mat();
        using (var enclosed = new Mat(padded, new Rect(1, 1, closed.Cols, closed.Rows)))
        {
            Cv2.BitwiseOr(closed, enclosed, filled);
        }

        return filled;
    }

    /// <summary>
    /// Leke filtrelerinden geçen tüm lekeler (yoğunluk sayımı için) ve eşleştirilecek en büyük <see cref="MaxBlobs"/>
    /// tanesi, x'e göre sıralı ve ortalama parlaklıkları ölçülmüş.
    /// </summary>
    private static (List<Blob> All, List<Blob> Paired) Blobs(Mat candidates, Mat y, Rect frame)
    {
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(candidates, labels, stats, centroids);

        var blobs = new List<Blob>();
        for (var i = 1; i < count; i++)
        {
            var r = new Rect(
                stats.At<int>(i, (int)ConnectedComponentsTypes.Left),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Top),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Width),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Height));
            var area = stats.At<int>(i, (int)ConnectedComponentsTypes.Area);
            if (area < MinBlobArea || r.Width < MinBlobWidth || r.Width < r.Height || r.Width > MaxBlobWidth
                || r.Left <= 0 || r.Top <= 0 || r.Right >= frame.Width || r.Bottom >= frame.Height)
            {
                continue;
            }

            blobs.Add(new Blob(r, area, centroids.At<double>(i, 0), centroids.At<double>(i, 1), i));
        }

        var paired = blobs.Count > MaxBlobs ? blobs.OrderByDescending(b => b.Area).Take(MaxBlobs).ToList() : [.. blobs];
        paired.Sort((p, q) => p.X.CompareTo(q.X));

        // Ortalama parlaklık yalnız eşleştirilecek lekeler için ölçülür.
        for (var k = 0; k < paired.Count; k++)
        {
            var blob = paired[k];
            using var labelRoi = new Mat(labels, blob.Bounds);
            using var mask = new Mat();
            Cv2.InRange(labelRoi, new Scalar(blob.Label), new Scalar(blob.Label), mask);
            using var lumaRoi = new Mat(y, blob.Bounds);
            paired[k] = blob with { MeanY = Cv2.Mean(lumaRoi, mask)[0] };
        }

        return (blobs, paired);
    }

    private static double Fraction(Mat mask, Rect r)
    {
        using var roi = new Mat(mask, r);
        return Cv2.CountNonZero(roi) / (double)(r.Width * r.Height);
    }

    private static (double Mean, double Std) MeanStd(Mat y, Rect r)
    {
        using var roi = new Mat(y, r);
        Cv2.MeanStdDev(roi, out var mean, out var std);
        return (mean[0], std[0]);
    }

    /// <summary>Bölgenin sol yarısı ile aynalanmış sağ yarısı arasındaki normalize ilinti (−1…1).</summary>
    private static double Symmetry(Mat y, Rect r)
    {
        var half = r.Width / 2;
        using var roi = new Mat(y, r);
        using var luma = new Mat();
        roi.ConvertTo(luma, MatType.CV_32F);
        using var left = new Mat(luma, new Rect(0, 0, half, r.Height));
        using var right = new Mat(luma, new Rect(r.Width - half, 0, half, r.Height));
        using var flipped = new Mat();
        Cv2.Flip(right, flipped, FlipMode.Y);
        using var result = new Mat();
        Cv2.MatchTemplate(left, flipped, result, TemplateMatchModes.CCoeffNormed);
        return result.At<float>(0, 0);
    }

    /// <summary>Bölgedeki satır ortalamalarının en küçüğü.</summary>
    private static double DarkestRow(Mat y, Rect r)
    {
        using var roi = new Mat(y, r);
        using var rows = new Mat();
        Cv2.Reduce(roi, rows, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_32F);
        Cv2.MinMaxLoc(rows, out double min, out double _);
        return min;
    }

    private readonly record struct Blob(Rect Bounds, int Area, double X, double Y, int Label, double MeanY = 0);
}

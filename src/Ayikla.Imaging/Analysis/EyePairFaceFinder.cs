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
    /// <summary>Yerel ten parlaklığı penceresi (tam çözünürlük pikseli): penceredeki ten piksellerinin ortalama Y'si.</summary>
    public const int LocalWindow = 61;

    /// <summary>
    /// Yerel ten parlaklığı bu kadar küçültülmüş karede hesaplanıp büyütülür: yumuşak bir eşik haritasıdır ve tam karede
    /// 32 bit pencere toplamları kare başına analiz süresini %30 artırıyordu (Aşama 8 hız ölçümü).
    /// </summary>
    public const int LocalScale = 4;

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

    /// <summary>
    /// Lekelerin ortalama parlaklığı / yanak ortalaması üst sınırı. Aşama 8'de 0,45; düğün setinde flaşlı yüzlerin gerçek göz
    /// çifti 0,46–0,50 ölçüldü ve kaş çifti seçiliyordu (Aşama 10). Gevşeme açık sette sahte göz çifti ekler; gözü tam
    /// çözünürlükte bulunamayan göz çifti yüzü <see cref="FrameAnalyzer"/>'da düşer.
    /// </summary>
    public const double MaxEyeContrast = 0.55;

    /// <summary>Alt yüz (orta ± 0.6·d, göz çizgisinden 0.3·d aşağıdan 1.0·d yüksekliğinde) doldurulmuş ten oranı alt sınırı.</summary>
    public const double MinLowerFaceSkin = 0.9;

    /// <summary>
    /// Ağız bandı (orta ± 0.45·d, göz çizgisinden 0.75·d aşağıdan 0.75·d yüksekliğinde) en koyu satır / yanak üst sınırı. Aşama
    /// 8'de 0,8; gülümsemede dişler bandı aydınlatıyor, düğün setinde 0,81–0,87 (Aşama 10; sahte yüz artmadı).
    /// </summary>
    public const double MaxMouthDarkness = 0.88;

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

    /// <summary>
    /// Göz kutusu (göz analizi için): leke merkezinde <c>0.55·d</c> genişliğinde, <c>0.25·d</c> yüksekliğinde, lekeyi de
    /// kapsar. Leke yalnız iris / kirpik çizgisidir; bileşen geçişinin göz boşluğu gibi göz akını da kapsamazsa açık göz
    /// kapalı ölçülür ve seride iki geçişin açıklıkları karşılaştırılamaz (Aşama 8 son inceleme).
    /// </summary>
    public const double EyeExtentWidth = 0.55;

    public const double EyeExtentHeight = 0.25;

    /// <summary>Örtüşen iki aday aynı yüz: kesişim / birleşim bundan büyük.</summary>
    public const double DuplicateIoU = 0.3;

    /// <summary>Aynı yüzün iki çifti (kaşlar, gözler): göz aralıklarının oranı (küçük / büyük) alt sınırı.</summary>
    public const double SameFaceDistance = 0.75;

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
        var (opened, closed) = FaceRegionFinder.SkinMasks(ycrcb, _options.YMin, (_options.CrMin, _options.CrMax, _options.CbMin, _options.CbMax));
        using (opened)
        using (closed)
        {
            return FindIn(ycrcb, opened, closed);
        }
    }

    /// <summary>
    /// <see cref="Find"/>; YCrCb görüntüsü ve ayardaki ten kutusunun maskeleri (3×3 açılmış, üstüne 7×7 kapanmış) çağıranda
    /// hazırsa yeniden hesaplanmaz.
    /// </summary>
    internal IReadOnlyList<FaceCandidate> FindIn(Mat ycrcb, Mat opened, Mat closed)
    {
        // Tüm hesap tenin sınır kutusunda yapılır: kutunun dışında ten, dolayısıyla göz adayı yoktur (Aşama 8 hız ölçümü:
        // tam kare 32 bit tamponlar kare başına birkaç ms ekliyordu).
        var frame = new Rect(0, 0, ycrcb.Width, ycrcb.Height);
        var skinBounds = Cv2.BoundingRect(closed);
        if (skinBounds.Width < MinBlobWidth || skinBounds.Height < 1)
        {
            return [];
        }

        using var filled = FillEnclosed(closed, skinBounds);
        using var y = new Mat();
        Cv2.ExtractChannel(ycrcb, y, 0);
        using var candidates = new Mat(ycrcb.Size(), MatType.CV_8UC1, Scalar.All(0));
        using (var dark = DarkerThanLocalSkin(y, opened, skinBounds))
        using (var filledPart = new Mat(filled, skinBounds))
        using (var target = new Mat(candidates, skinBounds))
        {
            Cv2.BitwiseAnd(dark, filledPart, target);
        }

        using var labels = new Mat();
        var (all, paired) = Blobs(candidates, labels, frame);

        var faces = new List<Pair>();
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

                if (Verify(a, b, d, opened, filled, y, ycrcb, labels, frame, all) is { } face)
                {
                    faces.Add(face);
                }
            }
        }

        // Örtüşen adaylar aynı yüzdür; karşıtlığı en güçlü olan kümeyi açar. Kaş çifti göz çiftinden koyu olabilir: gözler
        // kaşların altındadır, kümede göz aralığı benzer (±%25) adaylardan göz çizgisi en altta olan seçilir (bileşen
        // geçişinin kuralı; Aşama 8 son inceleme: kaş çiftinin göz kutusu göz akını kapsamaz, açık göz kapalı ölçülür).
        var ordered = faces.OrderBy(f => f.Contrast).ToList();
        var used = new bool[ordered.Count];
        var kept = new List<FaceCandidate>();
        for (var i = 0; i < ordered.Count; i++)
        {
            if (used[i])
            {
                continue;
            }

            var lead = ordered[i];
            var chosen = lead;
            for (var j = i; j < ordered.Count; j++)
            {
                if (used[j] || FaceRegionFinder.IoU(lead.Face.Bounds, ordered[j].Face.Bounds) <= DuplicateIoU)
                {
                    continue;
                }

                used[j] = true;
                var other = ordered[j];
                if (other.D >= SameFaceDistance * lead.D && other.D <= lead.D / SameFaceDistance && other.EyeLine > chosen.EyeLine)
                {
                    chosen = other;
                }
            }

            if (!kept.Any(k => FaceRegionFinder.IoU(k.Bounds, chosen.Face.Bounds) > DuplicateIoU))
            {
                kept.Add(chosen.Face);
            }
        }

        return kept;
    }

    /// <summary>Yüz yapısı doğrulaması; geçerse aday ve karşıtlığı (küçük = güçlü) döner.</summary>
    private Pair? Verify(Blob a, Blob b, double d, Mat opened, Mat filled, Mat y, Mat ycrcb, Mat labels, Rect frame, List<Blob> all)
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

        var contrast = (MeanLuma(labels, y, a) + MeanLuma(labels, y, b)) / 2 / cheekY;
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
        return new Pair(new FaceCandidate(box, EyeExtent(a, d) & frame, EyeExtent(b, d) & frame, fill, ByEyePair: true), contrast, d, ey);
    }

    /// <summary>
    /// <paramref name="bounds"/> içinde yerel ten parlaklığının <see cref="DarkRatio"/> katından koyu pikseller (8 bit maske,
    /// <paramref name="bounds"/> boyutunda). Yerel ten parlaklığı = penceredeki ten piksellerinin ortalama Y'si
    /// (<c>ortalama(Y·ten) / ortalama(ten)</c>); <see cref="LocalScale"/> kat küçültülmüş karede hesaplanır ve doğrusal
    /// büyütülür. Pencerede ten yoksa eşik 0'dır: koyu piksel yok.
    /// </summary>
    private static Mat DarkerThanLocalSkin(Mat y, Mat opened, Rect bounds)
    {
        var small = new Size((y.Width + LocalScale - 1) / LocalScale, (y.Height + LocalScale - 1) / LocalScale);
        using var lumaMean = new Mat();
        using var skinMean = new Mat();
        using (var skinLuma = new Mat())
        using (var lumaSmall = new Mat())
        using (var skinSmall = new Mat())
        {
            Cv2.BitwiseAnd(y, opened, skinLuma); // ten maskesi 0 / 255: ten dışı 0
            Cv2.Resize(skinLuma, lumaSmall, small, 0, 0, InterpolationFlags.Area);
            Cv2.Resize(opened, skinSmall, small, 0, 0, InterpolationFlags.Area);
            lumaSmall.ConvertTo(lumaMean, MatType.CV_32F);
            skinSmall.ConvertTo(skinMean, MatType.CV_32F);
        }

        var window = new Size(LocalWindow / LocalScale, LocalWindow / LocalScale);
        Cv2.BoxFilter(lumaMean, lumaMean, MatType.CV_32F, window);
        Cv2.BoxFilter(skinMean, skinMean, MatType.CV_32F, window);
        Cv2.Max(skinMean, 1.0, skinMean); // pencerenin 1/255'inden az ten: eşik ≈ 0

        // eşik = DarkRatio · ortalama(Y·ten) · 255 / ortalama(ten · 255)
        using var threshold = new Mat();
        using (var ratio = new Mat())
        {
            Cv2.Divide(lumaMean, skinMean, ratio, DarkRatio * 255);
            ratio.ConvertTo(threshold, MatType.CV_8U);
        }

        using var full = new Mat();
        Cv2.Resize(threshold, full, y.Size(), 0, 0, InterpolationFlags.Linear);
        var dark = new Mat();
        using (var lumaPart = new Mat(y, bounds))
        using (var thresholdPart = new Mat(full, bounds))
        {
            Cv2.Compare(lumaPart, thresholdPart, dark, CmpTypes.LT);
        }

        return dark;
    }

    /// <summary>
    /// Kapamanın iç boşlukları (dışarıyla bağlantısı olmayan bölge) doldurulur. Kapamanın sınır kutusu dışı tümüyle boştur
    /// ve dışarıya bağlıdır: dolgu yalnız kutuda yapılır.
    /// </summary>
    private static Mat FillEnclosed(Mat closed, Rect bounds)
    {
        var filled = closed.Clone();
        var inner = new Rect(1, 1, bounds.Width, bounds.Height);
        using var padded = new Mat(bounds.Height + 2, bounds.Width + 2, MatType.CV_8UC1, Scalar.All(0));
        using (var source = new Mat(closed, bounds))
        using (var target = new Mat(padded, inner))
        {
            source.CopyTo(target);
        }

        Cv2.BitwiseNot(padded, padded);
        Cv2.FloodFill(padded, new Point(0, 0), Scalar.All(0));

        using (var enclosed = new Mat(padded, inner))
        using (var target = new Mat(filled, bounds))
        {
            Cv2.BitwiseOr(target, enclosed, target);
        }

        return filled;
    }

    /// <summary>
    /// Leke filtrelerinden geçen tüm lekeler (yoğunluk sayımı için) ve eşleştirilecek en büyük <see cref="MaxBlobs"/>
    /// tanesi, x'e göre sıralı. Etiketler <paramref name="labels"/>'a yazılır: ortalama parlaklık yalnız doğrulamaya giren
    /// lekeler için ölçülür.
    /// </summary>
    private static (List<Blob> All, List<Blob> Paired) Blobs(Mat candidates, Mat labels, Rect frame)
    {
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
        return (blobs, paired);
    }

    /// <summary>Lekenin kendi piksellerinin ortalama parlaklığı.</summary>
    private static double MeanLuma(Mat labels, Mat y, Blob blob)
    {
        using var labelRoi = new Mat(labels, blob.Bounds);
        using var mask = new Mat();
        Cv2.InRange(labelRoi, new Scalar(blob.Label), new Scalar(blob.Label), mask);
        using var lumaRoi = new Mat(y, blob.Bounds);
        return Cv2.Mean(lumaRoi, mask)[0];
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

    private static Rect EyeExtent(Blob blob, double d)
    {
        var width = Math.Max(2, (int)(EyeExtentWidth * d));
        var height = Math.Max(2, (int)(EyeExtentHeight * d));
        return new Rect((int)blob.X - (width / 2), (int)blob.Y - (height / 2), width, height) | blob.Bounds;
    }

    /// <summary>Bölgenin sol yarısı ile aynalanmış sağ yarısı arasındaki normalize ilinti (−1…1).</summary>
    internal static double Symmetry(Mat y, Rect r)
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

    /// <summary>Doğrulanmış çift: aday, karşıtlık (küçük = güçlü), göz aralığı ve göz çizgisi.</summary>
    private readonly record struct Pair(FaceCandidate Face, double Contrast, double D, double EyeLine);

    private readonly record struct Blob(Rect Bounds, int Area, double X, double Y, int Label);
}

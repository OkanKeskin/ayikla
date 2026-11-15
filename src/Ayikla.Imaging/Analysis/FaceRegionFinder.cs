using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Kural tabanlı yüz bölgesi bulma (Bölüm 5.4); eğitilmiş model yoktur.
/// <list type="number">
/// <item>YCrCb ten maskesi (<see cref="FaceDetectionOptions"/>), 3×3 açma (gürültü), bileşen için ayrıca 7×7 kapama.</item>
/// <item>Bağlı bileşen filtreleri: alan, genişlik, yükseklik / genişlik oranı, elips doluluğu, ten Cr ortancası.</item>
/// <item>Yüz onayı: bileşenin içinde, üst yarıda, yatayda simetrik, benzer büyüklükte iki ten olmayan boşluk (göz).
/// Boşluklar yalnızca açılmış maskeden alınır; kapama kirpik çizgisi gibi ince boşlukları silerdi.</item>
/// </list>
/// <para>
/// Aşama 7.1 (etiketli gerçek çekim): krem kazak, sütun ve şeftali çiçekler geniş ten kutusunun kenarına düşer ve yüzü
/// boyunla birlikte tek dev bileşene bağlar. Maske ikinci kez dar kutuyla (<see cref="NarrowCrMin"/>…) çıkarılır, iki
/// geçişin adayları birleştirilir. Gözlük çerçevesi iki gözün boşluğunu köprüden tek boşluğa bağlarsa, boşluklar köprüde
/// kesilip göz çifti yeniden aranır.
/// </para>
/// <para>
/// Aşama 8 (açık set, bulgu F7): yüz boyun, saç ya da ten renkli arka planla birleştiğinde bileşen şekil filtrelerinden
/// geçemez, kapalı göz tende boşluk bırakmaz. Üçüncü geçiş <see cref="EyePairFaceFinder"/> yüzü göz çiftinden bulur;
/// adayları bileşen geçişlerinin adaylarıyla örtüşmüyorsa eklenir.
/// </para>
/// </summary>
public sealed class FaceRegionFinder(FaceDetectionOptions? options = null) : IFaceRegionFinder
{
    /// <summary>Göz boşluğunun alanı, yüz bileşeni alanının en az bu oranı.</summary>
    public const double MinHoleAreaRatio = 0.001;

    /// <summary>İki göz merkezinin dikey farkı / yüz yüksekliği üst sınırı.</summary>
    public const double MaxEyeVerticalOffset = 0.10;

    /// <summary>İki göz boşluğunun alan oranı (küçük / büyük) alt sınırı.</summary>
    public const double MinEyeAreaSimilarity = 0.4;

    /// <summary>Göz boşluğu genişlik / yükseklik alt sınırı: göz ve kaş yataydır, ahşap damarı gibi dikey çizgiler elenir.</summary>
    public const double MinHoleAspect = 0.8;

    /// <summary>
    /// Göz boşluğu genişliği / yüz genişliği alt sınırı. Açık göz ve kapalı gözün kirpik çizgisi yüz genişliğinin
    /// ~%20'sidir; cephedeki vida, pencere gibi küçük noktalar elenir.
    /// </summary>
    public const double MinEyeWidthRatio = 0.08;

    /// <summary>İkinci geçişin dar ten kutusu (ayardaki kutuyla kesişimi kullanılır): insan teninin çekirdeği.</summary>
    public const int NarrowCrMin = 138;

    public const int NarrowCrMax = 168;

    public const int NarrowCbMin = 85;

    public const int NarrowCbMax = 122;

    /// <summary>
    /// Parlak ışıkta (bileşenin Y ortancası en az bu) ten doygunluğunu yitirir: Cr alt sınırı
    /// <see cref="BrightSkinCrAllowance"/> kadar gevşer. Açık ten, parlak ışık ≈ Cr 139; krem kazak 130–132 yine elenir.
    /// </summary>
    public const int BrightSkinY = 200;

    public const int BrightSkinCrAllowance = 3;

    /// <summary>İki geçişte aynı yüz: kesişim / birleşim bundan büyükse büyük olan kalır.</summary>
    public const double DuplicateIoU = 0.3;

    private readonly FaceDetectionOptions _options = options ?? new FaceDetectionOptions();

    public IReadOnlyList<FaceCandidate> Find(Mat bgr)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        if (bgr.Empty())
        {
            return [];
        }

        using var ycrcb = new Mat();
        Cv2.CvtColor(bgr, ycrcb, ColorConversionCodes.BGR2YCrCb);

        var wide = (_options.CrMin, _options.CrMax, _options.CbMin, _options.CbMax);
        var narrow = (
            CrMin: Math.Max(_options.CrMin, NarrowCrMin),
            CrMax: Math.Min(_options.CrMax, NarrowCrMax),
            CbMin: Math.Max(_options.CbMin, NarrowCbMin),
            CbMax: Math.Min(_options.CbMax, NarrowCbMax));

        var (opened, closed) = SkinMasks(ycrcb, _options.YMin, wide);
        using (opened)
        using (closed)
        {
            var faces = FindIn(bgr, ycrcb, opened, closed);
            if (narrow != wide && narrow.CrMin <= narrow.CrMax && narrow.CbMin <= narrow.CbMax)
            {
                var (narrowOpened, narrowClosed) = SkinMasks(ycrcb, _options.YMin, narrow);
                using (narrowOpened)
                using (narrowClosed)
                {
                    faces.AddRange(FindIn(bgr, ycrcb, narrowOpened, narrowClosed));
                }
            }

            var found = Distinct(faces);

            // Göz çifti önce geçiş (Aşama 8): bileşen geçişlerinin bulamadığı yüzler eklenir, aynı yüz iki kez sayılmaz.
            // Merkezi bulunmuş bir yüzün içinde kalan aday o yüzün parçasıdır (burun delikleri, desen). Geniş kutunun
            // maskeleri paylaşılır.
            foreach (var face in new EyePairFaceFinder(_options).FindIn(ycrcb, opened, closed))
            {
                var center = new Point(face.Bounds.X + (face.Bounds.Width / 2), face.Bounds.Y + (face.Bounds.Height / 2));
                if (!found.Any(f => IoU(f.Bounds, face.Bounds) > DuplicateIoU || f.Bounds.Contains(center)))
                {
                    found.Add(face);
                }
            }

            return found;
        }
    }

    /// <summary>Örtüşen adaylardan büyüğü kalır (iki geçiş aynı yüzü bulur).</summary>
    private static List<FaceCandidate> Distinct(List<FaceCandidate> faces)
    {
        var kept = new List<FaceCandidate>(faces.Count);
        foreach (var face in faces.OrderByDescending(f => f.Bounds.Width * f.Bounds.Height))
        {
            if (!kept.Any(k => IoU(k.Bounds, face.Bounds) > DuplicateIoU))
            {
                kept.Add(face);
            }
        }

        return kept;
    }

    internal static double IoU(Rect a, Rect b)
    {
        var inter = a & b;
        var i = (double)inter.Width * inter.Height;
        return i / ((a.Width * a.Height) + (b.Width * b.Height) - i);
    }

    /// <summary>Ten maskesi: 3×3 açılmış (gürültü) ve onun 7×7 kapanmışı (bileşen). Çağıran ikisini de serbest bırakır.</summary>
    internal static (Mat Opened, Mat Closed) SkinMasks(Mat ycrcb, int yMin, (int CrMin, int CrMax, int CbMin, int CbMax) box)
    {
        using var skin = new Mat();
        Cv2.InRange(ycrcb, new Scalar(yMin, box.CrMin, box.CbMin), new Scalar(255, box.CrMax, box.CbMax), skin);

        using var small = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(3, 3));
        using var large = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(7, 7));
        var opened = new Mat();
        Cv2.MorphologyEx(skin, opened, MorphTypes.Open, small);
        var closed = new Mat();
        Cv2.MorphologyEx(opened, closed, MorphTypes.Close, large);
        return (opened, closed);
    }

    private List<FaceCandidate> FindIn(Mat bgr, Mat ycrcb, Mat opened, Mat closed)
    {
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(closed, labels, stats, centroids);

        var minArea = _options.MinAreaRatio * bgr.Width * bgr.Height;
        var faces = new List<FaceCandidate>();
        for (var label = 1; label < count; label++)
        {
            var rect = new Rect(
                stats.At<int>(label, (int)ConnectedComponentsTypes.Left),
                stats.At<int>(label, (int)ConnectedComponentsTypes.Top),
                stats.At<int>(label, (int)ConnectedComponentsTypes.Width),
                stats.At<int>(label, (int)ConnectedComponentsTypes.Height));
            var area = stats.At<int>(label, (int)ConnectedComponentsTypes.Area);
            if (area <= minArea || rect.Width < 4 || rect.Height < 4 || rect.Width > _options.MaxWidthRatio * bgr.Width)
            {
                continue;
            }

            // Yan kenara dayanan bileşen kadrajın dışına taşan arka plandır (Aşama 7.1: kenardaki kuru çiçek dekoru).
            // Üst kenar serbest: yakın planda saç kadrajdan taşar. Alt kenar yalnız bileşen karenin üst yarısında
            // başlıyorsa serbest (yakın planda boyun); alt yarıda başlayıp alt kenardan taşan "yüz"ün gözleri karenin en
            // alt çeyreğindedir: köşedeki dekor (Aşama 7.2, JPEG q60 sonrası çiçek dekoru).
            if (rect.Left <= 0 || rect.Right >= bgr.Width || (rect.Bottom >= bgr.Height && rect.Top >= bgr.Height / 2))
            {
                continue;
            }

            var aspect = rect.Height / (double)rect.Width;
            if (aspect < _options.MinAspect || aspect > _options.MaxAspect)
            {
                continue;
            }

            var fill = area / (Math.PI / 4 * rect.Width * rect.Height);
            if (fill < _options.MinFill)
            {
                continue;
            }

            var (medianY, medianCr) = SkinMedians(labels, ycrcb, label, rect);
            var crFloor = _options.CrMin + _options.SkinCrMedianMargin - (medianY >= BrightSkinY ? BrightSkinCrAllowance : 0);
            if (medianCr < crFloor)
            {
                continue; // dekor: ten kutusunun kenarında, insan teninden az kırmızı
            }

            if (FindEyes(labels, opened, label, rect, area) is { } eyes)
            {
                faces.Add(new FaceCandidate(rect, eyes.Left, eyes.Right, fill));
            }
        }

        return faces;
    }

    /// <summary>Bileşen piksellerinin Y ve Cr (YCrCb) ortancaları.</summary>
    private static (int Y, int Cr) SkinMedians(Mat labels, Mat ycrcb, int label, Rect rect)
    {
        using var labelRoi = new Mat(labels, rect);
        using var mask = new Mat();
        Cv2.InRange(labelRoi, new Scalar(label), new Scalar(label), mask);
        using var colorRoi = new Mat(ycrcb, rect);
        var total = Cv2.CountNonZero(mask);
        return (Median(colorRoi, mask, 0, total), Median(colorRoi, mask, 1, total));
    }

    /// <summary>Maskeli piksellerin bir kanaldaki ortancası (<paramref name="total"/> = maskedeki piksel sayısı).</summary>
    internal static int Median(Mat image, Mat mask, int channel, int total)
    {
        using var hist = new Mat();
        Cv2.CalcHist([image], [channel], mask, hist, 1, [256], [new Rangef(0, 256)]);
        var seen = 0f;
        for (var value = 0; value < 256; value++)
        {
            seen += hist.At<float>(value);
            if (seen * 2 >= total)
            {
                return value;
            }
        }

        return 255;
    }

    /// <summary>Göz çifti; bulunamazsa gözlük köprüsü kesilmiş boşluklarda yeniden aranır.</summary>
    private (Rect Left, Rect Right)? FindEyes(Mat labels, Mat opened, int label, Rect face, int faceArea) =>
        FindEyes(labels, opened, label, face, faceArea, cutBridge: false)
        ?? FindEyes(labels, opened, label, face, faceArea, cutBridge: true);

    private (Rect Left, Rect Right)? FindEyes(Mat labels, Mat opened, int label, Rect face, int faceArea, bool cutBridge)
    {
        using var holes = EnclosedNonSkin(labels, opened, label, face);

        // İris ten aralığına düşerse göz akı iki parçaya bölünür; yüz genişliğinin 1/10'u kadar yatay kapama aynı gözün
        // parçalarını birleştirir (iki göz arası ve kaş–göz arası bundan geniştir).
        using (var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, face.Width / 10), 1)))
        {
            Cv2.MorphologyEx(holes, holes, MorphTypes.Close, bridge);
        }

        if (cutBridge && !CutGlassesBridge(holes))
        {
            return null; // kesilecek köprü yok: sonuç ilk aramayla aynı olurdu
        }

        using var holeLabels = new Mat();
        using var holeStats = new Mat();
        using var holeCentroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(holes, holeLabels, holeStats, holeCentroids);

        var candidates = new List<Hole>();
        for (var i = 1; i < count; i++)
        {
            var r = new Rect(
                holeStats.At<int>(i, (int)ConnectedComponentsTypes.Left),
                holeStats.At<int>(i, (int)ConnectedComponentsTypes.Top),
                holeStats.At<int>(i, (int)ConnectedComponentsTypes.Width),
                holeStats.At<int>(i, (int)ConnectedComponentsTypes.Height));
            var area = holeStats.At<int>(i, (int)ConnectedComponentsTypes.Area);
            var cx = holeCentroids.At<double>(i, 0);
            var cy = holeCentroids.At<double>(i, 1);

            var touchesBorder = r.Left <= 1 || r.Top <= 1 || r.Right >= face.Width - 1 || r.Bottom >= face.Height - 1;
            if (touchesBorder
                || area < MinHoleAreaRatio * faceArea
                || r.Width < MinEyeWidthRatio * face.Width
                || r.Width < MinHoleAspect * r.Height
                || cy >= face.Height / 2.0)
            {
                continue;
            }

            candidates.Add(new Hole(new Rect(r.X + face.X, r.Y + face.Y, r.Width, r.Height), area, cx, cy));
        }

        (Hole Left, Hole Right)? best = null;
        foreach (var a in candidates)
        {
            foreach (var b in candidates)
            {
                if (a.X >= face.Width / 2.0 || b.X <= face.Width / 2.0)
                {
                    continue; // a solda, b sağda olmalı
                }

                var gap = (b.X - a.X) / face.Width;
                var similarity = Math.Min(a.Area, b.Area) / (double)Math.Max(a.Area, b.Area);
                if (Math.Abs(a.Y - b.Y) > MaxEyeVerticalOffset * face.Height
                    || gap < _options.MinEyeGap || gap > _options.MaxEyeGap
                    || similarity < MinEyeAreaSimilarity)
                {
                    continue;
                }

                // Gözler kaşların altındadır: geçerli çiftlerden en alttaki, eşitlikte büyük olan.
                if (best is not { } current || Better((a, b), current))
                {
                    best = (a, b);
                }
            }
        }

        return best is { } pair ? (pair.Left.Bounds, pair.Right.Bounds) : null;
    }

    /// <summary>
    /// Gözlük köprüsü: yüzün üst %60'ında, orta %30–70 sütunlarından boşluk pikseli en az olanı (çerçeve köprüsü ince,
    /// camlar dolu) 3 px genişliğinde keser. Boşluklar zaten ayrıksa (en az sütun boş) kesmez ve false döner.
    /// </summary>
    private static bool CutGlassesBridge(Mat holes)
    {
        var width = holes.Width;
        var height = (int)(holes.Height * 0.6);
        if (width < 20 || height < 1)
        {
            return false;
        }

        using var upper = new Mat(holes, new Rect(0, 0, width, height));
        using var columns = new Mat();
        Cv2.Reduce(upper, columns, ReduceDimension.Row, ReduceTypes.Sum, MatType.CV_32S);

        var best = -1;
        var least = int.MaxValue;
        for (var x = (int)(width * 0.3); x <= (int)(width * 0.7); x++)
        {
            var value = columns.At<int>(0, x);
            if (value < least)
            {
                least = value;
                best = x;
            }
        }

        if (best < 0 || least == 0)
        {
            return false;
        }

        Cv2.Rectangle(holes, new Rect(best - 1, 0, 3, height), Scalar.All(0), -1);
        return true;
    }

    private static bool Better((Hole Left, Hole Right) candidate, (Hole Left, Hole Right) current)
    {
        var y = (candidate.Left.Y + candidate.Right.Y) / 2;
        var currentY = (current.Left.Y + current.Right.Y) / 2;
        if (Math.Abs(y - currentY) > 1)
        {
            return y > currentY;
        }

        return candidate.Left.Area + candidate.Right.Area > current.Left.Area + current.Right.Area;
    }

    /// <summary>
    /// Yüz bileşeninin içinde kalan (dışarıyla bağlantısı olmayan) bölge doldurulur; o bölgede açılmış maskeye göre ten
    /// olmayan pikseller boşluk sayılır. Dönen maske yüz sınır kutusu boyutundadır.
    /// </summary>
    private static Mat EnclosedNonSkin(Mat labels, Mat opened, int label, Rect face)
    {
        using var labelRoi = new Mat(labels, face);
        using var component = new Mat();
        Cv2.InRange(labelRoi, new Scalar(label), new Scalar(label), component);

        // Kenarı bir piksel genişletilmiş tersten dış bölge silinir; kalan beyaz = kapalı iç boşluklar.
        using var padded = new Mat(face.Height + 2, face.Width + 2, MatType.CV_8UC1, Scalar.All(0));
        using (var inner = new Mat(padded, new Rect(1, 1, face.Width, face.Height)))
        {
            component.CopyTo(inner);
        }

        Cv2.BitwiseNot(padded, padded);
        Cv2.FloodFill(padded, new Point(0, 0), Scalar.All(0));

        using var filled = new Mat();
        using (var enclosed = new Mat(padded, new Rect(1, 1, face.Width, face.Height)))
        {
            Cv2.BitwiseOr(component, enclosed, filled);
        }

        using var openedRoi = new Mat(opened, face);
        using var nonSkin = new Mat();
        Cv2.BitwiseNot(openedRoi, nonSkin);
        var holes = new Mat();
        Cv2.BitwiseAnd(filled, nonSkin, holes);
        return holes;
    }

    private readonly record struct Hole(Rect Bounds, int Area, double X, double Y);
}

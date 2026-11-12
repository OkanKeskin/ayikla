using Ayikla.Core.Analysis;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Kural tabanlı yüz bölgesi bulma (Bölüm 5.4); eğitilmiş model yoktur.
/// <list type="number">
/// <item>YCrCb ten maskesi (<see cref="FaceDetectionOptions"/>), 3×3 açma (gürültü), bileşen için ayrıca 7×7 kapama.</item>
/// <item>Bağlı bileşen filtreleri: alan, yükseklik / genişlik oranı, elips doluluğu.</item>
/// <item>Yüz onayı: bileşenin içinde, üst yarıda, yatayda simetrik, benzer büyüklükte iki ten olmayan boşluk (göz).
/// Boşluklar yalnızca açılmış maskeden alınır; kapama kirpik çizgisi gibi ince boşlukları silerdi.</item>
/// </list>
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
        using var skin = new Mat();
        Cv2.InRange(ycrcb, new Scalar(_options.YMin, _options.CrMin, _options.CbMin), new Scalar(255, _options.CrMax, _options.CbMax), skin);

        using var small = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(3, 3));
        using var large = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(7, 7));
        using var opened = new Mat();
        Cv2.MorphologyEx(skin, opened, MorphTypes.Open, small);
        using var closed = new Mat();
        Cv2.MorphologyEx(opened, closed, MorphTypes.Close, large);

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
            if (area <= minArea || rect.Width < 4 || rect.Height < 4)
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

            if (FindEyes(labels, opened, label, rect, area) is { } eyes)
            {
                faces.Add(new FaceCandidate(rect, eyes.Left, eyes.Right, fill));
            }
        }

        return faces;
    }

    private (Rect Left, Rect Right)? FindEyes(Mat labels, Mat opened, int label, Rect face, int faceArea)
    {
        using var holes = EnclosedNonSkin(labels, opened, label, face);

        // İris ten aralığına düşerse göz akı iki parçaya bölünür; yüz genişliğinin 1/10'u kadar yatay kapama aynı gözün
        // parçalarını birleştirir (iki göz arası ve kaş–göz arası bundan geniştir).
        using (var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, face.Width / 10), 1)))
        {
            Cv2.MorphologyEx(holes, holes, MorphTypes.Close, bridge);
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

using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Eğik ufuk (Aşama 32; Bölüm 12 "Hough doğruları ile"): analiz karesinin grisinde Canny kenarları ve olasılıksal Hough
/// doğruları. Yataydan en çok <see cref="MaxAngle"/>° sapan parçalar aynı doğru üzerindeyse birleştirilir. Ufuk sayılan doğru:
/// <list type="bullet">
/// <item>kareyi baştan başa geçer (parçaların kapsadığı genişlik ≥ <see cref="MinCoverage"/>);</item>
/// <item>iki bölgeyi ayırır: hemen üstündeki ve altındaki şeritlerin ortalama tonu en az <see cref="MinContrast"/> farklı ve
/// fark doğru boyunca tutarlı (≥ <see cref="MinConsistency"/>). Pist / yol çizgisi, koltuk sırası, masa kenarı gibi
/// iki yanı aynı zemin olan perspektif çizgileri elenir.</item>
/// </list>
/// Birden çok ufuk adayında en üstteki seçilir (deniz ufku, altındaki eğik kıyı çizgisinden önce gelir); üstünde kareyi
/// kısmen geçen ve açısı farklı bir çizgi varsa ufuk belirsizdir.
/// Klasik görüntü işleme; model yok.
/// </summary>
public sealed class HorizonAnalyzer
{
    public const double MaxAngle = 12;

    /// <summary>Doğrunun parçalarının kapsadığı genişlik, kare genişliğine oranla.</summary>
    public const double MinCoverage = 0.8;

    /// <summary>Doğrunun üstündeki ve altındaki şeritlerin ortalama gri tonu farkı (0–255).</summary>
    public const double MinContrast = 20;

    /// <summary>Doğru boyunca örneklerin bu oranında fark aynı yönde olmalı.</summary>
    public const double MinConsistency = 0.8;

    /// <summary>Ufkun üstünde belirsizlik yaratan çizginin en kısa kapsaması.</summary>
    public const double MinPartialCoverage = 0.35;

    /// <summary>Üstteki çizgi ufuktan bu kadar farklı açıdaysa ufuk belirsiz (derece).</summary>
    public const double ConflictAngle = 1.5;

    /// <summary>Kenar pikselinin yataya / düşeye yakın sayılması için gradyan yönü toleransı (derece).</summary>
    private const double EdgeSlack = 15;

    /// <summary>Dik çizgilerin kanıt sayılması için toplam uzunluğu (kare yüksekliğine oranla).</summary>
    private const double MinUprightFraction = 0.5;

    /// <summary>Parçaların aynı doğruda sayılması için iki kenardaki (x = 0 ve x = genişlik) en büyük düşey fark (px).</summary>
    private const double MergeTolerance = 8;

    /// <summary>
    /// Şeritler doğrudan bu kadar uzakta başlar ve bu kadar kalındır (px). Boşluk, kenarın kendisini ve 24 px'ten ince
    /// çizgileri (pist / yol şeridi, kablo, koltuk sırası) dışarıda bırakır: ince çizginin tek kenarı sınır sayılmaz.
    /// </summary>
    private const int BandGap = 12;

    private const int BandHeight = 30;

    private const int SampleStep = 8;

    /// <summary>En çok bu kadar uzun parçaya bakılır.</summary>
    private const int MaxSegments = 300;

    /// <param name="gray">8 bit gri analiz karesi (uzun kenar 1024, yönü düzeltilmiş).</param>
    /// <returns>
    /// Ufkun açısı (derece; görüntü koordinatında y aşağı, pozitif = sağa doğru alçalıyor); ufuk bulunmazsa null.
    /// </returns>
    public double? Measure(Mat gray)
    {
        ArgumentNullException.ThrowIfNull(gray);
        var width = gray.Width;
        if (width < 64 || gray.Height < 64)
        {
            return null;
        }

        using var blurred = new Mat();
        Cv2.GaussianBlur(gray, blurred, new Size(5, 5), 0);
        using var edges = new Mat();
        Cv2.Canny(blurred, edges, 50, 150);

        // Hough'a yalnız yataya yakın kenar pikselleri girer (gradyan düşeye yakın): yaprak, kalabalık, çakıl gibi dokulu
        // karelerde kenarların çoğu elenir, süre kenar yoğunluğuyla patlamaz (Aşama 32 incelemesi).
        using var gx = new Mat();
        using var gy = new Mat();
        Cv2.Sobel(blurred, gx, MatType.CV_32F, 1, 0);
        Cv2.Sobel(blurred, gy, MatType.CV_32F, 0, 1);
        using var magnitude = new Mat();
        using var direction = new Mat();
        Cv2.CartToPolar(gx, gy, magnitude, direction, angleInDegrees: true);
        using var horizontalEdges = Oriented(edges, direction, [(90 - EdgeSlack, 90 + EdgeSlack), (270 - EdgeSlack, 270 + EdgeSlack)]);

        var segments = Cv2.HoughLinesP(horizontalEdges, 1, Math.PI / 180, 60, width * 0.15, width * 0.03)
            .Select(s => s.P1.X <= s.P2.X ? s : new LineSegmentPoint(s.P2, s.P1))
            .Where(s => s.P2.X > s.P1.X && Math.Abs(Math.Atan2(s.P2.Y - s.P1.Y, s.P2.X - s.P1.X) * 180 / Math.PI) <= MaxAngle)
            .OrderByDescending(s => s.Length())
            .Take(MaxSegments)
            .ToList();

        var lines = new List<Line>();
        foreach (var segment in segments)
        {
            var (left, right) = Ends(segment, width);
            var line = lines.FirstOrDefault(l => Math.Abs(l.Left - left) <= MergeTolerance && Math.Abs(l.Right - right) <= MergeTolerance);
            if (line is null)
            {
                lines.Add(new Line(left, right, segment));
            }
            else
            {
                line.Segments.Add(segment);
            }
        }

        double Middle((double Intercept, double Slope) f) => f.Intercept + (f.Slope * width / 2.0);
        double Degrees((double Intercept, double Slope) f) => Math.Atan(f.Slope) * 180 / Math.PI;

        var boundaries = lines
            .Where(l => l.Coverage(width) >= MinCoverage)
            .Select(l => l.Fit())
            .Where(f => IsBoundary(blurred, f.Intercept, f.Slope))
            .OrderBy(Middle)
            .ToList();
        if (boundaries.Count == 0)
        {
            return null;
        }

        var h = boundaries[0];

        // Perspektifte birbirine yaklaşan sınırlar (tavan / duvar ve duvar / zemin kenarı ters yönlere eğik): kamera düz
        // olabilir, ufuk belirsiz.
        if (boundaries.Skip(1).Any(f => Math.Sign(Degrees(f)) == -Math.Sign(Degrees(h)) && Math.Abs(Degrees(f) - Degrees(h)) > ConflictAngle))
        {
            return null;
        }

        // Üstünde kareyi kısmen geçen, açısı farklı uzun bir çizgi varsa (dağın arkasında kalan düz deniz ufku) bulunan
        // çizgi ufuk olmayabilir (kıyı çizgisi): belirsiz, not verilmez.
        var conflicting = lines
            .Where(l => l.Coverage(width) >= MinPartialCoverage)
            .Select(l => l.Fit())
            .Any(f => Middle(f) < Middle(h) - MergeTolerance && Math.Abs(Degrees(f) - Degrees(h)) > ConflictAngle);
        if (conflicting)
        {
            return null;
        }

        // Kamera dönmüşse dik çizgiler (kapı kasası, direk, duvar köşesi) de aynı açıyla döner; perspektif ise yatay bir
        // kenarı eğik gösterip dikleri dik bırakır. Yeterince dik çizgi varsa ve ufukla uyuşmuyorsa not verilmez.
        var upright = UprightTilt(edges, direction, gray.Height);
        return upright is { } u && Math.Abs(u - Degrees(h)) > ConflictAngle ? null : Degrees(h);
    }

    /// <summary>Kenar maskesinin, gradyan yönü (derece, 0–360) verilen aralıklardan birinde olan pikselleri.</summary>
    private static Mat Oriented(Mat edges, Mat direction, (double From, double To)[] ranges)
    {
        using var mask = new Mat(edges.Size(), MatType.CV_8UC1, Scalar.All(0));
        using var part = new Mat();
        foreach (var (from, to) in ranges)
        {
            Cv2.InRange(direction, new Scalar(Math.Max(from, 0)), new Scalar(Math.Min(to, 360)), part);
            Cv2.BitwiseOr(mask, part, mask);
        }

        var result = new Mat(edges.Size(), MatType.CV_8UC1, Scalar.All(0));
        edges.CopyTo(result, mask);
        return result;
    }

    /// <summary>
    /// Dike yakın uzun çizgilerin uzunluk ağırlıklı ortanca eğimi (derece; ufukla aynı işaret: pozitif = saat yönünde
    /// dönmüş). Toplam uzunluk kare yüksekliğinin yarısından azsa kanıt yok: null.
    /// </summary>
    private static double? UprightTilt(Mat edges, Mat direction, int height)
    {
        using var vertical = Oriented(edges, direction, [(0, EdgeSlack), (180 - EdgeSlack, 180 + EdgeSlack), (360 - EdgeSlack, 360)]);
        var tilts = Cv2.HoughLinesP(vertical, 1, Math.PI / 180, 60, height * 0.2, height * 0.03)
            .Select(s => s.P1.Y <= s.P2.Y ? s : new LineSegmentPoint(s.P2, s.P1))
            .Where(s => s.P2.Y > s.P1.Y)
            .Select(s => (Tilt: Math.Atan2(-(s.P2.X - s.P1.X), s.P2.Y - s.P1.Y) * 180 / Math.PI, Length: s.Length()))
            .Where(t => Math.Abs(t.Tilt) <= MaxAngle)
            .OrderBy(t => t.Tilt)
            .ToList();
        var total = tilts.Sum(t => t.Length);
        if (total < height * MinUprightFraction)
        {
            return null;
        }

        var half = total / 2;
        foreach (var (tilt, length) in tilts)
        {
            half -= length;
            if (half <= 0)
            {
                return tilt;
            }
        }

        return tilts[^1].Tilt;
    }

    /// <summary>Parçanın uzantısının x = 0 ve x = genişlik noktalarındaki y'si.</summary>
    private static (double Left, double Right) Ends(LineSegmentPoint s, int width)
    {
        var slope = (s.P2.Y - s.P1.Y) / (double)(s.P2.X - s.P1.X);
        var left = s.P1.Y - (slope * s.P1.X);
        return (left, left + (slope * width));
    }

    /// <summary>Doğrunun hemen üstü ve altı farklı tonda mı, fark doğru boyunca tutarlı mı?</summary>
    private static bool IsBoundary(Mat gray, double intercept, double slope)
    {
        var height = gray.Rows;
        var width = gray.Cols;
        double above = 0, below = 0;
        var signs = new List<int>();
        for (var x = 0; x + SampleStep <= width; x += SampleStep)
        {
            var y = (int)Math.Round(intercept + (slope * (x + (SampleStep / 2.0))));
            var top = y - BandGap - BandHeight;
            var bottom = y + BandGap + BandHeight;
            if (top < 0 || bottom > height)
            {
                continue;
            }

            using var upper = new Mat(gray, new Rect(x, top, SampleStep, BandHeight));
            using var lower = new Mat(gray, new Rect(x, y + BandGap, SampleStep, BandHeight));
            var a = Cv2.Mean(upper).Val0;
            var b = Cv2.Mean(lower).Val0;
            above += a;
            below += b;
            signs.Add(Math.Sign(a - b));
        }

        if (signs.Count < (width / SampleStep) / 2)
        {
            return false; // doğru çoğunlukla kare dışında
        }

        var contrast = (above - below) / signs.Count;
        var direction = Math.Sign(contrast);
        return Math.Abs(contrast) >= MinContrast && signs.Count(s => s == direction) >= signs.Count * MinConsistency;
    }

    private sealed class Line(double left, double right, LineSegmentPoint first)
    {
        public double Left { get; } = left;

        public double Right { get; } = right;

        public List<LineSegmentPoint> Segments { get; } = [first];

        /// <summary>Parçaların x aralıklarının birleşiminin genişliğe oranı.</summary>
        public double Coverage(int width)
        {
            var covered = 0;
            var end = int.MinValue;
            foreach (var s in Segments.OrderBy(s => s.P1.X))
            {
                var start = Math.Max(s.P1.X, end);
                if (s.P2.X > start)
                {
                    covered += s.P2.X - start;
                }

                end = Math.Max(end, s.P2.X);
            }

            return covered / (double)width;
        }

        /// <summary>Parça uçlarından uzunluk ağırlıklı en küçük kareler: y = Intercept + Slope · x.</summary>
        public (double Intercept, double Slope) Fit()
        {
            double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
            foreach (var s in Segments)
            {
                var w = s.Length();
                foreach (var p in new[] { s.P1, s.P2 })
                {
                    sw += w;
                    sx += w * p.X;
                    sy += w * p.Y;
                    sxx += w * p.X * p.X;
                    sxy += w * p.X * p.Y;
                }
            }

            var slope = ((sw * sxy) - (sx * sy)) / ((sw * sxx) - (sx * sx));
            return ((sy - (slope * sx)) / sw, slope);
        }
    }
}

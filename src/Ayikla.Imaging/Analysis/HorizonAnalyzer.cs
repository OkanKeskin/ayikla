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
        var segments = Cv2.HoughLinesP(edges, 1, Math.PI / 360, 60, width * 0.15, width * 0.03)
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

        var horizon = lines
            .Where(l => l.Coverage(width) >= MinCoverage)
            .Select(l => l.Fit())
            .Where(f => IsBoundary(blurred, f.Intercept, f.Slope))
            .OrderBy(Middle)
            .Select(f => ((double Intercept, double Slope)?)f)
            .FirstOrDefault();
        if (horizon is not { } h)
        {
            return null;
        }

        // Üstünde kareyi kısmen geçen, açısı farklı uzun bir çizgi varsa (dağın arkasında kalan düz deniz ufku) bulunan
        // çizgi ufuk olmayabilir (kıyı çizgisi): belirsiz, not verilmez.
        var conflicting = lines
            .Where(l => l.Coverage(width) >= MinPartialCoverage)
            .Select(l => l.Fit())
            .Any(f => Middle(f) < Middle(h) - MergeTolerance && Math.Abs(Degrees(f) - Degrees(h)) > ConflictAngle);
        return conflicting ? null : Degrees(h);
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

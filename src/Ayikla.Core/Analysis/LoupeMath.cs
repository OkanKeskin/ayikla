using Ayikla.Core.Localization;
namespace Ayikla.Core.Analysis;

/// <summary>Büyük önizleme (Bölüm 9.3) hesapları: %100 odak noktası, odak haritası rengi, histogram eğrisi.</summary>
public static class LoupeMath
{
    /// <summary>Isı haritası katmanının opaklığı: %45.</summary>
    public const byte HeatAlpha = 115;

    /// <summary>
    /// %100 yakınlaştırmada ortalanacak nokta (0–1, kare boyutuna göre), öncelik sırasıyla: <paramref name="prefer"/>'a
    /// uyan yüz (Aşama 15: önemli kişi), kameranın kesin odak noktası (Aşama 23), en büyük yüzün merkezi, kameranın
    /// ızgaradan tahmin edilen odak noktası, en keskin ızgara hücresinin merkezi (odak kontrolü için).
    /// </summary>
    public static (double X, double Y) FocusPoint(FrameAnalysis frame, Func<FaceAnalysis, bool>? prefer = null)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var hasFaces = frame.Faces.Count > 0 && frame.Width > 0 && frame.Height > 0;
        var preferred = hasFaces && prefer is not null ? frame.Faces.Where(prefer).ToList() : [];
        if (preferred.Count > 0)
        {
            return Center(frame, preferred);
        }

        if (frame.Focus is { Approximate: false } exact)
        {
            return (exact.X, exact.Y);
        }

        if (hasFaces)
        {
            return Center(frame, frame.Faces);
        }

        if (frame.Focus is { } approximate)
        {
            return (approximate.X, approximate.Y);
        }

        var cells = frame.Sharpness.CellScores;
        var grid = frame.Sharpness.GridSize;
        if (cells.Count == 0 || grid <= 0)
        {
            return (0.5, 0.5);
        }

        var best = 0;
        for (var i = 1; i < cells.Count; i++)
        {
            if (cells[i] > cells[best])
            {
                best = i;
            }
        }

        return (((best % grid) + 0.5) / grid, ((best / grid) + 0.5) / grid);
    }

    /// <summary>Yakın planda gösterilecek en çok yüz sayısı.</summary>
    public const int MaxCloseupFaces = 4;

    /// <summary>Yüz kırpıntısının kenarı, yüz kutusunun uzun kenarına oranla (saç, çene, kulak girsin).</summary>
    public const double CloseupFaceMargin = 1.4;

    /// <summary>Gösterilen önizlemede bundan küçük kırpıntı ayrıntı vermez: yakın plana girmez.</summary>
    public const int MinCloseupPixels = 48;

    /// <summary>
    /// Büyük önizlemenin yakın plan şeridi (Aşama 23): önce kameranın odak penceresi (analizde ölçülenin aynısı), sonra
    /// önemli kişinin, ardından en büyük yüzler. Koordinatlar gösterilen önizlemenin pikselinde (analiz karesiyle aynı yönde),
    /// kare ve görüntü içinde.
    /// </summary>
    public static IReadOnlyList<LoupeCloseup> Closeups(
        FrameAnalysis frame, int imageWidth, int imageHeight, Func<FaceAnalysis, bool>? prefer = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var result = new List<LoupeCloseup>();
        if (imageWidth <= 0 || imageHeight <= 0)
        {
            return result;
        }

        LoupeCloseup Square(string label, double centerX, double centerY, double side)
        {
            var size = (int)Math.Round(Math.Min(side, Math.Min(imageWidth, imageHeight)));
            var x = (int)Math.Round(Math.Clamp(centerX - (size / 2.0), 0, imageWidth - size));
            var y = (int)Math.Round(Math.Clamp(centerY - (size / 2.0), 0, imageHeight - size));
            return new LoupeCloseup(label, x, y, size);
        }

        if (frame.Focus is { } focus)
        {
            result.Add(Square(
                focus.Approximate ? L.T("Kamera odağı (yaklaşık)", "Camera focus (approximate)") : L.T("Kamera odağı", "Camera focus"),
                focus.X * imageWidth,
                focus.Y * imageHeight,
                focus.Size * Math.Max(imageWidth, imageHeight)));
        }

        if (frame.Width <= 0 || frame.Height <= 0)
        {
            return result;
        }

        var scale = imageWidth / (double)frame.Width;
        var faces = frame.Faces
            .OrderByDescending(f => prefer?.Invoke(f) == true)
            .ThenByDescending(f => (long)f.Bounds.Width * f.Bounds.Height)
            .Select(f => (Face: f, Side: Math.Max(f.Bounds.Width, f.Bounds.Height) * CloseupFaceMargin * scale))
            .Where(f => f.Side >= MinCloseupPixels)
            .Take(MaxCloseupFaces)
            .ToList();
        for (var i = 0; i < faces.Count; i++)
        {
            var b = faces[i].Face.Bounds;
            result.Add(Square(L.T($"Yüz {i + 1}", $"Face {i + 1}"), (b.X + (b.Width / 2.0)) * scale, (b.Y + (b.Height / 2.0)) * scale, faces[i].Side));
        }

        return result;
    }

    private static (double X, double Y) Center(FrameAnalysis frame, IReadOnlyList<FaceAnalysis> faces)
    {
        var face = faces.MaxBy(f => (long)f.Bounds.Width * f.Bounds.Height)!.Bounds;
        return (
            Math.Clamp((face.X + (face.Width / 2.0)) / frame.Width, 0, 1),
            Math.Clamp((face.Y + (face.Height / 2.0)) / frame.Height, 0, 1));
    }

    /// <summary>
    /// Odak haritası hücre rengi: soğuk mavi (bulanık) → sarı → kırmızı (en keskin). Laplacian varyansı çarpık
    /// dağıldığı için log ölçekte (Bölüm 5.2.7).
    /// </summary>
    public static (byte A, byte R, byte G, byte B) HeatColor(double score, double max)
    {
        var t = max > 0 && score > 0 ? Math.Clamp(Math.Log(1 + score) / Math.Log(1 + max), 0, 1) : 0;

        // 0: mavi (40, 90, 255) · 0,5: sarı (255, 210, 40) · 1: kırmızı (230, 50, 40)
        (double R, double G, double B) from, to;
        double u;
        if (t < 0.5)
        {
            (from, to, u) = ((40, 90, 255), (255, 210, 40), t / 0.5);
        }
        else
        {
            (from, to, u) = ((255, 210, 40), (230, 50, 40), (t - 0.5) / 0.5);
        }

        return (
            HeatAlpha,
            (byte)Math.Round(from.R + ((to.R - from.R) * u)),
            (byte)Math.Round(from.G + ((to.G - from.G) * u)),
            (byte)Math.Round(from.B + ((to.B - from.B) * u)));
    }

    /// <summary>
    /// Histogram eğrisinin noktaları: kutu başına bir nokta, x soldan sağa, y yukarı doğru (en yüksek kutu tepede).
    /// Log ölçek: tek bir dev kutu (ör. patlak gökyüzü) geri kalanı düzleştirmesin.
    /// </summary>
    public static IReadOnlyList<(double X, double Y)> HistogramPoints(IReadOnlyList<int> histogram, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(histogram);
        if (histogram.Count == 0)
        {
            return [];
        }

        var max = Math.Log(1 + histogram.Max());
        var step = histogram.Count > 1 ? width / (histogram.Count - 1) : 0;
        var points = new (double X, double Y)[histogram.Count];
        for (var i = 0; i < histogram.Count; i++)
        {
            var value = max > 0 ? Math.Log(1 + Math.Max(0, histogram[i])) / max : 0;
            points[i] = (i * step, height - (value * height));
        }

        return points;
    }
}

/// <summary>Büyük önizlemenin yakın plan kırpıntısı: gösterilen önizlemenin pikselinde kare alan.</summary>
public sealed record LoupeCloseup(string Label, int X, int Y, int Size);

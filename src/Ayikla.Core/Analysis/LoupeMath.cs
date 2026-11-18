namespace Ayikla.Core.Analysis;

/// <summary>Büyük önizleme (Bölüm 9.3) hesapları: %100 odak noktası, odak haritası rengi, histogram eğrisi.</summary>
public static class LoupeMath
{
    /// <summary>Isı haritası katmanının opaklığı: %45.</summary>
    public const byte HeatAlpha = 115;

    /// <summary>
    /// %100 yakınlaştırmada ortalanacak nokta (0–1, kare boyutuna göre): en büyük yüzün merkezi, yüz yoksa en keskin
    /// ızgara hücresinin merkezi (odak kontrolü için). <paramref name="prefer"/> verilmişse ve ona uyan yüz varsa önce o
    /// yüzler arasından seçilir (Aşama 15: önemli kişi).
    /// </summary>
    public static (double X, double Y) FocusPoint(FrameAnalysis frame, Func<FaceAnalysis, bool>? prefer = null)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (frame.Faces.Count > 0 && frame.Width > 0 && frame.Height > 0)
        {
            var preferred = prefer is null ? [] : frame.Faces.Where(prefer).ToList();
            var faces = preferred.Count > 0 ? preferred : frame.Faces;
            var face = faces.MaxBy(f => (long)f.Bounds.Width * f.Bounds.Height)!.Bounds;
            return (
                Math.Clamp((face.X + (face.Width / 2.0)) / frame.Width, 0, 1),
                Math.Clamp((face.Y + (face.Height / 2.0)) / frame.Height, 0, 1));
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

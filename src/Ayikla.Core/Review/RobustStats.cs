namespace Ayikla.Core.Review;

/// <summary>Medyan / MAD tabanlı robust istatistik (Bölüm 6.2–6.3).</summary>
public static class RobustStats
{
    /// <summary>Normal dağılımda MAD'ı standart sapmaya çeviren katsayı.</summary>
    public const double MadScale = 1.4826;

    /// <summary>Medyan. Diziyi yerinde sıralar; çift sayıda ortadaki ikisinin ortalaması.</summary>
    public static double Median(Span<double> values)
    {
        if (values.IsEmpty)
        {
            throw new ArgumentException("Boş dizinin medyanı yok.", nameof(values));
        }

        values.Sort();
        var middle = values.Length / 2;
        return values.Length % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    /// <summary>Medyan mutlak sapma.</summary>
    public static double Mad(ReadOnlySpan<double> values, double median)
    {
        var deviations = new double[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            deviations[i] = Math.Abs(values[i] - median);
        }

        return Median(deviations);
    }

    /// <summary>
    /// <c>z = (x − medyan) / (1,4826 × MAD)</c>. Ölçek <paramref name="floor"/>'un altına inmez: MAD sıfırsa
    /// (özdeş kareler) sonsuz z yerine anlamlı bir değer üretilir.
    /// </summary>
    public static double ZScore(double x, double median, double mad, double floor) =>
        (x - median) / Math.Max(MadScale * mad, floor);
}

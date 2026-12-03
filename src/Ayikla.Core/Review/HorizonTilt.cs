using System.Globalization;

namespace Ayikla.Core.Review;

/// <summary>
/// Eğik ufuk notu (Aşama 32). Eleme sebebi değildir: kare düzeltilebilir. 1°'den küçük eğim fark edilmez, 10°'den büyüğü
/// büyük olasılıkla bilinçli (eğik kadraj).
/// </summary>
public static class HorizonTilt
{
    public const double MinTilt = 1.0;

    public const double MaxTilt = 10.0;

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static bool IsTilted(double? angle) =>
        angle is { } a && Math.Abs(a) >= MinTilt && Math.Abs(a) <= MaxTilt;

    /// <returns>"Ufuk 2,3° eğik (sağ taraf aşağıda) · düzeltilebilir"; eğik değilse null.</returns>
    public static string? Describe(double? angle) =>
        IsTilted(angle)
            ? $"Ufuk {Math.Abs(angle!.Value).ToString("0.0", Turkish)}° eğik ({(angle.Value > 0 ? "sağ" : "sol")} taraf aşağıda) · düzeltilebilir"
            : null;
}

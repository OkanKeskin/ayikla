namespace Ayikla.Core.Analysis;

/// <summary>Pozlamanın mutlak uç değer sınırları (Bölüm 5.3). Analizör bayrağı, eşik motoru açıklama metnini bunlardan üretir.</summary>
public static class ExposureLimits
{
    /// <summary>Patlak piksel oranı bunu aşarsa aşırı aydınlık.</summary>
    public const double OverexposedClippedRatio = 0.08;

    /// <summary>Karanlık piksel oranı bunu aşarsa aşırı karanlık.</summary>
    public const double UnderexposedDarkRatio = 0.45;

    /// <summary>Ortalama parlaklık bunun altındaysa aşırı karanlık.</summary>
    public const double UnderexposedMeanLuma = 25;
}

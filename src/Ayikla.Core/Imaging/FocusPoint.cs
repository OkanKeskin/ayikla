namespace Ayikla.Core.Imaging;

/// <summary>
/// Kameranın dosyaya yazdığı odak noktası (Aşama 23): saklanan görüntüye göre (yön düzeltmesinden önce) 0–1 koordinatı.
/// Göz / yüz izlemeli AF'de bu nokta kameranın bulduğu göz ya da yüzdür. Uygulama bir model çalıştırmaz, yalnız okur.
/// </summary>
/// <param name="Size">AF alanının uzun kenarı, görüntünün uzun kenarına oranla (0–1); bilinmiyorsa null.</param>
/// <param name="Approximate">Konum kameranın nokta ızgarasından tahmin edildi (Nikon DSLR adlı noktaları): pencere büyük tutulur.</param>
/// <param name="Aspect">
/// Kameranın koordinat alanının en-boy oranı (genişlik / yükseklik, yön öncesi); görüntüyle örtüşmezse (kırpılmış dışa aktarım,
/// APS-C / 1:1 kipi) nokta kullanılmaz. Bilinmiyorsa (Panasonic 0–1 verir) null.
/// </param>
public sealed record FocusPoint(double X, double Y, double? Size = null, bool Approximate = false, double? Aspect = null)
{
    /// <summary>Görüntü içindeyse odak noktası, değilse (bozuk / boş makernote) null.</summary>
    public static FocusPoint? Create(double x, double y, double? size = null, bool approximate = false, double? aspect = null) =>
        x is >= 0 and <= 1 && y is >= 0 and <= 1
            ? new FocusPoint(x, y, size is > 0 and <= 1 ? size : null, approximate, aspect is > 0 and < 100 ? aspect : null)
            : null;

    /// <summary>Yön düzeltilmiş (çözülmüş analiz karesindeki) konum; <c>FrameDecoder</c> ile aynı dönüşümler.</summary>
    public FocusPoint Oriented(ExifOrientation orientation)
    {
        var (x, y) = orientation switch
        {
            ExifOrientation.FlipHorizontal => (1 - X, Y),
            ExifOrientation.Rotate180 => (1 - X, 1 - Y),
            ExifOrientation.FlipVertical => (X, 1 - Y),
            ExifOrientation.Transpose => (Y, X),
            ExifOrientation.Rotate90 => (1 - Y, X),
            ExifOrientation.Transverse => (1 - Y, 1 - X),
            ExifOrientation.Rotate270 => (Y, 1 - X),
            _ => (X, Y),
        };
        return this with { X = x, Y = y };
    }
}

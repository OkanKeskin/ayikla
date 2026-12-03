using System.Globalization;

namespace Ayikla.Core.Imaging;

/// <summary>EXIF özetinden uygulamanın kullandığı alanlar.</summary>
/// <param name="CaptureTime">DateTimeOriginal + SubSecTimeOriginal (kamera saatine göre, saat dilimi yok).</param>
/// <param name="Focus">Kameranın odak noktası (Aşama 23); yalnız analizde kullanılır, meta veri önbelleğine yazılmaz.</param>
/// <param name="CameraSerial">Gövde seri numarası (EXIF BodySerialNumber; Aşama 30); yazmayan kamerada null.</param>
public sealed record PhotoMetadata(
    DateTime? CaptureTime,
    ExifOrientation Orientation,
    string? CameraModel,
    int? Iso,
    double? ExposureSeconds,
    double? FNumber,
    double? FocalLengthMm,
    FocusPoint? Focus = null,
    string? CameraSerial = null)
{
    public static PhotoMetadata Empty { get; } = new(null, ExifOrientation.Normal, null, null, null, null, null);

    /// <summary>Kamera kimliği (Aşama 30): model, seri numarası varsa "model#seri"; model yoksa null.</summary>
    public string? CameraKey => CameraModel is null ? null : CameraSerial is null ? CameraModel : $"{CameraModel}#{CameraSerial}";

    /// <summary>
    /// SubSecTimeOriginal, saniyenin ondalık basamaklarıdır: "83" → 0,83 sn, "806" → 0,806 sn.
    /// Seri çekim gruplaması (Bölüm 5.6) bu hassasiyete ihtiyaç duyar.
    /// </summary>
    public static DateTime? CombineCaptureTime(DateTime? dateTimeOriginal, string? subSecTimeOriginal)
    {
        if (dateTimeOriginal is not { } time)
        {
            return null;
        }

        var digits = subSecTimeOriginal?.Trim();
        if (string.IsNullOrEmpty(digits) || !digits.All(char.IsAsciiDigit))
        {
            return time;
        }

        var fraction = double.Parse("0." + digits, CultureInfo.InvariantCulture);
        return time.AddTicks((long)Math.Round(fraction * TimeSpan.TicksPerSecond));
    }
}

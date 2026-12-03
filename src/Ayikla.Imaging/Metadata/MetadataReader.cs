using System.Globalization;
using Ayikla.Core.Imaging;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Ayikla.Imaging.Metadata;

/// <summary>
/// MetadataExtractor ile EXIF özetini okur. Dosya yalnızca okuma izniyle açılır (SD kart kuralı).
/// NEF, ARW ve DNG'de çekim bilgileri ilk alt IFD'de değil, DateTimeOriginal içeren dizinde bulunur.
/// </summary>
public sealed class MetadataReader : IMetadataReader
{
    private const string ExifDateFormat = "yyyy:MM:dd HH:mm:ss";

    /// <remarks>
    /// RAW okunamıyorsa (bozuk / tanınmayan, <see cref="PhotoMetadata.Empty"/>) aynı adlı eşlik eden görüntünün meta verisi
    /// kullanılır (Aşama 19): önizleme de oradan alındığı için yön ve çekim zamanı ona aittir. Geçici hata (null) için
    /// kullanılmaz, RAW sonra yeniden okunur.
    /// </remarks>
    public PhotoMetadata? Read(string path)
    {
        var metadata = ReadFile(path);
        if (metadata == PhotoMetadata.Empty && Ayikla.Core.Files.SupportedFormats.FindCompanion(path) is { } companion
            && ReadFile(companion) is { } fromCompanion)
        {
            return fromCompanion;
        }

        return metadata;
    }

    private static PhotoMetadata? ReadFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var directories = ImageMetadataReader.ReadMetadata(stream);
            return Extract(directories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // dosya o an okunamadı (kilitli, yok, kart çıkarıldı): geçici
        }
        catch (Exception)
        {
            // Sözleşme: bozuk veya tanınmayan dosya hiçbir zaman taramayı durdurmaz.
            // MetadataExtractor bozuk veride çok çeşitli istisna türleri fırlatabiliyor.
            return PhotoMetadata.Empty;
        }
    }

    private static PhotoMetadata Extract(IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        ExifDirectoryBase? shot =
            directories.OfType<ExifSubIfdDirectory>().FirstOrDefault(d => d.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal))
            ?? (ExifDirectoryBase?)directories.OfType<ExifIfd0Directory>().FirstOrDefault(d => d.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal))
            ?? directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();

        var orientation = ifd0 is not null && ifd0.TryGetInt32(ExifDirectoryBase.TagOrientation, out var o) && o is >= 1 and <= 8
            ? (ExifOrientation)o
            : ExifOrientation.Normal;

        return new PhotoMetadata(
            CaptureTime: PhotoMetadata.CombineCaptureTime(
                ParseExifDate(shot?.GetString(ExifDirectoryBase.TagDateTimeOriginal)),
                shot?.GetString(ExifDirectoryBase.TagSubsecondTimeOriginal)),
            Orientation: orientation,
            CameraModel: NullIfBlank(ifd0?.GetString(ExifDirectoryBase.TagModel)),
            Iso: shot is not null && shot.TryGetInt32(ExifDirectoryBase.TagIsoEquivalent, out var iso) && iso > 0 ? iso : null,
            ExposureSeconds: Rational(shot, ExifDirectoryBase.TagExposureTime),
            FNumber: Rational(shot, ExifDirectoryBase.TagFNumber),
            FocalLengthMm: Rational(shot, ExifDirectoryBase.TagFocalLength),
            Focus: FocusPointParser.Read(directories),
            CameraSerial: NullIfBlank(directories.OfType<ExifSubIfdDirectory>()
                .Select(d => d.GetString(ExifDirectoryBase.TagBodySerialNumber))
                .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))));
    }

    private static DateTime? ParseExifDate(string? value) =>
        DateTime.TryParseExact(value?.Trim().TrimEnd('\0'), ExifDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static double? Rational(MetadataExtractor.Directory? directory, int tag) =>
        directory is not null && directory.TryGetRational(tag, out var value) && value.Denominator != 0 && value.ToDouble() > 0
            ? value.ToDouble()
            : null;

    private static string? NullIfBlank(string? value)
    {
        var trimmed = value?.Trim().TrimEnd('\0').Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

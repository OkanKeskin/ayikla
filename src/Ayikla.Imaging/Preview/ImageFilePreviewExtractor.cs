using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using ImageMagick;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// RAW olmayan JPEG dışı görüntüler. PNG: dosyanın kendisi önizlemedir (OpenCV çözer). HEIF (.heic, .heif, .hif):
/// Magick.NET (libheif) ile çözülür ve tam çözünürlükte JPEG'e dönüştürülür; HEIF yön dönüşümleri kapsayıcıdadır ve
/// çözülürken uygulanır, bu yüzden önizleme <see cref="PreviewImage.IsOriented"/> olarak işaretlenir. Kaynak salt okunur.
/// </summary>
public sealed class ImageFilePreviewExtractor : IPreviewExtractor
{
    /// <summary>HEIF'ten üretilen önizleme JPEG kalitesi.</summary>
    public const int HeifJpegQuality = 92;

    static ImageFilePreviewExtractor()
    {
        // Paralellik analiz hattının işçilerinden gelir (OpenCV için de 1 iş parçacığı kullanılıyor).
        ResourceLimits.Thread = 1;
    }

    public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
    {
        byte[] bytes;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true);
            bytes = new byte[stream.Length];
            await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PreviewExtractionException($"Dosya okunamadı: {ex.Message}", ex, isTransient: true);
        }

        if (SupportedFormats.IsHeif(path))
        {
            return DecodeHeif(bytes);
        }

        return PngInfo.TryReadSize(bytes, out var width, out var height)
            ? new PreviewImage(bytes, width, height, PreviewSource.ImageFile)
            : throw new PreviewExtractionException("Dosya geçerli bir PNG değil.");
    }

    private static PreviewImage DecodeHeif(byte[] bytes)
    {
        if (MagickFormatInfo.Create(MagickFormat.Heic) is not { SupportsReading: true })
        {
            throw new PreviewExtractionException("HEIF çözücü yok.");
        }

        try
        {
            using var image = new MagickImage(bytes);
            image.Strip(); // önizleme yalnız piksel taşır; EXIF meta veri dosyadan ayrıca okunur
            image.Format = MagickFormat.Jpeg;
            image.Quality = HeifJpegQuality;
            var jpeg = image.ToByteArray();
            return new PreviewImage(jpeg, (int)image.Width, (int)image.Height, PreviewSource.HeifDecoded, IsOriented: true);
        }
        catch (MagickException ex)
        {
            throw new PreviewExtractionException($"HEIF çözülemedi: {ex.Message}", ex);
        }
    }
}

using Ayikla.Core;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// JPEG dosyalarını doğrudan okur; PNG ve HEIF görüntü çıkarıcısına gider; RAW için önce LibRaw, başarısız olursa ExifTool
/// yedeği. İkisi de kalıcı olarak başarısızsa (Aşama 19) aynı adlı eşlik eden JPEG / HEIF / PNG (RAW + JPEG çifti) kullanılır.
/// </summary>
public sealed class CompositePreviewExtractor(
    IPreviewExtractor jpeg,
    IPreviewExtractor primaryRaw,
    IPreviewExtractor? fallbackRaw,
    IAppLog log,
    IPreviewExtractor? images = null) : IPreviewExtractor
{
    private readonly IPreviewExtractor _images = images ?? new ImageFilePreviewExtractor();

    public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
    {
        if (SupportedFormats.IsJpeg(path))
        {
            return await jpeg.ExtractAsync(path, ct).ConfigureAwait(false);
        }

        if (SupportedFormats.IsPng(path) || SupportedFormats.IsHeif(path))
        {
            return await _images.ExtractAsync(path, ct).ConfigureAwait(false);
        }

        try
        {
            return await ExtractRawAsync(path, ct).ConfigureAwait(false);
        }
        catch (PreviewExtractionException rawError) when (!rawError.IsTransient && Companion(path) is { } companion)
        {
            // Geçici hata (kilitli dosya) için kullanılmaz: RAW sonra yeniden denenir.
            log.Warn($"{Path.GetFileName(path)}: {rawError.Message} Eşlik eden {Path.GetFileName(companion)} kullanılıyor.", rawError);
            try
            {
                return await ExtractAsync(companion, ct).ConfigureAwait(false);
            }
            catch (PreviewExtractionException companionError)
            {
                log.Warn($"{Path.GetFileName(companion)}: {companionError.Message}", companionError);
                throw rawError;
            }
        }
    }

    /// <summary>RAW ile aynı klasörde, aynı adlı (uzantı hariç) görüntü; öncelik <see cref="SupportedFormats.CompanionRank"/>.</summary>
    private static string? Companion(string rawPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(rawPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return null;
            }

            var name = Path.GetFileNameWithoutExtension(rawPath);
            return Directory.EnumerateFiles(directory, name + ".*")
                .Where(f => SupportedFormats.IsImage(f)
                    && string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(SupportedFormats.CompanionRank)
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<PreviewImage> ExtractRawAsync(string path, CancellationToken ct)
    {
        try
        {
            return await primaryRaw.ExtractAsync(path, ct).ConfigureAwait(false);
        }
        catch (PreviewExtractionException primaryError) when (fallbackRaw is not null)
        {
            log.Warn($"{Path.GetFileName(path)}: {primaryError.Message} ExifTool yedeği deneniyor.", primaryError);
            try
            {
                return await fallbackRaw.ExtractAsync(path, ct).ConfigureAwait(false);
            }
            catch (PreviewExtractionException fallbackError) when (primaryError.IsTransient && !fallbackError.IsTransient)
            {
                // Dosya kilitliyse yedek de okuyamaz ve "önizleme yok" der; asıl neden geçici, öyle kalmalı.
                throw new PreviewExtractionException(fallbackError.Message, fallbackError, isTransient: true);
            }
        }
    }
}

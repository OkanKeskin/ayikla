using Ayikla.Core;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>JPEG dosyalarını doğrudan okur; PNG ve HEIF görüntü çıkarıcısına gider; RAW için önce LibRaw, başarısız olursa ExifTool yedeği.</summary>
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

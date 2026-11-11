using Ayikla.Core;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>JPEG dosyalarını doğrudan okur; RAW için önce LibRaw, başarısız olursa ExifTool yedeği.</summary>
public sealed class CompositePreviewExtractor(
    IPreviewExtractor jpeg,
    IPreviewExtractor primaryRaw,
    IPreviewExtractor? fallbackRaw,
    IAppLog log) : IPreviewExtractor
{
    public async Task<PreviewImage> ExtractAsync(string path, CancellationToken ct)
    {
        if (SupportedFormats.IsJpeg(path))
        {
            return await jpeg.ExtractAsync(path, ct).ConfigureAwait(false);
        }

        try
        {
            return await primaryRaw.ExtractAsync(path, ct).ConfigureAwait(false);
        }
        catch (PreviewExtractionException ex) when (fallbackRaw is not null)
        {
            log.Warn($"{Path.GetFileName(path)}: {ex.Message} ExifTool yedeği deneniyor.", ex);
            return await fallbackRaw.ExtractAsync(path, ct).ConfigureAwait(false);
        }
    }
}

using Ayikla.Core.Imaging;

namespace Ayikla.Imaging.Preview;

/// <summary>Kaynak JPEG ise önizleme dosyanın kendisidir; salt okunur okunur.</summary>
public sealed class JpegFilePreviewExtractor : IPreviewExtractor
{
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

        return JpegInfo.TryReadSize(bytes, out var width, out var height)
            ? new PreviewImage(bytes, width, height, PreviewSource.JpegFile)
            : throw new PreviewExtractionException("Dosya geçerli bir JPEG değil.");
    }
}

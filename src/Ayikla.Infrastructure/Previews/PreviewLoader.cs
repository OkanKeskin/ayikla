using Ayikla.Core.Files;
using Ayikla.Core.Imaging;

namespace Ayikla.Infrastructure.Previews;

/// <summary>Büyük önizleme (loupe) için tam boyutlu önizleme JPEG'i.</summary>
public interface IPreviewLoader
{
    /// <summary>Yönü düzeltilmiş JPEG (uzun kenar en çok <see cref="PreviewLoader.MaxLongEdge"/>).</summary>
    /// <exception cref="PreviewExtractionException">Önizleme alınamazsa.</exception>
    Task<byte[]> LoadAsync(PhotoItem item, CancellationToken ct);
}

/// <summary>
/// RAW içindeki gömülü JPEG'i (ya da JPEG / HEIC / PNG'nin kendisini) çıkarıcıdan alır; RAW tam çözülmez (Bölüm 7.1).
/// Kaynak dosya yalnızca okunur. Yön düzeltmesi gerekmiyorsa ve boyut sınırın altındaysa JPEG yeniden kodlanmaz.
/// </summary>
public sealed class PreviewLoader(IPreviewExtractor extractor, IMetadataReader metadata, IThumbnailRenderer renderer) : IPreviewLoader
{
    /// <summary>Bellek sınırı: 6000 px uzun kenar (~36 MP) çoğu gömülü önizlemeyi olduğu gibi taşır.</summary>
    public const int MaxLongEdge = 6000;

    public async Task<byte[]> LoadAsync(PhotoItem item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);

        var path = item.PrimaryPath;
        var preview = await extractor.ExtractAsync(path, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var orientation = preview.IsOriented ? ExifOrientation.Normal : metadata.Read(path)?.Orientation ?? ExifOrientation.Normal;
        if (orientation == ExifOrientation.Normal && preview.LongEdge is > 0 and <= MaxLongEdge)
        {
            return preview.JpegData;
        }

        return await Task.Run(() => renderer.Render(preview, orientation, MaxLongEdge), ct).ConfigureAwait(false);
    }
}

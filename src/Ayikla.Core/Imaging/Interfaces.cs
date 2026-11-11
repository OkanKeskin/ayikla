namespace Ayikla.Core.Imaging;

/// <summary>RAW veya JPEG dosyasından analiz için önizleme JPEG'i çıkarır (Bölüm 7.1). Kaynağı yalnızca okur.</summary>
public interface IPreviewExtractor
{
    /// <exception cref="PreviewExtractionException">Önizleme alınamazsa.</exception>
    Task<PreviewImage> ExtractAsync(string path, CancellationToken ct);
}

/// <summary>EXIF özetini okur. Hiç istisna fırlatmaz; okunamazsa <see cref="PhotoMetadata.Empty"/> döner.</summary>
public interface IMetadataReader
{
    PhotoMetadata Read(string path);
}

/// <summary>Önizlemeden yönü düzeltilmiş küçük resim JPEG'i üretir.</summary>
public interface IThumbnailRenderer
{
    byte[] Render(PreviewImage preview, ExifOrientation orientation, int longEdge);
}

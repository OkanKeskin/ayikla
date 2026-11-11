using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;

namespace Ayikla.Imaging.Preview;

/// <summary>
/// Önizlemeden yönü düzeltilmiş küçük resim üretir (uzun kenar 320 px, JPEG kalite 85; Bölüm 7.3).
/// Çözme, ölçekleme ve yön <see cref="FrameDecoder"/>'dadır.
/// </summary>
public sealed class ThumbnailRenderer : IThumbnailRenderer
{
    public const int JpegQuality = 85;

    public byte[] Render(PreviewImage preview, ExifOrientation orientation, int longEdge)
    {
        using var frame = FrameDecoder.Decode(preview, orientation, longEdge);
        return FrameDecoder.EncodeJpeg(frame, JpegQuality);
    }
}

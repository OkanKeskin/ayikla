using Ayikla.Core.Imaging;
using OpenCvSharp;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Önizlemeyi istenen uzun kenara, yönü düzeltilmiş BGR kareye çözer (Bölüm 5.1). Büyük JPEG'ler
/// azaltılmış ölçekte (1/2, 1/4, 1/8) çözülür. Dönen <see cref="Mat"/>'ı çağıran serbest bırakır.
/// </summary>
public static class FrameDecoder
{
    private static readonly int[] ReductionFactors = [8, 4, 2];

    /// <exception cref="PreviewExtractionException">Önizleme çözülemezse.</exception>
    public static Mat Decode(PreviewImage preview, ExifOrientation orientation, int longEdge)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentOutOfRangeException.ThrowIfLessThan(longEdge, 1);

        using var decoded = Cv2.ImDecode(preview.JpegData, DecodeMode(preview.LongEdge, longEdge));
        if (decoded.Empty())
        {
            throw new PreviewExtractionException("Önizleme çözülemedi.");
        }

        using var scaled = Resize(decoded, longEdge);
        // HEIF gibi kaynaklarda yön çözülürken uygulanmıştır; EXIF yönü bir kez daha uygulanırsa görüntü iki kez döner.
        return Orient(scaled, preview.IsOriented ? ExifOrientation.Normal : orientation);
    }

    /// <summary>
    /// JPEG'in kendi küçültmesiyle (1/2, 1/4, 1/8) en az <paramref name="longEdge"/> uzun kenarlı çözülmüş, yönü düzeltilmiş
    /// kare; yeniden ölçeklenmez. <see cref="Resize"/> ile <see cref="Decode"/>'un verdiği kareyi verir, büyük hali başka ölçüler
    /// (odak noktası, Aşama 23) için ikinci çözme yapılmadan kullanılır.
    /// </summary>
    public static Mat DecodeReduced(PreviewImage preview, ExifOrientation orientation, int longEdge)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentOutOfRangeException.ThrowIfLessThan(longEdge, 1);

        using var decoded = Cv2.ImDecode(preview.JpegData, DecodeMode(preview.LongEdge, longEdge));
        if (decoded.Empty())
        {
            throw new PreviewExtractionException("Önizleme çözülemedi.");
        }

        return Orient(decoded, preview.IsOriented ? ExifOrientation.Normal : orientation);
    }

    /// <summary>Uzun kenarı <paramref name="longEdge"/>'e küçültür; asla büyütmez (o durumda kopya döner).</summary>
    public static Mat Resize(Mat source, int longEdge)
    {
        var scale = (double)longEdge / Math.Max(source.Width, source.Height);
        if (scale >= 1)
        {
            return source.Clone();
        }

        var size = new Size(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)));
        var result = new Mat();
        Cv2.Resize(source, result, size, interpolation: InterpolationFlags.Area);
        return result;
    }

    public static byte[] EncodeJpeg(Mat bgr, int quality)
    {
        Cv2.ImEncode(".jpg", bgr, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, quality));
        return jpeg;
    }

    /// <summary>
    /// JPEG içindeki EXIF yönü her zaman yok sayılır: OpenCV onu kendiliğinden uygular, biz de
    /// <see cref="Orient"/> ile uygularız; ikisi birden olursa görüntü iki kez döner.
    /// </summary>
    private static ImreadModes DecodeMode(int sourceLongEdge, int targetLongEdge)
    {
        var factor = ReductionFactors.FirstOrDefault(f => sourceLongEdge > 0 && sourceLongEdge / f >= targetLongEdge);
        var mode = factor switch
        {
            8 => ImreadModes.ReducedColor8,
            4 => ImreadModes.ReducedColor4,
            2 => ImreadModes.ReducedColor2,
            _ => ImreadModes.Color,
        };
        return mode | ImreadModes.IgnoreOrientation;
    }

    private static Mat Orient(Mat source, ExifOrientation orientation)
    {
        var result = new Mat();
        switch (orientation)
        {
            case ExifOrientation.FlipHorizontal:
                Cv2.Flip(source, result, FlipMode.Y);
                break;
            case ExifOrientation.Rotate180:
                Cv2.Rotate(source, result, RotateFlags.Rotate180);
                break;
            case ExifOrientation.FlipVertical:
                Cv2.Flip(source, result, FlipMode.X);
                break;
            case ExifOrientation.Transpose:
                Cv2.Transpose(source, result);
                break;
            case ExifOrientation.Rotate90:
                Cv2.Rotate(source, result, RotateFlags.Rotate90Clockwise);
                break;
            case ExifOrientation.Transverse:
                using (var rotated = new Mat())
                {
                    Cv2.Rotate(source, rotated, RotateFlags.Rotate180);
                    Cv2.Transpose(rotated, result);
                }

                break;
            case ExifOrientation.Rotate270:
                Cv2.Rotate(source, result, RotateFlags.Rotate90Counterclockwise);
                break;
            default:
                source.CopyTo(result);
                break;
        }

        return result;
    }
}

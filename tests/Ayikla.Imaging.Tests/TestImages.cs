using Ayikla.Core.Imaging;
using OpenCvSharp;

namespace Ayikla.Imaging.Tests;

/// <summary>Testler için sentetik JPEG'ler: gri zemin, sol üst çeyrek işaret renginde.</summary>
public static class TestImages
{
    public static readonly Scalar Red = new(0, 0, 255);

    public static byte[] Jpeg(int width, int height, ExifOrientation? orientation = null, Scalar? markerColor = null)
    {
        using var image = new Mat(height, width, MatType.CV_8UC3, new Scalar(128, 128, 128));
        using (var corner = new Mat(image, new Rect(0, 0, width / 2, height / 2)))
        {
            corner.SetTo(markerColor ?? Red);
        }

        Cv2.ImEncode(".jpg", image, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, 95));
        return orientation is { } o ? WithExifOrientation(jpeg, o) : jpeg;
    }

    /// <summary>SOI'den hemen sonra yalnızca Orientation etiketi içeren bir APP1/EXIF segmenti ekler.</summary>
    public static byte[] WithExifOrientation(byte[] jpeg, ExifOrientation orientation)
    {
        var value = (byte)orientation;
        byte[] app1 =
        [
            0xFF, 0xE1, 0x00, 0x22,                          // APP1, uzunluk 34
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, // TIFF başlığı (little endian), IFD0 ofseti 8
            0x01, 0x00,                                      // 1 giriş
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00,  // 0x0112 Orientation, SHORT, adet 1
            value, 0x00, 0x00, 0x00,                         // değer
            0x00, 0x00, 0x00, 0x00,                          // sonraki IFD yok
        ];

        return [.. jpeg.AsSpan(0, 2), .. app1, .. jpeg.AsSpan(2)];
    }

    /// <summary>Görüntünün verilen köşesindeki küçük bölgenin ortalama rengi işaret rengine yakın mı?</summary>
    public static bool CornerIsMarker(Mat image, Corner corner, Scalar? markerColor = null)
    {
        var marker = markerColor ?? Red;
        var size = Math.Max(2, Math.Min(image.Width, image.Height) / 10);
        var x = corner is Corner.TopRight or Corner.BottomRight ? image.Width - size : 0;
        var y = corner is Corner.BottomLeft or Corner.BottomRight ? image.Height - size : 0;
        using var region = new Mat(image, new Rect(x, y, size, size));
        var mean = Cv2.Mean(region);
        return Math.Abs(mean.Val0 - marker.Val0) < 40 && Math.Abs(mean.Val1 - marker.Val1) < 40 && Math.Abs(mean.Val2 - marker.Val2) < 40;
    }

    public enum Corner
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }
}

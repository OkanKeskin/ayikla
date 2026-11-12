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

    /// <summary>
    /// Kenar yönleri dağınık (izotropik) sentetik doku: daireler, rastgele açılı çizgiler ve üçgenler.
    /// Eksene paralel dikdörtgen kullanılmaz; yatay/dikey kenarlar yön ölçümünü yanıltır.
    /// </summary>
    public static Mat Texture(int width, int height, int seed = 7)
    {
        var random = new Random(seed);
        var image = new Mat(height, width, MatType.CV_8UC3, new Scalar(128, 128, 128));
        Scalar Gray() { var v = random.Next(20, 236); return new Scalar(v, v, v); }
        Point P() => new(random.Next(width), random.Next(height));

        for (var i = 0; i < 260; i++)
        {
            switch (i % 3)
            {
                case 0:
                    Cv2.Circle(image, P(), random.Next(4, 60), Gray(), -1, LineTypes.AntiAlias);
                    break;
                case 1:
                    Cv2.Line(image, P(), P(), Gray(), random.Next(1, 5), LineTypes.AntiAlias);
                    break;
                default:
                    var c = P();
                    Point Near() => new(c.X + random.Next(-70, 71), c.Y + random.Next(-70, 71));
                    Cv2.FillConvexPoly(image, [c, Near(), Near()], Gray(), LineTypes.AntiAlias);
                    break;
            }
        }

        return image;
    }

    public static Mat ToGray(Mat bgr)
    {
        var gray = new Mat();
        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
        return gray;
    }

    public static Mat GaussianBlurred(Mat source, double sigma)
    {
        var result = new Mat();
        if (sigma <= 0)
        {
            source.CopyTo(result);
        }
        else
        {
            Cv2.GaussianBlur(source, result, new Size(0, 0), sigma);
        }

        return result;
    }

    /// <summary>Doğrusal hareket çekirdeği: <paramref name="angleDegrees"/> yönünde (görüntü koordinatlarında, y aşağı) uzunluk boyunca ortalama.</summary>
    public static Mat MotionBlurred(Mat source, int length, double angleDegrees)
    {
        using var kernel = new Mat(length, length, MatType.CV_32F, Scalar.All(0));
        var center = new Point2f((length - 1) / 2f, (length - 1) / 2f);
        var radians = angleDegrees * Math.PI / 180;
        var dx = (float)Math.Cos(radians) * (length - 1) / 2f;
        var dy = (float)Math.Sin(radians) * (length - 1) / 2f;
        Cv2.Line(kernel, new Point(center.X - dx, center.Y - dy), new Point(center.X + dx, center.Y + dy), Scalar.All(1), 1);
        var sum = Cv2.Sum(kernel).Val0;
        kernel.ConvertTo(kernel, MatType.CV_32F, 1 / sum);

        var result = new Mat();
        Cv2.Filter2D(source, result, -1, kernel);
        return result;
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

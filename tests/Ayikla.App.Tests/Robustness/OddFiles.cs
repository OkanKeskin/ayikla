using ImageMagick;
using OpenCvSharp;

namespace Ayikla.App.Tests.Robustness;

/// <summary>Geçici klasöre garip ama gerçekte karşılaşılabilecek dosyalar yazar (Aşama 7.2, Task 1). Her üretici yazdığı yolu döner.</summary>
internal static class OddFiles
{
    /// <summary>Keskin kenarlı, dokulu, tekrarlanabilir sahne (BGR).</summary>
    public static Mat Scene(int width, int height, int seed = 1)
    {
        var mat = new Mat(height, width, MatType.CV_8UC3, new Scalar(90, 110, 130));
        var random = new Random(seed);
        var count = Math.Max(8, width * height / 20000);
        for (var i = 0; i < count; i++)
        {
            var color = new Scalar(random.Next(256), random.Next(256), random.Next(256));
            var p = new Point(random.Next(width), random.Next(height));
            var size = Math.Max(2, Math.Min(width, height) / 12);
            if (i % 2 == 0)
            {
                Cv2.Rectangle(mat, new Rect(p.X, p.Y, random.Next(1, size), random.Next(1, size)), color, -1);
            }
            else
            {
                Cv2.Circle(mat, p, random.Next(1, size), color, 2);
            }
        }

        return mat;
    }

    public static byte[] Jpeg(Mat mat, int quality = 92, bool progressive = false)
    {
        var parameters = new List<ImageEncodingParam> { new(ImwriteFlags.JpegQuality, quality) };
        if (progressive)
        {
            parameters.Add(new ImageEncodingParam(ImwriteFlags.JpegProgressive, 1));
        }

        Cv2.ImEncode(".jpg", mat, out var bytes, [.. parameters]);
        return bytes;
    }

    private static string Write(string folder, string name, byte[] bytes)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] SceneJpeg(int width = 1600, int height = 1200, int seed = 1)
    {
        using var scene = Scene(width, height, seed);
        return Jpeg(scene);
    }

    public static string ZeroByte(string folder) => Write(folder, "sifir.jpg", []);

    public static string TruncatedJpeg(string folder)
    {
        var jpeg = SceneJpeg();
        return Write(folder, "yarim.jpg", jpeg[..(jpeg.Length / 2)]);
    }

    public static string RandomBytes(string folder, string extension, int seed = 7)
    {
        var bytes = new byte[200_000];
        new Random(seed).NextBytes(bytes);
        return Write(folder, $"rastgele{extension}", bytes);
    }

    public static string JpegRenamedAs(string folder, string extension) => Write(folder, $"aslinda-jpeg{extension}", SceneJpeg());

    public static string GrayscaleJpeg(string folder)
    {
        using var scene = Scene(1600, 1200);
        using var gray = scene.CvtColor(ColorConversionCodes.BGR2GRAY);
        return Write(folder, "gri.jpg", Jpeg(gray));
    }

    public static string CmykJpeg(string folder)
    {
        using var image = new MagickImage(SceneJpeg());
        image.ColorSpace = ColorSpace.CMYK;
        image.Format = MagickFormat.Jpeg;
        return Write(folder, "cmyk.jpg", image.ToByteArray());
    }

    public static string ProgressiveJpeg(string folder)
    {
        using var scene = Scene(1600, 1200);
        return Write(folder, "asamali.jpg", Jpeg(scene, progressive: true));
    }

    public static string Png16Bit(string folder)
    {
        using var scene = Scene(1600, 1200);
        using var deep = new Mat();
        scene.ConvertTo(deep, MatType.CV_16UC3, 257);
        Cv2.ImEncode(".png", deep, out var png);
        return Write(folder, "derin16.png", png);
    }

    public static string PngWithAlpha(string folder)
    {
        using var scene = Scene(1600, 1200);
        using var bgra = scene.CvtColor(ColorConversionCodes.BGR2BGRA);
        Cv2.ImEncode(".png", bgra, out var png);
        return Write(folder, "saydam.png", png);
    }

    public static string PalettePng(string folder)
    {
        using var scene = Scene(1600, 1200);
        Cv2.ImEncode(".png", scene, out var png);
        using var image = new MagickImage(png);
        image.Format = MagickFormat.Png8;
        return Write(folder, "palet.png", image.ToByteArray());
    }

    public static string OnePixelJpeg(string folder)
    {
        using var pixel = new Mat(1, 1, MatType.CV_8UC3, new Scalar(10, 200, 30));
        return Write(folder, "bir-piksel.jpg", Jpeg(pixel));
    }

    public static string PanoramaJpeg(string folder) => Write(folder, "panorama.jpg", SceneJpeg(12000, 400, seed: 3));

    public static string HugePng(string folder)
    {
        using var scene = Scene(16000, 12000, seed: 5);
        Cv2.ImEncode(".png", scene, out var png, new ImageEncodingParam(ImwriteFlags.PngCompression, 1));
        return Write(folder, "dev.png", png);
    }

    public static string ConstantJpeg(string folder, byte gray)
    {
        using var flat = new Mat(1200, 1600, MatType.CV_8UC3, new Scalar(gray, gray, gray));
        return Write(folder, $"sabit-{gray}.jpg", Jpeg(flat));
    }

    /// <summary>1600×1200 sahne, yalnız Orientation etiketli elle kurulmuş EXIF (1–8). Pikseller döndürülmez.</summary>
    public static string JpegWithOrientation(string folder, int orientation)
    {
        var jpeg = SceneJpeg(seed: 10 + orientation);
        byte[] app1 =
        [
            0xFF, 0xE1, 0x00, 0x22,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00,
            (byte)orientation, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
        return Write(folder, $"yon-{orientation}.jpg", [.. jpeg[..2], .. app1, .. jpeg[2..]]);
    }

    /// <summary>SOI'den hemen sonra geçersiz IFD ofsetli bir EXIF (APP1) bölümü.</summary>
    public static string JpegWithBrokenExif(string folder)
    {
        var jpeg = SceneJpeg(seed: 20);
        byte[] payload = [.. "Exif\0\0"u8, (byte)'I', (byte)'I', 42, 0, 0xF0, 0xFF, 0xFF, 0xFF, 1, 2, 3, 4, 5, 6, 7, 8];
        var length = payload.Length + 2;
        byte[] app1 = [0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF), .. payload];
        return Write(folder, "bozuk-exif.jpg", [.. jpeg[..2], .. app1, .. jpeg[2..]]);
    }

    /// <summary>Gerçek bir RAW örneğinin ilk %30'u; örnek yoksa null.</summary>
    public static string? TruncatedRaw(string folder, string sampleFile)
    {
        var sample = Path.Combine(EndToEnd.SamplesDirectory, sampleFile);
        if (!File.Exists(sample))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(sample);
        return Write(folder, $"kesik-{sampleFile}", bytes[..(bytes.Length * 3 / 10)]);
    }
}

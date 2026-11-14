using OpenCvSharp;

namespace Ayikla.Imaging.Tests.Samples;

/// <summary>
/// Kontrollü bozma işlemleri (Aşama 7.2, Task 2). Ölçek parametreleri analiz çözünürlüğü (uzun kenar 1024) birimindedir;
/// kaynak daha büyükse <c>× uzunKenar / 1024</c> ile ölçeklenir. Hepsi yeni bir <see cref="Mat"/> döner.
/// </summary>
public static class Degradation
{
    private static double Scale(Mat bgr) => Math.Max(bgr.Width, bgr.Height) / 1024.0;

    public static Mat Gaussian(Mat bgr, double sigma1024)
    {
        var result = new Mat();
        Cv2.GaussianBlur(bgr, result, new Size(0, 0), sigma1024 * Scale(bgr));
        return result;
    }

    /// <summary>Doğrusal hareket çekirdeği: <paramref name="length1024"/> uzunluğunda, <paramref name="angleDeg"/> açılı çizgi.</summary>
    public static Mat Motion(Mat bgr, int length1024, double angleDeg)
    {
        var length = Math.Max(1, (int)Math.Round(length1024 * Scale(bgr)));
        var size = length % 2 == 0 ? length + 1 : length;
        using var kernel = new Mat(size, size, MatType.CV_32FC1, Scalar.All(0));
        var c = size / 2.0;
        var dx = Math.Cos(angleDeg * Math.PI / 180) * (length / 2.0);
        var dy = -Math.Sin(angleDeg * Math.PI / 180) * (length / 2.0);
        Cv2.Line(kernel, new Point((int)Math.Round(c - dx), (int)Math.Round(c - dy)), new Point((int)Math.Round(c + dx), (int)Math.Round(c + dy)), Scalar.All(1), 1);
        var sum = Cv2.Sum(kernel).Val0;
        using var normalized = kernel / sum;
        var result = new Mat();
        Cv2.Filter2D(bgr, result, -1, normalized.ToMat(), borderType: BorderTypes.Reflect);
        return result;
    }

    /// <summary>Doğrusal ışıkta 2^ev çarpanı (sRGB → doğrusal → × → kırp → sRGB).</summary>
    public static Mat Exposure(Mat bgr, double ev)
    {
        var factor = Math.Pow(2, ev);
        var lut = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var c = i / 255.0;
            var linear = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            var scaled = Math.Min(1, linear * factor);
            var srgb = scaled <= 0.0031308 ? scaled * 12.92 : (1.055 * Math.Pow(scaled, 1 / 2.4)) - 0.055;
            lut[i] = (byte)Math.Clamp(Math.Round(srgb * 255), 0, 255);
        }

        using var table = Mat.FromPixelData(1, 256, MatType.CV_8UC1, lut);
        var result = new Mat();
        Cv2.LUT(bgr, table, result);
        return result;
    }

    /// <summary>Kaynak çözünürlüğünde σ standart sapmalı Gauss gürültüsü (ISO benzetimi), tohumlu.</summary>
    public static Mat Noise(Mat bgr, double sigma, int seed)
    {
        using var wide = new Mat();
        bgr.ConvertTo(wide, MatType.CV_16SC3);
        using var noise = new Mat(bgr.Size(), MatType.CV_16SC3);
        var rng = new RNG((ulong)seed);
        rng.Fill(noise, DistributionType.Normal, Scalar.All(0), Scalar.All(sigma));
        using var sum = new Mat();
        Cv2.Add(wide, noise, sum);
        var result = new Mat();
        sum.ConvertTo(result, MatType.CV_8UC3);
        return result;
    }

    public static Mat Recompress(Mat bgr, int quality)
    {
        Cv2.ImEncode(".jpg", bgr, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, quality));
        return Cv2.ImDecode(jpeg, ImreadModes.Color);
    }
}

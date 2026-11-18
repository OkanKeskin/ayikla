using Ayikla.Core.Analysis;
using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

public class ExposureAnalyzerTests
{
    private readonly ExposureAnalyzer _analyzer = new();

    /// <summary>
    /// 100×100 kare: son <paramref name="count"/> piksel (alttan) <paramref name="special"/>, gerisi <paramref name="rest"/>.
    /// Alttan doldurulur: üst yarıda kalan, üst kenara değen patlak gökyüzü sayılır (Aşama 12).
    /// </summary>
    private static Mat Pixels(int count, Scalar special, Scalar rest)
    {
        var image = new Mat(100, 100, MatType.CV_8UC3, rest);
        for (var i = 0; i < count; i++)
        {
            image.Set(99 - (i / 100), i % 100, new Vec3b((byte)special.Val0, (byte)special.Val1, (byte)special.Val2));
        }

        return image;
    }

    [Fact]
    public void Normal_image_has_no_flag()
    {
        using var texture = Texture(1024, 768);

        var result = _analyzer.Analyze(texture);

        Assert.Equal(ExposureFlag.None, result.Flag);
        Assert.InRange(result.MeanLuma, 60, 200);
    }

    [Fact]
    public void Brightened_image_is_overexposed()
    {
        using var texture = Texture(1024, 768);
        using var bright = new Mat();
        Cv2.Add(texture, new Scalar(150, 150, 150), bright); // doygun toplama: 255'te kırpılır

        var result = _analyzer.Analyze(bright);

        Assert.Equal(ExposureFlag.Overexposed, result.Flag);
        Assert.True(result.ClippedRatio > 0.08);
    }

    [Fact]
    public void Darkened_image_is_underexposed()
    {
        using var texture = Texture(1024, 768);
        using var dark = new Mat();
        texture.ConvertTo(dark, MatType.CV_8UC3, 0.05);

        Assert.Equal(ExposureFlag.Underexposed, _analyzer.Analyze(dark).Flag);
    }

    [Fact]
    public void Very_dark_mean_is_underexposed_even_without_black_pixels()
    {
        using var flat = new Mat(100, 100, MatType.CV_8UC3, new Scalar(20, 20, 20));

        var result = _analyzer.Analyze(flat);

        Assert.Equal(ExposureFlag.Underexposed, result.Flag);
        Assert.Equal(0, result.DarkRatio);
        Assert.Equal(20, result.MeanLuma, precision: 0);
    }

    [Theory]
    [InlineData(800, ExposureFlag.None)]          // tam %8: eşik kesin büyüktür (> %8)
    [InlineData(810, ExposureFlag.Overexposed)]   // %8,1
    public void Overexposure_threshold_is_exclusive(int clippedPixels, ExposureFlag expected)
    {
        using var image = Pixels(clippedPixels, Scalar.All(255), Scalar.All(128));

        Assert.Equal(expected, _analyzer.Analyze(image).Flag);
    }

    [Theory]
    [InlineData(4500, ExposureFlag.None)]          // tam %45 karanlık, ortalama ≥ 25
    [InlineData(4510, ExposureFlag.Underexposed)]  // %45,1
    public void Underexposure_threshold_is_exclusive(int darkPixels, ExposureFlag expected)
    {
        // Kalan pikseller aydınlık konu değil (Y < 128, Aşama 13): yalnız karanlık oran sınırı sınanır.
        using var image = Pixels(darkPixels, Scalar.All(0), Scalar.All(100));

        Assert.Equal(expected, _analyzer.Analyze(image).Flag);
    }

    [Fact]
    public void Reports_per_channel_clipping()
    {
        // Saf kırmızı Y'de kırpılmaz (Y ≈ 76) ama kırmızı kanal patlamıştır.
        using var image = Pixels(3000, new Scalar(0, 0, 255), Scalar.All(128));

        var result = _analyzer.Analyze(image);

        Assert.Equal(0.30, result.ClippedRed, precision: 3);
        Assert.Equal(0, result.ClippedGreen);
        Assert.Equal(0, result.ClippedBlue);
        Assert.Equal(0, result.ClippedRatio);
    }

    [Fact]
    public void Histogram_sums_to_pixel_count()
    {
        using var texture = Texture(640, 480);

        var result = _analyzer.Analyze(texture);

        Assert.Equal(256, result.Histogram.Count);
        Assert.Equal(640 * 480, result.Histogram.Sum());
    }

    [Fact]
    public void Clipped_sky_in_the_upper_half_is_not_overexposed()
    {
        // Aşama 12 (düğün seti DSC07340): dış çekimde yalnız gökyüzü patlak; kişiler ve zemin doğru pozlanmış.
        using var image = new Mat(100, 100, MatType.CV_8UC3, Scalar.All(128));
        Cv2.Rectangle(image, new Rect(0, 0, 100, 30), Scalar.All(255), -1);

        var result = _analyzer.Analyze(image);

        Assert.Equal(ExposureFlag.None, result.Flag);
        Assert.Equal(0.30, result.ClippedRatio, 2);
    }

    [Fact]
    public void Clipped_region_reaching_the_lower_half_is_overexposed()
    {
        // Gökyüzünden zemine inen patlak (açık setteki anıt karesi) gökyüzü değildir.
        using var image = new Mat(100, 100, MatType.CV_8UC3, Scalar.All(128));
        Cv2.Rectangle(image, new Rect(0, 0, 100, 30), Scalar.All(255), -1);
        Cv2.Rectangle(image, new Rect(40, 30, 20, 41), Scalar.All(255), -1);

        Assert.Equal(ExposureFlag.Overexposed, _analyzer.Analyze(image).Flag);
    }

    [Fact]
    public void Clipped_clothing_with_well_exposed_faces_is_not_overexposed()
    {
        // Aşama 12 (DSC08682): flaşta beyaz gömlek patlak, yüzler doğru pozlanmış.
        using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.All(128));
        Cv2.Rectangle(image, new Rect(60, 120, 80, 60), Scalar.All(255), -1);
        var exposure = _analyzer.Analyze(image);
        Assert.Equal(ExposureFlag.Overexposed, exposure.Flag);

        Assert.Equal(ExposureFlag.None, ExposureAnalyzer.WithFaces(exposure, image, [new Rect(70, 40, 60, 70)]));
        Assert.Equal(ExposureFlag.Overexposed, ExposureAnalyzer.WithFaces(exposure, image, []));
    }

    [Fact]
    public void Blown_out_face_keeps_overexposed()
    {
        using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.All(128));
        Cv2.Rectangle(image, new Rect(60, 120, 80, 60), Scalar.All(255), -1);
        Cv2.Rectangle(image, new Rect(80, 60, 40, 30), Scalar.All(255), -1); // yüzün yarısı patlak
        var exposure = _analyzer.Analyze(image);

        Assert.Equal(ExposureFlag.Overexposed, ExposureAnalyzer.WithFaces(exposure, image, [new Rect(70, 40, 60, 70)]));
    }

    [Fact]
    public void Face_veto_keeps_underexposed_in_a_dark_frame()
    {
        // Aşama 12 son inceleme: karanlık salonda flaş portresi, beyaz gömlek patlak, fon %45'ten çok karanlık. Yüz kuralı
        // "aşırı aydınlık"ı kaldırınca "aşırı karanlık" kontrolü yeniden yapılır (gömleksiz aynı kare karanlık sayılırdı).
        // Yüz aydınlık konu eşiğinin (Y 128) altında: gömleksiz aynı kare karanlık sayılır; patlak gömlek aydınlık konu
        // sayılmaz (Aşama 13).
        using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.All(0));
        var face = new Rect(70, 40, 60, 70);
        Cv2.Rectangle(image, face, Scalar.All(100), -1);
        Cv2.Rectangle(image, new Rect(60, 120, 80, 60), Scalar.All(255), -1);
        var exposure = _analyzer.Analyze(image);
        Assert.Equal(ExposureFlag.Overexposed, exposure.Flag);

        Assert.Equal(ExposureFlag.Underexposed, ExposureAnalyzer.WithFaces(exposure, image, [face]));
    }

    [Fact]
    public void Face_does_not_cancel_a_heavy_blowout()
    {
        // Aşama 12 son inceleme: dekordaki tek bir sahte yüz, karenin yarısı patlakken mutlak bayrağı kaldırmamalı.
        using var image = new Mat(200, 200, MatType.CV_8UC3, Scalar.All(128));
        Cv2.Rectangle(image, new Rect(0, 100, 200, 100), Scalar.All(255), -1);
        var exposure = _analyzer.Analyze(image);

        Assert.Equal(ExposureFlag.Overexposed, ExposureAnalyzer.WithFaces(exposure, image, [new Rect(70, 20, 60, 70)]));
    }

    /// <summary>100×100 kare, satır satır: <paramref name="black"/> satır 0, <paramref name="mid"/> satır 60, kalanı <paramref name="lit"/>.</summary>
    private static Mat Bands(int black, int mid, byte lit)
    {
        var image = new Mat(100, 100, MatType.CV_8UC3, Scalar.All(lit));
        Cv2.Rectangle(image, new Rect(0, 0, 100, black), Scalar.All(0), -1);
        Cv2.Rectangle(image, new Rect(0, black, 100, mid), Scalar.All(60), -1);
        return image;
    }

    [Fact]
    public void Dark_background_with_a_lit_subject_is_not_underexposed()
    {
        // Aşama 13 (düğün seti DSC08962): gece fonunda ışıkla aydınlanmış gelin. Karanlık oran %45'i aşıyor ama ortalama
        // normal ve karenin %10'u aydınlık: karanlık bölge fondur.
        using var image = Bands(50, 40, 200);

        var result = _analyzer.Analyze(image);

        Assert.True(result.DarkRatio > 0.45);
        Assert.Equal(ExposureFlag.None, result.Flag);
    }

    [Fact]
    public void Dark_frame_without_a_lit_subject_is_underexposed()
    {
        using var image = Bands(50, 50, 60);

        Assert.Equal(ExposureFlag.Underexposed, _analyzer.Analyze(image).Flag);
    }

    [Fact]
    public void Very_dark_mean_is_underexposed_even_with_a_lit_subject()
    {
        using var image = Bands(75, 15, 150);

        var result = _analyzer.Analyze(image);

        Assert.True(result.MeanLuma < 25, $"ortalama {result.MeanLuma:F1}");
        Assert.Equal(ExposureFlag.Underexposed, result.Flag);
    }
}

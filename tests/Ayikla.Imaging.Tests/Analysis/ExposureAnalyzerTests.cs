using Ayikla.Core.Analysis;
using Ayikla.Imaging.Analysis;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

public class ExposureAnalyzerTests
{
    private readonly ExposureAnalyzer _analyzer = new();

    /// <summary>100×100 kare: ilk <paramref name="count"/> piksel <paramref name="special"/>, gerisi <paramref name="rest"/>.</summary>
    private static Mat Pixels(int count, Scalar special, Scalar rest)
    {
        var image = new Mat(100, 100, MatType.CV_8UC3, rest);
        for (var i = 0; i < count; i++)
        {
            image.Set(i / 100, i % 100, new Vec3b((byte)special.Val0, (byte)special.Val1, (byte)special.Val2));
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
        using var image = Pixels(darkPixels, Scalar.All(0), Scalar.All(200));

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
}
